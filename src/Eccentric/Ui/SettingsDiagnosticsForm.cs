using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Tabbed Eccentric Settings & Local Sanitized Diagnostics window (CFG-01..CFG-10, CAP-04..07).
    /// Separate from Basic's DisplayShot.ini; never mutates Basic settings or uploads diagnostics.
    /// </summary>
    internal sealed class SettingsDiagnosticsForm : Form
    {
        readonly float scale;
        readonly EccentricSettings settings;
        readonly ShortcutRegistry shortcuts;
        readonly Action onApplied;
        readonly ThemedTabStrip tabs;

        readonly ListView lvShortcuts = new ListView();
        readonly TextBox txtCombo = new TextBox();
        readonly CheckBox chkBindingEnabled = new CheckBox();

        readonly ComboBox cmbFormat = new ComboBox();
        readonly NumericUpDown numQuality = new NumericUpDown();
        readonly TextBox txtTemplate = new TextBox();
        readonly Label lblTemplatePreview = new Label();
        readonly ComboBox cmbRecentFolders = new ComboBox();
        readonly NumericUpDown numPreviewMs = new NumericUpDown();
        readonly CheckBox chkPreviewMuted = new CheckBox();
        readonly CheckBox chkPreviewHover = new CheckBox();
        readonly ComboBox cmbHistoryMode = new ComboBox();
        readonly CheckBox chkRememberStyle = new CheckBox();
        readonly ComboBox cmbAppearance = new ComboBox();

        readonly CheckedListBox clbToolbar = new CheckedListBox();
        readonly CheckBox chkIncludePaths = new CheckBox();
        readonly TextBox txtDiagOutput = new TextBox();

        EventHandler onThemeChanged;
        bool populatingValues = true;

        public SettingsDiagnosticsForm(EccentricSettings settings, ShortcutRegistry shortcuts, Action onApplied)
        {
            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            this.settings = settings ?? EccentricSettings.Current;
            this.shortcuts = shortcuts ?? new ShortcutRegistry();
            this.onApplied = onApplied;

            Text = "DisplayShot Eccentric - Settings & Diagnostics";
            Font = DpiLayout.UiFont(scale, 12f, false);
            ClientSize = DpiLayout.Sz(820, 600, scale);
            MinimumSize = DpiLayout.Sz(740, 540, scale);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            tabs = new ThemedTabStrip(scale);

            BuildUi();
            PopulateValues();
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);

            onThemeChanged = delegate { EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current); };
            EccentricUiTheme.ThemeChanged += onThemeChanged;
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        void BuildUi()
        {
            tabs.Dock = DockStyle.Fill;

            Panel tabShortcuts = tabs.AddPage("Shortcuts");
            BuildShortcutsTab(tabShortcuts);
            Panel tabSave = tabs.AddPage("Save & Preview");
            BuildSavePreviewTab(tabSave);
            Panel tabToolbar = tabs.AddPage("Toolbar");
            BuildToolbarTab(tabToolbar);
            Panel tabTransfer = tabs.AddPage("Transfer & Diagnostics");
            BuildTransferDiagnosticsTab(tabTransfer);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = S(52);
            footer.Tag = "surface";
            footer.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen div = new Pen(EccentricUiTheme.Current.Slate))
                    pe.Graphics.DrawLine(div, 0, 0, footer.Width, 0);
            };

            ThemedButton btnSave = MakeBtn("Save & Apply", ButtonVariant.Primary, 0, S(10), S(142), S(32), "action-save", "Save DisplayShot.Eccentric.ini and apply settings (Ctrl+S)");
            btnSave.Click += delegate { SaveAndApply(); };
            ThemedButton btnClose = MakeBtn("Close", ButtonVariant.Secondary, 0, S(10), S(96), S(32), null, "Close window (Esc)");
            btnClose.Click += delegate { Close(); };

            EventHandler layoutFooter = delegate
            {
                int rightMargin = S(14);
                int gap = S(8);
                btnClose.Location = new Point(Math.Max(S(12), footer.ClientSize.Width - rightMargin - btnClose.Width), S(10));
                btnSave.Location = new Point(Math.Max(S(12), btnClose.Left - gap - btnSave.Width), S(10));
            };
            footer.Resize += layoutFooter;
            footer.Controls.Add(btnSave);
            footer.Controls.Add(btnClose);

            Controls.Add(tabs);
            Controls.Add(footer);
            layoutFooter(footer, EventArgs.Empty);
        }

        ThemedButton MakeBtn(string text, ButtonVariant variant, int x, int y, int w, int h, string glyphName, string hint)
        {
            ThemedButton b = new ThemedButton(text, variant);
            b.Font = DpiLayout.UiFont(scale, 12f, variant == ButtonVariant.Primary || variant == ButtonVariant.Danger);
            if (!string.IsNullOrEmpty(glyphName))
            {
                b.GlyphName = glyphName;
                b.GlyphSize = S(16);
            }
            if (!string.IsNullOrEmpty(hint))
                b.Hint = hint;
            b.SetBounds(x, y, w, h);
            return b;
        }

        void BuildShortcutsTab(Panel tp)
        {
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = S(88);

            chkBindingEnabled.Text = "Enabled";
            chkBindingEnabled.SetBounds(0, S(10), S(96), S(24));

            txtCombo.SetBounds(S(104), S(10), S(204), S(24));
            txtCombo.BorderStyle = BorderStyle.FixedSingle;

            ThemedButton btnApplyKey = MakeBtn("Update Binding", ButtonVariant.Secondary, S(318), S(8), S(138), S(30), null, "Apply enabled flag and shortcut combo to selected action");
            btnApplyKey.Click += delegate { UpdateSelectedShortcut(); };

            Label note = new Label();
            note.Text = "Global capture shortcuts default to disabled so Basic's Ctrl+Alt+X is never stolen. Conflicts report tray fallback without guessing owning processes.";
            note.Tag = "muted";
            note.Dock = DockStyle.Bottom;
            note.Height = S(38);

            bottom.Controls.AddRange(new Control[] { chkBindingEnabled, txtCombo, btnApplyKey, note });

            lvShortcuts.Dock = DockStyle.Fill;
            lvShortcuts.View = View.Details;
            lvShortcuts.FullRowSelect = true;
            lvShortcuts.BorderStyle = BorderStyle.FixedSingle;
            lvShortcuts.Columns.Add("Action", S(180));
            lvShortcuts.Columns.Add("Scope", S(82));
            lvShortcuts.Columns.Add("Enabled", S(72));
            lvShortcuts.Columns.Add("Combo", S(146));
            lvShortcuts.Columns.Add("Status / Conflict", S(270));
            lvShortcuts.SelectedIndexChanged += delegate { OnSelectShortcut(); };

            tp.Controls.Add(lvShortcuts);
            tp.Controls.Add(bottom);
        }

        void BuildSavePreviewTab(Panel tp)
        {
            tp.AutoScroll = true;

            int y = S(8);
            Label l1 = MakeLabel("Quick-save format:", S(4), y);
            cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbFormat.Items.AddRange(new[] { "png", "jpeg", "bmp", "gif", "tiff" });
            cmbFormat.SetBounds(S(196), y, S(170), S(24));
            cmbFormat.SelectedIndexChanged += delegate { if (!populatingValues) RefreshTemplatePreview(); };
            tp.Controls.AddRange(new Control[] { l1, cmbFormat });
            y += S(34);

            Label l2 = MakeLabel("JPEG quality (1-100):", S(4), y);
            numQuality.Minimum = 1; numQuality.Maximum = 100;
            numQuality.BorderStyle = BorderStyle.FixedSingle;
            numQuality.SetBounds(S(196), y, S(104), S(24));
            tp.Controls.AddRange(new Control[] { l2, numQuality });
            y += S(34);

            Label l3 = MakeLabel("Filename template:", S(4), y);
            txtTemplate.SetBounds(S(196), y, S(368), S(24));
            txtTemplate.BorderStyle = BorderStyle.FixedSingle;
            txtTemplate.TextChanged += delegate { if (!populatingValues) RefreshTemplatePreview(); };
            tp.Controls.AddRange(new Control[] { l3, txtTemplate });
            y += S(28);

            lblTemplatePreview.Font = DpiLayout.MonoFont(scale, 11.5f);
            lblTemplatePreview.Tag = "muted";
            lblTemplatePreview.TextAlign = ContentAlignment.MiddleLeft;
            lblTemplatePreview.SetBounds(S(196), y, S(512), S(22));
            tp.Controls.Add(lblTemplatePreview);
            y += S(28);

            Label l4 = MakeLabel("Recent save folders:", S(4), y);
            cmbRecentFolders.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbRecentFolders.SetBounds(S(196), y, S(368), S(24));
            ThemedButton btnUseRecent = MakeBtn("Set Quick-Save", ButtonVariant.Secondary, S(572), y - S(2), S(136), S(28), null, "Set selected recent folder as quick-save destination");
            btnUseRecent.Click += delegate
            {
                if (cmbRecentFolders.SelectedItem != null)
                {
                    string folder = cmbRecentFolders.SelectedItem.ToString();
                    settings.SelectSaveFolder(folder);
                    MessageBox.Show(this, "Quick-save folder updated to:\n" + folder, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            tp.Controls.AddRange(new Control[] { l4, cmbRecentFolders, btnUseRecent });
            y += S(38);

            Label l5 = MakeLabel("Preview duration (ms, 0=off):", S(4), y);
            numPreviewMs.Minimum = 0; numPreviewMs.Maximum = 30000; numPreviewMs.Increment = 500;
            numPreviewMs.BorderStyle = BorderStyle.FixedSingle;
            numPreviewMs.SetBounds(S(196), y, S(104), S(24));
            chkPreviewMuted.Text = "Mute preview";
            chkPreviewMuted.SetBounds(S(316), y, S(136), S(24));
            chkPreviewHover.Text = "Pause on hover";
            chkPreviewHover.SetBounds(S(460), y, S(160), S(24));
            tp.Controls.AddRange(new Control[] { l5, numPreviewMs, chkPreviewMuted, chkPreviewHover });
            y += S(36);

            Label l6 = MakeLabel("History mode:", S(4), y);
            cmbHistoryMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbHistoryMode.Items.AddRange(new[] { "off", "session", "durable" });
            cmbHistoryMode.SetBounds(S(196), y, S(170), S(24));
            tp.Controls.AddRange(new Control[] { l6, cmbHistoryMode });
            y += S(36);

            chkRememberStyle.Text = "Remember color & stroke width per annotation tool (CFG-03/04)";
            chkRememberStyle.SetBounds(S(4), y, S(456), S(24));
            ThemedButton btnResetStyles = MakeBtn("Reset Tool Styles", ButtonVariant.Secondary, S(470), y - S(2), S(150), S(28), null, "Reset remembered per-tool annotation styles to defaults");
            btnResetStyles.Click += delegate { settings.ResetToolStyles(); MessageBox.Show(this, "Annotation tool styles reset to defaults.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); };
            tp.Controls.AddRange(new Control[] { chkRememberStyle, btnResetStyles });
            y += S(38);

            Label lTheme = MakeLabel("Appearance (Eccentric):", S(4), y);
            cmbAppearance.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAppearance.Items.AddRange(new[] { "dark", "light", "system" });
            cmbAppearance.SetBounds(S(196), y, S(170), S(24));
            cmbAppearance.SelectedIndexChanged += delegate
            {
                if (populatingValues) return;
                EccentricUiTheme.SetMode(EccentricPalette.ParseMode(cmbAppearance.SelectedItem as string), true);
            };
            Label lThemeHint = new Label();
            lThemeHint.Text = "Live preview across Eccentric windows";
            lThemeHint.Tag = "muted";
            lThemeHint.TextAlign = ContentAlignment.MiddleLeft;
            lThemeHint.SetBounds(S(376), y, S(332), S(24));
            tp.Controls.AddRange(new Control[] { lTheme, cmbAppearance, lThemeHint });
            y += S(38);

            WindowIsolationCapability cap = IsolatedWindowCapture.ProbeCapability();
            Label lblCap = new Label();
            lblCap.Tag = "accent";
            lblCap.SetBounds(S(4), y, S(704), S(42));
            lblCap.Text = "Window Isolation Probe (CAP-07): WGC=" + (cap.WgcAvailable ? "available" : "unavailable")
                + " (" + cap.WgcReason + ") | Transparent Margin=" + (cap.TransparentMarginSupported ? "available" : "unavailable");
            tp.Controls.Add(lblCap);
        }

        void BuildToolbarTab(Panel tp)
        {
            Panel actions = new Panel();
            actions.Dock = DockStyle.Right;
            actions.Width = S(156);

            ThemedButton btnUp = MakeBtn("Move Up", ButtonVariant.Secondary, S(12), 0, S(136), S(30), null, "Move selected toolbar action up");
            btnUp.Click += delegate { MoveToolbarItem(-1); };
            ThemedButton btnDown = MakeBtn("Move Down", ButtonVariant.Secondary, S(12), S(38), S(136), S(30), null, "Move selected toolbar action down");
            btnDown.Click += delegate { MoveToolbarItem(1); };
            ThemedButton btnReset = MakeBtn("Reset Default", ButtonVariant.Secondary, S(12), S(88), S(136), S(30), null, "Restore default Eccentric toolbar ordering and visibility");
            btnReset.Click += delegate
            {
                settings.ResetToolbarLayout();
                PopulateToolbarList();
            };
            actions.Controls.AddRange(new Control[] { btnUp, btnDown, btnReset });

            clbToolbar.Dock = DockStyle.Fill;
            clbToolbar.CheckOnClick = true;
            clbToolbar.IntegralHeight = false;
            clbToolbar.BorderStyle = BorderStyle.FixedSingle;

            tp.Controls.Add(clbToolbar);
            tp.Controls.Add(actions);
        }

        void BuildTransferDiagnosticsTab(Panel tp)
        {
            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = S(78);

            chkIncludePaths.Text = "Include local save folder paths in preference export/import (opt-in)";
            chkIncludePaths.SetBounds(0, S(4), S(560), S(24));

            ThemedButton btnExp = MakeBtn("Export Preferences...", ButtonVariant.Secondary, 0, S(36), S(164), S(30), null, "Export Eccentric preferences to a local JSON file");
            btnExp.Click += delegate { ExportPreferences(); };
            ThemedButton btnImp = MakeBtn("Import Preferences...", ButtonVariant.Secondary, S(172), S(36), S(164), S(30), null, "Preview and import validated Eccentric preferences JSON");
            btnImp.Click += delegate { ImportPreferences(); };
            ThemedButton btnDiag = MakeBtn("Generate Sanitized Diagnostics", ButtonVariant.Secondary, S(344), S(36), S(220), S(30), null, "Rebuild local sanitized diagnostic JSON report");
            btnDiag.Click += delegate { GenerateDiagnostics(); };
            ThemedButton btnSaveDiag = MakeBtn("Save Report...", ButtonVariant.Secondary, S(572), S(36), S(138), S(30), "action-saveas", "Save sanitized diagnostic report locally (no upload)");
            btnSaveDiag.Click += delegate { SaveDiagnostics(); };

            topBar.Controls.AddRange(new Control[] { chkIncludePaths, btnExp, btnImp, btnDiag, btnSaveDiag });

            txtDiagOutput.Dock = DockStyle.Fill;
            txtDiagOutput.Multiline = true;
            txtDiagOutput.ReadOnly = true;
            txtDiagOutput.ScrollBars = ScrollBars.Both;
            txtDiagOutput.BorderStyle = BorderStyle.FixedSingle;
            txtDiagOutput.Font = DpiLayout.MonoFont(scale, 11.5f);

            tp.Controls.Add(txtDiagOutput);
            tp.Controls.Add(topBar);
        }

        Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Tag = "muted";
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(x, y, S(186), S(24));
            return l;
        }

        void PopulateValues()
        {
            populatingValues = true;
            try
            {
                RefreshShortcutsList();
                int fi = cmbFormat.Items.IndexOf(settings.DefaultFormat);
                cmbFormat.SelectedIndex = fi >= 0 ? fi : 0;
                numQuality.Value = Math.Max(1, Math.Min(100, settings.JpegQuality));
                txtTemplate.Text = settings.FilenameTemplate;
                RefreshTemplatePreview();

                cmbRecentFolders.Items.Clear();
                IList<string> recent = settings.RecentSaveFolders;
                for (int i = 0; i < recent.Count; i++) cmbRecentFolders.Items.Add(recent[i]);
                if (cmbRecentFolders.Items.Count > 0) cmbRecentFolders.SelectedIndex = 0;

                numPreviewMs.Value = Math.Max(0, Math.Min(30000, settings.PreviewDurationMs));
                chkPreviewMuted.Checked = settings.PreviewMuted;
                chkPreviewHover.Checked = settings.PreviewHoverPause;
                int hi = cmbHistoryMode.Items.IndexOf(settings.HistoryMode);
                cmbHistoryMode.SelectedIndex = hi >= 0 ? hi : 1;
                chkRememberStyle.Checked = settings.RememberStylePerTool;
                int ti = cmbAppearance.Items.IndexOf(settings.AppearanceTheme);
                cmbAppearance.SelectedIndex = ti >= 0 ? ti : 0;

                PopulateToolbarList();
                GenerateDiagnostics();
            }
            finally
            {
                populatingValues = false;
            }
        }

        void RefreshShortcutsList()
        {
            lvShortcuts.Items.Clear();
            IList<ShortcutBinding> all = shortcuts.GetAllBindings();
            for (int i = 0; i < all.Count; i++)
            {
                ShortcutBinding b = all[i];
                ListViewItem lvi = new ListViewItem(b.ActionId);
                lvi.Tag = b;
                lvi.SubItems.Add(b.IsGlobal ? "Global" : "Canvas");
                lvi.SubItems.Add(b.Enabled ? "Yes" : "No");
                lvi.SubItems.Add(b.DisplayCombo ?? "");
                lvi.SubItems.Add(b.RegistrationConflict ? ("CONFLICT: " + b.ConflictMessage) : "OK");
                lvShortcuts.Items.Add(lvi);
            }
        }

        void OnSelectShortcut()
        {
            if (lvShortcuts.SelectedItems.Count == 0) return;
            ShortcutBinding b = lvShortcuts.SelectedItems[0].Tag as ShortcutBinding;
            if (b == null) return;
            chkBindingEnabled.Checked = b.Enabled;
            txtCombo.Text = b.DisplayCombo ?? "";
        }

        void UpdateSelectedShortcut()
        {
            if (lvShortcuts.SelectedItems.Count == 0) return;
            ShortcutBinding b = lvShortcuts.SelectedItems[0].Tag as ShortcutBinding;
            if (b == null) return;
            string err;
            if (!shortcuts.SetBinding(b.ActionId, chkBindingEnabled.Checked, txtCombo.Text, out err))
            {
                MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            RefreshShortcutsList();
        }

        void RefreshTemplatePreview()
        {
            string sample = PathSafety.ExpandFilenameTemplate(txtTemplate.Text, DateTime.Now, 1920, 1080, 1, "eccentric");
            lblTemplatePreview.Text = "Preview: " + sample + "." + (cmbFormat.SelectedItem != null ? cmbFormat.SelectedItem.ToString() : "png");
        }

        void PopulateToolbarList()
        {
            clbToolbar.Items.Clear();
            IList<ToolbarItemSpec> items = ToolbarLayoutEngine.ApplyCustomization(
                ToolbarLayoutEngine.DefaultItems(), settings.ToolbarOrder, settings.HiddenButtons);
            for (int i = 0; i < items.Count; i++)
            {
                clbToolbar.Items.Add(items[i].Id + " — " + items[i].Label, items[i].Visible);
            }
        }

        void MoveToolbarItem(int delta)
        {
            int idx = clbToolbar.SelectedIndex;
            if (idx < 0) return;
            int target = idx + delta;
            if (target < 0 || target >= clbToolbar.Items.Count) return;
            object item = clbToolbar.Items[idx];
            bool chk = clbToolbar.GetItemChecked(idx);
            clbToolbar.Items.RemoveAt(idx);
            clbToolbar.Items.Insert(target, item);
            clbToolbar.SetItemChecked(target, chk);
            clbToolbar.SelectedIndex = target;
        }

        void SaveAndApply()
        {
            settings.DefaultFormat = cmbFormat.SelectedItem != null ? cmbFormat.SelectedItem.ToString() : "png";
            settings.JpegQuality = (int)numQuality.Value;
            settings.FilenameTemplate = txtTemplate.Text;
            settings.PreviewDurationMs = (int)numPreviewMs.Value;
            settings.PreviewMuted = chkPreviewMuted.Checked;
            settings.PreviewHoverPause = chkPreviewHover.Checked;
            settings.HistoryMode = cmbHistoryMode.SelectedItem != null ? cmbHistoryMode.SelectedItem.ToString() : "session";
            settings.RememberStylePerTool = chkRememberStyle.Checked;
            settings.AppearanceTheme = cmbAppearance.SelectedItem != null ? cmbAppearance.SelectedItem.ToString() : "dark";

            List<string> order = new List<string>();
            List<string> hidden = new List<string>();
            for (int i = 0; i < clbToolbar.Items.Count; i++)
            {
                string row = clbToolbar.Items[i].ToString();
                int sep = row.IndexOf(' ');
                string id = sep > 0 ? row.Substring(0, sep) : row;
                order.Add(id);
                if (!clbToolbar.GetItemChecked(i)) hidden.Add(id);
            }
            settings.ToolbarOrder = string.Join(",", order.ToArray());
            settings.HiddenButtons = string.Join(",", hidden.ToArray());
            shortcuts.SaveToSettings(settings);

            string err;
            if (!settings.TrySave(out err))
            {
                MessageBox.Show(this, "Could not save DisplayShot.Eccentric.ini:\n" + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            EccentricUiTheme.RefreshFromSettings(true);
            if (onApplied != null) onApplied();
            MessageBox.Show(this, "Eccentric settings saved.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void ExportPreferences()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "JSON (*.json)|*.json";
                dlg.FileName = "displayshot-eccentric-preferences.json";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string json = PreferenceTransferService.ExportPreferencesJson(settings, chkIncludePaths.Checked);
                string err;
                if (!PathSafety.AtomicWriteText(dlg.FileName, json, true, out err))
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    txtDiagOutput.Text = "Exported preferences to " + dlg.FileName + "\r\n\r\n" + json;
            }
        }

        void ImportPreferences()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "JSON (*.json)|*.json";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string json = File.ReadAllText(dlg.FileName);
                PreferenceImportPreview preview;
                if (!PreferenceTransferService.PreviewImportPreferences(json, settings, chkIncludePaths.Checked, out preview))
                {
                    MessageBox.Show(this, "Invalid preferences file:\n" + string.Join("\n", preview.Errors.ToArray()), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in preview.Changes) lines.Add(kv.Key + ": " + kv.Value);
                string summary = lines.Count == 0 ? "(no changes)" : string.Join("\n", lines.ToArray());
                DialogResult dr = MessageBox.Show(this,
                    "Apply these validated preference changes?\n\n" + summary + "\n\nExcluded: " + string.Join(", ", preview.ExcludedCategories),
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return;
                string err;
                if (PreferenceTransferService.ApplyImportPreferences(json, settings, chkIncludePaths.Checked, out preview, out err))
                {
                    PopulateValues();
                    EccentricUiTheme.RefreshFromSettings(true);
                    if (onApplied != null) onApplied();
                }
                else MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void GenerateDiagnostics()
        {
            Screen[] screens = Screen.AllScreens;
            IntRect[] mons = new IntRect[screens.Length];
            float[] scales = new float[screens.Length];
            for (int i = 0; i < screens.Length; i++)
            {
                mons[i] = IntRect.FromDrawingRectangle(screens[i].Bounds);
                scales[i] = Native.MonitorScale(new Point(screens[i].Bounds.Left + 1, screens[i].Bounds.Top + 1));
            }
            JsonValue report = DiagnosticsReportBuilder.BuildSanitizedReport(settings, null, mons, scales, new List<string>(), null, null);
            txtDiagOutput.Text = StrictJson.Serialize(report, true).Replace("\n", "\r\n");
        }

        void SaveDiagnostics()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "JSON (*.json)|*.json";
                dlg.FileName = "displayshot-eccentric-diagnostics.json";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Screen[] screens = Screen.AllScreens;
                IntRect[] mons = new IntRect[screens.Length];
                float[] scales = new float[screens.Length];
                for (int i = 0; i < screens.Length; i++)
                {
                    mons[i] = IntRect.FromDrawingRectangle(screens[i].Bounds);
                    scales[i] = Native.MonitorScale(new Point(screens[i].Bounds.Left + 1, screens[i].Bounds.Top + 1));
                }
                JsonValue report = DiagnosticsReportBuilder.BuildSanitizedReport(settings, null, mons, scales, new List<string>(), null, null);
                string err;
                if (!DiagnosticsReportBuilder.ExportReportToFile(dlg.FileName, report, true, out err))
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    MessageBox.Show(this, "Saved sanitized diagnostic report locally (no upload).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        static Control FindFocusedControl(Control root)
        {
            ContainerControl cc = root as ContainerControl;
            Control cur = cc != null ? cc.ActiveControl : null;
            while (cur is ContainerControl)
            {
                Control next = ((ContainerControl)cur).ActiveControl;
                if (next == null || next == cur) break;
                cur = next;
            }
            return cur;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Control focused = FindFocusedControl(this);
                ComboBox activeCombo = focused as ComboBox;
                if (activeCombo != null && activeCombo.DroppedDown)
                    return base.ProcessCmdKey(ref msg, keyData);
                Close();
                return true;
            }
            if (keyData == Keys.Enter)
            {
                Control focused = FindFocusedControl(this);
                if (focused == txtCombo)
                {
                    UpdateSelectedShortcut();
                    return true;
                }
            }
            if (keyData == (Keys.Control | Keys.S))
            {
                SaveAndApply();
                return true;
            }
            if (tabs != null && tabs.TabCount > 1)
            {
                if (keyData == (Keys.Control | Keys.Tab))
                {
                    tabs.SelectedIndex = (tabs.SelectedIndex + 1) % tabs.TabCount;
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Shift | Keys.Tab))
                {
                    tabs.SelectedIndex = (tabs.SelectedIndex - 1 + tabs.TabCount) % tabs.TabCount;
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (onThemeChanged != null)
            {
                EccentricUiTheme.ThemeChanged -= onThemeChanged;
                onThemeChanged = null;
            }
            EccentricUiTheme.RefreshFromSettings(true);
            base.OnFormClosed(e);
        }
    }
}
