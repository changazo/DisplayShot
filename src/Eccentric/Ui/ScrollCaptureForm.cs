using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Visible, user-controlled Scrolling Screenshot HUD (CAP-08, CAP-09, CAP-10).
    /// Floats outside the chosen region so it never appears in captured frames. Supports manual
    /// vertical/horizontal frame capture, recoverable pause/realign, and bounded user-started
    /// auto-scroll that immediately stops on focus, target, or monitor topology change.
    /// </summary>
    internal sealed class ScrollCaptureForm : Form
    {
        readonly Rectangle captureRegion;
        readonly List<Bitmap> frames = new List<Bitmap>();
        readonly AutoScrollController autoController = new AutoScrollController();
        readonly Timer autoTimer = new Timer();
        readonly float scale;
        readonly EventHandler onThemeChanged;

        readonly StatusBadge statusBadge;
        readonly ComboBox cmbAxis = new ComboBox();
        readonly CheckerboardPreviewBox previewBox;
        readonly Label lblStatus = new Label();
        readonly ThemedButton btnAddFrame;
        readonly ThemedButton btnAuto;
        readonly ThemedButton btnFinish;
        readonly ThemedButton btnCancel;

        Bitmap lastPreview;
        public Bitmap ResultBitmap { get; private set; }
        public ScrollStitchResult LastStitchResult { get; private set; }

        public ScrollCaptureForm(Rectangle regionScreenPhysical)
        {
            captureRegion = regionScreenPhysical;
            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            Text = "DisplayShot Eccentric - Scroll Capture";
            Font = DpiLayout.UiFont(scale, 12f, false);
            TopMost = true;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ClientSize = DpiLayout.Sz(372, 476, scale);
            StartPosition = FormStartPosition.Manual;

            statusBadge = new StatusBadge("MANUAL", BadgeTone.Neutral, false);
            previewBox = new CheckerboardPreviewBox(scale);
            btnAddFrame = new ThemedButton("Capture Frame", ButtonVariant.Secondary);
            btnAuto = new ThemedButton("Start Auto-Scroll", ButtonVariant.Secondary);
            btnFinish = new ThemedButton("Finish & Stitch", ButtonVariant.Primary);
            btnCancel = new ThemedButton("Cancel (Esc)", ButtonVariant.Secondary);

            Rectangle mon = Native.MonitorBounds(new Point(regionScreenPhysical.Right, regionScreenPhysical.Top));
            int gap = DpiLayout.S(12, scale);
            int x = regionScreenPhysical.Right + gap + Width <= mon.Right
                ? regionScreenPhysical.Right + gap
                : Math.Max(mon.Left + DpiLayout.S(8, scale), regionScreenPhysical.Left - Width - gap);
            Location = new Point(x, Math.Max(mon.Top + DpiLayout.S(8, scale), regionScreenPhysical.Top));

            BuildUi();
            ApplyCurrentTheme();

            onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += onThemeChanged;

            autoTimer.Interval = 450;
            autoTimer.Tick += delegate { OnAutoTick(); };
        }

        void BuildUi()
        {
            statusBadge.Font = DpiLayout.UiFont(scale, 11.5f, true);
            statusBadge.SetBounds(S(10), S(10), S(132), S(24));

            Label lbl = new Label();
            lbl.Text = "Region: " + captureRegion.Width + "x" + captureRegion.Height + " px";
            lbl.Tag = "accent";
            lbl.Font = DpiLayout.UiFont(scale, 12f, true);
            lbl.TextAlign = ContentAlignment.MiddleRight;
            lbl.AutoEllipsis = true;
            lbl.SetBounds(S(148), S(10), S(214), S(24));

            Label lblAxis = new Label();
            lblAxis.Text = "Axis:";
            lblAxis.Tag = "muted";
            lblAxis.TextAlign = ContentAlignment.MiddleLeft;
            lblAxis.SetBounds(S(10), S(40), S(44), S(24));

            cmbAxis.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAxis.Font = DpiLayout.UiFont(scale, 12f, false);
            cmbAxis.Items.AddRange(new[] { "Vertical", "Horizontal" });
            cmbAxis.SelectedIndex = 0;
            cmbAxis.SetBounds(S(56), S(40), S(132), S(24));

            previewBox.SetBounds(S(10), S(74), S(352), S(276));
            previewBox.EmptyTitle = "Ready for scroll capture";
            previewBox.EmptyHint = "Scroll the target content manually and click Capture Frame, or start bounded Auto-Scroll.";

            lblStatus.SetBounds(S(10), S(356), S(352), S(38));
            lblStatus.Tag = "muted";
            lblStatus.Font = DpiLayout.UiFont(scale, 11.5f, false);
            lblStatus.Text = "Scroll the target content manually and click Capture Frame, or start bounded Auto-Scroll (Esc to stop).";

            ConfigureBtn(btnAddFrame, 10, 400, 171, "action-scroll", 16, false);
            btnAddFrame.Hint = "Capture the current scroll position as the next frame";
            btnAddFrame.Click += delegate { CaptureOneFrame(); };

            ConfigureBtn(btnAuto, 191, 400, 171, null, 16, false);
            btnAuto.Hint = "Start or stop bounded auto-scroll (Esc stops immediately)";
            btnAuto.Click += delegate { ToggleAutoScroll(); };

            ConfigureBtn(btnFinish, 10, 436, 171, null, 16, true);
            btnFinish.Hint = "Finish scrolling and return the stitched image";
            btnFinish.Click += delegate { FinishAndClose(); };

            ConfigureBtn(btnCancel, 191, 436, 171, null, 16, false);
            btnCancel.Hint = "Cancel scroll capture (Esc)";
            btnCancel.Click += delegate { StopAuto(); DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[]
            {
                statusBadge, lbl, lblAxis, cmbAxis, previewBox, lblStatus,
                btnAddFrame, btnAuto, btnFinish, btnCancel
            });
            KeyPreview = true;
        }

        void ConfigureBtn(ThemedButton b, int x, int y, int w, string glyphName, int glyphPx, bool semibold)
        {
            b.Font = DpiLayout.UiFont(scale, 12f, semibold);
            b.GlyphName = glyphName;
            b.GlyphSize = S(glyphPx);
            b.SetBounds(S(x), S(y), S(w), S(30));
        }

        void ApplyCurrentTheme()
        {
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);
        }

        void UpdateBadgeState()
        {
            if (autoController.IsRunning)
            {
                statusBadge.Text = "AUTO-SCROLL";
                statusBadge.Tone = BadgeTone.Accent;
                statusBadge.ShowDot = true;
            }
            else if (LastStitchResult != null && frames.Count > 1 && LastStitchResult.AcceptedFrameCount > 1)
            {
                statusBadge.Text = "STITCHED";
                statusBadge.Tone = BadgeTone.Success;
                statusBadge.ShowDot = false;
            }
            else
            {
                statusBadge.Text = "MANUAL";
                statusBadge.Tone = BadgeTone.Neutral;
                statusBadge.ShowDot = false;
            }
        }

        ScrollAxis CurrentAxis()
        {
            return cmbAxis.SelectedIndex == 1 ? ScrollAxis.Horizontal : ScrollAxis.Vertical;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            CaptureOneFrame();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (autoController.IsRunning)
                {
                    StopAuto();
                    lblStatus.Text = "Auto-scroll stopped by user (Esc).";
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void CaptureOneFrame()
        {
            try
            {
                Bitmap frame = DisplayShot.Capture.CaptureRegion(captureRegion);
                frames.Add(frame);
                RecomputeLivePreview();
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Frame capture error: " + ex.Message;
            }
        }

        void RecomputeLivePreview()
        {
            ScrollStitchResult res;
            string code, err;
            if (!ScrollStitchEngine.TryStitch(frames, CurrentAxis(), null, out res, out code, out err))
            {
                lblStatus.Text = "Stitch notice (" + code + "): " + err;
                UpdateBadgeState();
                return;
            }
            if (LastStitchResult != null) LastStitchResult.Dispose();
            LastStitchResult = res;

            Bitmap old = lastPreview;
            lastPreview = (Bitmap)res.StitchedImage.Clone();
            previewBox.Image = lastPreview;
            if (old != null) old.Dispose();

            UpdateBadgeState();
            lblStatus.Text = "Frames: " + frames.Count + " | Accepted: " + res.AcceptedFrameCount
                + " | Rejected: " + res.RejectedFrameCount + " | Size: " + res.OutputWidthPx + "x" + res.OutputHeightPx
                + " (" + res.Status + ")";
        }

        void ToggleAutoScroll()
        {
            if (autoController.IsRunning)
            {
                StopAuto();
                lblStatus.Text = "Auto-scroll paused by user.";
                return;
            }
            IntPtr target = WindowFromPoint(new Native.POINT(captureRegion.Left + captureRegion.Width / 2, captureRegion.Top + captureRegion.Height / 2));
            Screen[] screens = Screen.AllScreens;
            IntRect[] topo = new IntRect[screens.Length];
            for (int i = 0; i < screens.Length; i++) topo[i] = IntRect.FromDrawingRectangle(screens[i].Bounds);
            string err;
            if (!autoController.StartByUser(target, topo, out err))
            {
                lblStatus.Text = err;
                UpdateBadgeState();
                return;
            }
            btnAuto.Text = "Stop Auto-Scroll";
            btnAuto.Variant = ButtonVariant.Danger;
            UpdateBadgeState();
            autoTimer.Start();
        }

        void StopAuto()
        {
            autoTimer.Stop();
            autoController.Stop(AutoScrollStopReason.UserStopped, "Stopped by user.");
            btnAuto.Text = "Start Auto-Scroll";
            btnAuto.Variant = ButtonVariant.Secondary;
            UpdateBadgeState();
        }

        void OnAutoTick()
        {
            IntPtr fg = GetForegroundWindow();
            Screen[] screens = Screen.AllScreens;
            IntRect[] topo = new IntRect[screens.Length];
            for (int i = 0; i < screens.Length; i++) topo[i] = IntRect.FromDrawingRectangle(screens[i].Bounds);
            string reason;
            if (!autoController.CanPerformNextStep(fg, topo, DateTime.UtcNow, out reason))
            {
                autoTimer.Stop();
                btnAuto.Text = "Start Auto-Scroll";
                btnAuto.Variant = ButtonVariant.Secondary;
                lblStatus.Text = reason;
                UpdateBadgeState();
                return;
            }

            // Narrow scroll-wheel message posted ONLY to the chosen visible region window
            int wheelDelta = -120 * 3;
            uint msg = CurrentAxis() == ScrollAxis.Horizontal ? 0x020Eu /*WM_MOUSEHWHEEL*/ : 0x020Au /*WM_MOUSEWHEEL*/;
            int cx = captureRegion.Left + captureRegion.Width / 2;
            int cy = captureRegion.Top + captureRegion.Height / 2;
            IntPtr target = WindowFromPoint(new Native.POINT(cx, cy));
            if (target != IntPtr.Zero)
                PostMessage(target, (int)msg, (IntPtr)(wheelDelta << 16), (IntPtr)((cy << 16) | (cx & 0xFFFF)));

            CaptureOneFrame();
            if (LastStitchResult != null && LastStitchResult.FrameLog.Count > 0)
            {
                ScrollFrameRecord last = LastStitchResult.FrameLog[LastStitchResult.FrameLog.Count - 1];
                autoController.RecordStepOutcome(last.Decision);
                if (!autoController.IsRunning)
                {
                    autoTimer.Stop();
                    btnAuto.Text = "Start Auto-Scroll";
                    btnAuto.Variant = ButtonVariant.Secondary;
                    lblStatus.Text = autoController.StopMessage;
                    UpdateBadgeState();
                }
            }
        }

        void FinishAndClose()
        {
            StopAuto();
            if (LastStitchResult != null && LastStitchResult.StitchedImage != null)
            {
                statusBadge.Text = "STITCHED";
                statusBadge.Tone = BadgeTone.Success;
                statusBadge.ShowDot = false;
                ResultBitmap = (Bitmap)LastStitchResult.StitchedImage.Clone();
                DialogResult = DialogResult.OK;
            }
            else
            {
                DialogResult = DialogResult.Cancel;
            }
            Close();
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= onThemeChanged;
            autoTimer.Stop();
            autoTimer.Dispose();
            previewBox.Image = null;
            if (lastPreview != null) { lastPreview.Dispose(); lastPreview = null; }
            for (int i = 0; i < frames.Count; i++) if (frames[i] != null) frames[i].Dispose();
            frames.Clear();
            base.OnFormClosed(e);
        }

        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT pt);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
    }
}
