using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class SessionConsentDialog : Form
    {
        private readonly NumericUpDown _numDuration;
        private readonly NumericUpDown _numRefreshes;
        private readonly NumericUpDown _numPins;
        private readonly CheckBox _chkAllowRefresh;
        private readonly CheckedListBox _lstActions;
        private readonly Label _lblCallerValue;
        private readonly StatusBadge _badgeTrust;
        private readonly StatusBadge _badgeCountdown;
        private readonly ThemedButton _btnApprove;
        private readonly ThemedButton _btnDeny;
        private readonly Timer _timer;
        private readonly float _scale;
        private readonly EventHandler _onThemeChanged;
        private int _remainingSeconds;
        private bool _timedOut;

        public SessionConsentDialog(SessionGrant grant)
        {
            if (grant == null) throw new ArgumentNullException("grant");

            AutoScaleMode = AutoScaleMode.None;
            _scale = DpiLayout.ScaleForForm(this);

            Text = EditionProfile.Eccentric.DisplayName + " — Live Session Request";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = DpiLayout.UiFont(_scale, 12f, false);
            KeyPreview = true;

            int pad = S(16);
            int width = S(540);

            int trustW = S(180);
            _badgeTrust = new StatusBadge("UNTRUSTED CALLER", BadgeTone.Warning, true);
            _badgeTrust.Font = DpiLayout.UiFont(_scale, 10.5f, true);
            _badgeTrust.SetBounds(width - pad - trustW, pad, trustW, S(24));

            Label lblHeader = new Label();
            lblHeader.Text = "Allow live Eccentric automation session?";
            lblHeader.Font = DpiLayout.UiFont(_scale, 13.5f, true);
            lblHeader.AutoEllipsis = true;
            lblHeader.TextAlign = ContentAlignment.MiddleLeft;
            lblHeader.SetBounds(pad, pad, width - pad * 2 - trustW - S(8), S(24));

            Label lblUntrustedTitle = new Label();
            lblUntrustedTitle.Text = "Caller (untrusted caller label):";
            lblUntrustedTitle.Tag = "accent";
            lblUntrustedTitle.SetBounds(pad, lblHeader.Bottom + S(8), width - pad * 2, S(18));

            _lblCallerValue = new Label();
            _lblCallerValue.Text = (grant.CallerLabel ?? "External automation caller") + "  (untrusted caller label)";
            _lblCallerValue.Font = DpiLayout.UiFont(_scale, 12.5f, true);
            _lblCallerValue.BorderStyle = BorderStyle.FixedSingle;
            _lblCallerValue.Padding = new Padding(S(6), S(4), S(6), S(4));
            _lblCallerValue.TextAlign = ContentAlignment.MiddleLeft;
            _lblCallerValue.AutoEllipsis = true;
            _lblCallerValue.UseMnemonic = false;
            _lblCallerValue.SetBounds(pad, lblUntrustedTitle.Bottom + S(4), width - pad * 2, S(28));

            Label lblWorkspaceTitle = new Label();
            lblWorkspaceTitle.Text = "Workspace root:";
            lblWorkspaceTitle.Tag = "muted";
            lblWorkspaceTitle.SetBounds(pad, _lblCallerValue.Bottom + S(10), width - pad * 2, S(18));

            TextBox tbWorkspace = new TextBox();
            tbWorkspace.Text = grant.WorkspaceRoot ?? "";
            tbWorkspace.ReadOnly = true;
            tbWorkspace.Font = DpiLayout.MonoFont(_scale, 11.5f);
            tbWorkspace.BorderStyle = BorderStyle.FixedSingle;
            tbWorkspace.SetBounds(pad, lblWorkspaceTitle.Bottom + S(4), width - pad * 2, S(24));

            Label lblOpsTitle = new Label();
            lblOpsTitle.Text = "Requested operations:";
            lblOpsTitle.Tag = "muted";
            lblOpsTitle.SetBounds(pad, tbWorkspace.Bottom + S(10), width - pad * 2, S(18));

            _lstActions = new CheckedListBox();
            _lstActions.BorderStyle = BorderStyle.FixedSingle;
            _lstActions.CheckOnClick = true;
            _lstActions.Font = DpiLayout.UiFont(_scale, 12f, false);
            _lstActions.SetBounds(pad, lblOpsTitle.Bottom + S(4), width - pad * 2, S(98));

            List<string> sortedActions = new List<string>();
            if (grant.AllowedActions != null)
            {
                sortedActions.AddRange(grant.AllowedActions);
                sortedActions.Sort(StringComparer.Ordinal);
            }
            for (int i = 0; i < sortedActions.Count; i++)
            {
                _lstActions.Items.Add(sortedActions[i], true);
            }

            int rowY = _lstActions.Bottom + S(12);
            int colW = (width - pad * 2 - S(16)) / 3;

            int defaultMinutes = SessionManager.DefaultSessionMinutes;
            if (grant.ExpiresAtUtc > grant.CreatedAtUtc)
            {
                int calcMin = (int)Math.Round((grant.ExpiresAtUtc - grant.CreatedAtUtc).TotalMinutes);
                if (calcMin >= 1 && calcMin <= SessionManager.MaxSessionMinutes)
                {
                    defaultMinutes = calcMin;
                }
            }

            Label lblDur = new Label();
            lblDur.Text = "Duration (min):";
            lblDur.Tag = "muted";
            lblDur.SetBounds(pad, rowY, colW, S(18));

            _numDuration = new NumericUpDown();
            _numDuration.Minimum = 1;
            _numDuration.Maximum = SessionManager.MaxSessionMinutes;
            _numDuration.Value = defaultMinutes;
            _numDuration.Font = DpiLayout.UiFont(_scale, 12f, false);
            _numDuration.SetBounds(pad, lblDur.Bottom + S(4), colW, S(24));

            Label lblRef = new Label();
            lblRef.Text = "Refresh quota:";
            lblRef.Tag = "muted";
            lblRef.SetBounds(pad + colW + S(8), rowY, colW, S(18));

            _numRefreshes = new NumericUpDown();
            _numRefreshes.Minimum = 0;
            _numRefreshes.Maximum = 100;
            _numRefreshes.Value = Math.Max(0, Math.Min(100, grant.MaxRefreshes >= 0 ? grant.MaxRefreshes : SessionManager.DefaultMaxRefreshes));
            _numRefreshes.Font = DpiLayout.UiFont(_scale, 12f, false);
            _numRefreshes.SetBounds(pad + colW + S(8), lblRef.Bottom + S(4), colW, S(24));

            Label lblPins = new Label();
            lblPins.Text = "Max pins:";
            lblPins.Tag = "muted";
            lblPins.SetBounds(pad + (colW + S(8)) * 2, rowY, colW, S(18));

            _numPins = new NumericUpDown();
            _numPins.Minimum = 0;
            _numPins.Maximum = 32;
            _numPins.Value = Math.Max(0, Math.Min(32, grant.MaxPins >= 0 ? grant.MaxPins : SessionManager.DefaultMaxPins));
            _numPins.Font = DpiLayout.UiFont(_scale, 12f, false);
            _numPins.SetBounds(pad + (colW + S(8)) * 2, lblPins.Bottom + S(4), colW, S(24));

            _chkAllowRefresh = new CheckBox();
            _chkAllowRefresh.Text = "Allow bounded scoped refresh";
            _chkAllowRefresh.Checked = false; // MUST be UNCHECKED by default
            _chkAllowRefresh.Font = DpiLayout.UiFont(_scale, 12f, false);
            _chkAllowRefresh.SetBounds(pad, _numDuration.Bottom + S(12), width - pad * 2, S(22));

            _remainingSeconds = SessionManager.DefaultConsentSeconds;
            if (grant.ConsentDeadlineUtc > DateTime.UtcNow)
            {
                int rem = (int)Math.Ceiling((grant.ConsentDeadlineUtc - DateTime.UtcNow).TotalSeconds);
                if (rem >= 1 && rem <= SessionManager.DefaultConsentSeconds)
                {
                    _remainingSeconds = rem;
                }
            }

            _badgeCountdown = new StatusBadge(
                FormatCountdownText(_remainingSeconds),
                _remainingSeconds <= 10 ? BadgeTone.Danger : BadgeTone.Warning,
                true);
            _badgeCountdown.Font = DpiLayout.UiFont(_scale, 11.5f, true);
            _badgeCountdown.SetBounds(pad, _chkAllowRefresh.Bottom + S(12), S(186), S(26));

            _btnApprove = new ThemedButton("Approve", ButtonVariant.Primary);
            _btnApprove.Font = DpiLayout.UiFont(_scale, 12f, true);
            _btnApprove.SetBounds(width - pad - S(196), _chkAllowRefresh.Bottom + S(10), S(96), S(30));
            _btnApprove.Click += delegate { ApproveAndClose(); };

            _btnDeny = new ThemedButton("Deny", ButtonVariant.Secondary);
            _btnDeny.Font = DpiLayout.UiFont(_scale, 12f, false);
            _btnDeny.SetBounds(width - pad - S(92), _chkAllowRefresh.Bottom + S(10), S(92), S(30));
            _btnDeny.Click += delegate { DenyAndClose(); };

            Controls.AddRange(new Control[]
            {
                lblHeader,
                _badgeTrust,
                lblUntrustedTitle,
                _lblCallerValue,
                lblWorkspaceTitle,
                tbWorkspace,
                lblOpsTitle,
                _lstActions,
                lblDur,
                _numDuration,
                lblRef,
                _numRefreshes,
                lblPins,
                _numPins,
                _chkAllowRefresh,
                _badgeCountdown,
                _btnApprove,
                _btnDeny
            });

            ClientSize = new Size(width, _btnApprove.Bottom + pad);
            ApplyCurrentTheme();

            _onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;

            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += OnCountdownTick;
            _timer.Start();
        }

        public bool TimedOut
        {
            get { return _timedOut; }
        }

        public int ApprovedDurationMinutes
        {
            get { return (int)_numDuration.Value; }
        }

        public int ApprovedMaxRefreshes
        {
            get { return (int)_numRefreshes.Value; }
        }

        public int ApprovedMaxPins
        {
            get { return (int)_numPins.Value; }
        }

        public bool ApprovedAllowScopedRefresh
        {
            get { return _chkAllowRefresh.Checked; }
        }

        public string[] ApprovedActions
        {
            get
            {
                List<string> selected = new List<string>();
                for (int i = 0; i < _lstActions.CheckedItems.Count; i++)
                {
                    string item = _lstActions.CheckedItems[i] as string;
                    if (!string.IsNullOrEmpty(item))
                    {
                        selected.Add(item);
                    }
                }
                return selected.ToArray();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DenyAndClose();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                if (_btnDeny.Focused)
                {
                    DenyAndClose();
                }
                else
                {
                    ApproveAndClose();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            _timer.Stop();
            _timer.Dispose();
            base.OnFormClosed(e);
        }

        private void ApplyCurrentTheme()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            EccentricUiTheme.ApplyToForm(this, p);
            _lblCallerValue.BackColor = p.Surface;
            _lblCallerValue.ForeColor = p.Lavender;
        }

        private void ApproveAndClose()
        {
            _timer.Stop();
            DialogResult = DialogResult.OK;
            Close();
        }

        private void DenyAndClose()
        {
            _timer.Stop();
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void OnCountdownTick(object sender, EventArgs e)
        {
            _remainingSeconds--;
            if (_remainingSeconds <= 0)
            {
                _remainingSeconds = 0;
                _timedOut = true;
                _timer.Stop();
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            _badgeCountdown.Text = FormatCountdownText(_remainingSeconds);
            _badgeCountdown.Tone = _remainingSeconds <= 10 ? BadgeTone.Danger : BadgeTone.Warning;
        }

        private static string FormatCountdownText(int seconds)
        {
            return string.Format(CultureInfo.InvariantCulture, "Auto-cancels in {0}s", seconds);
        }

        private int S(int v)
        {
            return DpiLayout.S(v, _scale);
        }
    }

    public sealed class SessionBannerForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly SessionManager _sessionManager;
        private readonly PinStateStore _pinStore;
        private readonly PinManager _pinManager;
        private readonly Panel _panel;
        private readonly StatusBadge _badgeSession;
        private readonly Label _lblStatus;
        private readonly ThemedButton _btnStop;
        private readonly Timer _refreshTimer;
        private readonly float _scale;
        private readonly EventHandler _onThemeChanged;

        private string _activeSessionId;
        private string _callerLabel;
        private bool _dragging;
        private Point _dragStartScreen;
        private Point _dragStartLoc;

        public Action<string> OnSessionRevoked;

        public SessionBannerForm(SessionManager sessionManager, PinStateStore pinStore, PinManager pinManager)
        {
            if (sessionManager == null) throw new ArgumentNullException("sessionManager");
            if (pinStore == null) throw new ArgumentNullException("pinStore");

            _sessionManager = sessionManager;
            _pinStore = pinStore;
            _pinManager = pinManager;

            AutoScaleMode = AutoScaleMode.None;
            _scale = DpiLayout.ScaleForForm(this);

            Text = EditionProfile.Eccentric.DisplayName + " — Active Session";
            FormBorderStyle = FormBorderStyle.None;
            Font = DpiLayout.UiFont(_scale, 12f, false);
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;

            _panel = new BufferedPanel();
            Controls.Add(_panel);

            _badgeSession = new StatusBadge("LIVE SESSION", BadgeTone.Accent, true);
            _badgeSession.Font = DpiLayout.UiFont(_scale, 11f, true);
            _badgeSession.Size = new Size(S(124), S(24));

            _lblStatus = new Label();
            _lblStatus.Text = "Active session: none";
            _lblStatus.Font = DpiLayout.UiFont(_scale, 12f, true);
            _lblStatus.AutoSize = true;
            _lblStatus.UseMnemonic = false;

            _btnStop = new ThemedButton("Stop & Revoke", ButtonVariant.Danger);
            _btnStop.Font = DpiLayout.UiFont(_scale, 12f, true);
            _btnStop.Size = new Size(S(118), S(28));
            _btnStop.Hint = "Immediately stop and revoke this automation session";
            _btnStop.Click += delegate { StopAndRevokeCurrent(); };

            _panel.Controls.Add(_badgeSession);
            _panel.Controls.Add(_lblStatus);
            _panel.Controls.Add(_btnStop);

            AttachDrag(_panel);
            AttachDrag(_badgeSession);
            AttachDrag(_lblStatus);

            ApplyCurrentTheme();
            LayoutBanner();

            _onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;

            _refreshTimer = new Timer();
            _refreshTimer.Interval = 1000;
            _refreshTimer.Tick += delegate { RefreshLiveStatus(); };
        }

        public string ActiveSessionId
        {
            get { return _activeSessionId; }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        public void ShowForSession(string sessionId, string callerLabel)
        {
            _activeSessionId = sessionId;
            _callerLabel = string.IsNullOrEmpty(callerLabel) ? "External caller" : callerLabel;
            RefreshLiveStatus();
            if (!Visible)
            {
                Show();
            }
            _refreshTimer.Start();
        }

        public void ClearSession()
        {
            _activeSessionId = null;
            _callerLabel = null;
            _refreshTimer.Stop();
            if (Visible)
            {
                Hide();
            }
        }

        public void RefreshLiveStatus()
        {
            if (string.IsNullOrEmpty(_activeSessionId))
            {
                ClearSession();
                return;
            }

            JsonValue statusJson;
            string code, err;
            if (!_sessionManager.GetSessionStatus(_activeSessionId, DateTime.UtcNow, out statusJson, out code, out err))
            {
                _pinStore.CloseAllForSession(_activeSessionId);
                if (_pinManager != null) _pinManager.SyncFromStore();
                ClearSession();
                return;
            }

            JsonValue isActiveVal = statusJson.Get("isActive");
            if (isActiveVal == null || isActiveVal.Kind != JsonKind.Bool || !isActiveVal.BoolValue)
            {
                _pinStore.CloseAllForSession(_activeSessionId);
                if (_pinManager != null) _pinManager.SyncFromStore();
                ClearSession();
                return;
            }

            long remSeconds = 0;
            JsonValue remVal = statusJson.Get("remainingSeconds");
            if (remVal != null) remVal.AsInt(out remSeconds);
            int remMinutes = Math.Max(1, (int)Math.Ceiling(remSeconds / 60.0));

            int pinCount = _pinStore.ListPins(PinOwnerKind.AgentSession, _activeSessionId).Count;

            _badgeSession.Text = string.Format(CultureInfo.InvariantCulture, "LIVE \u2022 {0}m", remMinutes);
            _badgeSession.Tone = remSeconds <= 60 ? BadgeTone.Warning : BadgeTone.Accent;

            _lblStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Active session: {0} | {1} min | {2} pins",
                _callerLabel ?? "Caller",
                remMinutes,
                pinCount);
            LayoutBanner();
        }

        public void StopAndRevokeCurrent()
        {
            string targetId = _activeSessionId;
            if (string.IsNullOrEmpty(targetId))
            {
                ClearSession();
                return;
            }

            _sessionManager.RevokeSession(targetId, "Stopped and revoked by user from session banner.");
            _pinStore.CloseAllForSession(targetId);
            if (_pinManager != null)
            {
                _pinManager.SyncFromStore();
            }

            if (OnSessionRevoked != null)
            {
                OnSessionRevoked(targetId);
            }

            ClearSession();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            base.OnFormClosed(e);
        }

        private void ApplyCurrentTheme()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            EccentricUiTheme.ApplyToForm(this, p);
            BackColor = p.Grape;
            _panel.BackColor = p.Background;
            _lblStatus.BackColor = p.Background;
            _lblStatus.ForeColor = p.Lavender;
        }

        private void LayoutBanner()
        {
            int padX = S(10);
            int gap = S(10);
            int contentH = S(40);

            _badgeSession.Location = new Point(padX, (contentH - _badgeSession.Height) / 2);
            _lblStatus.Location = new Point(_badgeSession.Right + gap, (contentH - _lblStatus.Height) / 2);
            _btnStop.Location = new Point(_lblStatus.Right + S(14), (contentH - _btnStop.Height) / 2);

            int contentW = _btnStop.Right + padX;
            _panel.SetBounds(1, 1, contentW, contentH);

            bool firstPosition = Width <= 10 || Location == Point.Empty;
            ClientSize = new Size(contentW + 2, contentH + 2);
            if (firstPosition)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + S(10));
            }
        }

        private void AttachDrag(Control ctrl)
        {
            ctrl.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragging = true;
                    _dragStartScreen = Control.MousePosition;
                    _dragStartLoc = Location;
                }
            };
            ctrl.MouseMove += delegate
            {
                if (!_dragging) return;
                Point cur = Control.MousePosition;
                Location = new Point(_dragStartLoc.X + (cur.X - _dragStartScreen.X), _dragStartLoc.Y + (cur.Y - _dragStartScreen.Y));
            };
            ctrl.MouseUp += delegate
            {
                _dragging = false;
            };
        }

        private int S(int v)
        {
            return DpiLayout.S(v, _scale);
        }
    }

    internal sealed class HistorySelectDialog : Form
    {
        private readonly CheckedListBox _listBox;
        private readonly List<HistoryEntry> _entries;
        private readonly ThemedButton _btnCancel;
        private readonly float _scale;
        private readonly EventHandler _onThemeChanged;

        public HistorySelectDialog(IList<HistoryEntry> entries)
        {
            _entries = entries != null ? new List<HistoryEntry>(entries) : new List<HistoryEntry>();
            AutoScaleMode = AutoScaleMode.None;
            _scale = DpiLayout.ScaleForForm(this);

            Text = EditionProfile.Eccentric.DisplayName + " — Select History to Share";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = DpiLayout.UiFont(_scale, 12f, false);
            ClientSize = DpiLayout.Sz(468, 352, _scale);
            KeyPreview = true;

            int pad = S(14);
            int innerW = S(468) - pad * 2;

            StatusBadge badgeScope = new StatusBadge("EXPLICIT SHARE", BadgeTone.Accent, false);
            badgeScope.Font = DpiLayout.UiFont(_scale, 11f, true);
            badgeScope.SetBounds(pad, S(12), S(132), S(24));

            Label lbl = new Label();
            lbl.Text = "Select only the captures you want to share with this session:";
            lbl.Tag = "muted";
            lbl.SetBounds(pad, S(42), innerW, S(20));

            _listBox = new CheckedListBox();
            _listBox.BorderStyle = BorderStyle.FixedSingle;
            _listBox.CheckOnClick = true;
            _listBox.Font = DpiLayout.UiFont(_scale, 12f, false);
            _listBox.SetBounds(pad, S(66), innerW, S(228));

            for (int i = 0; i < _entries.Count; i++)
            {
                HistoryEntry e = _entries[i];
                string tag = e.Kept ? "[Kept] " : "";
                string red = e.Redacted ? "[Redacted] " : "";
                string text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}{1}{2} ({3}x{4}) - {5}",
                    tag,
                    red,
                    e.EntryId,
                    e.WidthPx,
                    e.HeightPx,
                    string.IsNullOrEmpty(e.Label) ? e.CapturedAtUtc : e.Label);
                _listBox.Items.Add(text, false);
            }

            int btnY = S(308);
            ThemedButton btnShare = new ThemedButton("Share Selected", ButtonVariant.Primary);
            btnShare.Font = DpiLayout.UiFont(_scale, 12f, true);
            btnShare.SetBounds(S(468) - pad - S(214), btnY, S(120), S(30));
            btnShare.Click += delegate { DialogResult = DialogResult.OK; Close(); };

            _btnCancel = new ThemedButton("Cancel", ButtonVariant.Secondary);
            _btnCancel.Font = DpiLayout.UiFont(_scale, 12f, false);
            _btnCancel.SetBounds(S(468) - pad - S(86), btnY, S(86), S(30));
            _btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            Controls.AddRange(new Control[] { badgeScope, lbl, _listBox, btnShare, _btnCancel });
            ApplyCurrentTheme();

            _onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;
        }

        public string[] SelectedEntryIds
        {
            get
            {
                List<string> ids = new List<string>();
                for (int i = 0; i < _listBox.CheckedIndices.Count; i++)
                {
                    int idx = _listBox.CheckedIndices[i];
                    if (idx >= 0 && idx < _entries.Count)
                    {
                        ids.Add(_entries[idx].EntryId);
                    }
                }
                return ids.ToArray();
            }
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
                DialogResult = _btnCancel.Focused ? DialogResult.Cancel : DialogResult.OK;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            base.OnFormClosed(e);
        }

        private void ApplyCurrentTheme()
        {
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);
        }

        private int S(int v)
        {
            return DpiLayout.S(v, _scale);
        }
    }
}
