using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;
using Microsoft.Win32;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Resident background tray host for DisplayShot Eccentric.
    /// Completely isolated from DisplayShot Basic (separate window title, mutexes, Run value, and INI).
    /// </summary>
    internal static class EccentricBackground
    {
        public static string WindowTitle { get { return EditionProfile.Eccentric.BackgroundWindowTitle; } }
        public const int WM_CAPTURE = 0x8000 + 1, WM_QUIT_BACKGROUND = 0x8000 + 2;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string RunValue { get { return EditionProfile.Eccentric.RunValueName; } }

        public static bool IsResidentProcess;

        static IntPtr ResidentWindow() { return FindWindow(null, WindowTitle); }

        public static bool IsEnabled
        {
            get
            {
                return IsResidentProcess
                    ? !EccentricResidentContext.Current.ExitAfterCapture
                    : ResidentWindow() != IntPtr.Zero;
            }
        }

        public static void SetEnabled(bool on)
        {
            if (IsResidentProcess)
            {
                EccentricResidentContext.Current.ExitAfterCapture = !on;
                return;
            }
            IntPtr w = ResidentWindow();
            if (on && w == IntPtr.Zero)
            {
                using (Process p = Process.Start(Application.ExecutablePath, "--background --announce"))
                {
                    try { p.WaitForInputIdle(5000); }
                    catch (InvalidOperationException) { }
                }
            }
            else if (!on && w != IntPtr.Zero)
            {
                PostMessage(w, WM_QUIT_BACKGROUND, IntPtr.Zero, IntPtr.Zero);
            }
        }

        public static bool StartWithWindows
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunValue) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\" --background");
                    else k.DeleteValue(RunValue, false);
                }
                if (value) SetEnabled(true);
            }
        }

        public static bool RequestCapture()
        {
            IntPtr w = ResidentWindow();
            if (w == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(w, out pid);
            AllowSetForegroundWindow(pid);
            return PostMessage(w, WM_CAPTURE, IntPtr.Zero, IntPtr.Zero);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
    }

    internal sealed class EccentricResidentContext : ApplicationContext
    {
        public static EccentricResidentContext Current;
        public bool ExitAfterCapture;

        const int MOD_NOREPEAT = 0x4000;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly MessageWindow window;
        readonly Control uiMarshaler;
        readonly ShortcutRegistry shortcuts = new ShortcutRegistry();
        readonly Dictionary<int, string> registeredHotkeyActions = new Dictionary<int, string>();
        readonly PinStateStore pinStore;
        readonly PinManager pinManager;
        readonly HistoryStore historyStore;
        readonly SessionManager sessionManager;
        readonly ArtifactLeaseStore leaseStore;
        readonly SessionBannerForm sessionBanner;
        readonly EccentricIpcHost ipcHost;

        ToolStripMenuItem miCapture, miDelay, miRepeat, miMonitor, miStartup;
        ToolStripMenuItem miHideRestorePins, miRecentHistory, miStopAgentSession;
        EccentricOverlayForm overlay;
        TrayToast toast;
        PreviewToastForm previewToast;
        CooperativeCaptureLease activeLease;

        public EccentricResidentContext(bool announce)
        {
            Current = this;
            window = new MessageWindow(this);
            uiMarshaler = new Control();
            IntPtr unusedHandle = uiMarshaler.Handle;
            GC.KeepAlive(unusedHandle);

            pinStore = new PinStateStore();
            pinManager = new PinManager(pinStore, uiMarshaler);
            pinManager.ReAnnotateHandler = delegate(PinRecord pin, Bitmap bmp)
            {
                OpenEditOverlay(bmp, pin != null ? pin.PinId : null);
            };
            pinManager.OcrHandler = delegate(PinRecord pin, Bitmap bmp)
            {
                string srcPath = pin != null && !string.IsNullOrEmpty(pin.SourceArtifactPath) && File.Exists(pin.SourceArtifactPath)
                    ? pin.SourceArtifactPath
                    : CreateLazyPngForOcr(bmp);
                if (!string.IsNullOrEmpty(srcPath) && File.Exists(srcPath))
                {
                    LaunchOcrReview(srcPath);
                }
            };

            string spoolRoot, keptRoot;
            ResolveHistoryRoots(out spoolRoot, out keptRoot);
            HistoryRetentionMode historyMode = ParseHistoryMode(EccentricSettings.Current.HistoryMode);
            historyStore = new HistoryStore(spoolRoot, keptRoot, historyMode);
            if (historyMode == HistoryRetentionMode.SessionOnly)
            {
                historyStore.RecoverAndSweepOrphanedSpool();
            }

            sessionManager = new SessionManager();
            leaseStore = new ArtifactLeaseStore(EccentricCaptureHandoff.GetLazyCacheRoot(null));
            sessionBanner = new SessionBannerForm(sessionManager, pinStore, pinManager);

            string pipeName = LocalPipeIpc.BuildPipeName(EccentricSettings.Current.ProfileRoot);
            ipcHost = new EccentricIpcHost(
                pipeName,
                Application.ExecutablePath,
                EccentricSettings.Current.ProfileRoot,
                sessionManager,
                pinStore,
                historyStore,
                leaseStore,
                uiMarshaler,
                pinManager,
                null);
            ipcHost.AttachBanner(sessionBanner);

            shortcuts.LoadFromSettings(EccentricSettings.Current);
            SyncLegacyInteractiveHotkey();

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.Font = Theme.UiAt(Native.MonitorScale(Cursor.Position));
            EccentricUiTheme.ThemeChanged += delegate
            {
                try { menu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current); } catch { }
            };

            miCapture = new ToolStripMenuItem(FormatMenuLabel("Capture Region", "capture.interactive"));
            miCapture.Font = new Font(menu.Font, FontStyle.Bold);
            miCapture.Click += delegate { StartCapture(); };

            miDelay = new ToolStripMenuItem("Capture Delayed");
            for (int i = 0; i < DelayCaptureConfig.PresetSeconds.Length; i++)
            {
                int sec = DelayCaptureConfig.PresetSeconds[i];
                ToolStripMenuItem miPreset = new ToolStripMenuItem(sec.ToString(CultureInfo.InvariantCulture) + " seconds");
                miPreset.Click += delegate { StartDelayCapture(sec); };
                miDelay.DropDownItems.Add(miPreset);
            }

            miRepeat = new ToolStripMenuItem(FormatMenuLabel("Repeat Last Region", "capture.repeat"));
            miRepeat.Click += delegate { StartRepeatCapture(); };

            miMonitor = new ToolStripMenuItem(FormatMenuLabel("Capture Current Monitor", "capture.monitor"));
            miMonitor.Click += delegate { StartMonitorCapture(); };

            ToolStripMenuItem miPinClipboard = new ToolStripMenuItem("Pin Clipboard Image");
            miPinClipboard.Click += delegate { PinClipboardImageAction(); };

            ToolStripMenuItem miPinCard = new ToolStripMenuItem("Pin Text / Color Swatch...");
            miPinCard.Click += delegate { PinCardDialogAction(); };

            miHideRestorePins = new ToolStripMenuItem("Hide / Restore All Pins");
            miHideRestorePins.Click += delegate
            {
                bool hidden = pinManager.ToggleHideRestoreAll();
                miHideRestorePins.Text = hidden ? "Restore All Pins" : "Hide / Restore All Pins";
            };

            ToolStripMenuItem miRecoverPins = new ToolStripMenuItem("Recover Off-Screen Pins");
            miRecoverPins.Click += delegate
            {
                int recovered = pinManager.RecoverOffscreen();
                ShowToast(
                    recovered > 0 ? "Pins recovered" : "All pins visible",
                    recovered > 0 ? recovered.ToString(CultureInfo.InvariantCulture) + " off-screen pin(s) moved onto primary monitor." : "No pins were off-screen.",
                    3500);
            };

            ToolStripMenuItem miDisableClickThrough = new ToolStripMenuItem("Disable Click-Through on All Pins");
            miDisableClickThrough.Click += delegate { pinManager.DisableAllClickThrough(); };

            miRecentHistory = new ToolStripMenuItem("Recent History");
            miRecentHistory.DropDownOpening += delegate { PopulateRecentHistoryMenu(); };
            miRecentHistory.DropDownItems.Add(new ToolStripMenuItem("(Loading...)"));

            miStopAgentSession = new ToolStripMenuItem("Stop Active Agent Session");
            miStopAgentSession.Click += delegate
            {
                int closed = ipcHost.RevokeAllActiveSessions("Stopped by user from tray menu.");
                ShowToast("Agent session stopped", closed > 0 ? closed.ToString(CultureInfo.InvariantCulture) + " ephemeral pin(s) closed." : "Active agent session revoked.", 4000);
            };

            miStartup = new ToolStripMenuItem("Start with Windows");
            miStartup.Click += delegate { EccentricBackground.StartWithWindows = !EccentricBackground.StartWithWindows; };

            ToolStripMenuItem miImportBasic = new ToolStripMenuItem("Import Safe Preferences from Basic...");
            miImportBasic.Click += delegate { ImportSafePreferencesFromBasic(); };

            ToolStripMenuItem miShelf = new ToolStripMenuItem("Image Shelf...");
            miShelf.Click += delegate
            {
                ShelfForm sf = new ShelfForm(historyStore,
                    delegate(string p)
                    {
                        Bitmap bmp;
                        ImageHeaderInfo hdr;
                        string c, e;
                        if (ImageFileCodec.TryLoadBitmapBounded(p, out bmp, out hdr, out c, out e))
                        {
                            using (bmp) OpenEditOverlay(bmp, null);
                        }
                    },
                    delegate(string p)
                    {
                        Bitmap bmp;
                        ImageHeaderInfo hdr;
                        string c, e;
                        if (ImageFileCodec.TryLoadBitmapBounded(p, out bmp, out hdr, out c, out e))
                        {
                            using (bmp)
                            {
                                PinRecord pin;
                                string pErr;
                                pinManager.CreateUserImagePin(bmp, null, null, 0, p, out pin, out pErr);
                            }
                        }
                    });
                sf.Show();
            };

            ToolStripMenuItem miCompose = new ToolStripMenuItem("Beautify && Compose...");
            miCompose.Click += delegate
            {
                BeautifyComposeForm bf = new BeautifyComposeForm(null);
                bf.Show();
            };

            ToolStripMenuItem miSettings = new ToolStripMenuItem("Settings && Diagnostics...");
            miSettings.Click += delegate
            {
                using (SettingsDiagnosticsForm dlg = new SettingsDiagnosticsForm(EccentricSettings.Current, shortcuts, delegate { ConfigureOptionalHotkeys(false); }))
                    dlg.ShowDialog();
            };

            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { Quit(); };

            ToolStripMenuItem miScroll = new ToolStripMenuItem("Scroll Capture (Vertical / Horizontal)...");
            miScroll.Click += delegate
            {
                StartRegionPicker(delegate(Rectangle region)
                {
                    using (ScrollCaptureForm sf = new ScrollCaptureForm(region))
                    {
                        if (sf.ShowDialog() == DialogResult.OK && sf.ResultBitmap != null)
                        {
                            using (Bitmap stitched = sf.ResultBitmap) OpenEditOverlay(stitched, null);
                        }
                    }
                });
            };

            ToolStripMenuItem miRecord = new ToolStripMenuItem("Record Region (GIF / MP4)...");
            miRecord.Click += delegate
            {
                StartRegionPicker(delegate(Rectangle region)
                {
                    RecordForm rf = new RecordForm(region);
                    rf.Show();
                });
            };

            menu.Items.AddRange(new ToolStripItem[]
            {
                miCapture,
                miDelay,
                miRepeat,
                miMonitor,
                miScroll,
                miRecord,
                new ToolStripSeparator(),
                miPinClipboard,
                miPinCard,
                miHideRestorePins,
                miRecoverPins,
                miDisableClickThrough,
                new ToolStripSeparator(),
                miRecentHistory,
                miShelf,
                miCompose,
                miStopAgentSession,
                new ToolStripSeparator(),
                miSettings,
                miStartup,
                miImportBasic,
                new ToolStripSeparator(),
                miExit
            });
            menu.Opening += delegate
            {
                miStartup.Checked = EccentricBackground.StartWithWindows;
                miCapture.Text = FormatMenuLabel("Capture Region", "capture.interactive");
                miRepeat.Text = FormatMenuLabel("Repeat Last Region", "capture.repeat");
                miMonitor.Text = FormatMenuLabel("Capture Current Monitor", "capture.monitor");
                bool anyActive = ipcHost.HasAnyActiveSession();
                miStopAgentSession.Visible = anyActive;
                miStopAgentSession.Enabled = anyActive;
            };

            tray.Icon = SmallAppIcon();
            tray.Text = FormatTrayTooltip();
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) StartCapture(); };
            tray.Visible = true;
            pinStore.RecoveryRouteAvailable = true;

            try
            {
                ipcHost.Start();
            }
            catch (Exception)
            {
            }

            ConfigureOptionalHotkeys(announce);
        }

        void SyncLegacyInteractiveHotkey()
        {
            EccentricSettings cfg = EccentricSettings.Current;
            ShortcutBinding interactive = shortcuts.GetBinding("capture.interactive");
            if (interactive == null) return;

            if (!interactive.Enabled && cfg.GlobalHotkeyEnabled && cfg.GlobalHotkeyVk > 0)
            {
                string combo = !string.IsNullOrEmpty(cfg.GlobalHotkeyLabel)
                    ? cfg.GlobalHotkeyLabel
                    : ShortcutParser.FormatCombo(cfg.GlobalHotkeyModifiers, cfg.GlobalHotkeyVk);
                string err;
                shortcuts.SetBinding("capture.interactive", true, combo, out err);
            }
        }

        void ConfigureOptionalHotkeys(bool announce)
        {
            ShortcutBinding[] all = shortcuts.GetAllBindings();
            int nextId = 1;
            List<ShortcutBinding> conflicts = new List<ShortcutBinding>();
            List<string> activeLabels = new List<string>();

            for (int i = 0; i < all.Length; i++)
            {
                ShortcutBinding b = all[i];
                if (!b.IsGlobal || !b.Enabled || b.VirtualKey <= 0)
                {
                    continue;
                }

                int hotkeyId = nextId++;
                bool ok = RegisterHotKey(
                    window.Handle,
                    hotkeyId,
                    b.Modifiers | MOD_NOREPEAT,
                    b.VirtualKey);

                if (ok)
                {
                    registeredHotkeyActions[hotkeyId] = b.ActionId;
                    if (!string.IsNullOrEmpty(b.DisplayCombo))
                    {
                        activeLabels.Add(b.DisplayCombo);
                    }
                }
                else
                {
                    shortcuts.RecordExternalConflict(b.ActionId, "Win32 RegisterHotKey failed");
                    conflicts.Add(b);
                }
            }

            if (conflicts.Count > 0)
            {
                ShortcutBinding first = conflicts[0];
                string combo = string.IsNullOrEmpty(first.DisplayCombo) ? first.ActionId : first.DisplayCombo;
                ShowToast(
                    combo + " could not be registered",
                    "Use the DisplayShot Eccentric tray icon or menu to capture.",
                    9000);
            }
            else if (announce)
            {
                if (activeLabels.Count > 0)
                {
                    ShowToast(
                        "DisplayShot Eccentric is running in the background",
                        "Press " + activeLabels[0] + " or click the tray icon to capture.",
                        5000);
                }
                else
                {
                    ShowToast(
                        "DisplayShot Eccentric is running in the background",
                        "Click the DisplayShot Eccentric icon in the tray to capture.",
                        5000);
                }
            }
        }

        string FormatMenuLabel(string title, string actionId)
        {
            ShortcutBinding b = shortcuts.GetBinding(actionId);
            if (b != null && b.Enabled && !b.RegistrationConflict && !string.IsNullOrEmpty(b.DisplayCombo))
            {
                return title + "  (" + b.DisplayCombo + ")";
            }
            return title;
        }

        string FormatTrayTooltip()
        {
            ShortcutBinding interactive = shortcuts.GetBinding("capture.interactive");
            if (interactive != null && interactive.Enabled && !interactive.RegistrationConflict && !string.IsNullOrEmpty(interactive.DisplayCombo))
            {
                return EditionProfile.Eccentric.DisplayName + " (" + interactive.DisplayCombo + ")";
            }
            return EditionProfile.Eccentric.DisplayName;
        }

        void DispatchShortcutAction(string actionId)
        {
            if (string.Equals(actionId, "capture.delay", StringComparison.OrdinalIgnoreCase))
            {
                StartDelayCapture(DelayCaptureConfig.PresetSeconds[0]);
                return;
            }
            if (string.Equals(actionId, "capture.repeat", StringComparison.OrdinalIgnoreCase))
            {
                StartRepeatCapture();
                return;
            }
            if (string.Equals(actionId, "capture.monitor", StringComparison.OrdinalIgnoreCase))
            {
                StartMonitorCapture();
                return;
            }
            StartCapture();
        }

        void ShowToast(string title, string detail, int milliseconds)
        {
            if (toast != null) toast.Close();
            toast = new TrayToast(title, detail, milliseconds);
            toast.FormClosed += delegate { toast = null; };
            toast.Show();
        }

        void ReleaseActiveLease()
        {
            if (activeLease != null)
            {
                activeLease.Dispose();
                activeLease = null;
            }
        }

        bool EnsureNotAlreadyCapturing()
        {
            if (overlay != null) { EccentricProgram.ForceForeground(overlay.Handle); return false; }
            IntPtr other = FindWindow(null, EccentricProgram.OverlayTitle);
            if (other != IntPtr.Zero) { EccentricProgram.ForceForeground(other); return false; }
            return true;
        }

        void StartCapture()
        {
            StartCaptureWithOptionalRect(null);
        }

        void StartDelayCapture(int seconds)
        {
            if (!EnsureNotAlreadyCapturing()) return;

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
            {
                ShowToast("DisplayShot Eccentric capture busy", "Another DisplayShot capture is already active.", 4000);
                return;
            }

            activeLease = lease;
            bool proceed = false;
            try
            {
                if (toast != null)
                {
                    toast.Close();
                    EccentricCaptureHandoff.SafeDwmFlush();
                }
                proceed = EccentricCaptureHandoff.RunDelayCountdown(seconds, null);
                if (!proceed)
                {
                    ReleaseActiveLease();
                    return;
                }
                LaunchOverlayLocked(null);
            }
            catch
            {
                ReleaseActiveLease();
                throw;
            }
        }

        void StartRepeatCapture()
        {
            if (!EnsureNotAlreadyCapturing()) return;

            RepeatRegionState state = new RepeatRegionState(
                EccentricSettings.Current.LastCaptureRect.HasValue ? EccentricSettings.Current.LastCaptureRect.Value : IntRect.Empty,
                EccentricSettings.Current.LastCaptureTopology,
                DateTime.UtcNow);

            IntRect targetRect;
            string rCode, rErr;
            if (!state.TryValidateForRepeat(EccentricCaptureHandoff.GetCurrentMonitorBounds(), out targetRect, out rCode, out rErr))
            {
                ShowToast("Cannot repeat last region", rErr, 6000);
                return;
            }

            StartCaptureWithOptionalRect(targetRect.ToDrawingRectangle());
        }

        void StartMonitorCapture()
        {
            if (!EnsureNotAlreadyCapturing()) return;

            MonitorDescriptor[] monitors = EccentricCaptureHandoff.GetCurrentMonitors();
            MonitorDescriptor selected;
            string err;
            if (!MonitorSelector.TrySelectUnderPoint(monitors, Cursor.Position.X, Cursor.Position.Y, out selected, out err))
            {
                ShowToast("Cannot capture current monitor", err, 5000);
                return;
            }

            StartCaptureWithOptionalRect(selected.Bounds.ToDrawingRectangle());
        }

        void StartCaptureWithOptionalRect(Rectangle? initialScreenRect)
        {
            if (!EnsureNotAlreadyCapturing()) return;

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
            {
                ShowToast("DisplayShot Eccentric capture busy", "Another DisplayShot capture is already active.", 4000);
                return;
            }

            activeLease = lease;
            try
            {
                if (toast != null)
                {
                    toast.Close();
                    EccentricCaptureHandoff.SafeDwmFlush();
                }
                LaunchOverlayLocked(initialScreenRect);
            }
            catch
            {
                ReleaseActiveLease();
                throw;
            }
        }

        void LaunchOverlayLocked(Rectangle? initialScreenRect)
        {
            overlay = EccentricProgram.CreateOverlay();
            if (initialScreenRect.HasValue)
            {
                overlay.SetPreselectedScreenRect(initialScreenRect.Value);
            }
            AttachOverlayHandlers(overlay, null);
            overlay.Show();
        }

        void AttachOverlayHandlers(EccentricOverlayForm targetOverlay, string updatePinId)
        {
            targetOverlay.CaptureCompleted += delegate(object sender, CaptureCompletedEventArgs e)
            {
                OnOverlayCaptureCompleted(e, updatePinId);
            };
            targetOverlay.FormClosed += delegate
            {
                if (overlay == targetOverlay)
                {
                    overlay = null;
                }
                targetOverlay.Dispose();
                ReleaseActiveLease();
                GC.Collect();
                if (ExitAfterCapture) Quit();
            };
        }

        void OnOverlayCaptureCompleted(CaptureCompletedEventArgs e, string updatePinId)
        {
            if (e == null || e.Image == null) return;

            byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(e.Image);
            string label = e.ContainsRedactions
                ? "Redacted Capture"
                : (!string.IsNullOrEmpty(e.SavedPath) ? Path.GetFileName(e.SavedPath) : "Capture");

            if (historyStore.Mode != HistoryRetentionMode.Off)
            {
                HistoryEntry histEntry;
                string hCode, hErr;
                historyStore.AddCapture(
                    pngBytes,
                    e.Image.Width,
                    e.Image.Height,
                    e.ContainsRedactions,
                    label,
                    null,
                    out histEntry,
                    out hCode,
                    out hErr);
            }

            if (!string.IsNullOrEmpty(updatePinId))
            {
                string pinErr;
                if (pinManager.UpdatePinVisual(updatePinId, e.Image, 0, out pinErr))
                {
                    return;
                }
            }

            if (e.PinRequested)
            {
                PinRecord pin;
                string pinErr;
                if (!pinManager.CreateUserImagePin(e.Image, null, null, 0, e.SavedPath, out pin, out pinErr))
                {
                    ShowToast("Could not create pin", pinErr ?? "Unknown error.", 4000);
                }
                return;
            }

            string statusText;
            if (!string.IsNullOrEmpty(e.SavedPath))
            {
                statusText = e.CopiedToClipboard ? "Saved & copied to clipboard" : "Saved capture";
            }
            else if (e.CopiedToClipboard)
            {
                statusText = "Copied to clipboard";
            }
            else
            {
                statusText = "Capture ready";
            }

            ShowCapturePreviewToast(e.Image, statusText, e.SavedPath);
        }

        void ShowCapturePreviewToast(Bitmap bmp, string statusText, string savedPath)
        {
            if (previewToast != null && !previewToast.IsDisposed)
            {
                previewToast.Close();
            }

            previewToast = new PreviewToastForm(bmp, statusText, savedPath);
            previewToast.OnPinClicked = delegate(Bitmap img, string path)
            {
                PinRecord pin;
                string err;
                if (!pinManager.CreateUserImagePin(img, null, null, 0, path, out pin, out err))
                {
                    ShowToast("Pin failed", err ?? "Unable to pin image.", 4000);
                }
            };
            previewToast.OnEditClicked = delegate(Bitmap img, string path)
            {
                OpenEditOverlay(img, null);
            };
            previewToast.OnOcrClicked = delegate(Bitmap img, string path)
            {
                string srcPath = !string.IsNullOrEmpty(path) && File.Exists(path) ? path : CreateLazyPngForOcr(img);
                if (!string.IsNullOrEmpty(srcPath) && File.Exists(srcPath))
                {
                    LaunchOcrReview(srcPath);
                }
            };
            previewToast.FormClosed += delegate
            {
                previewToast = null;
            };
            previewToast.Show();
        }

        string CreateLazyPngForOcr(Bitmap bmp)
        {
            if (bmp == null) return null;
            try
            {
                byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
                LeaseEntry entry;
                string code, err;
                if (leaseStore.CreateLeasedArtifact(pngBytes, ".png", "image", "image/png", bmp.Width, bmp.Height,
                    EditionProfile.Eccentric.Id, ResourceBudgets.DefaultLeaseMinutes, false, out entry, out code, out err))
                {
                    return entry.Path;
                }
            }
            catch { }
            return null;
        }

        void LaunchOcrReview(string imagePath)
        {
            string packsDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs");
            string ocrPack = Path.Combine(packsDir, "ocr-tesseract");
            string barPack = Path.Combine(packsDir, "barcode-zbar");
            OcrReviewForm f = new OcrReviewForm(imagePath, ocrPack, barPack, null);
            f.Show();
        }

        void StartRegionPicker(Action<Rectangle> onPicked)
        {
            if (onPicked == null) return;
            if (!EnsureNotAlreadyCapturing()) return;

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
            {
                ShowToast("DisplayShot Eccentric capture busy", "Another DisplayShot capture is already active.", 4000);
                return;
            }

            activeLease = lease;
            try
            {
                Rectangle desktop = Native.VirtualScreen;
                WindowList windows = new WindowList(desktop);
                GdiSurface snap = GdiSurface.CaptureScreen(desktop);
                try
                {
                    overlay = new EccentricOverlayForm(snap, desktop, windows);
                }
                catch
                {
                    snap.Dispose();
                    throw;
                }
                overlay.OnRegionSelected = delegate(Rectangle picked)
                {
                    ReleaseActiveLease();
                    if (picked.Width >= 16 && picked.Height >= 16)
                    {
                        onPicked(picked);
                    }
                };
                overlay.FormClosed += delegate
                {
                    overlay = null;
                    ReleaseActiveLease();
                };
                overlay.Show();
            }
            catch
            {
                ReleaseActiveLease();
                throw;
            }
        }

        void OpenEditOverlay(Bitmap bmp, string updatePinId)
        {
            if (bmp == null) return;
            if (!EnsureNotAlreadyCapturing()) return;

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
            {
                ShowToast("DisplayShot Eccentric capture busy", "Another DisplayShot capture is already active.", 4000);
                return;
            }

            activeLease = lease;
            try
            {
                overlay = EccentricOverlayForm.CreateForEdit(bmp);
                AttachOverlayHandlers(overlay, updatePinId);
                overlay.Show();
            }
            catch
            {
                ReleaseActiveLease();
                throw;
            }
        }

        void PinClipboardImageAction()
        {
            PinRecord pin;
            string err;
            if (!pinManager.PinClipboardImageOneTime(out pin, out err))
            {
                ShowToast("Cannot pin clipboard image", err ?? "Clipboard does not contain a valid image.", 4000);
            }
        }

        void PinCardDialogAction()
        {
            using (PinCardInputDialog dlg = new PinCardInputDialog())
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                PinRecord pin;
                string err;
                bool ok = dlg.IsSwatch
                    ? pinManager.PinColorSwatch(dlg.CardValue, null, out pin, out err)
                    : pinManager.PinTextCard(dlg.CardValue, null, out pin, out err);
                if (!ok)
                {
                    ShowToast("Cannot pin card", err ?? "Invalid card input.", 4000);
                }
            }
        }

        void PopulateRecentHistoryMenu()
        {
            for (int i = 0; i < miRecentHistory.DropDownItems.Count; i++)
            {
                ToolStripMenuItem oldItem = miRecentHistory.DropDownItems[i] as ToolStripMenuItem;
                if (oldItem != null && oldItem.Image != null)
                {
                    Image img = oldItem.Image;
                    oldItem.Image = null;
                    img.Dispose();
                }
            }
            miRecentHistory.DropDownItems.Clear();

            List<HistoryEntry> entries = historyStore.ListForHumanUi();
            if (entries.Count == 0)
            {
                ToolStripMenuItem empty = new ToolStripMenuItem("(No recent captures)");
                empty.Enabled = false;
                miRecentHistory.DropDownItems.Add(empty);
                return;
            }

            int start = Math.Max(0, entries.Count - 15);
            for (int i = entries.Count - 1; i >= start; i--)
            {
                miRecentHistory.DropDownItems.Add(CreateHistoryEntryMenuItem(entries[i]));
            }

            miRecentHistory.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem miClearRecent = new ToolStripMenuItem("Clear Recent (Non-Kept)");
            miClearRecent.Click += delegate { historyStore.ClearRecent(); };
            miRecentHistory.DropDownItems.Add(miClearRecent);
        }

        ToolStripMenuItem CreateHistoryEntryMenuItem(HistoryEntry entry)
        {
            string prefix = entry.Kept ? "[Kept] " : "";
            string red = entry.Redacted ? "[Redacted] " : "";
            string itemText = string.Format(
                CultureInfo.InvariantCulture,
                "{0}{1}{2} ({3}x{4})",
                prefix,
                red,
                string.IsNullOrEmpty(entry.Label) ? entry.EntryId : entry.Label,
                entry.WidthPx,
                entry.HeightPx);

            ToolStripMenuItem miEntry = new ToolStripMenuItem(itemText);
            string thumbPath = historyStore.GetOrCreateThumbnail(entry.EntryId, 48);
            if (!string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath))
            {
                Bitmap thumbBmp;
                ImageHeaderInfo hdr;
                string tCode, tErr;
                if (ImageFileCodec.TryLoadBitmapBounded(thumbPath, out thumbBmp, out hdr, out tCode, out tErr))
                {
                    miEntry.Image = thumbBmp;
                }
            }

            ToolStripMenuItem miCopyBack = new ToolStripMenuItem("Restore to Clipboard");
            miCopyBack.Click += delegate
            {
                if (string.IsNullOrEmpty(entry.ImagePath) || !File.Exists(entry.ImagePath)) return;
                Bitmap loaded;
                ImageHeaderInfo hdr;
                string lCode, lErr;
                if (ImageFileCodec.TryLoadBitmapBounded(entry.ImagePath, out loaded, out hdr, out lCode, out lErr))
                {
                    using (loaded)
                    {
                        ClipboardService.WriteImage(loaded);
                    }
                }
            };

            ToolStripMenuItem miPinHist = new ToolStripMenuItem("Pin to Screen");
            miPinHist.Click += delegate
            {
                if (string.IsNullOrEmpty(entry.ImagePath) || !File.Exists(entry.ImagePath)) return;
                Bitmap loaded;
                ImageHeaderInfo hdr;
                string lCode, lErr;
                if (ImageFileCodec.TryLoadBitmapBounded(entry.ImagePath, out loaded, out hdr, out lCode, out lErr))
                {
                    using (loaded)
                    {
                        PinRecord p;
                        string pErr;
                        pinManager.CreateUserImagePin(loaded, null, null, 0, entry.ImagePath, out p, out pErr);
                    }
                }
            };

            ToolStripMenuItem miReopen = new ToolStripMenuItem("Reopen in Editor");
            miReopen.Click += delegate
            {
                if (string.IsNullOrEmpty(entry.ImagePath) || !File.Exists(entry.ImagePath)) return;
                Bitmap loaded;
                ImageHeaderInfo hdr;
                string lCode, lErr;
                if (ImageFileCodec.TryLoadBitmapBounded(entry.ImagePath, out loaded, out hdr, out lCode, out lErr))
                {
                    using (loaded)
                    {
                        OpenEditOverlay(loaded, null);
                    }
                }
            };

            ToolStripMenuItem miKeep = new ToolStripMenuItem(entry.Kept ? "Kept" : "Keep Permanently");
            miKeep.Enabled = !entry.Kept;
            miKeep.Click += delegate
            {
                HistoryEntry kept;
                string kCode, kErr;
                historyStore.KeepEntry(entry.EntryId, out kept, out kCode, out kErr);
            };

            ToolStripMenuItem miDelete = new ToolStripMenuItem("Delete");
            miDelete.Click += delegate
            {
                string dCode, dErr;
                historyStore.DeleteEntry(entry.EntryId, entry.Kept, out dCode, out dErr);
            };

            miEntry.DropDownItems.AddRange(new ToolStripItem[]
            {
                miCopyBack,
                miPinHist,
                miReopen,
                new ToolStripSeparator(),
                miKeep,
                miDelete
            });
            return miEntry;
        }

        static void ResolveHistoryRoots(out string spoolRoot, out string keptRoot)
        {
            string baseRoot = !string.IsNullOrEmpty(EccentricSettings.Current.DataRoot)
                ? EccentricSettings.Current.DataRoot
                : EccentricSettings.Current.ProfileRoot;
            string err;
            if (!PathSafety.TryEnsureWritableRoot(baseRoot, true, out err))
            {
                baseRoot = Path.Combine(Path.GetTempPath(), "DisplayShot.Eccentric");
                PathSafety.TryEnsureWritableRoot(baseRoot, true, out err);
            }
            spoolRoot = Path.Combine(baseRoot, "history-spool");
            keptRoot = Path.Combine(baseRoot, "history-kept");
        }

        static HistoryRetentionMode ParseHistoryMode(string modeStr)
        {
            if (string.Equals(modeStr, "off", StringComparison.OrdinalIgnoreCase))
            {
                return HistoryRetentionMode.Off;
            }
            if (string.Equals(modeStr, "durable", StringComparison.OrdinalIgnoreCase))
            {
                return HistoryRetentionMode.Durable;
            }
            return HistoryRetentionMode.SessionOnly;
        }

        internal static void RunBasicMigrationDialog(IWin32Window owner)
        {
            string basicIniPath = EccentricSettings.DefaultBasicIniPath();
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "Select DisplayShot Basic settings (DisplayShot.ini)";
                dlg.Filter = "INI files (*.ini)|*.ini|All files (*.*)|*.*";
                dlg.CheckFileExists = true;
                dlg.FileName = File.Exists(basicIniPath) ? Path.GetFileName(basicIniPath) : EditionProfile.Basic.IniFileName;
                string initialDir = Path.GetDirectoryName(basicIniPath);
                if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir))
                    dlg.InitialDirectory = initialDir;
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                basicIniPath = dlg.FileName;
            }

            BasicMigrationPreview preview = EccentricSettings.PreviewMigrationFromBasic(basicIniPath);
            StringBuilder msg = new StringBuilder();
            msg.AppendLine("Copy safe preferences from DisplayShot Basic (read-only):");
            msg.AppendLine("Source: " + preview.SourcePath);
            msg.AppendLine();
            msg.AppendLine("Will import:");
            msg.AppendLine("  - Save folder: " + (preview.SaveFolder ?? "(unchanged)"));
            msg.AppendLine("  - Also copy when saving: " + (preview.CopyOnSave.HasValue ? (preview.CopyOnSave.Value ? "Yes" : "No") : "(unchanged)"));
            msg.AppendLine("  - Hidden toolbar buttons: " + (preview.HiddenButtons != null ? (preview.HiddenButtons.Length == 0 ? "(none)" : preview.HiddenButtons) : "(unchanged)"));
            msg.AppendLine();
            msg.AppendLine("Explicitly excluded (never modified or imported):");
            msg.AppendLine("  - " + string.Join(", ", preview.ExcludedKeys));
            msg.AppendLine();
            msg.Append("Apply copy-only import into DisplayShot.Eccentric.ini?");

            if (MessageBox.Show(owner, msg.ToString(), EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;

            string error;
            if (!EccentricSettings.Current.ApplyMigrationFromBasic(basicIniPath, out error))
            {
                MessageBox.Show(owner, "Import failed:\n" + error, EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(owner, "Safe preferences copied to DisplayShot.Eccentric.ini.\nDisplayShot.ini was not modified.", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ImportSafePreferencesFromBasic()
        {
            RunBasicMigrationDialog(null);
        }

        void Quit()
        {
            foreach (int hotkeyId in registeredHotkeyActions.Keys)
            {
                UnregisterHotKey(window.Handle, hotkeyId);
            }
            registeredHotkeyActions.Clear();
            ReleaseActiveLease();

            if (pinStore != null)
            {
                pinStore.OnRecoveryRouteLost();
                pinStore.RecoveryRouteAvailable = false;
            }
            if (ipcHost != null)
            {
                ipcHost.Dispose();
            }
            if (pinManager != null)
            {
                pinManager.CloseAllForms();
            }
            if (sessionBanner != null && !sessionBanner.IsDisposed)
            {
                sessionBanner.Close();
                sessionBanner.Dispose();
            }
            if (previewToast != null && !previewToast.IsDisposed)
            {
                previewToast.Close();
            }
            if (historyStore != null && historyStore.Mode == HistoryRetentionMode.SessionOnly)
            {
                historyStore.CleanupSessionSpool();
            }

            if (toast != null) toast.Close();
            tray.Visible = false;
            tray.Dispose();
            if (uiMarshaler != null && !uiMarshaler.IsDisposed)
            {
                uiMarshaler.Dispose();
            }
            window.DestroyHandle();
            ExitThread();
        }

        static Icon SmallAppIcon()
        {
            Icon distinct = EccentricAssets.CreateEccentricTrayIcon();
            if (distinct != null) return distinct;
            IntPtr[] large = new IntPtr[1], small = new IntPtr[1];
            if (ExtractIconEx(Application.ExecutablePath, 0, large, small, 1) > 0 && small[0] != IntPtr.Zero)
                return Icon.FromHandle(small[0]);
            return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }

        sealed class MessageWindow : NativeWindow
        {
            readonly EccentricResidentContext owner;

            public MessageWindow(EccentricResidentContext owner)
            {
                this.owner = owner;
                CreateParams cp = new CreateParams();
                cp.Caption = EccentricBackground.WindowTitle;
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_HOTKEY)
                {
                    int hotkeyId = m.WParam.ToInt32();
                    string actionId;
                    if (owner.registeredHotkeyActions.TryGetValue(hotkeyId, out actionId))
                    {
                        owner.DispatchShortcutAction(actionId);
                    }
                    else
                    {
                        owner.StartCapture();
                    }
                    return;
                }
                if (m.Msg == EccentricBackground.WM_CAPTURE)
                {
                    owner.StartCapture();
                    return;
                }
                if (m.Msg == EccentricBackground.WM_QUIT_BACKGROUND)
                {
                    if (owner.overlay != null) owner.ExitAfterCapture = true;
                    else owner.Quit();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, int modifiers, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, int count);
    }
}
