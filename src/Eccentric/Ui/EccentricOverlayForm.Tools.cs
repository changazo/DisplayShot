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
        // Annotation tools, sub-panel, and undo/redo

        void InitToolControls()
        {
            subPanel = new BufferedPanel();
            subPanel.BackColor = EccentricUiTheme.Current.Background;
            subPanel.Paint += delegate(object o, PaintEventArgs e)
            {
                EccentricPalette pal = EccentricUiTheme.Current;
                using (Pen p = new Pen(pal.Slate)) e.Graphics.DrawRectangle(p, 0, 0, subPanel.Width - 1, subPanel.Height - 1);
            };
            subPanel.Visible = false;

            penButtons = new ImageButton[3];
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                ImageButton b = new ImageButton();
                b.Click += delegate
                {
                    if (tool == Tool.Pixelate)
                    {
                        pixelLevel = idx;
                        EccentricSettings.Current.SetWidthForTool("pixelate", PixelBlocks[idx]);
                        EccentricSettings.Current.SaveBestEffort();
                    }
                    else
                    {
                        penWidth = PenWidths[idx];
                        if (widthSlider != null) widthSlider.Value = penWidth;
                        EccentricSettings.Current.SetWidthForTool(ToolSettingsKey(tool), penWidth);
                        EccentricSettings.Current.LastPenWidth = penWidth;
                        EccentricSettings.Current.SaveBestEffort();
                    }
                    SyncPenButtons();
                };
                subPanel.Controls.Add(b);
                penButtons[i] = b;
            }

            colorPreview = new Panel();
            colorPreview.BackColor = shapeColor;
            colorPreview.Paint += delegate(object o, PaintEventArgs e)
            {
                using (Pen p = new Pen(EccentricUiTheme.Current.Slate)) e.Graphics.DrawRectangle(p, 0, 0, colorPreview.Width - 1, colorPreview.Height - 1);
            };
            subPanel.Controls.Add(colorPreview);

            for (int i = 0; i < 16; i++)
            {
                Color c = Color.FromArgb((SwatchRgb[i] >> 16) & 0xFF, (SwatchRgb[i] >> 8) & 0xFF, SwatchRgb[i] & 0xFF);
                SwatchButton sw = new SwatchButton(c);
                sw.Click += delegate { PickColor(c); };
                subPanel.Controls.Add(sw);
                swatches.Add(sw);
            }

            fontCombo = new SizePicker(FontSizes);
            fontCombo.ValueChanged += delegate { ApplyFontSize(); };
            fontCombo.Visible = false;
            subPanel.Controls.Add(fontCombo);

            // ANN-12 continuous numeric width & opacity sliders
            widthSlider = new ThemedSlider(1, 24, penWidth);
            widthSlider.ValueChanged += delegate
            {
                if (tool == Tool.Pixelate) return;
                penWidth = widthSlider.Value;
                if (lblWidthVal != null) lblWidthVal.Text = penWidth + "px";
                EccentricSettings.Current.SetWidthForTool(ToolSettingsKey(tool), penWidth);
                EccentricSettings.Current.LastPenWidth = penWidth;
                SyncPenButtons();
            };
            lblWidthVal = new Label();
            lblWidthVal.Tag = "muted";
            lblWidthVal.TextAlign = ContentAlignment.MiddleLeft;
            lblWidthVal.Text = penWidth + "px";

            opacitySlider = new ThemedSlider(15, 100, toolOpacityPct);
            opacitySlider.ValueChanged += delegate
            {
                toolOpacityPct = opacitySlider.Value;
                if (lblOpacityVal != null) lblOpacityVal.Text = toolOpacityPct + "%";
            };
            lblOpacityVal = new Label();
            lblOpacityVal.Tag = "muted";
            lblOpacityVal.TextAlign = ContentAlignment.MiddleLeft;
            lblOpacityVal.Text = toolOpacityPct + "%";

            subPanel.Controls.Add(widthSlider);
            subPanel.Controls.Add(lblWidthVal);
            subPanel.Controls.Add(opacitySlider);
            subPanel.Controls.Add(lblOpacityVal);

            Controls.Add(subPanel);
            subPanel.BringToFront();
            LayoutSubPanel();
            SyncPenButtons();
        }

        void LayoutSubPanel()
        {
            if (subPanel == null) return;
            EccentricPalette pal = EccentricUiTheme.Current;
            bool pixel = tool == Tool.Pixelate;
            bool isText = tool == Tool.Text || tool == Tool.TextCapsule;
            bool hideColors = pixel || tool == Tool.Blur || tool == Tool.Spotlight || tool == Tool.Select || tool == Tool.Eraser || tool == Tool.Eyedropper;
            bool showWidthSlider = !pixel && !isText && tool != Tool.Redact && tool != Tool.Blur && tool != Tool.Spotlight && tool != Tool.Select && tool != Tool.Eraser && tool != Tool.Eyedropper;
            bool showOpacitySlider = !pixel && !isText && tool != Tool.Redact && tool != Tool.Blur && tool != Tool.Select && tool != Tool.Eraser && tool != Tool.Eyedropper;

            int[] penX = { 3, 29, 55 };
            string[] penGlyph = { "pen-1", "pen-2", "pen-3" };
            for (int i = 0; i < 3; i++)
            {
                penButtons[i].Bounds = new Rectangle(S(penX[i]), S(6), S(26), S(26));
                Color gTint = penButtons[i].Selected ? pal.AccentText : pal.Lavender;
                penButtons[i].Glyph = EccentricAssets.Glyph(penGlyph[i], S(28), gTint);
            }
            colorPreview.Bounds = new Rectangle(S(87), S(7), S(24), S(24));
            for (int i = 0; i < swatches.Count; i++)
                swatches[i].Bounds = new Rectangle(S(119 + 16 * (i % 8)), S(i < 8 ? 6 : 22), S(12), S(12));
            fontCombo.Bounds = new Rectangle(S(6), S(8), S(74), S(23));
            fontCombo.Font = Theme.UiAt(uiScale);

            colorPreview.Visible = !hideColors;
            foreach (SwatchButton sw in swatches) sw.Visible = !hideColors;
            fontCombo.Visible = isText;

            int baseW = hideColors ? 86 : 250;
            bool anySlider = showWidthSlider || showOpacitySlider;
            if (widthSlider != null)
            {
                widthSlider.Visible = showWidthSlider;
                lblWidthVal.Visible = showWidthSlider;
                opacitySlider.Visible = showOpacitySlider;
                lblOpacityVal.Visible = showOpacitySlider;
                if (anySlider)
                {
                    int sy = S(42);
                    int sw = Math.Max(S(70), S(baseW) / 2 - S(42));
                    Font sf = DpiLayout.UiFont(uiScale, 11f, false);
                    lblWidthVal.Font = sf;
                    lblOpacityVal.Font = sf;
                    if (showWidthSlider)
                    {
                        widthSlider.Bounds = new Rectangle(S(8), sy, sw, S(20));
                        lblWidthVal.Bounds = new Rectangle(S(10) + sw, sy, S(34), S(20));
                        widthSlider.Value = Math.Max(widthSlider.Minimum, Math.Min(widthSlider.Maximum, penWidth));
                        lblWidthVal.Text = penWidth + "px";
                    }
                    if (showOpacitySlider)
                    {
                        int ox = showWidthSlider ? (S(48) + sw) : S(8);
                        int ow = showWidthSlider ? sw : Math.Max(S(70), S(baseW) - S(52));
                        opacitySlider.Bounds = new Rectangle(ox, sy, ow, S(20));
                        lblOpacityVal.Bounds = new Rectangle(ox + ow + S(2), sy, S(36), S(20));
                        opacitySlider.Value = Math.Max(opacitySlider.Minimum, Math.Min(opacitySlider.Maximum, toolOpacityPct));
                        lblOpacityVal.Text = toolOpacityPct + "%";
                    }
                    widthSlider.ApplyPalette(pal);
                    opacitySlider.ApplyPalette(pal);
                }
            }
            subPanel.BackColor = pal.Background;
            EccentricUiTheme.ApplyTree(subPanel, pal);
            subPanel.Size = new Size(S(anySlider ? Math.Max(baseW, 250) : baseW), S(anySlider ? 68 : 39));
        }

        void SyncPenButtons()
        {
            EccentricPalette pal = EccentricUiTheme.Current;
            bool pixel = tool == Tool.Pixelate;
            string[] pixelHints = { "Small blocks", "Medium blocks", "Large blocks" };
            string[] penGlyph = { "pen-1", "pen-2", "pen-3" };
            for (int i = 0; i < 3; i++)
            {
                penButtons[i].Selected = pixel ? pixelLevel == i : penWidth == PenWidths[i];
                penButtons[i].Hint = pixel ? pixelHints[i] : PenWidths[i] + " px";
                Color gTint = penButtons[i].Selected ? pal.AccentText : pal.Lavender;
                penButtons[i].Glyph = EccentricAssets.Glyph(penGlyph[i], S(28), gTint);
            }
            if (lblWidthVal != null) lblWidthVal.Text = penWidth + "px";
        }

        void PlaceSubPanel()
        {
            Rectangle mon = MonitorClientBounds(new Point(frontRect.Right - 1, frontRect.Bottom - 1));
            if (mon.Bottom < frontRect.Bottom + S(85))
            {
                if (frontRect.Top - S(90) < mon.Top)
                {
                    toolbar.Top = frontRect.Top + S(5);
                    subPanel.Top = frontRect.Top + S(50);
                }
                else
                {
                    toolbar.Top = frontRect.Top - S(90);
                    subPanel.Top = frontRect.Top - S(45);
                }
            }
            else subPanel.Top = toolbar.Top + S(45);
            subPanel.Left = toolbar.Left;
        }

        static bool ToolUsesSubPanel(Tool t)
        {
            return t != Tool.None
                && t != Tool.Select
                && t != Tool.Eraser
                && t != Tool.Eyedropper
                && t != Tool.Spotlight
                && t != Tool.Blur;
        }

        void SelectTool(Tool t)
        {
            if (t == Tool.Text || t == Tool.TextCapsule) { SelectTextTool(t); return; }
            textToolSelected = false;
            drawMode = t != Tool.None;
            tool = t;
            if (t != Tool.Select) selectedObjectId = null;
            LoadPreferencesForTool(t);
            if (t == Tool.Redact && shapeColor == DefaultColor)
            {
                shapeColor = Color.Black;
            }
            SetToolButtonStates(t);
            fontCombo.Visible = false;
            LayoutSubPanel();
            SyncPenButtons();
            SetPreview(shapeColor);
            if (textEditing) CommitText();
            PlaceSubPanel();
            bool hasPens = t != Tool.Redact && ToolUsesSubPanel(t);
            ShowPens(hasPens);
            if (ToolUsesSubPanel(t))
            {
                ToggleSubPanel(t);
            }
            else
            {
                for (int k = 0; k < panelToggle.Length; k++) panelToggle[k] = false;
                subPanel.Visible = false;
            }
            textToolArmed = false;
            if (t == Tool.Blur)
            {
                ShowEyedropperNotice("Cosmetic blur only (use Redact for sensitive data)");
            }
            Invalidate(frontRect);
        }

        void SelectTextTool(Tool textToolKind)
        {
            textToolSelected = true;
            if (textToolArmed && tool == textToolKind)
            {
                subPanel.Visible = !subPanel.Visible;
                if (textEditing) CommitText();
                return;
            }
            textToolArmed = true;
            tool = textToolKind;
            drawMode = true;
            selectedObjectId = null;
            LoadPreferencesForTool(textToolKind);
            SetToolButtonStates(textToolKind);
            LayoutSubPanel();
            fontCombo.Visible = true;
            SetPreview(textColor);
            PlaceSubPanel();
            ShowPens(false);
            ToggleSubPanel(textToolKind);
        }

        void ToggleSubPanel(Tool t)
        {
            int i = (int)t;
            subPanel.Visible = !panelToggle[i];
            bool now = !panelToggle[i];
            for (int k = 0; k < panelToggle.Length; k++) panelToggle[k] = false;
            panelToggle[i] = now;
            if (subPanel.Visible) subPanel.BringToFront();
        }

        void ShowPens(bool show)
        {
            foreach (ImageButton b in penButtons) b.Visible = show;
        }

        void SetToolButtonStates(Tool t)
        {
            if (t == Tool.Highlight && toolOpacityPct == 100) toolOpacityPct = 35;
            else if (t == Tool.Spotlight && toolOpacityPct == 100) toolOpacityPct = 55;
            else if (t != Tool.Highlight && t != Tool.Spotlight && toolOpacityPct < 100 && (tool == Tool.Highlight || tool == Tool.Spotlight)) toolOpacityPct = 100;

            btnRect.Selected = t == Tool.Rectangle;
            btnOval.Selected = t == Tool.Oval;
            btnLine.Selected = t == Tool.Line;
            btnArrow.Selected = t == Tool.Arrow;
            btnBrush.Selected = t == Tool.Brush;
            if (btnHighlight != null) btnHighlight.Selected = t == Tool.Highlight;
            if (btnStep != null) btnStep.Selected = t == Tool.Step;
            btnText.Selected = t == Tool.Text;
            btnPixelate.Selected = t == Tool.Pixelate;
            if (btnRedact != null) btnRedact.Selected = t == Tool.Redact;
            if (btnMore != null)
            {
                btnMore.Selected = t == Tool.Spotlight
                    || t == Tool.Blur
                    || t == Tool.Eraser
                    || t == Tool.Select
                    || t == Tool.TextCapsule
                    || t == Tool.Eyedropper;
            }
            if (toolbar != null) LayoutToolbar(false);
        }

        void SetPreview(Color c) { colorPreview.BackColor = c; }

        void PickColor(Color c)
        {
            if (tool == Tool.Text || tool == Tool.TextCapsule)
            {
                textColor = c;
            }
            else
            {
                shapeColor = c;
            }
            int rgb = ((c.R << 16) | (c.G << 8) | c.B) & 0xFFFFFF;
            EccentricSettings.Current.SetColorForTool(ToolSettingsKey(tool), rgb);
            EccentricSettings.Current.LastColorRgb = rgb;
            EccentricSettings.Current.SaveBestEffort();
            if (currentText != null)
            {
                currentText.SelectAll();
                currentText.SelectionColor = c;
                currentText.SelectionFont = new Font(currentText.Font.FontFamily, CurrentComboSize());
                currentText.Select(currentText.TextLength, 0);
                currentText.SelectionColor = c;
                currentText.SelectionFont = new Font(currentText.Font.FontFamily, CurrentComboSize());
                fontSize = CurrentComboSize();
                if (currentText.Visible) currentText.Focus();
            }
            SetPreview(c);
        }

        int CurrentComboSize() { return fontCombo.Value; }

        void ApplyFontSize()
        {
            fontSize = CurrentComboSize();
            if (currentText == null) return;
            currentText.SelectionFont = new Font(currentText.Font.FontFamily, fontSize);
            currentText.SelectionColor = textColor;
            if (currentText.Visible) currentText.Focus();
        }

        Point FrontLocal(Point p) { return new Point(p.X - frontRect.X, p.Y - frontRect.Y); }

        void EnsureAnnotationInitialized()
        {
            if (annotated) return;
            annotated = true;
            if (pristineFront != null) pristineFront.Dispose();
            if (committedFront != null) committedFront.Dispose();
            pristineFront = GdiSurface.Crop(front, new Rectangle(0, 0, front.Width, front.Height));
            committedFront = GdiSurface.Crop(front, new Rectangle(0, 0, front.Width, front.Height));
            if (eccentricDoc == null)
            {
                using (Bitmap bmp = pristineFront.ToBitmap())
                {
                    eccentricDoc = new EccentricDocument(bmp);
                }
            }
        }

        bool ToolsMouseDown(MouseEventArgs e)
        {
            if (mode != Mode.Selected) return false;
            if (tool == Tool.None) return false;
            if (!drawMode) return false;

            EnsureAnnotationInitialized();
            Point local = FrontLocal(e.Location);

            if (tool == Tool.Text || tool == Tool.TextCapsule)
            {
                if (!textEditing) OpenTextBox(local);
                else CommitText();
                return true;
            }

            if (tool == Tool.Eyedropper)
            {
                SampleAndCopyPixel(local);
                return true;
            }

            if (tool == Tool.Eraser)
            {
                if (eccentricDoc != null)
                {
                    string hitId = eccentricDoc.HitTest(local.X, local.Y);
                    if (!string.IsNullOrEmpty(hitId))
                    {
                        DeleteObjectById(hitId);
                    }
                }
                return true;
            }

            if (tool == Tool.Select)
            {
                if (!string.IsNullOrEmpty(selectedObjectId))
                {
                    Rectangle selBounds;
                    if (TryGetObjectDisplayBounds(selectedObjectId, out selBounds))
                    {
                        Rectangle resizeCorner = new Rectangle(selBounds.Right - 8, selBounds.Bottom - 8, 12, 12);
                        if (resizeCorner.Contains(local))
                        {
                            resizingSelectedObj = true;
                            objDragStart = local;
                            objOrigRect = selBounds;
                            return true;
                        }
                    }
                }

                string hitId = eccentricDoc != null ? eccentricDoc.HitTest(local.X, local.Y) : null;
                selectedObjectId = hitId;
                if (!string.IsNullOrEmpty(hitId))
                {
                    movingSelectedObj = true;
                    objDragStart = local;
                    objDragLast = local;
                }
                Invalidate(frontRect);
                return true;
            }

            drawStart = ClampLocalPoint(local);
            mouseDrawing = true;
            activeStrokePoints.Clear();
            if (tool == Tool.Brush || tool == Tool.Highlight)
            {
                activeStrokePoints.Add(drawStart);
            }
            return true;
        }

        bool ToolsMouseMove(MouseEventArgs e)
        {
            if (mode != Mode.Selected || !drawMode) return false;
            if (!mouseDrawing && !movingSelectedObj && !resizingSelectedObj && handlesEnabled)
            {
                int h = HandleAt(e.Location);
                if (h != 0)
                {
                    if (Cursor != HandleCursor(h)) Cursor = HandleCursor(h);
                    return true;
                }
            }

            Point local = ClampLocalPoint(FrontLocal(e.Location));

            if (tool == Tool.Select)
            {
                if (movingSelectedObj && !string.IsNullOrEmpty(selectedObjectId))
                {
                    int dx = local.X - objDragLast.X;
                    int dy = local.Y - objDragLast.Y;
                    if (dx != 0 || dy != 0)
                    {
                        ApplyMoveDelta(selectedObjectId, dx, dy);
                        objDragLast = local;
                    }
                    return true;
                }
                if (resizingSelectedObj && !string.IsNullOrEmpty(selectedObjectId))
                {
                    int newW = Math.Max(4, objOrigRect.Width + (local.X - objDragStart.X));
                    int newH = Math.Max(4, objOrigRect.Height + (local.Y - objDragStart.Y));
                    ApplyResizeBox(selectedObjectId, objOrigRect.X, objOrigRect.Y, newW, newH);
                    return true;
                }
                Cursor c = Cursors.Default;
                if (!string.IsNullOrEmpty(selectedObjectId))
                {
                    Rectangle sb;
                    if (TryGetObjectDisplayBounds(selectedObjectId, out sb) && new Rectangle(sb.Right - 8, sb.Bottom - 8, 12, 12).Contains(local))
                    {
                        c = Cursors.SizeNWSE;
                    }
                }
                if (Cursor != c) Cursor = c;
                return true;
            }

            if (Cursor != (tool == Tool.Eyedropper ? Cursors.Cross : Cursors.Default))
            {
                Cursor = tool == Tool.Eyedropper ? Cursors.Cross : Cursors.Default;
            }

            if (mouseDrawing) DrawShape(drawStart, local, true);
            else TextHoverReEdit(e.Location);
            return true;
        }

        bool ToolsMouseUp(MouseEventArgs e)
        {
            if (mode != Mode.Selected) return false;

            if (tool == Tool.Select)
            {
                movingSelectedObj = false;
                resizingSelectedObj = false;
                return true;
            }

            bool wasDrawing = mouseDrawing;
            mouseDrawing = false;
            if (drawMode && wasDrawing)
            {
                Point local = ClampLocalPoint(FrontLocal(e.Location));
                Point end = DrawShape(drawStart, local, false);
                CommitCompletedShapeToDocument(drawStart, end);
            }
            return tool == Tool.Text || tool == Tool.TextCapsule || drawMode;
        }

        static bool IsRubberBandTool(Tool t)
        {
            return t == Tool.Rectangle
                || t == Tool.Oval
                || t == Tool.Line
                || t == Tool.Arrow
                || t == Tool.Pixelate
                || t == Tool.Spotlight
                || t == Tool.Redact
                || t == Tool.Blur
                || t == Tool.Step;
        }

        Point DrawShape(Point a, Point b, bool live)
        {
            if (front == null) return b;
            IntPtr hdc = front.Hdc;
            if (IsRubberBandTool(tool))
            {
                if ((tool == Tool.Line || tool == Tool.Arrow) && (ModifierKeys & Keys.Shift) != 0)
                    b = GeometryMath.SnapTo45(a, b);
                b = ClampEndPoint(b);
                if (live && (DateTime.Now - lastRubberBand).TotalMilliseconds <= 10) return b;
                if (live) lastRubberBand = DateTime.Now;
                committedFront.CopyTo(hdc, 0, 0, front.Width, front.Height, 0, 0);
                if (tool == Tool.Pixelate || tool == Tool.Blur)
                {
                    Rectangle r = GeometryMath.NormalizedRect(a, b);
                    Pixelate(front, r, tool == Tool.Blur ? 8 : PixelBlocks[pixelLevel]);
                }
                else if (tool == Tool.Redact)
                {
                    Rectangle r = GeometryMath.NormalizedRect(a, b);
                    Gdi.FillRect(hdc, r, Color.FromArgb(255, shapeColor.R, shapeColor.G, shapeColor.B));
                }
                else if (tool == Tool.Spotlight)
                {
                    Rectangle r = GeometryMath.NormalizedRect(a, b);
                    Gdi.WithPen(hdc, 2, Theme.Blush, delegate { Gdi.Rectangle(hdc, r.Left, r.Top, r.Right, r.Bottom); });
                }
                else if (tool == Tool.Step)
                {
                    if (Math.Abs(b.X - a.X) > 8 || Math.Abs(b.Y - a.Y) > 8)
                    {
                        DrawArrow(hdc, a, b, 3, shapeColor);
                    }
                    Gdi.WithPen(hdc, 2, shapeColor, delegate { Gdi.Ellipse(hdc, a.X - 12, a.Y - 12, a.X + 12, a.Y + 12); });
                }
                else if (tool == Tool.Arrow) DrawArrow(hdc, a, b, penWidth, shapeColor);
                else Gdi.WithPen(hdc, penWidth, shapeColor, delegate
                {
                    if (tool == Tool.Rectangle) Gdi.Rectangle(hdc, a.X, a.Y, b.X, b.Y);
                    else if (tool == Tool.Oval) Gdi.Ellipse(hdc, a.X, a.Y, b.X, b.Y);
                    else Gdi.Line(hdc, a.X, a.Y, b.X, b.Y);
                });
            }
            else if (tool == Tool.Brush || tool == Tool.Highlight)
            {
                int w = tool == Tool.Highlight ? Math.Max(12, penWidth * 3) : penWidth;
                Gdi.WithPen(hdc, w, shapeColor, delegate { Gdi.Line(hdc, a.X, a.Y, b.X, b.Y); });
                drawStart = b;
                activeStrokePoints.Add(b);
            }
            else return b;
            Invalidate(frontRect);
            return b;
        }

        void CommitCompletedShapeToDocument(Point start, Point end)
        {
            if (eccentricDoc == null) return;

            JsonValue objJson = BuildAnnotationObjectJson(tool, start, end);
            if (objJson == null) return;

            JsonValue op = JsonValue.Object();
            op.Set("op", JsonValue.FromString("add"));
            op.Set("object", objJson);

            JsonValue ops = JsonValue.Array();
            ops.Add(op);

            List<string> affected;
            string code, err;
            if (eccentricDoc.ApplyUserBatch(ops, out affected, out code, out err))
            {
                if (affected.Count > 0)
                {
                    selectedObjectId = affected[affected.Count - 1];
                }
                RenderDocToFront();
            }
            else
            {
                RenderDocToFront();
            }
            activeStrokePoints.Clear();
        }

        JsonValue BuildAnnotationObjectJson(Tool t, Point start, Point end)
        {
            JsonValue obj = JsonValue.Object();
            JsonValue geom = JsonValue.Object();
            JsonValue style = JsonValue.Object();
            string hex = FormatRgbHex(shapeColor);

            switch (t)
            {
                case Tool.Rectangle:
                case Tool.Oval:
                case Tool.Pixelate:
                case Tool.Spotlight:
                case Tool.Redact:
                case Tool.Blur:
                {
                    Rectangle r = GeometryMath.NormalizedRect(start, end);
                    r.Intersect(new Rectangle(0, 0, eccentricDoc.WidthPx, eccentricDoc.HeightPx));
                    if (r.Width < 1 || r.Height < 1) return null;

                    geom.Set("x", JsonValue.FromInt(r.X));
                    geom.Set("y", JsonValue.FromInt(r.Y));
                    geom.Set("width", JsonValue.FromInt(r.Width));
                    geom.Set("height", JsonValue.FromInt(r.Height));

                    if (t == Tool.Rectangle) obj.Set("kind", JsonValue.FromString("rectangle"));
                    else if (t == Tool.Oval) obj.Set("kind", JsonValue.FromString("oval"));
                    else if (t == Tool.Pixelate) obj.Set("kind", JsonValue.FromString("pixelate"));
                    else if (t == Tool.Spotlight) obj.Set("kind", JsonValue.FromString("spotlight"));
                    else if (t == Tool.Redact) obj.Set("kind", JsonValue.FromString("redact"));
                    else obj.Set("kind", JsonValue.FromString("blur"));

                    if (t == Tool.Pixelate)
                    {
                        style.Set("blockSize", JsonValue.FromInt(PixelBlocks[pixelLevel]));
                    }
                    else if (t == Tool.Spotlight)
                    {
                        style.Set("color", JsonValue.FromString("#000000"));
                        style.Set("opacity", JsonValue.FromDouble(Math.Max(0.15, Math.Min(0.95, toolOpacityPct / 100.0))));
                    }
                    else if (t == Tool.Redact)
                    {
                        // R-31: Solid Redact is ALWAYS strictly opaque (never translucent)
                        style.Set("color", JsonValue.FromString(hex));
                    }
                    else if (t == Tool.Blur)
                    {
                        style.Set("blurRadius", JsonValue.FromInt(10));
                    }
                    else
                    {
                        style.Set("color", JsonValue.FromString(hex));
                        style.Set("widthPx", JsonValue.FromInt(penWidth));
                        if (toolOpacityPct < 100) style.Set("opacity", JsonValue.FromDouble(toolOpacityPct / 100.0));
                    }
                    break;
                }

                case Tool.Line:
                case Tool.Arrow:
                {
                    obj.Set("kind", JsonValue.FromString(t == Tool.Line ? "line" : "arrow"));
                    JsonValue fromArr = JsonValue.Array();
                    fromArr.Add(JsonValue.FromInt(start.X));
                    fromArr.Add(JsonValue.FromInt(start.Y));
                    JsonValue toArr = JsonValue.Array();
                    toArr.Add(JsonValue.FromInt(end.X));
                    toArr.Add(JsonValue.FromInt(end.Y));
                    geom.Set("from", fromArr);
                    geom.Set("to", toArr);
                    style.Set("color", JsonValue.FromString(hex));
                    style.Set("widthPx", JsonValue.FromInt(penWidth));
                    if (toolOpacityPct < 100) style.Set("opacity", JsonValue.FromDouble(toolOpacityPct / 100.0));
                    break;
                }

                case Tool.Brush:
                case Tool.Highlight:
                {
                    obj.Set("kind", JsonValue.FromString(t == Tool.Highlight ? "highlight" : "brush"));
                    JsonValue ptsArr = JsonValue.Array();
                    for (int i = 0; i < activeStrokePoints.Count; i++)
                    {
                        JsonValue p = JsonValue.Array();
                        p.Add(JsonValue.FromInt(activeStrokePoints[i].X));
                        p.Add(JsonValue.FromInt(activeStrokePoints[i].Y));
                        ptsArr.Add(p);
                    }
                    if (ptsArr.ArrayValue.Count == 0)
                    {
                        JsonValue p = JsonValue.Array();
                        p.Add(JsonValue.FromInt(start.X));
                        p.Add(JsonValue.FromInt(start.Y));
                        ptsArr.Add(p);
                    }
                    if (ptsArr.ArrayValue.Count == 1)
                    {
                        ptsArr.Add(ptsArr.ArrayValue[0]);
                    }
                    geom.Set("points", ptsArr);
                    style.Set("color", JsonValue.FromString(hex));
                    style.Set("widthPx", JsonValue.FromInt(t == Tool.Highlight ? Math.Max(12, penWidth * 3) : penWidth));
                    if (t == Tool.Highlight)
                    {
                        style.Set("opacity", JsonValue.FromDouble(Math.Max(0.15, Math.Min(0.85, toolOpacityPct / 100.0))));
                    }
                    else if (toolOpacityPct < 100)
                    {
                        style.Set("opacity", JsonValue.FromDouble(toolOpacityPct / 100.0));
                    }
                    break;
                }

                case Tool.Step:
                {
                    obj.Set("kind", JsonValue.FromString("step"));
                    obj.Set("stepNumber", JsonValue.FromInt(1));
                    geom.Set("x", JsonValue.FromInt(start.X));
                    geom.Set("y", JsonValue.FromInt(start.Y));
                    int distSq = (end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y);
                    if (distSq >= 64)
                    {
                        JsonValue ptrArr = JsonValue.Array();
                        ptrArr.Add(JsonValue.FromInt(end.X));
                        ptrArr.Add(JsonValue.FromInt(end.Y));
                        geom.Set("pointer", ptrArr);
                    }
                    style.Set("color", JsonValue.FromString(hex));
                    style.Set("widthPx", JsonValue.FromInt(Math.Max(24, penWidth * 3 + 20)));
                    break;
                }

                default:
                    return null;
            }

            obj.Set("geometry", geom);
            obj.Set("style", style);
            return obj;
        }

        void RenderDocToFront()
        {
            if (eccentricDoc == null || front == null) return;
            using (EccentricRenderResult res = eccentricDoc.RenderFinal())
            {
                lastRenderContainsRedactions = res.ContainsRedactions;
                using (Graphics g = Graphics.FromHdc(front.Hdc))
                {
                    g.DrawImageUnscaled(res.Image, 0, 0);
                }
            }
            SnapshotCommitted();
            Invalidate(frontRect);
        }

        void ShiftDocumentObjects(int dx, int dy)
        {
            if (eccentricDoc == null || (dx == 0 && dy == 0)) return;
            List<AnnotationObject> objs = eccentricDoc.Objects;
            if (objs.Count == 0) return;
            JsonValue ops = JsonValue.Array();
            for (int i = 0; i < objs.Count; i++)
            {
                JsonValue op = JsonValue.Object();
                op.Set("op", JsonValue.FromString("move"));
                op.Set("id", JsonValue.FromString(objs[i].Id));
                op.Set("dx", JsonValue.FromInt(dx));
                op.Set("dy", JsonValue.FromInt(dy));
                ops.Add(op);
            }
            List<string> ignored;
            string code, err;
            eccentricDoc.ApplyUserBatch(ops, out ignored, out code, out err);
        }

        void RebuildDocumentWithCurrentSource()
        {
            if (front == null) return;
            List<AnnotationObject> existingObjs = eccentricDoc != null ? eccentricDoc.Objects : new List<AnnotationObject>();
            if (eccentricDoc != null) eccentricDoc.Dispose();
            using (Bitmap src = front.ToBitmap())
            {
                eccentricDoc = new EccentricDocument(src);
            }
            if (existingObjs.Count > 0)
            {
                JsonValue ops = JsonValue.Array();
                for (int i = 0; i < existingObjs.Count; i++)
                {
                    JsonValue op = JsonValue.Object();
                    op.Set("op", JsonValue.FromString("add"));
                    op.Set("object", existingObjs[i].ToJson());
                    ops.Add(op);
                }
                List<string> ignored;
                string code, err;
                eccentricDoc.ApplyUserBatch(ops, out ignored, out code, out err);
            }
        }

        void ApplyMoveDelta(string objId, int dx, int dy)
        {
            if (eccentricDoc == null || string.IsNullOrEmpty(objId)) return;
            JsonValue op = JsonValue.Object();
            op.Set("op", JsonValue.FromString("move"));
            op.Set("id", JsonValue.FromString(objId));
            op.Set("dx", JsonValue.FromInt(dx));
            op.Set("dy", JsonValue.FromInt(dy));
            JsonValue ops = JsonValue.Array();
            ops.Add(op);
            List<string> ignored;
            string code, err;
            if (eccentricDoc.ApplyUserBatch(ops, out ignored, out code, out err))
            {
                RenderDocToFront();
            }
        }

        void ApplyResizeBox(string objId, int x, int y, int width, int height)
        {
            if (eccentricDoc == null || string.IsNullOrEmpty(objId)) return;
            JsonValue geom = JsonValue.Object();
            geom.Set("x", JsonValue.FromInt(x));
            geom.Set("y", JsonValue.FromInt(y));
            geom.Set("width", JsonValue.FromInt(width));
            geom.Set("height", JsonValue.FromInt(height));

            JsonValue op = JsonValue.Object();
            op.Set("op", JsonValue.FromString("resize"));
            op.Set("id", JsonValue.FromString(objId));
            op.Set("geometry", geom);
            JsonValue ops = JsonValue.Array();
            ops.Add(op);
            List<string> ignored;
            string code, err;
            if (eccentricDoc.ApplyUserBatch(ops, out ignored, out code, out err))
            {
                RenderDocToFront();
            }
        }

        void DeleteObjectById(string objId)
        {
            if (eccentricDoc == null || string.IsNullOrEmpty(objId)) return;
            JsonValue op = JsonValue.Object();
            op.Set("op", JsonValue.FromString("delete"));
            op.Set("id", JsonValue.FromString(objId));
            JsonValue ops = JsonValue.Array();
            ops.Add(op);
            List<string> ignored;
            string code, err;
            if (eccentricDoc.ApplyUserBatch(ops, out ignored, out code, out err))
            {
                if (string.Equals(selectedObjectId, objId, StringComparison.Ordinal))
                {
                    selectedObjectId = null;
                }
                RenderDocToFront();
            }
        }

        void DeleteSelectedObject()
        {
            if (!string.IsNullOrEmpty(selectedObjectId))
            {
                DeleteObjectById(selectedObjectId);
            }
        }

        void DuplicateSelectedObject()
        {
            if (eccentricDoc == null || string.IsNullOrEmpty(selectedObjectId)) return;
            JsonValue op = JsonValue.Object();
            op.Set("op", JsonValue.FromString("duplicate"));
            op.Set("id", JsonValue.FromString(selectedObjectId));
            op.Set("offsetX", JsonValue.FromInt(16));
            op.Set("offsetY", JsonValue.FromInt(16));
            JsonValue ops = JsonValue.Array();
            ops.Add(op);
            List<string> affected;
            string code, err;
            if (eccentricDoc.ApplyUserBatch(ops, out affected, out code, out err))
            {
                if (affected.Count > 0)
                {
                    selectedObjectId = affected[affected.Count - 1];
                }
                RenderDocToFront();
            }
        }

        void SampleAndCopyPixel(Point local)
        {
            if (eccentricDoc == null) return;
            string hex, rgb, err;
            Color sampled;
            if (eccentricDoc.SamplePixel(local.X, local.Y, true, out sampled, out hex, out rgb, out err))
            {
                bool copyRgb = (ModifierKeys & Keys.Shift) != 0;
                string toCopy = copyRgb ? rgb : hex;
                try
                {
                    Clipboard.SetText(toCopy, TextDataFormat.UnicodeText);
                }
                catch (Exception)
                {
                }
                ShowEyedropperNotice("Copied " + toCopy);
            }
        }

        void ShowEyedropperNotice(string message)
        {
            eyedropperToastText = message;
            eyedropperToastUntil = DateTime.UtcNow.AddSeconds(2.5);
            Invalidate(frontRect);
        }

        bool TryGetObjectDisplayBounds(string objId, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            if (eccentricDoc == null || string.IsNullOrEmpty(objId)) return false;
            List<AnnotationObject> objs = eccentricDoc.Objects;
            for (int i = 0; i < objs.Count; i++)
            {
                AnnotationObject o = objs[i];
                if (!string.Equals(o.Id, objId, StringComparison.Ordinal)) continue;
                switch (o.Kind)
                {
                    case AnnotationKind.Rectangle:
                    case AnnotationKind.Oval:
                    case AnnotationKind.Pixelate:
                    case AnnotationKind.Spotlight:
                    case AnnotationKind.Redact:
                    case AnnotationKind.Blur:
                        bounds = new Rectangle(o.X, o.Y, Math.Max(4, o.Width), Math.Max(4, o.Height));
                        return true;
                    case AnnotationKind.Text:
                        bounds = new Rectangle(o.X, o.Y, Math.Max(20, o.Width > 0 ? o.Width : 80), Math.Max(16, o.Height > 0 ? o.Height : 28));
                        return true;
                    case AnnotationKind.Line:
                    case AnnotationKind.Arrow:
                        bounds = GeometryMath.NormalizedRect(new Point(o.X1, o.Y1), new Point(o.X2, o.Y2));
                        bounds.Width = Math.Max(8, bounds.Width);
                        bounds.Height = Math.Max(8, bounds.Height);
                        return true;
                    case AnnotationKind.Step:
                        bounds = new Rectangle(o.X - 14, o.Y - 14, 28, 28);
                        return true;
                    default:
                        if (o.Points != null && o.Points.Count > 0)
                        {
                            int minX = o.Points[0].X, maxX = o.Points[0].X, minY = o.Points[0].Y, maxY = o.Points[0].Y;
                            for (int p = 1; p < o.Points.Count; p++)
                            {
                                if (o.Points[p].X < minX) minX = o.Points[p].X;
                                if (o.Points[p].X > maxX) maxX = o.Points[p].X;
                                if (o.Points[p].Y < minY) minY = o.Points[p].Y;
                                if (o.Points[p].Y > maxY) maxY = o.Points[p].Y;
                            }
                            bounds = new Rectangle(minX, minY, Math.Max(8, maxX - minX), Math.Max(8, maxY - minY));
                            return true;
                        }
                        return false;
                }
            }
            return false;
        }

        void PaintSelectedObjectChrome(Graphics g)
        {
            if (tool != Tool.Select || string.IsNullOrEmpty(selectedObjectId)) return;
            Rectangle localBounds;
            if (!TryGetObjectDisplayBounds(selectedObjectId, out localBounds)) return;
            EccentricPalette pal = EccentricUiTheme.Current;
            Rectangle screenBounds = new Rectangle(
                frontRect.X + localBounds.X,
                frontRect.Y + localBounds.Y,
                localBounds.Width,
                localBounds.Height);
            using (Pen dashPen = new Pen(pal.Blush, 1.5f))
            {
                dashPen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(dashPen, screenBounds);
            }
            int hs = Math.Max(8, S(8));
            Rectangle handle = new Rectangle(screenBounds.Right - hs / 2, screenBounds.Bottom - hs / 2, hs, hs);
            using (SolidBrush b = new SolidBrush(pal.Grape))
            using (Pen p = new Pen(pal.AccentText, 1f))
            {
                g.FillRectangle(b, handle);
                g.DrawRectangle(p, handle);
            }
        }

        void PaintEyedropperNotice(Graphics g)
        {
            if (string.IsNullOrEmpty(eyedropperToastText) || DateTime.UtcNow > eyedropperToastUntil) return;
            EccentricPalette pal = EccentricUiTheme.Current;
            Font font = DpiLayout.UiFont(uiScale, 12.5f, true);
            Size sz = TextRenderer.MeasureText(eyedropperToastText, font);
            int swSize = S(14);
            int pad = S(10);
            Rectangle pill = new Rectangle(frontRect.X + S(10), frontRect.Y + S(10), sz.Width + swSize + pad * 2 + S(8), Math.Max(sz.Height + S(10), swSize + S(10)));
            Theme.FillRounded(g, pill, S(6), Color.FromArgb(232, pal.Background.R, pal.Background.G, pal.Background.B));
            Theme.DrawRounded(g, pill, S(6), pal.Grape);
            Rectangle swRect = new Rectangle(pill.X + pad, pill.Y + (pill.Height - swSize) / 2, swSize, swSize);
            Theme.FillRounded(g, swRect, S(3), shapeColor);
            Theme.DrawRounded(g, swRect, S(3), pal.Slate);
            Rectangle txtRect = new Rectangle(swRect.Right + S(6), pill.Y, pill.Right - swRect.Right - S(10), pill.Height);
            TextRenderer.DrawText(g, eyedropperToastText, font, txtRect, pal.Lavender, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        Point ClampLocalPoint(Point p)
        {
            int maxX = Math.Max(0, frontRect.Width - 1);
            int maxY = Math.Max(0, frontRect.Height - 1);
            int x = p.X < 0 ? 0 : (p.X > maxX ? maxX : p.X);
            int y = p.Y < 0 ? 0 : (p.Y > maxY ? maxY : p.Y);
            return new Point(x, y);
        }

        static string FormatRgbHex(Color c)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        static void DrawArrow(IntPtr hdc, Point a, Point b, int width, Color color)
        {
            Point shaftEnd;
            Point[] tri = GeometryMath.ComputeArrowTriangle(a, b, width, out shaftEnd);
            if (tri.Length == 0) return;
            Gdi.WithPen(hdc, width, color, delegate
            {
                Gdi.Line(hdc, a.X, a.Y, shaftEnd.X, shaftEnd.Y);
            });
            Gdi.FillPolygon(hdc, tri, color);
        }

        static void Pixelate(GdiSurface surface, Rectangle r, int block)
        {
            r.Intersect(new Rectangle(0, 0, surface.Width, surface.Height));
            if (r.Width <= 0 || r.Height <= 0) return;
            int sw = (r.Width + block - 1) / block, sh = (r.Height + block - 1) / block;
            using (GdiSurface small = new GdiSurface(sw, sh))
            {
                Gdi.SetStretchBltMode(small.Hdc, Gdi.HALFTONE);
                Gdi.SetBrushOrgEx(small.Hdc, 0, 0, IntPtr.Zero);
                Gdi.StretchBlt(small.Hdc, 0, 0, sw, sh, surface.Hdc, r.X, r.Y, sw * block, sh * block, Native.SRCCOPY);
                int save = Gdi.SaveDC(surface.Hdc);
                Gdi.IntersectClipRect(surface.Hdc, r.Left, r.Top, r.Right, r.Bottom);
                Gdi.SetStretchBltMode(surface.Hdc, Gdi.COLORONCOLOR);
                Gdi.StretchBlt(surface.Hdc, r.X, r.Y, sw * block, sh * block, small.Hdc, 0, 0, sw, sh, Native.SRCCOPY);
                Gdi.RestoreDC(surface.Hdc, save);
            }
        }

        Point ClampEndPoint(Point p)
        {
            int m = (tool == Tool.Pixelate || tool == Tool.Redact || tool == Tool.Blur || tool == Tool.Spotlight) ? 0 : penWidth;
            if (p.X < 0) p.X = m;
            if (p.Y < 0) p.Y = m;
            if (p.X > frontRect.Width) p.X = frontRect.Width - m + (m > 0 ? 1 : 0);
            if (p.Y > frontRect.Height) p.Y = frontRect.Height - m + (m > 0 ? 1 : 0);
            return p;
        }

        void SnapshotCommitted()
        {
            if (committedFront != null) committedFront.Dispose();
            committedFront = GdiSurface.Crop(front, new Rectangle(0, 0, front.Width, front.Height));
        }

        void OpenTextBox(Point local)
        {
            AnnotationTextBox box = new AnnotationTextBox();
            box.Font = new Font("Segoe UI", 8f);
            box.Size = new Size(fontSize * 2 + 50, fontSize * 2 + 8);
            int left = frontRect.Left + local.X, top = frontRect.Top + local.Y;
            if (left + box.Width > frontRect.Right) left = frontRect.Right - box.Width - 3;
            if (top + box.Height > frontRect.Bottom) top = frontRect.Bottom - box.Height - 3;
            box.Location = new Point(left, top);
            box.PaintBackground = PaintUnderTextBox;
            box.DragBounds = delegate { return frontRect; };
            box.ContentsResized += TextBoxContentsResized;
            Controls.Add(box);
            box.BringToFront();
            toolbar.BringToFront();
            subPanel.BringToFront();
            box.SelectionFont = new Font(box.Font.FontFamily, fontSize);
            box.SelectionColor = textColor;
            textBoxes.Add(box);
            currentText = box;
            textEditing = true;
            box.Focus();
        }

        void PaintUnderTextBox(IntPtr hdc, Rectangle boxBounds)
        {
            if (front == null) return;
            front.CopyTo(hdc, 0, 0, boxBounds.Width, boxBounds.Height, boxBounds.X - frontRect.X, boxBounds.Y - frontRect.Y);
        }

        void TextBoxContentsResized(object sender, ContentsResizedEventArgs e)
        {
            AnnotationTextBox box = (AnnotationTextBox)sender;
            int availW = frontRect.Right - box.Left, availH = frontRect.Bottom - box.Top;
            int w = e.NewRectangle.Width + 20;
            if (w > availW) { box.WordWrap = true; w = availW; }
            int h = Math.Min(e.NewRectangle.Height + 22, availH);
            if (box.Width != w || box.Height != h) box.Size = new Size(Math.Max(w, box.Width), Math.Max(h, 10));
            box.Invalidate();
        }

        void CommitText()
        {
            if (!textEditing || currentText == null) { textEditing = false; return; }
            AnnotationTextBox box = currentText;
            box.ReEditing = false;
            string rawText = (box.Text ?? "").TrimEnd('\r', '\n');
            box.Visible = false;

            if (rawText.Length > 0 && eccentricDoc != null)
            {
                EnsureAnnotationInitialized();
                int lx = Math.Max(0, Math.Min(eccentricDoc.WidthPx - 2, box.Left - frontRect.Left));
                int ly = Math.Max(0, Math.Min(eccentricDoc.HeightPx - 2, box.Top - frontRect.Top));
                int lw = Math.Max(1, Math.Min(eccentricDoc.WidthPx - lx, box.Width));
                int lh = Math.Max(1, Math.Min(eccentricDoc.HeightPx - ly, box.Height));

                JsonValue geom = JsonValue.Object();
                geom.Set("x", JsonValue.FromInt(lx));
                geom.Set("y", JsonValue.FromInt(ly));
                geom.Set("width", JsonValue.FromInt(lw));
                geom.Set("height", JsonValue.FromInt(lh));

                JsonValue style = JsonValue.Object();
                style.Set("color", JsonValue.FromString(FormatRgbHex(textColor)));
                style.Set("fontSizePx", JsonValue.FromInt(Math.Max(8, fontSize)));
                if (tool == Tool.TextCapsule)
                {
                    double lum = 0.299 * textColor.R + 0.587 * textColor.G + 0.114 * textColor.B;
                    style.Set("background", JsonValue.FromString(lum > 140.0 ? "#D8000000" : "#E6FFFFFF"));
                }

                JsonValue objJson = JsonValue.Object();
                objJson.Set("kind", JsonValue.FromString("text"));
                objJson.Set("geometry", geom);
                objJson.Set("text", JsonValue.FromString(rawText));
                objJson.Set("style", style);

                JsonValue op = JsonValue.Object();
                op.Set("op", JsonValue.FromString("add"));
                op.Set("object", objJson);

                JsonValue ops = JsonValue.Array();
                ops.Add(op);

                List<string> affected;
                string code, err;
                if (eccentricDoc.ApplyUserBatch(ops, out affected, out code, out err))
                {
                    if (affected.Count > 0) selectedObjectId = affected[affected.Count - 1];
                    RenderDocToFront();
                }
            }
            else
            {
                BurnText(box);
                AddRecord(new Record { Kind = Tool.Text, TextBox = box });
                if (annotated) SnapshotCommitted();
            }

            textEditing = false;
            textToolArmed = false;
            Invalidate(frontRect);
            Focus();
        }

        void BurnText(AnnotationTextBox box)
        {
            Rectangle r = box.Bounds;
            using (GdiSurface buf = new GdiSurface(r.Width, r.Height))
            {
                box.RenderTo(buf.Hdc);
                buf.CopyTo(front.Hdc, r.X - frontRect.X, r.Y - frontRect.Y, r.Width, r.Height, 0, 0);
            }
        }

        void TextHoverReEdit(Point clientPoint)
        {
            if (!textToolSelected || pristineFront == null) return;
            for (int i = 0; i < records.Count; i++)
            {
                AnnotationTextBox box = records[i].TextBox;
                if (box == null) continue;
                Rectangle b = box.Bounds;
                if (!(b.Left < clientPoint.X && clientPoint.X < b.Right && b.Top < clientPoint.Y && clientPoint.Y < b.Bottom)) continue;
                if (box.ReEditing) return;
                if (textEditing && currentText != box) CommitText();
                records.RemoveAll(delegate(Record r) { return r.TextBox == box; });
                Replay();
                SnapshotCommitted();
                box.ReEditing = true;
                box.Visible = true;
                box.BringToFront();
                toolbar.BringToFront();
                subPanel.BringToFront();
                currentText = box;
                tool = Tool.Text;
                textEditing = true;
                textToolArmed = true;
                box.Select(0, 0);
                box.Focus();
                box.Invalidate();
                return;
            }
        }

        void AddRecord(Record r)
        {
            records.Add(r);
            redoStack.Clear();
        }

        void Undo()
        {
            if (mode != Mode.Selected) return;
            if (textEditing) CommitText();
            if (eccentricDoc != null && eccentricDoc.UndoDepth > 0)
            {
                string code, err;
                if (eccentricDoc.Undo(null, out code, out err))
                {
                    RenderDocToFront();
                    return;
                }
            }
            if (records.Count > 0 && pristineFront != null)
            {
                redoStack.Add(records[records.Count - 1]);
                records.RemoveAt(records.Count - 1);
                Replay();
                SnapshotCommitted();
                Invalidate(frontRect);
            }
            else ResetToHover();
        }

        void Redo()
        {
            if (mode != Mode.Selected) return;
            if (textEditing) CommitText();
            if (eccentricDoc != null && eccentricDoc.RedoDepth > 0)
            {
                string code, err;
                if (eccentricDoc.Redo(null, out code, out err))
                {
                    RenderDocToFront();
                    return;
                }
            }
            if (redoStack.Count == 0 || pristineFront == null) return;
            records.Add(redoStack[redoStack.Count - 1]);
            redoStack.RemoveAt(redoStack.Count - 1);
            Replay();
            SnapshotCommitted();
            Invalidate(frontRect);
        }

        static void ShiftRecords(List<Record> list, int dx, int dy)
        {
            foreach (Record r in list)
            {
                r.P1.Offset(dx, dy);
                r.P2.Offset(dx, dy);
            }
        }

        void Replay()
        {
            pristineFront.CopyTo(front.Hdc, 0, 0, front.Width, front.Height, 0, 0);
            foreach (Record r in records)
            {
                if (r.Kind == Tool.Text && r.TextBox != null)
                {
                    BurnText(r.TextBox);
                }
            }
        }

        void ResetTools()
        {
            DisposeTools();
            tool = Tool.None;
            drawMode = annotated = textEditing = textToolArmed = textToolSelected = mouseDrawing = false;
            movingSelectedObj = resizingSelectedObj = false;
            selectedObjectId = null;
            lastRenderContainsRedactions = false;
            activeStrokePoints.Clear();
            for (int k = 0; k < panelToggle.Length; k++) panelToggle[k] = false;
            LoadInitialToolPreferences();
            handlesEnabled = true;
            SetToolButtonStates(Tool.None);
            SyncPenButtons();
            subPanel.Visible = false;
        }

        void DisposeTools()
        {
            foreach (AnnotationTextBox b in textBoxes) { Controls.Remove(b); b.Dispose(); }
            textBoxes.Clear();
            records.Clear();
            redoStack.Clear();
            currentText = null;
            if (eccentricDoc != null) { eccentricDoc.Dispose(); eccentricDoc = null; }
            if (pristineFront != null) { pristineFront.Dispose(); pristineFront = null; }
            if (committedFront != null) { committedFront.Dispose(); committedFront = null; }
            if (moreToolsMenu != null) { moreToolsMenu.Dispose(); moreToolsMenu = null; }
        }

    }
}
