using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    internal sealed partial class EccentricOverlayForm : Form
    {
        // ------------------------------------------------------------------------------------------
        // Toolbar & Gear menu

        void InitControls()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            toolbar = new BufferedPanel();
            toolbar.BackColor = p.Background;
            toolbar.Visible = false;
            toolbar.Paint += PaintToolbarDecorations;

            readout = AddItem("size", "Size (W \u00D7 H)", 0, null, null, 92);
            btnRect = AddButton("rect", "Rectangle", 1, "tool-rect", "Rectangle");
            btnOval = AddButton("oval", "Oval", 1, "tool-oval", "Oval");
            btnLine = AddButton("line", "Line", 1, "tool-line", "Line (hold Shift for 45\u00B0 steps)");
            btnArrow = AddButton("arrow", "Arrow", 1, "tool-arrow", "Arrow (hold Shift for 45\u00B0 steps)");
            btnBrush = AddButton("brush", "Brush", 1, "tool-brush", "Brush");
            btnHighlight = AddButton("highlight", "Highlight", 1, "tool-highlight", "Highlight (single-pass translucent marker)");
            btnStep = AddButton("step", "Step Badge", 1, "tool-step", "Step Badge (auto-numbered 1, 2, 3...)");
            btnText = AddButton("text", "Text", 1, "tool-text", "Text");
            btnPixelate = AddButton("pixelate", "Pixelate", 1, "tool-pixelate", "Pixelate (cosmetic only \u2014 use Solid Redact for sensitive data)");
            btnRedact = AddButton("redact", "Solid Redact", 1, "tool-redact", "Solid Redact (irreversible opaque mask \u2014 flattens & strips metadata)");
            btnMore = AddButton("more", "More Tools", 1, "action-more", "More Eccentric tools & workspaces (Spotlight, Blur, Eraser, Eyedropper, Beautify, OCR, Scroll, Record)");
            btnUndo = AddButton("undo", "Undo", 2, "action-undo", "Undo (Ctrl+Z)   Redo (Ctrl+Y)");
            btnPin = AddButton("pin", "Pin to Screen", 2, "action-pin", "Pin selection as floating always-on-top window");
            btnExit = AddButton("close", "Close", 2, "action-close", "Close (Esc)");
            btnCopy = AddButton("copy", "Copy", 3, "action-copy", "Copy to clipboard (Ctrl+C)");
            btnSaveAs = AddButton("saveas", "Save as", 3, "action-saveas", "Save as\u2026 choose folder and format (Ctrl+Shift+S)");
            btnSaveAs.Primary = true;
            btnQuickSave = new SaveButton();
            AddItem("save", "Save", 3, btnQuickSave, null, 39);

            btnGear = new ImageButton();
            btnGear.Hint = "Toolbar buttons and options";
            toolbar.Controls.Add(btnGear);
            InitGearMenu();
            InitMoreToolsMenu();

            btnRect.Click += delegate { SelectTool(Tool.Rectangle); };
            btnOval.Click += delegate { SelectTool(Tool.Oval); };
            btnLine.Click += delegate { SelectTool(Tool.Line); };
            btnArrow.Click += delegate { SelectTool(Tool.Arrow); };
            btnBrush.Click += delegate { SelectTool(Tool.Brush); };
            btnHighlight.Click += delegate { SelectTool(Tool.Highlight); };
            btnStep.Click += delegate { SelectTool(Tool.Step); };
            btnText.Click += delegate { SelectTool(Tool.Text); };
            btnPixelate.Click += delegate { SelectTool(Tool.Pixelate); };
            btnRedact.Click += delegate { SelectTool(Tool.Redact); };
            btnMore.Click += delegate
            {
                SyncMoreToolsMenu();
                moreToolsMenu.Font = Theme.UiAt(uiScale);
                moreToolsMenu.Show(btnMore, new Point(0, btnMore.Height + S(4)));
            };
            btnUndo.Click += delegate { Undo(); };
            btnPin.Click += delegate { PinSelection(); };
            btnExit.Click += delegate { Close(); };
            btnCopy.Click += delegate { Copy(); };
            btnSaveAs.Click += delegate { SaveAs(); };
            btnQuickSave.SaveClick += delegate { QuickSave(); };
            btnQuickSave.FolderClick += delegate { ChooseSaveFolder(); };
            btnGear.Click += delegate
            {
                gearMenu.Font = Theme.UiAt(uiScale);
                gearMenu.Show(btnGear, new Point(btnGear.Width - gearMenu.Width, btnGear.Height + S(4)));
            };

            Controls.Add(toolbar);
            UpdateSaveHints();
            InitToolControls();
            LayoutToolbar();
        }

        void InitMoreToolsMenu()
        {
            moreToolsMenu = new ContextMenuStrip();
            moreToolsMenu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current);
            moreToolsMenu.ShowImageMargin = false;
            moreToolsMenu.ShowCheckMargin = true;

            ToolStripMenuItem miSelect = new ToolStripMenuItem("Select / Move / Resize");
            miSelect.Tag = Tool.Select;
            miSelect.Click += delegate { SelectTool(Tool.Select); };

            ToolStripMenuItem miDuplicate = new ToolStripMenuItem("Duplicate Selected");
            miDuplicate.Tag = "duplicate";
            miDuplicate.Click += delegate { DuplicateSelectedObject(); };

            ToolStripMenuItem miEraser = new ToolStripMenuItem("Eraser / Delete Object");
            miEraser.Tag = Tool.Eraser;
            miEraser.Click += delegate { SelectTool(Tool.Eraser); };

            ToolStripMenuItem miHighlight = new ToolStripMenuItem("Highlight (Single-Pass)");
            miHighlight.Tag = Tool.Highlight;
            miHighlight.Click += delegate { SelectTool(Tool.Highlight); };

            ToolStripMenuItem miStep = new ToolStripMenuItem("Step Badge (1, 2, 3...)");
            miStep.Tag = Tool.Step;
            miStep.Click += delegate { SelectTool(Tool.Step); };

            ToolStripMenuItem miTextCap = new ToolStripMenuItem("Text Capsule");
            miTextCap.Tag = Tool.TextCapsule;
            miTextCap.Click += delegate { SelectTool(Tool.TextCapsule); };

            ToolStripMenuItem miSpotlight = new ToolStripMenuItem("Spotlight (Dim Outside)");
            miSpotlight.Tag = Tool.Spotlight;
            miSpotlight.Click += delegate { SelectTool(Tool.Spotlight); };

            ToolStripMenuItem miRedact = new ToolStripMenuItem("Redact (Opaque Mask)");
            miRedact.Tag = Tool.Redact;
            miRedact.Click += delegate { SelectTool(Tool.Redact); };

            ToolStripMenuItem miBlur = new ToolStripMenuItem("Gaussian Blur (Cosmetic Only)");
            miBlur.Tag = Tool.Blur;
            miBlur.Click += delegate { SelectTool(Tool.Blur); };

            ToolStripMenuItem miEyedropper = new ToolStripMenuItem("Eyedropper (Copy HEX / Shift=RGB)");
            miEyedropper.Tag = Tool.Eyedropper;
            miEyedropper.Click += delegate { SelectTool(Tool.Eyedropper); };

            ToolStripMenuItem miPinSel = new ToolStripMenuItem("Pin Selection to Screen");
            miPinSel.Click += delegate { PinSelection(); };

            ToolStripMenuItem miBeautify = new ToolStripMenuItem("Beautify / Compose Selection...");
            miBeautify.Click += delegate { OpenSelectionInBeautify(); };

            ToolStripMenuItem miOcr = new ToolStripMenuItem("OCR / Table / QR Review...");
            miOcr.Click += delegate { OpenSelectionInOcr(); };

            ToolStripMenuItem miScroll = new ToolStripMenuItem("Scroll Capture This Region...");
            miScroll.Click += delegate { LaunchScrollFromSelection(); };

            ToolStripMenuItem miRecord = new ToolStripMenuItem("Record This Region (GIF / MP4)...");
            miRecord.Click += delegate { LaunchRecordFromSelection(); };

            moreToolsMenu.Items.AddRange(new ToolStripItem[]
            {
                miSelect,
                miDuplicate,
                miEraser,
                new ToolStripSeparator(),
                miHighlight,
                miStep,
                miTextCap,
                miSpotlight,
                miRedact,
                miBlur,
                new ToolStripSeparator(),
                miEyedropper,
                miPinSel,
                new ToolStripSeparator(),
                miBeautify,
                miOcr,
                miScroll,
                miRecord
            });
        }

        void SyncMoreToolsMenu()
        {
            if (moreToolsMenu == null) return;
            foreach (ToolStripItem item in moreToolsMenu.Items)
            {
                ToolStripMenuItem mi = item as ToolStripMenuItem;
                if (mi == null) continue;
                if (mi.Tag is Tool)
                {
                    mi.Checked = tool == (Tool)mi.Tag;
                }
                else if (mi.Tag is string && (string)mi.Tag == "duplicate")
                {
                    mi.Enabled = !string.IsNullOrEmpty(selectedObjectId);
                }
            }
        }

        ToolbarItem AddItem(string id, string label, int group, Control control, string glyph, int designWidth)
        {
            ToolbarItem item = new ToolbarItem { Id = id, Label = label, Group = group, Control = control, Glyph = glyph, DesignWidth = designWidth };
            toolbarItems.Add(item);
            if (control != null) toolbar.Controls.Add(control);
            return item;
        }

        ImageButton AddButton(string id, string label, int group, string glyph, string hint)
        {
            ImageButton b = new ImageButton();
            b.Hint = hint;
            AddItem(id, label, group, b, glyph, 32);
            return b;
        }

        static HashSet<string> HiddenIds()
        {
            return new HashSet<string>(EccentricSettings.Current.HiddenButtons.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
        }

        void LayoutToolbar(bool place = true)
        {
            EccentricPalette pal = EccentricUiTheme.Current;
            HashSet<string> hidden = HiddenIds();
            dividers.Clear();
            int size = S(32);
            int rowStep = S(40);
            int padX = S(12);
            int padTop = S(8);

            // Compute available monitor width for responsive 2-row wrapping on narrow/portrait displays (CFG-10)
            Rectangle mon = MonitorClientBounds(toolbarAnchor.IsEmpty ? PointToClient(Cursor.Position) : toolbarAnchor);
            int maxWidth = mon.Width > S(260) ? mon.Width - S(16) : int.MaxValue;

            // Measure single-row width first
            int singleX = padX;
            int lg = -1;
            foreach (ToolbarItem item in toolbarItems)
            {
                item.Visible = !hidden.Contains(item.Id);
                if (item.Control != null) item.Control.Visible = item.Visible;
                ImageButton b = item.Control as ImageButton;
                if (b != null)
                {
                    b.Size = new Size(size, size);
                    Color tint = (b.Primary || b.Selected) ? pal.AccentText : pal.Lavender;
                    b.Glyph = string.IsNullOrEmpty(item.Glyph) ? null : EccentricAssets.Glyph(item.Glyph, size, tint);
                }
                if (item.Control == btnQuickSave) btnQuickSave.Scale = uiScale;
                if (!item.Visible) continue;
                if (lg >= 0 && item.Group != lg) singleX += S(17);
                else if (lg >= 0) singleX += S(8);
                singleX += item.Control == btnQuickSave ? btnQuickSave.Width : S(item.DesignWidth);
                lg = item.Group;
            }
            if (lg >= 0) singleX += S(17);
            int singleTotalW = singleX + size + S(10);
            bool wrapTwoRows = singleTotalW > maxWidth;

            int x = padX;
            int y = padTop;
            int rowMaxX = padX;
            int lastGroup = -1;
            int rowIndex = 0;

            foreach (ToolbarItem item in toolbarItems)
            {
                if (!item.Visible) continue;
                int itemW = item.Control == btnQuickSave ? btnQuickSave.Width : S(item.DesignWidth);
                int nextAdvance = (lastGroup >= 0 && item.Group != lastGroup) ? S(17) : (lastGroup >= 0 ? S(8) : 0);

                // Break cleanly onto row 2 when approaching available monitor width (prefer group boundary or overflow)
                if (wrapTwoRows && rowIndex == 0 && lastGroup >= 0 && (x + nextAdvance + itemW + S(16) > maxWidth || (item.Group >= 2 && x > maxWidth / 2)))
                {
                    rowMaxX = Math.Max(rowMaxX, x);
                    rowIndex = 1;
                    x = padX;
                    y = padTop + rowStep;
                    lastGroup = -1;
                    nextAdvance = 0;
                }

                if (lastGroup >= 0 && item.Group != lastGroup)
                {
                    dividers.Add(new Point(x + S(4), y));
                    x += S(17);
                }
                else if (lastGroup >= 0)
                {
                    x += S(8);
                }

                item.X = x;
                item.Y = y;
                if (item.Control != null) item.Control.Location = new Point(x, y);
                x += itemW;
                rowMaxX = Math.Max(rowMaxX, x);
                lastGroup = item.Group;
            }

            if (lastGroup >= 0)
            {
                dividers.Add(new Point(x + S(4), y));
                x += S(17);
            }
            btnGear.Size = new Size(size, size);
            btnGear.Glyph = EccentricAssets.Glyph("action-gear", size, pal.Lavender);
            btnGear.Location = new Point(x, y);
            rowMaxX = Math.Max(rowMaxX, x + size);

            toolbar.BackColor = pal.Background;
            toolbar.Width = rowMaxX + S(10);
            toolbar.Height = rowIndex == 0 ? S(48) : S(48 + 40);
            if (place && toolbar.Visible) PlaceToolbar(toolbarAnchor);
            if (subPanel != null && subPanel.Visible) subPanel.Left = toolbar.Left;
            toolbar.Invalidate();
        }

        void InitGearMenu()
        {
            gearMenu = new ContextMenuStrip();
            gearMenu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current);
            gearMenu.ShowImageMargin = false;
            gearMenu.ShowCheckMargin = true;
            ToolStripMenuItem title = new ToolStripMenuItem("Show in the toolbar");
            title.Enabled = false;
            gearMenu.Items.Add(title);
            gearMenu.Items.Add(new ToolStripSeparator());
            foreach (ToolbarItem item in toolbarItems)
            {
                ToolbarItem it = item;
                ToolStripMenuItem mi = new ToolStripMenuItem(it.Label);
                mi.Tag = it.Id;
                mi.Click += delegate { SetItemHidden(it.Id, it.Visible); };
                gearMenu.Items.Add(mi);
            }
            gearMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem showAll = new ToolStripMenuItem("Show all");
            showAll.Click += delegate
            {
                EccentricSettings.Current.HiddenButtons = "";
                EccentricSettings.Current.SaveBestEffort();
                LayoutToolbar();
                SyncGearMenu();
            };
            gearMenu.Items.Add(showAll);

            gearMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miCopyAsFile = new ToolStripMenuItem("Copy as File");
            miCopyAsFile.ShortcutKeyDisplayString = "Ctrl+Shift+C";
            miCopyAsFile.Click += delegate { gearMenu.Close(); CopyAsFile(); };
            ToolStripMenuItem miCopyPngPath = new ToolStripMenuItem("Copy PNG Path");
            miCopyPngPath.ShortcutKeyDisplayString = "Ctrl+Alt+C";
            miCopyPngPath.Click += delegate { gearMenu.Close(); CopyPngPath(); };
            ToolStripMenuItem miResetStyles = new ToolStripMenuItem("Reset tool styles");
            miResetStyles.Click += delegate { ResetToolStylesFromMenu(); };
            gearMenu.Items.Add(miCopyAsFile);
            gearMenu.Items.Add(miCopyPngPath);
            gearMenu.Items.Add(miResetStyles);

            gearMenu.Items.Add(new ToolStripSeparator());
            miCopyOnSave = new ToolStripMenuItem("Also copy when saving");
            miCopyOnSave.Click += delegate
            {
                EccentricSettings.Current.CopyOnSave = !EccentricSettings.Current.CopyOnSave;
                EccentricSettings.Current.SaveBestEffort();
                miCopyOnSave.Checked = EccentricSettings.Current.CopyOnSave;
                UpdateSaveHints();
            };
            gearMenu.Items.Add(miCopyOnSave);

            miBackground = new ToolStripMenuItem(FormatBackgroundMenuLabel());
            miBackground.Click += delegate
            {
                miBackground.Checked = !miBackground.Checked;
                EccentricBackground.SetEnabled(miBackground.Checked);
            };
            miStartup = new ToolStripMenuItem("Start with Windows");
            miStartup.Click += delegate
            {
                EccentricBackground.StartWithWindows = !miStartup.Checked;
                miStartup.Checked = EccentricBackground.StartWithWindows;
                if (miStartup.Checked) miBackground.Checked = true;
            };
            gearMenu.Items.Add(miBackground);
            gearMenu.Items.Add(miStartup);

            gearMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miImportBasic = new ToolStripMenuItem("Import Safe Preferences from Basic...");
            miImportBasic.Click += delegate { ImportBasicFromGearMenu(); };
            gearMenu.Items.Add(miImportBasic);

            gearMenu.Opening += delegate { SyncGearMenu(); };
            gearMenu.Closing += delegate(object o, ToolStripDropDownClosingEventArgs e)
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
            };
        }

        static string FormatBackgroundMenuLabel()
        {
            EccentricSettings cfg = EccentricSettings.Current;
            if (cfg.GlobalHotkeyEnabled && cfg.GlobalHotkeyVk > 0 && !string.IsNullOrEmpty(cfg.GlobalHotkeyLabel))
                return "Run in the background (" + cfg.GlobalHotkeyLabel + ")";
            return "Run in the background";
        }

        void ResetToolStylesFromMenu()
        {
            EccentricSettings.Current.ResetToolStyles();
            EccentricSettings.Current.SaveBestEffort();
            LoadInitialToolPreferences();
            if (tool != Tool.None)
            {
                LoadPreferencesForTool(tool);
                SetPreview(tool == Tool.Text ? textColor : shapeColor);
            }
            else
            {
                SetPreview(shapeColor);
            }
            SyncPenButtons();
        }

        void ImportBasicFromGearMenu()
        {
            gearMenu.Close();
            TopMost = false;
            try
            {
                EccentricResidentContext.RunBasicMigrationDialog(this);
                LayoutToolbar();
                UpdateSaveHints();
                SyncGearMenu();
            }
            finally
            {
                TopMost = true;
                Activate();
            }
        }

        void SetItemHidden(string id, bool hide)
        {
            HashSet<string> hidden = HiddenIds();
            if (hide) hidden.Add(id); else hidden.Remove(id);
            EccentricSettings.Current.HiddenButtons = string.Join(",", new List<string>(hidden).ToArray());
            EccentricSettings.Current.SaveBestEffort();
            LayoutToolbar();
            SyncGearMenu();
        }

        void SyncGearMenu()
        {
            HashSet<string> hidden = HiddenIds();
            foreach (ToolStripItem mi in gearMenu.Items)
            {
                ToolStripMenuItem m = mi as ToolStripMenuItem;
                if (m != null && m.Tag is string) m.Checked = !hidden.Contains((string)m.Tag);
            }
            miCopyOnSave.Checked = EccentricSettings.Current.CopyOnSave;
            miBackground.Text = FormatBackgroundMenuLabel();
            miBackground.Checked = EccentricBackground.IsEnabled;
            miStartup.Checked = EccentricBackground.StartWithWindows;
        }

        void PaintToolbarDecorations(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette pal = EccentricUiTheme.Current;
            using (Pen p = new Pen(pal.Slate))
            {
                g.DrawRectangle(p, 0, 0, toolbar.Width - 1, toolbar.Height - 1);
                foreach (Point dv in dividers) g.DrawLine(p, dv.X, dv.Y + S(2), dv.X, dv.Y + S(30));
            }
            if (!readout.Visible) return;
            Font font = DpiLayout.UiFont(uiScale, 12f, true);
            int rx = readout.X + S(1), ry = readout.Y, h = S(32);
            TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, frontRect.Width.ToString(), font, new Rectangle(rx, ry, S(40), h), pal.Lavender, f);
            TextRenderer.DrawText(g, "\u00D7", font, new Rectangle(rx + S(35), ry, S(12), h), pal.Muted, f);
            TextRenderer.DrawText(g, frontRect.Height.ToString(), font, new Rectangle(rx + S(52), ry, S(40), h), pal.Lavender, f);
        }

        void PlaceToolbar(Point p)
        {
            toolbarAnchor = p;
            float scale = Native.MonitorScale(new Point(p.X + desktop.X, p.Y + desktop.Y));
            if (Math.Abs(scale - uiScale) > 0.01f)
            {
                uiScale = scale;
                LayoutToolbar(false);
                LayoutSubPanel();
                Invalidate(Rectangle.Inflate(frontRect, 12, 12));
            }
            Rectangle mon = MonitorClientBounds(p);
            int left = Math.Max(Math.Max(mon.Left, 0), p.X - toolbar.Width);
            int top;
            if (mon.Bottom >= p.Y + toolbar.Height) top = p.Y;
            else
            {
                int t0 = p.Y - frontRect.Height;
                top = t0 - toolbar.Height > mon.Top ? t0 - toolbar.Height : t0 + S(8);
            }
            toolbar.Location = new Point(left, top);
            toolbar.Invalidate();
        }

        // ------------------------------------------------------------------------------------------
        // Output (Copy, CopyAsFile, CopyPngPath, QuickSave, SaveAs, Handoff)

        Bitmap FinalImage()
        {
            if (front == null) ReplaceFront();
            if (eccentricDoc != null && annotated)
            {
                using (EccentricRenderResult res = eccentricDoc.RenderFinal())
                {
                    lastRenderContainsRedactions = res.ContainsRedactions;
                    return ImageFileCodec.CloneClean32bppArgb(res.Image);
                }
            }
            return front.ToBitmap();
        }

        void RaiseCaptureCompleted(Bitmap bmp, string savedPath, bool copied, bool pinRequested)
        {
            EventHandler<CaptureCompletedEventArgs> handler = CaptureCompleted;
            if (handler == null || bmp == null) return;
            CaptureCompletedEventArgs args = new CaptureCompletedEventArgs();
            args.Image = ImageFileCodec.CloneClean32bppArgb(bmp);
            args.SavedPath = savedPath;
            args.CopiedToClipboard = copied;
            args.ContainsRedactions = lastRenderContainsRedactions;
            args.PinRequested = pinRequested;
            try
            {
                handler(this, args);
            }
            finally
            {
                if (args.Image != null) args.Image.Dispose();
            }
        }

        void PinSelection()
        {
            CommitText();
            RecordLastCaptureRegion();
            using (Bitmap bmp = FinalImage())
            {
                Hide();
                RaiseCaptureCompleted(bmp, null, false, true);
            }
            Close();
        }

        string WriteSelectionTempPng(Bitmap bmp)
        {
            string cacheRoot = EccentricCaptureHandoff.GetLazyCacheRoot(null);
            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
            LeaseEntry entry;
            string code, err;
            if (store.CreateLeasedArtifact(pngBytes, ".png", "image", "image/png", bmp.Width, bmp.Height,
                EditionProfile.Eccentric.Id, ResourceBudgets.DefaultLeaseMinutes, false, out entry, out code, out err))
            {
                return entry.Path;
            }
            return null;
        }

        void OpenSelectionInBeautify()
        {
            CommitText();
            RecordLastCaptureRegion();
            using (Bitmap bmp = FinalImage())
            {
                string tmp = WriteSelectionTempPng(bmp);
                Hide();
                if (!string.IsNullOrEmpty(tmp))
                {
                    BeautifyComposeForm bf = new BeautifyComposeForm(new List<string> { tmp });
                    bf.Show();
                }
            }
            Close();
        }

        void OpenSelectionInOcr()
        {
            CommitText();
            RecordLastCaptureRegion();
            using (Bitmap bmp = FinalImage())
            {
                string tmp = WriteSelectionTempPng(bmp);
                Hide();
                if (!string.IsNullOrEmpty(tmp))
                {
                    string packsDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs");
                    OcrReviewForm f = new OcrReviewForm(tmp, Path.Combine(packsDir, "ocr-tesseract"), Path.Combine(packsDir, "barcode-zbar"), null);
                    f.Show();
                }
            }
            Close();
        }

        void LaunchScrollFromSelection()
        {
            if (frontRect.Width < 16 || frontRect.Height < 16) return;
            Rectangle screenRect = new Rectangle(desktop.X + frontRect.X, desktop.Y + frontRect.Y, frontRect.Width, frontRect.Height);
            RecordLastCaptureRegion();
            Hide();
            Close();
            ScrollCaptureForm sf = new ScrollCaptureForm(screenRect);
            sf.Show();
        }

        void LaunchRecordFromSelection()
        {
            if (frontRect.Width < 16 || frontRect.Height < 16) return;
            Rectangle screenRect = new Rectangle(desktop.X + frontRect.X, desktop.Y + frontRect.Y, frontRect.Width, frontRect.Height);
            RecordLastCaptureRegion();
            Hide();
            Close();
            RecordForm rf = new RecordForm(screenRect);
            rf.Show();
        }

        void RecordLastCaptureRegion()
        {
            if (frontRect.Width <= 0 || frontRect.Height <= 0) return;
            IntRect physicalRect = new IntRect(desktop.X + frontRect.X, desktop.Y + frontRect.Y, frontRect.Width, frontRect.Height);
            EccentricSettings.Current.LastCaptureRect = physicalRect;
            EccentricSettings.Current.LastCaptureTopology = EccentricCaptureHandoff.GetCurrentMonitorBounds();
            EccentricSettings.Current.SaveBestEffort();
        }

        void AcceptHandoff()
        {
            CommitText();
            RecordLastCaptureRegion();
            Bitmap bmp = FinalImage();
            try
            {
                handoffAccepted = true;
                Hide();
                if (OnHandoffAccept != null)
                {
                    OnHandoffAccept(bmp);
                }
            }
            finally
            {
                bmp.Dispose();
            }
            Close();
        }

        void ShowCopiedFeedbackIfEnabled()
        {
            if (!EccentricSettings.Current.CopyMessageHidden)
            {
                using (CopiedForm msg = new CopiedForm(
                    EccentricSettings.Current.CopyMessageOnTop,
                    EditionProfile.Eccentric.DisplayName,
                    delegate
                    {
                        EccentricSettings.Current.CopyMessageHidden = true;
                        EccentricSettings.Current.SaveBestEffort();
                    }))
                {
                    msg.ShowDialog();
                }
            }
        }

        bool TryCreateLazyPngLease(Bitmap bmp, out LeaseEntry entry, out string error)
        {
            entry = null;
            string cacheRoot = EccentricCaptureHandoff.GetLazyCacheRoot(null);
            byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            int swept;
            store.SweepExpired(out swept);
            string code;
            return store.CreateLeasedArtifact(
                pngBytes,
                ".png",
                "image",
                "image/png",
                bmp.Width,
                bmp.Height,
                EditionProfile.Eccentric.Id,
                ResourceBudgets.DefaultLeaseMinutes,
                false,
                out entry,
                out code,
                out error);
        }

        void Copy()
        {
            CommitText();
            using (Bitmap bmp = FinalImage())
            {
                ClipboardWriteResult res = ClipboardService.WriteImage(bmp);
                if (!res.Ok)
                {
                    ShowWarning(string.IsNullOrEmpty(res.Message) ? "The clipboard is busy. Please try again." : res.Message);
                    return;
                }
                RecordLastCaptureRegion();
                Hide();
                RaiseCaptureCompleted(bmp, null, true, false);
            }
            if (CaptureCompleted == null)
            {
                ShowCopiedFeedbackIfEnabled();
            }
            Close();
        }

        void CopyAsFile()
        {
            CommitText();
            LeaseEntry entry;
            string err;
            using (Bitmap bmp = FinalImage())
            {
                if (!TryCreateLazyPngLease(bmp, out entry, out err))
                {
                    ShowWarning("Unable to stage temporary PNG file for clipboard:\n" + err);
                    return;
                }
                ClipboardWriteResult res = ClipboardService.WriteFileDrop(entry.Path);
                if (!res.Ok)
                {
                    ShowWarning(string.IsNullOrEmpty(res.Message) ? "The clipboard is busy. Please try again." : res.Message);
                    return;
                }
                RecordLastCaptureRegion();
                Hide();
                RaiseCaptureCompleted(bmp, entry.Path, true, false);
            }
            if (CaptureCompleted == null)
            {
                ShowCopiedFeedbackIfEnabled();
            }
            Close();
        }

        void CopyPngPath()
        {
            CommitText();
            LeaseEntry entry;
            string err;
            using (Bitmap bmp = FinalImage())
            {
                if (!TryCreateLazyPngLease(bmp, out entry, out err))
                {
                    ShowWarning("Unable to stage temporary PNG file for clipboard:\n" + err);
                    return;
                }

                PathQuoteStyle style;
                if (!ClipboardFormatting.TryGetQuoteStyleForMode(EccentricSettings.Current.PreferredClipboardMode, out style))
                {
                    style = PathQuoteStyle.None;
                }

                ClipboardWriteResult res = ClipboardService.WritePathText(entry.Path, style);
                if (!res.Ok)
                {
                    ShowWarning(string.IsNullOrEmpty(res.Message) ? "The clipboard is busy. Please try again." : res.Message);
                    return;
                }
                RecordLastCaptureRegion();
                Hide();
                RaiseCaptureCompleted(bmp, entry.Path, true, false);
            }
            if (CaptureCompleted == null)
            {
                ShowCopiedFeedbackIfEnabled();
            }
            Close();
        }

        static void CopyAfterSave(Bitmap bmp)
        {
            if (EccentricSettings.Current.CopyOnSave)
            {
                ClipboardService.WriteImage(bmp);
            }
        }

        static string QuickSaveFolder()
        {
            string folder = EccentricSettings.Current.SaveFolder;
            if (!string.IsNullOrEmpty(folder)) return folder;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        }

        static string DefaultExtensionForFormat(string fmt)
        {
            if (string.IsNullOrEmpty(fmt)) return ".png";
            string f = fmt.Trim().ToLowerInvariant().TrimStart('.');
            if (f == "jpg" || f == "jpeg") return ".jpg";
            if (f == "bmp") return ".bmp";
            if (f == "gif") return ".gif";
            if (f == "tif" || f == "tiff") return ".tif";
            return ".png";
        }

        string ExpandQuickSaveName()
        {
            return PathSafety.ExpandFilenameTemplate(
                EccentricSettings.Current.FilenameTemplate,
                DateTime.Now,
                Math.Max(1, frontRect.Width),
                Math.Max(1, frontRect.Height),
                quickSaveSequence,
                EditionProfile.Eccentric.Id);
        }

        void QuickSave()
        {
            if (OnHandoffAccept != null)
            {
                AcceptHandoff();
                return;
            }
            CommitText();
            string folder = QuickSaveFolder();
            try
            {
                Directory.CreateDirectory(folder);
                quickSaveSequence++;
                string ext = DefaultExtensionForFormat(EccentricSettings.Current.DefaultFormat);
                string baseName = ExpandQuickSaveName();
                string path = PathSafety.UniquePath(folder, baseName, ext);
                using (Bitmap bmp = FinalImage())
                {
                    SaveImage(bmp, path, EccentricSettings.Current.JpegQuality);
                    CopyAfterSave(bmp);
                    RecordLastCaptureRegion();
                    Hide();
                    RaiseCaptureCompleted(bmp, path, EccentricSettings.Current.CopyOnSave, false);
                }
                Close();
            }
            catch (Exception ex)
            {
                ShowWarning("The screenshot couldn't be saved to\n" + folder + "\n\n" + ex.Message +
                            "\n\nClick the small folder badge on the Save button to choose another folder.");
            }
        }

        void SaveAs()
        {
            CommitText();
            SetToolButtonStates(Tool.None);
            TopMost = false;
            string error = null;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg|Bitmap (*.bmp)|*.bmp|GIF image (*.gif)|*.gif|TIFF image (*.tif;*.tiff)|*.tif;*.tiff";
                dlg.FilterIndex = 1;
                dlg.DefaultExt = "png";
                dlg.AddExtension = true;
                dlg.OverwritePrompt = true;
                string folder = QuickSaveFolder();
                dlg.InitialDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                dlg.FileName = PathSafety.ExpandFilenameTemplate(
                    EccentricSettings.Current.FilenameTemplate,
                    DateTime.Now,
                    Math.Max(1, frontRect.Width),
                    Math.Max(1, frontRect.Height),
                    quickSaveSequence + 1,
                    EditionProfile.Eccentric.Id);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        using (Bitmap bmp = FinalImage())
                        {
                            SaveImage(bmp, dlg.FileName, EccentricSettings.Current.JpegQuality);
                            CopyAfterSave(bmp);
                            RecordLastCaptureRegion();
                            Hide();
                            RaiseCaptureCompleted(bmp, dlg.FileName, EccentricSettings.Current.CopyOnSave, false);
                        }
                        Close();
                        return;
                    }
                    catch (Exception ex) { error = ex.Message; }
                }
            }
            TopMost = true;
            SetToolButtonStates(tool);
            Activate();
            if (error != null) ShowWarning("The screenshot couldn't be saved:\n" + error);
        }

        void UpdateSaveHints()
        {
            btnQuickSave.MainHint = "Save to " + QuickSaveFolder() + (EccentricSettings.Current.CopyOnSave ? " and copy" : "") + " (Enter or Ctrl+S)";
            btnQuickSave.BadgeHint = "Change the folder Save uses\n(now: " + QuickSaveFolder() + ")";
        }

        void ChooseSaveFolder()
        {
            TopMost = false;
            string folder = FolderPicker.Pick(this, "Folder for Save", QuickSaveFolder());
            TopMost = true;
            Activate();
            if (folder == null) return;
            EccentricSettings.Current.SaveFolder = folder;
            EccentricSettings.Current.SaveBestEffort();
            UpdateSaveHints();
        }

        void ShowWarning(string text)
        {
            TopMost = false;
            MessageBox.Show(this, text, EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            TopMost = true;
            Activate();
        }

        static void SaveImage(Bitmap src, string path, int jpegQuality)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".bmp") { src.Save(path, ImageFormat.Bmp); return; }

            ImageFormat fmt = ext == ".jpg" || ext == ".jpeg" ? ImageFormat.Jpeg
                            : ext == ".gif" ? ImageFormat.Gif
                            : ext == ".tif" || ext == ".tiff" ? ImageFormat.Tiff
                            : ImageFormat.Png;

            using (Bitmap argb = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(argb))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
                }
                if (fmt == ImageFormat.Jpeg)
                {
                    ImageCodecInfo jpegCodec = FindEncoder(ImageFormat.Jpeg);
                    if (jpegCodec != null)
                    {
                        using (EncoderParameters ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Max(1, Math.Min(100, jpegQuality)));
                            argb.Save(path, jpegCodec, ep);
                            return;
                        }
                    }
                }
                argb.Save(path, fmt);
            }
        }

        static ImageCodecInfo FindEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == format.Guid) return codecs[i];
            }
            return null;
        }

    }
}
