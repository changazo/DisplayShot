using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Coordinates M2 Eccentric capture workflows (delay countdown, monitor selection,
    /// repeat-region topology checks, lazy clipboard cache root, and --capture-request handoff).
    /// </summary>
    internal static class EccentricCaptureHandoff
    {
        public static MonitorDescriptor[] GetCurrentMonitors()
        {
            Screen[] screens = Screen.AllScreens;
            MonitorDescriptor[] list = new MonitorDescriptor[screens.Length];
            for (int i = 0; i < screens.Length; i++)
            {
                Screen s = screens[i];
                MonitorDescriptor d = new MonitorDescriptor();
                d.Index = i;
                d.DeviceName = s.DeviceName ?? "";
                d.Bounds = IntRect.FromDrawingRectangle(s.Bounds);
                d.WorkingArea = IntRect.FromDrawingRectangle(s.WorkingArea);
                d.IsPrimary = s.Primary;
                Point center = new Point(
                    s.Bounds.Left + s.Bounds.Width / 2,
                    s.Bounds.Top + s.Bounds.Height / 2);
                d.ScaleFactor = Native.MonitorScale(center);
                list[i] = d;
            }
            return list;
        }

        public static IntRect[] GetCurrentMonitorBounds()
        {
            MonitorDescriptor[] monitors = GetCurrentMonitors();
            IntRect[] bounds = new IntRect[monitors.Length];
            for (int i = 0; i < monitors.Length; i++)
            {
                bounds[i] = monitors[i].Bounds;
            }
            return bounds;
        }

        public static string GetLazyCacheRoot(string preferredRoot)
        {
            string err;
            if (!string.IsNullOrEmpty(preferredRoot) && PathSafety.TryEnsureWritableRoot(preferredRoot, true, out err))
            {
                return preferredRoot;
            }

            if (!string.IsNullOrEmpty(EccentricSettings.Current.DataRoot))
            {
                string dataCache = Path.Combine(EccentricSettings.Current.DataRoot, "clipboard-cache");
                if (PathSafety.TryEnsureWritableRoot(dataCache, true, out err))
                {
                    return dataCache;
                }
            }

            string profileCache = Path.Combine(EccentricSettings.Current.ProfileRoot, "clipboard-cache");
            if (PathSafety.TryEnsureWritableRoot(profileCache, true, out err))
            {
                return profileCache;
            }

            string tempCache = Path.Combine(Path.GetTempPath(), "DisplayShot.Eccentric", "clipboard-cache");
            PathSafety.TryEnsureWritableRoot(tempCache, true, out err);
            return tempCache;
        }

        public static byte[] EncodeCleanPngBytes(Bitmap bmp)
        {
            using (Bitmap clean = ImageFileCodec.CloneClean32bppArgb(bmp))
            using (MemoryStream ms = new MemoryStream())
            {
                clean.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        public static bool RunDelayCountdown(int delaySeconds, IWin32Window owner)
        {
            string err;
            if (!DelayCaptureConfig.TryValidateDelay(delaySeconds, out err))
            {
                return false;
            }

            using (DelayCountdownForm dlg = new DelayCountdownForm(delaySeconds))
            {
                DialogResult res = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
                if (res != DialogResult.OK)
                {
                    return false;
                }
            }

            SafeDwmFlush();
            return true;
        }

        public static void SafeDwmFlush()
        {
            try
            {
                DwmFlush();
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
            catch (Exception)
            {
            }
        }

        public static int RunHandoffRequest(string requestFilePath)
        {
            CaptureHandoffRequest req;
            string code;
            string err;
            if (!InteractiveHandoff.ReadRequest(requestFilePath, EditionKind.Eccentric, out req, out code, out err))
            {
                return ExitCodes.FromErrorCode(code);
            }

            if (DateTime.UtcNow >= req.DeadlineUtc.ToUniversalTime())
            {
                PublishErrorResult(req, ErrorCodes.INTERNAL_ERROR, ErrorCodes.TIMEOUT, "Capture handoff request deadline expired before execution.");
                return ExitCodes.InternalError;
            }

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
            {
                PublishStatusResult(req, "busy", ErrorCodes.BUSY, null, "Another DisplayShot capture is already active.");
                return ExitCodes.BusyOrConflict;
            }

            using (lease)
            {
                MonitorDescriptor selectedMonitor = null;
                IntRect repeatRect = IntRect.Empty;

                if (req.Mode == "delay")
                {
                    if (!DelayCaptureConfig.TryValidateDelay(req.DelaySeconds, out err))
                    {
                        PublishErrorResult(req, ErrorCodes.INVALID_ARGUMENT, null, err);
                        return ExitCodes.InvalidArgument;
                    }
                }
                else if (req.Mode == "monitor")
                {
                    MonitorDescriptor[] monitors = GetCurrentMonitors();
                    bool ok = req.MonitorIndex.HasValue
                        ? MonitorSelector.TrySelectByIndex(monitors, req.MonitorIndex.Value, out selectedMonitor, out err)
                        : MonitorSelector.TrySelectUnderPoint(monitors, Cursor.Position.X, Cursor.Position.Y, out selectedMonitor, out err);
                    if (!ok)
                    {
                        PublishErrorResult(req, ErrorCodes.INVALID_ARGUMENT, null, err);
                        return ExitCodes.InvalidArgument;
                    }
                }
                else if (req.Mode == "repeat")
                {
                    RepeatRegionState repeatState = new RepeatRegionState(
                        EccentricSettings.Current.LastCaptureRect.HasValue ? EccentricSettings.Current.LastCaptureRect.Value : IntRect.Empty,
                        EccentricSettings.Current.LastCaptureTopology,
                        DateTime.UtcNow);
                    string rCode, rErr;
                    if (!repeatState.TryValidateForRepeat(GetCurrentMonitorBounds(), out repeatRect, out rCode, out rErr))
                    {
                        if (rCode == "TOPOLOGY_CHANGED")
                        {
                            PublishStatusResult(req, "busy", ErrorCodes.BUSY, ErrorCodes.TOPOLOGY_CHANGED, rErr);
                            return ExitCodes.BusyOrConflict;
                        }
                        PublishErrorResult(req, ErrorCodes.INVALID_ARGUMENT, null, rErr);
                        return ExitCodes.InvalidArgument;
                    }
                }

                string summary = DescribeRequest(req, selectedMonitor, repeatRect);
                string destination = !string.IsNullOrEmpty(req.OutputPath)
                    ? "Save selected crop to: " + req.OutputPath
                    : "Publish selected crop via temporary 20-minute artifact lease";

                bool timedOut = false;
                bool approved = false;
                using (CaptureApprovalForm prompt = new CaptureApprovalForm(
                    string.IsNullOrEmpty(req.CallerLabel) ? "Automation Caller" : req.CallerLabel,
                    summary,
                    destination,
                    req.DeadlineUtc))
                {
                    DialogResult dr = prompt.ShowDialog();
                    timedOut = prompt.TimedOut;
                    approved = dr == DialogResult.OK;
                }

                if (timedOut)
                {
                    PublishErrorResult(req, ErrorCodes.INTERNAL_ERROR, ErrorCodes.TIMEOUT, "Capture approval prompt timed out.");
                    return ExitCodes.InternalError;
                }

                if (!approved)
                {
                    PublishStatusResult(req, "denied", ErrorCodes.APPROVAL_DENIED, ErrorCodes.APPROVAL_DENIED, "User denied desktop capture request.");
                    return ExitCodes.ApprovalDenied;
                }

                SafeDwmFlush();

                if (req.Mode == "delay")
                {
                    if (!RunDelayCountdown(req.DelaySeconds, null))
                    {
                        PublishStatusResult(req, "cancelled", ErrorCodes.CANCELLED, null, "Delayed capture cancelled by user.");
                        return ExitCodes.Cancelled;
                    }
                }

                if (req.Mode == "monitor")
                {
                    using (Bitmap crop = Capture.CaptureRegion(selectedMonitor.Bounds.ToDrawingRectangle()))
                    {
                        EccentricSettings.Current.LastCaptureRect = selectedMonitor.Bounds;
                        EccentricSettings.Current.LastCaptureTopology = GetCurrentMonitorBounds();
                        EccentricSettings.Current.SaveBestEffort();
                        return CommitCropAndPublish(req, crop, "Monitor capture completed.");
                    }
                }

                if (req.Mode == "repeat")
                {
                    RepeatRegionState recheck = new RepeatRegionState(repeatRect, EccentricSettings.Current.LastCaptureTopology, DateTime.UtcNow);
                    string rCode, rErr;
                    IntRect verifiedRect;
                    if (!recheck.TryValidateForRepeat(GetCurrentMonitorBounds(), out verifiedRect, out rCode, out rErr))
                    {
                        PublishStatusResult(req, "busy", ErrorCodes.BUSY, ErrorCodes.TOPOLOGY_CHANGED, rErr);
                        return ExitCodes.BusyOrConflict;
                    }

                    using (Bitmap crop = Capture.CaptureRegion(verifiedRect.ToDrawingRectangle()))
                    {
                        EccentricSettings.Current.LastCaptureRect = verifiedRect;
                        EccentricSettings.Current.LastCaptureTopology = GetCurrentMonitorBounds();
                        EccentricSettings.Current.SaveBestEffort();
                        return CommitCropAndPublish(req, crop, "Repeat region capture completed.");
                    }
                }

                // Interactive or delayed interactive overlay capture
                int exitCode = ExitCodes.Cancelled;
                bool published = false;
                using (EccentricOverlayForm overlay = EccentricProgram.CreateOverlay())
                {
                    overlay.OnHandoffAccept = delegate(Bitmap crop)
                    {
                        published = true;
                        exitCode = CommitCropAndPublish(req, crop, "Interactive capture completed.");
                    };
                    overlay.OnHandoffCancel = delegate()
                    {
                        if (!published)
                        {
                            published = true;
                            PublishStatusResult(req, "cancelled", ErrorCodes.CANCELLED, null, "Interactive capture cancelled by user.");
                            exitCode = ExitCodes.Cancelled;
                        }
                    };
                    Application.Run(overlay);
                }
                GC.Collect();
                return exitCode;
            }
        }

        static string DescribeRequest(CaptureHandoffRequest req, MonitorDescriptor mon, IntRect repeatRect)
        {
            if (req.Mode == "delay")
            {
                return string.Format(CultureInfo.InvariantCulture, "Delayed interactive capture ({0}s countdown)", req.DelaySeconds);
            }
            if (req.Mode == "monitor" && mon != null)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "Capture Monitor {0} ({1}x{2} px at {3},{4})",
                    mon.Index, mon.Bounds.Width, mon.Bounds.Height, mon.Bounds.X, mon.Bounds.Y);
            }
            if (req.Mode == "repeat")
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "Repeat last region ({0}x{1} px at {2},{3})",
                    repeatRect.Width, repeatRect.Height, repeatRect.X, repeatRect.Y);
            }
            return "Interactive region or window capture";
        }

        static int CommitCropAndPublish(CaptureHandoffRequest req, Bitmap crop, string successMessage)
        {
            ArtifactReceipt receipt = null;
            string code, err;

            if (!string.IsNullOrEmpty(req.OutputPath))
            {
                if (!ImageFileCodec.TrySaveBitmapAtomic(
                    crop,
                    req.OutputPath,
                    null,
                    EccentricSettings.Current.JpegQuality,
                    req.AllowOverwrite,
                    true,
                    "user_export",
                    null,
                    false,
                    null,
                    null,
                    out receipt,
                    out code,
                    out err))
                {
                    PublishErrorResult(req, code, null, err);
                    return ExitCodes.FromErrorCode(code);
                }
            }
            else
            {
                string cacheRoot = GetLazyCacheRoot(req.CacheRoot);
                byte[] pngBytes = EncodeCleanPngBytes(crop);
                ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
                int swept;
                store.SweepExpired(out swept);
                LeaseEntry entry;
                if (!store.CreateLeasedArtifact(
                    pngBytes,
                    ".png",
                    "image",
                    "image/png",
                    crop.Width,
                    crop.Height,
                    EditionProfile.Eccentric.Id,
                    ResourceBudgets.DefaultLeaseMinutes,
                    false,
                    out entry,
                    out code,
                    out err))
                {
                    PublishErrorResult(req, code, null, err);
                    return ExitCodes.FromErrorCode(code);
                }
                receipt = entry.ToReceipt();
            }

            CaptureHandoffResult res = new CaptureHandoffResult();
            res.Edition = EditionProfile.Eccentric.Id;
            res.RequestId = req.RequestId;
            res.CorrelationId = req.CorrelationId;
            res.Status = "completed";
            res.Code = ErrorCodes.OK;
            res.Subcode = null;
            res.Message = successMessage;
            res.Artifact = receipt;

            string writeErr;
            if (!InteractiveHandoff.WriteResultAtomic(req.ResultFilePath, res, true, out writeErr))
            {
                return ExitCodes.IoError;
            }
            return ExitCodes.Ok;
        }

        static void PublishErrorResult(CaptureHandoffRequest req, string code, string subcode, string message)
        {
            PublishStatusResult(req, "error", code, subcode, message);
        }

        static void PublishStatusResult(CaptureHandoffRequest req, string status, string code, string subcode, string message)
        {
            if (req == null || string.IsNullOrEmpty(req.ResultFilePath))
            {
                return;
            }
            CaptureHandoffResult res = new CaptureHandoffResult();
            res.Edition = EditionProfile.Eccentric.Id;
            res.RequestId = req.RequestId;
            res.CorrelationId = req.CorrelationId;
            res.Status = status;
            res.Code = code;
            res.Subcode = subcode;
            res.Message = message ?? "";
            res.Artifact = null;

            string err;
            InteractiveHandoff.WriteResultAtomic(req.ResultFilePath, res, true, out err);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmFlush();
    }

    internal sealed class DelayCountdownForm : Form
    {
        readonly Timer timer = new Timer();
        readonly Label lblCount;
        readonly float scale;
        int remaining;

        public DelayCountdownForm(int seconds)
        {
            remaining = seconds;
            scale = Native.MonitorScale(Cursor.Position);

            Text = EditionProfile.Eccentric.DisplayName + " — Delayed Capture";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Theme.Charcoal;
            ClientSize = new Size(S(280), S(96));

            Panel panel = new BufferedPanel();
            panel.BackColor = Theme.Background;
            panel.SetBounds(1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
            Controls.Add(panel);

            lblCount = new Label();
            lblCount.Text = FormatText(remaining);
            lblCount.Font = new Font("Segoe UI Semibold", 15 * scale, GraphicsUnit.Pixel);
            lblCount.ForeColor = Theme.Lavender;
            lblCount.BackColor = Theme.Background;
            lblCount.AutoSize = true;
            lblCount.UseMnemonic = false;
            lblCount.Location = new Point(S(18), S(16));

            Label lblHint = new Label();
            lblHint.Text = "Press Esc to cancel";
            lblHint.Font = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            lblHint.ForeColor = Theme.Muted;
            lblHint.BackColor = Theme.Background;
            lblHint.AutoSize = true;
            lblHint.UseMnemonic = false;
            lblHint.Location = new Point(S(18), S(44));

            ImageButton btnCancel = new ImageButton();
            btnCancel.Text = "Cancel";
            btnCancel.Font = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            btnCancel.SetBounds(panel.Width - S(88), panel.Height - S(38), S(72), S(26));
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            panel.Controls.AddRange(new Control[] { lblCount, lblHint, btnCancel });

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + S(24));

            timer.Interval = 1000;
            timer.Tick += delegate
            {
                remaining--;
                if (remaining <= 0)
                {
                    timer.Stop();
                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }
                lblCount.Text = FormatText(remaining);
            };
        }

        int S(int v) { return (int)Math.Round(v * scale); }

        static string FormatText(int sec)
        {
            return "Capturing in " + sec.ToString(CultureInfo.InvariantCulture) + " s...";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            timer.Start();
            Activate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                timer.Stop();
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop();
            timer.Dispose();
            base.OnFormClosed(e);
        }
    }

    internal sealed class CaptureApprovalForm : Form
    {
        readonly Timer deadlineTimer = new Timer();
        readonly DateTime deadlineUtc;
        readonly float scale;
        public bool TimedOut;

        public CaptureApprovalForm(string callerLabel, string actionSummary, string destinationSummary, DateTime deadlineUtc)
        {
            this.deadlineUtc = deadlineUtc.ToUniversalTime();
            scale = Native.MonitorScale(Cursor.Position);

            Text = EditionProfile.Eccentric.DisplayName + " — Capture Approval";
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            BackColor = Theme.Charcoal;
            ClientSize = new Size(S(440), S(168));

            Panel panel = new BufferedPanel();
            panel.BackColor = Theme.Background;
            panel.SetBounds(1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
            Controls.Add(panel);

            PictureBox logo = new PictureBox();
            logo.Image = Assets.Get("logo.png");
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.SetBounds(S(18), S(18), S(28), S(28));

            Label lblTitle = MakeLabel("Allow desktop capture?", 14, true, Theme.Lavender);
            lblTitle.Location = new Point(S(56), S(16));

            Label lblCaller = MakeLabel("Caller: " + callerLabel, 12, false, Theme.Muted);
            lblCaller.Location = new Point(S(56), S(40));

            Label lblAction = MakeLabel(actionSummary, 12, false, Theme.Lavender);
            lblAction.Location = new Point(S(18), S(70));

            Label lblDest = MakeLabel(destinationSummary, 11, false, Theme.Muted);
            lblDest.Location = new Point(S(18), S(92));

            ImageButton btnDeny = new ImageButton();
            btnDeny.Text = "Deny (Esc)";
            btnDeny.Font = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            btnDeny.SetBounds(panel.Width - S(198), panel.Height - S(42), S(88), S(28));
            btnDeny.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            ImageButton btnApprove = new ImageButton();
            btnApprove.Text = "Approve";
            btnApprove.Primary = true;
            btnApprove.Font = new Font("Segoe UI Semibold", 12 * scale, GraphicsUnit.Pixel);
            btnApprove.SetBounds(panel.Width - S(102), panel.Height - S(42), S(84), S(28));
            btnApprove.Click += delegate
            {
                DialogResult = DialogResult.OK;
                Close();
            };

            panel.Controls.AddRange(new Control[] { logo, lblTitle, lblCaller, lblAction, lblDest, btnDeny, btnApprove });

            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);

            deadlineTimer.Interval = 250;
            deadlineTimer.Tick += delegate
            {
                if (DateTime.UtcNow >= this.deadlineUtc)
                {
                    TimedOut = true;
                    deadlineTimer.Stop();
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };
        }

        int S(int v) { return (int)Math.Round(v * scale); }

        Label MakeLabel(string text, float px, bool semibold, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", px * scale, GraphicsUnit.Pixel);
            l.ForeColor = color;
            l.BackColor = Theme.Background;
            l.AutoSize = true;
            l.MaximumSize = new Size(S(404), 0);
            l.UseMnemonic = false;
            return l;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            deadlineTimer.Start();
            Activate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            deadlineTimer.Stop();
            deadlineTimer.Dispose();
            base.OnFormClosed(e);
        }
    }
}
