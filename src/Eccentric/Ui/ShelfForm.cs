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
    /// Dedicated Image Shelf (HIS-07, HIS-08, HIS-09): opened explicitly via tray or shortcut
    /// (optional screen-edge trigger disabled by default). Displays ordered recent and user-kept
    /// screenshots with Keep, Reorder, Copy, Reopen, Pin, Delete, and Multi-Select Compose.
    /// </summary>
    internal sealed class ShelfForm : Form
    {
        readonly HistoryStore historyStore;
        readonly Action<string> onReopenImage;
        readonly Action<string> onPinImage;
        readonly float scale;
        readonly EventHandler onThemeChanged;

        readonly FlowLayoutPanel topBar = new FlowLayoutPanel();
        readonly Panel contentHost = new Panel();
        readonly ListView listView = new ListView();
        readonly EmptyStateBanner emptyBanner;
        readonly ImageList thumbs = new ImageList();
        readonly Label statusLabel = new Label();
        List<HistoryEntry> currentEntries = new List<HistoryEntry>();

        public ShelfForm(HistoryStore store, Action<string> reopenCallback, Action<string> pinCallback)
        {
            historyStore = store;
            onReopenImage = reopenCallback;
            onPinImage = pinCallback;

            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            Text = "DisplayShot Eccentric - Image Shelf";
            Font = DpiLayout.UiFont(scale, 12f, false);
            ClientSize = DpiLayout.Sz(960, 540, scale);
            MinimumSize = DpiLayout.Sz(520, 360, scale);
            StartPosition = FormStartPosition.CenterScreen;

            emptyBanner = new EmptyStateBanner(
                "Your Image Shelf is empty",
                "Captures appear here when Session or Durable History is enabled. Click Keep to pin favorites.",
                scale);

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

            ReloadEntries();
        }

        void BuildUi()
        {
            topBar.Dock = DockStyle.Top;
            topBar.FlowDirection = FlowDirection.LeftToRight;
            topBar.WrapContents = true;
            topBar.AutoSize = true;
            topBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topBar.Padding = new Padding(S(10), S(8), S(10), S(4));

            ThemedButton btnRefresh = MakeButton("Refresh", ButtonVariant.Secondary, 78, null, "Reload shelf items");
            btnRefresh.Click += delegate { ReloadEntries(); };

            ThemedButton btnKeep = MakeButton("Keep", ButtonVariant.Secondary, 68, null, "Pin selected captures to durable kept history");
            btnKeep.Click += delegate { KeepSelected(); };

            ThemedButton btnUp = MakeButton("Move Up", ButtonVariant.Secondary, 84, null, "Move selected item earlier in shelf order");
            btnUp.Click += delegate { ReorderSelected(-1); };

            ThemedButton btnDown = MakeButton("Move Down", ButtonVariant.Secondary, 96, null, "Move selected item later in shelf order");
            btnDown.Click += delegate { ReorderSelected(1); };

            ThemedButton btnCompose = MakeButton("Compose Selected...", ButtonVariant.Primary, 198, "action-beautify", "Open selected screenshots in Beautify / Collage Composer");
            btnCompose.Click += delegate { ComposeSelected(); };

            ThemedButton btnCopy = MakeButton("Copy", ButtonVariant.Secondary, 82, "action-copy", "Copy selected screenshot to clipboard");
            btnCopy.Click += delegate { CopySelected(); };

            ThemedButton btnPin = MakeButton("Pin", ButtonVariant.Secondary, 74, "action-pin", "Pin selected screenshot floating on screen");
            btnPin.Click += delegate { PinSelected(); };

            ThemedButton btnEdit = MakeButton("Edit", ButtonVariant.Secondary, 64, null, "Re-open selected screenshot in annotation overlay");
            btnEdit.Click += delegate { EditSelected(); };

            ThemedButton btnDel = MakeButton("Delete", ButtonVariant.Danger, 76, null, "Delete selected items from shelf");
            btnDel.Click += delegate { DeleteSelected(); };

            topBar.Controls.AddRange(new Control[]
            {
                btnRefresh, btnKeep, btnUp, btnDown, btnCompose, btnCopy, btnPin, btnEdit, btnDel
            });

            int thumbW = Math.Min(256, S(96));
            int thumbH = Math.Min(256, S(72));
            thumbs.ImageSize = new Size(thumbW, thumbH);
            thumbs.ColorDepth = ColorDepth.Depth32Bit;

            contentHost.Dock = DockStyle.Fill;
            contentHost.Padding = new Padding(S(10), S(4), S(10), S(6));

            listView.Dock = DockStyle.Fill;
            listView.View = View.Details;
            listView.FullRowSelect = true;
            listView.MultiSelect = true;
            listView.BorderStyle = BorderStyle.None;
            listView.Font = DpiLayout.UiFont(scale, 12f, false);
            listView.SmallImageList = thumbs;
            listView.Columns.Add("Order", S(124));
            listView.Columns.Add("Captured", S(176));
            listView.Columns.Add("Size", S(104));
            listView.Columns.Add("Status", S(136));
            listView.Columns.Add("Label", S(300));

            emptyBanner.Visible = false;

            contentHost.Controls.Add(listView);
            contentHost.Controls.Add(emptyBanner);
            contentHost.Resize += delegate { LayoutEmptyBanner(); };

            statusLabel.Dock = DockStyle.Bottom;
            statusLabel.Height = S(28);
            statusLabel.Tag = "muted";
            statusLabel.Font = DpiLayout.UiFont(scale, 11.5f, false);
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusLabel.Padding = new Padding(S(10), 0, S(10), 0);

            Controls.Add(contentHost);
            Controls.Add(topBar);
            Controls.Add(statusLabel);

            Resize += delegate
            {
                topBar.MaximumSize = new Size(Math.Max(S(120), ClientSize.Width), 0);
                LayoutEmptyBanner();
            };
            topBar.MaximumSize = new Size(Math.Max(S(120), ClientSize.Width), 0);
            LayoutEmptyBanner();
        }

        ThemedButton MakeButton(string text, ButtonVariant variant, int widthPx, string glyphName, string hint)
        {
            bool semibold = (variant == ButtonVariant.Primary || variant == ButtonVariant.Danger);
            ThemedButton b = new ThemedButton(text, variant);
            b.Font = DpiLayout.UiFont(scale, 12f, semibold);
            b.GlyphName = glyphName;
            b.GlyphSize = S(15);
            b.Hint = hint;
            b.Size = new Size(S(widthPx), S(30));
            b.Margin = new Padding(0, 0, S(6), S(6));
            return b;
        }

        void LayoutEmptyBanner()
        {
            int pad = S(16);
            int availW = Math.Max(S(240), contentHost.ClientSize.Width - pad * 2);
            int bw = Math.Min(availW, S(540));
            int bh = S(84);
            int bx = Math.Max(pad, (contentHost.ClientSize.Width - bw) / 2);
            int by = Math.Max(pad, (contentHost.ClientSize.Height - bh) / 3);
            emptyBanner.SetBounds(bx, by, bw, bh);
        }

        void ApplyCurrentTheme()
        {
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);
        }

        public void ReloadEntries()
        {
            listView.BeginUpdate();
            try
            {
                listView.Items.Clear();
                thumbs.Images.Clear();
                currentEntries = historyStore != null
                    ? new List<HistoryEntry>(historyStore.ListForHumanUi())
                    : new List<HistoryEntry>();

                for (int i = 0; i < currentEntries.Count; i++)
                {
                    HistoryEntry e = currentEntries[i];
                    string thumbPath = historyStore.GetOrCreateThumbnail(e.EntryId, 96);
                    int imgIdx = -1;
                    if (!string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath))
                    {
                        try
                        {
                            using (FileStream fs = File.OpenRead(thumbPath))
                            using (Image im = Image.FromStream(fs))
                            {
                                thumbs.Images.Add(new Bitmap(im));
                                imgIdx = thumbs.Images.Count - 1;
                            }
                        }
                        catch { }
                    }

                    ListViewItem lvi = new ListViewItem("#" + (i + 1));
                    lvi.Tag = e;
                    if (imgIdx >= 0) lvi.ImageIndex = imgIdx;
                    lvi.SubItems.Add(e.CapturedAtUtc ?? "");
                    lvi.SubItems.Add(e.WidthPx + "x" + e.HeightPx);
                    lvi.SubItems.Add((e.Kept ? "Kept" : "Recent") + (e.Redacted ? " (Redacted)" : ""));
                    lvi.SubItems.Add(e.Label ?? e.EntryId);
                    listView.Items.Add(lvi);
                }

                bool isEmpty = currentEntries.Count == 0;
                emptyBanner.Visible = isEmpty;
                listView.Visible = !isEmpty;
                if (isEmpty)
                {
                    LayoutEmptyBanner();
                    emptyBanner.BringToFront();
                }

                statusLabel.Text = "Mode: " + (historyStore != null ? historyStore.Mode.ToString() : "Off")
                    + " | Items: " + currentEntries.Count + " (explicit trigger only; no ambient watcher)";
            }
            finally
            {
                listView.EndUpdate();
            }
        }

        List<HistoryEntry> SelectedEntries()
        {
            List<HistoryEntry> list = new List<HistoryEntry>();
            for (int i = 0; i < listView.SelectedItems.Count; i++)
            {
                HistoryEntry e = listView.SelectedItems[i].Tag as HistoryEntry;
                if (e != null) list.Add(e);
            }
            return list;
        }

        void KeepSelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0 || historyStore == null) return;
            for (int i = 0; i < sel.Count; i++)
            {
                HistoryEntry kept;
                string code, err;
                if (!historyStore.KeepEntry(sel[i].EntryId, out kept, out code, out err))
                {
                    MessageBox.Show(this, "Could not keep item (" + code + "): " + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;
                }
            }
            ReloadEntries();
        }

        void ReorderSelected(int delta)
        {
            if (listView.SelectedIndices.Count != 1 || historyStore == null) return;
            int idx = listView.SelectedIndices[0];
            int target = idx + delta;
            if (target < 0 || target >= currentEntries.Count) return;

            HistoryEntry moved = currentEntries[idx];
            currentEntries.RemoveAt(idx);
            currentEntries.Insert(target, moved);
            string[] ids = new string[currentEntries.Count];
            for (int i = 0; i < currentEntries.Count; i++) ids[i] = currentEntries[i].EntryId;
            historyStore.ReorderShelf(ids);
            ReloadEntries();
            if (target < listView.Items.Count) listView.Items[target].Selected = true;
        }

        void ComposeSelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0)
            {
                statusLabel.Text = "Select one or more shelf images to compose.";
                return;
            }
            List<string> paths = new List<string>();
            for (int i = 0; i < sel.Count; i++)
            {
                if (!string.IsNullOrEmpty(sel[i].ImagePath) && File.Exists(sel[i].ImagePath))
                    paths.Add(sel[i].ImagePath);
            }
            if (paths.Count == 0) return;
            BeautifyComposeForm dlg = new BeautifyComposeForm(paths);
            dlg.Show(this);
        }

        void CopySelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0 || string.IsNullOrEmpty(sel[0].ImagePath) || !File.Exists(sel[0].ImagePath)) return;
            Bitmap bmp;
            ImageHeaderInfo hdr;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(sel[0].ImagePath, out bmp, out hdr, out code, out err))
            {
                statusLabel.Text = "Copy failed: " + err;
                return;
            }
            using (bmp)
            {
                ClipboardWriteResult r = ClipboardService.WriteImage(bmp);
                statusLabel.Text = r.Ok ? "Restored screenshot to clipboard." : "Clipboard failed: " + r.Message;
            }
        }

        void PinSelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0 || onPinImage == null) return;
            if (!string.IsNullOrEmpty(sel[0].ImagePath)) onPinImage(sel[0].ImagePath);
        }

        void EditSelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0 || onReopenImage == null) return;
            if (!string.IsNullOrEmpty(sel[0].ImagePath)) onReopenImage(sel[0].ImagePath);
        }

        void DeleteSelected()
        {
            List<HistoryEntry> sel = SelectedEntries();
            if (sel.Count == 0 || historyStore == null) return;
            for (int i = 0; i < sel.Count; i++)
            {
                bool allowKept = false;
                if (sel[i].Kept)
                {
                    DialogResult dr = MessageBox.Show(this,
                        "Delete kept item '" + (sel[i].Label ?? sel[i].EntryId) + "' from the kept store?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (dr != DialogResult.Yes) continue;
                    allowKept = true;
                }
                string code, err;
                historyStore.DeleteEntry(sel[i].EntryId, allowKept, out code, out err);
            }
            ReloadEntries();
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= onThemeChanged;
            thumbs.Dispose();
            base.OnFormClosed(e);
        }
    }
}
