using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace DisplayShot.Common
{
    public enum AnnotationKind
    {
        Rectangle = 0,
        Oval = 1,
        Line = 2,
        Arrow = 3,
        Brush = 4,
        Text = 5,
        Pixelate = 6,
        Highlight = 7,
        Step = 8,
        Spotlight = 9,
        Redact = 10,
        Blur = 11
    }

    public static class AnnotationKindHelper
    {
        public static bool IsBasicKind(AnnotationKind kind)
        {
            return kind == AnnotationKind.Rectangle
                || kind == AnnotationKind.Oval
                || kind == AnnotationKind.Line
                || kind == AnnotationKind.Arrow
                || kind == AnnotationKind.Brush
                || kind == AnnotationKind.Text
                || kind == AnnotationKind.Pixelate;
        }

        public static bool TryParse(string s, out AnnotationKind kind)
        {
            kind = AnnotationKind.Rectangle;
            if (string.IsNullOrEmpty(s))
            {
                return false;
            }

            switch (s)
            {
                case "rectangle": kind = AnnotationKind.Rectangle; return true;
                case "oval": kind = AnnotationKind.Oval; return true;
                case "line": kind = AnnotationKind.Line; return true;
                case "arrow": kind = AnnotationKind.Arrow; return true;
                case "brush": kind = AnnotationKind.Brush; return true;
                case "text": kind = AnnotationKind.Text; return true;
                case "pixelate": kind = AnnotationKind.Pixelate; return true;
                case "highlight": kind = AnnotationKind.Highlight; return true;
                case "step": kind = AnnotationKind.Step; return true;
                case "spotlight": kind = AnnotationKind.Spotlight; return true;
                case "redact": kind = AnnotationKind.Redact; return true;
                case "blur": kind = AnnotationKind.Blur; return true;
                default: return false;
            }
        }

        public static string ToWireString(AnnotationKind kind)
        {
            switch (kind)
            {
                case AnnotationKind.Rectangle: return "rectangle";
                case AnnotationKind.Oval: return "oval";
                case AnnotationKind.Line: return "line";
                case AnnotationKind.Arrow: return "arrow";
                case AnnotationKind.Brush: return "brush";
                case AnnotationKind.Text: return "text";
                case AnnotationKind.Pixelate: return "pixelate";
                case AnnotationKind.Highlight: return "highlight";
                case AnnotationKind.Step: return "step";
                case AnnotationKind.Spotlight: return "spotlight";
                case AnnotationKind.Redact: return "redact";
                case AnnotationKind.Blur: return "blur";
                default: return "rectangle";
            }
        }

        public static string[] BasicAllowedNames()
        {
            return new string[]
            {
                "rectangle",
                "oval",
                "line",
                "arrow",
                "brush",
                "text",
                "pixelate"
            };
        }

        public static string[] EccentricAllowedNames()
        {
            return new string[]
            {
                "rectangle",
                "oval",
                "line",
                "arrow",
                "brush",
                "text",
                "pixelate",
                "highlight",
                "step",
                "spotlight",
                "redact",
                "blur"
            };
        }
    }

    public sealed class AnnotationObject
    {
        public string Id;
        public int? ZIndex;
        public AnnotationKind Kind;

        // Geometry
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public bool HasTextBoxSize;
        public int X1;
        public int Y1;
        public int X2;
        public int Y2;
        public List<Point> Points;
        public List<List<Point>> Segments;
        public bool HasPointer;
        public int PointerX;
        public int PointerY;

        // Content
        public string Text;
        public int StepNumber;

        // Style
        public int ColorArgb;
        public string ColorHex;
        public int WidthPx;
        public double Opacity;
        public bool HasExplicitOpacity;
        public int FontSizePx;
        public string FontFamily;
        public bool HasBackground;
        public int BackgroundArgb;
        public string BackgroundHex;
        public int BlockSize;
        public int BlurRadius;

        public AnnotationObject()
        {
            Points = new List<Point>();
            Opacity = 1.0;
            ColorArgb = unchecked((int)0xFF000000);
            ColorHex = "#000000";
            WidthPx = 2;
            FontSizePx = 16;
            BlockSize = 10;
            BlurRadius = 8;
        }

        public AnnotationObject Clone()
        {
            AnnotationObject c = new AnnotationObject();
            c.Id = Id;
            c.ZIndex = ZIndex;
            c.Kind = Kind;
            c.X = X;
            c.Y = Y;
            c.Width = Width;
            c.Height = Height;
            c.HasTextBoxSize = HasTextBoxSize;
            c.X1 = X1;
            c.Y1 = Y1;
            c.X2 = X2;
            c.Y2 = Y2;
            c.Points = Points != null ? new List<Point>(Points) : new List<Point>();
            if (Segments != null)
            {
                c.Segments = new List<List<Point>>(Segments.Count);
                for (int i = 0; i < Segments.Count; i++)
                {
                    c.Segments.Add(new List<Point>(Segments[i]));
                }
            }
            c.HasPointer = HasPointer;
            c.PointerX = PointerX;
            c.PointerY = PointerY;
            c.Text = Text;
            c.StepNumber = StepNumber;
            c.ColorArgb = ColorArgb;
            c.ColorHex = ColorHex;
            c.WidthPx = WidthPx;
            c.Opacity = Opacity;
            c.HasExplicitOpacity = HasExplicitOpacity;
            c.FontSizePx = FontSizePx;
            c.FontFamily = FontFamily;
            c.HasBackground = HasBackground;
            c.BackgroundArgb = BackgroundArgb;
            c.BackgroundHex = BackgroundHex;
            c.BlockSize = BlockSize;
            c.BlurRadius = BlurRadius;
            return c;
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            if (!string.IsNullOrEmpty(Id))
            {
                obj.Set("id", JsonValue.FromString(Id));
            }
            if (ZIndex.HasValue)
            {
                obj.Set("zIndex", JsonValue.FromInt(ZIndex.Value));
            }
            obj.Set("kind", JsonValue.FromString(AnnotationKindHelper.ToWireString(Kind)));

            JsonValue geom = JsonValue.Object();
            switch (Kind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Oval:
                case AnnotationKind.Pixelate:
                case AnnotationKind.Spotlight:
                case AnnotationKind.Redact:
                case AnnotationKind.Blur:
                    geom.Set("x", JsonValue.FromInt(X));
                    geom.Set("y", JsonValue.FromInt(Y));
                    geom.Set("width", JsonValue.FromInt(Width));
                    geom.Set("height", JsonValue.FromInt(Height));
                    break;

                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                    geom.Set("from", PointToJson(X1, Y1));
                    geom.Set("to", PointToJson(X2, Y2));
                    break;

                case AnnotationKind.Brush:
                case AnnotationKind.Highlight:
                    if (Segments != null && Segments.Count > 0)
                    {
                        JsonValue segArr = JsonValue.Array();
                        for (int s = 0; s < Segments.Count; s++)
                        {
                            JsonValue poly = JsonValue.Array();
                            List<Point> pts = Segments[s];
                            for (int i = 0; i < pts.Count; i++)
                            {
                                poly.Add(PointToJson(pts[i].X, pts[i].Y));
                            }
                            segArr.Add(poly);
                        }
                        geom.Set("segments", segArr);
                    }
                    else
                    {
                        JsonValue ptsArr = JsonValue.Array();
                        if (Points != null)
                        {
                            for (int i = 0; i < Points.Count; i++)
                            {
                                ptsArr.Add(PointToJson(Points[i].X, Points[i].Y));
                            }
                        }
                        geom.Set("points", ptsArr);
                    }
                    break;

                case AnnotationKind.Text:
                    geom.Set("x", JsonValue.FromInt(X));
                    geom.Set("y", JsonValue.FromInt(Y));
                    if (HasTextBoxSize && Width > 0 && Height > 0)
                    {
                        geom.Set("width", JsonValue.FromInt(Width));
                        geom.Set("height", JsonValue.FromInt(Height));
                    }
                    break;

                case AnnotationKind.Step:
                    geom.Set("x", JsonValue.FromInt(X));
                    geom.Set("y", JsonValue.FromInt(Y));
                    if (HasPointer)
                    {
                        geom.Set("pointer", PointToJson(PointerX, PointerY));
                    }
                    break;
            }
            obj.Set("geometry", geom);

            if (Kind == AnnotationKind.Text)
            {
                obj.Set("text", JsonValue.FromString(Text ?? ""));
            }
            else if (Kind == AnnotationKind.Step)
            {
                obj.Set("stepNumber", JsonValue.FromInt(StepNumber));
            }

            JsonValue style = JsonValue.Object();
            switch (Kind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Oval:
                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                case AnnotationKind.Brush:
                case AnnotationKind.Highlight:
                    style.Set("color", JsonValue.FromString(ColorHex));
                    style.Set("widthPx", JsonValue.FromInt(WidthPx));
                    if (HasExplicitOpacity || Opacity < 1.0)
                    {
                        style.Set("opacity", JsonValue.FromDouble(Opacity));
                    }
                    break;

                case AnnotationKind.Text:
                    style.Set("color", JsonValue.FromString(ColorHex));
                    style.Set("fontSizePx", JsonValue.FromInt(FontSizePx));
                    if (!string.IsNullOrEmpty(FontFamily))
                    {
                        style.Set("fontFamily", JsonValue.FromString(FontFamily));
                    }
                    if (HasBackground && !string.IsNullOrEmpty(BackgroundHex))
                    {
                        style.Set("background", JsonValue.FromString(BackgroundHex));
                    }
                    if (HasExplicitOpacity || Opacity < 1.0)
                    {
                        style.Set("opacity", JsonValue.FromDouble(Opacity));
                    }
                    break;

                case AnnotationKind.Pixelate:
                    style.Set("blockSize", JsonValue.FromInt(BlockSize));
                    break;

                case AnnotationKind.Step:
                    style.Set("color", JsonValue.FromString(ColorHex));
                    if (HasBackground && !string.IsNullOrEmpty(BackgroundHex))
                    {
                        style.Set("background", JsonValue.FromString(BackgroundHex));
                    }
                    if (FontSizePx > 0)
                    {
                        style.Set("fontSizePx", JsonValue.FromInt(FontSizePx));
                    }
                    if (WidthPx > 0)
                    {
                        style.Set("widthPx", JsonValue.FromInt(WidthPx));
                    }
                    if (HasExplicitOpacity || Opacity < 1.0)
                    {
                        style.Set("opacity", JsonValue.FromDouble(Opacity));
                    }
                    break;

                case AnnotationKind.Spotlight:
                    if (!string.IsNullOrEmpty(ColorHex))
                    {
                        style.Set("color", JsonValue.FromString(ColorHex));
                    }
                    style.Set("opacity", JsonValue.FromDouble(Opacity));
                    break;

                case AnnotationKind.Redact:
                    style.Set("color", JsonValue.FromString(ColorHex));
                    break;

                case AnnotationKind.Blur:
                    style.Set("blurRadius", JsonValue.FromInt(BlurRadius));
                    if (HasExplicitOpacity || Opacity < 1.0)
                    {
                        style.Set("opacity", JsonValue.FromDouble(Opacity));
                    }
                    break;
            }
            obj.Set("style", style);
            return obj;
        }

        public static bool FromJson(
            JsonValue obj,
            EditionKind edition,
            int imgW,
            int imgH,
            bool requireId,
            out AnnotationObject result,
            out string code,
            out string error)
        {
            result = null;
            if (imgW <= 0 || imgH <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Image dimensions must be positive for annotation validation.";
                return false;
            }

            if (obj == null || obj.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation object must be a JSON object.";
                return false;
            }

            JsonValue kindVal = obj.Get("kind");
            if (kindVal == null || kindVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation object requires string 'kind'.";
                return false;
            }

            AnnotationKind kind;
            if (!AnnotationKindHelper.TryParse(kindVal.StringValue, out kind))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Unknown annotation kind '" + kindVal.StringValue + "'.";
                return false;
            }

            if (edition == EditionKind.Basic && !AnnotationKindHelper.IsBasicKind(kind))
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                error = "Annotation kind '" + kindVal.StringValue
                    + "' is not supported in Basic edition. Basic allowed subset: "
                    + string.Join(", ", AnnotationKindHelper.BasicAllowedNames()) + ".";
                return false;
            }

            // Reject unknown top-level keys on annotation object
            for (int i = 0; i < obj.Keys.Count; i++)
            {
                string k = obj.Keys[i];
                bool allowed = k == "id" || k == "zIndex" || k == "kind" || k == "geometry" || k == "style"
                    || (kind == AnnotationKind.Text && k == "text")
                    || (kind == AnnotationKind.Step && k == "stepNumber");
                if (!allowed)
                {
                    string extra = kind == AnnotationKind.Text ? ", text" : (kind == AnnotationKind.Step ? ", stepNumber" : "");
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unknown property '" + k + "' on '" + kindVal.StringValue + "' annotation object. Allowed keys: id, zIndex, kind, geometry, style" + extra + ".";
                    return false;
                }
            }

            AnnotationObject item = new AnnotationObject();
            item.Kind = kind;

            // Optional or required id
            JsonValue idVal = obj.Get("id");
            if (idVal != null && idVal.Kind != JsonKind.Null)
            {
                if (idVal.Kind != JsonKind.String || idVal.StringValue.Length < 1 || idVal.StringValue.Length > 128)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Annotation 'id' must be a string between 1 and 128 characters.";
                    return false;
                }
                item.Id = idVal.StringValue;
            }
            else if (requireId)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation object requires non-empty 'id'.";
                return false;
            }

            // Optional zIndex
            JsonValue zVal = obj.Get("zIndex");
            if (zVal != null && zVal.Kind != JsonKind.Null)
            {
                int z;
                if (!AnnotationPlanParser.TryGetBoundedInt(zVal, "zIndex", int.MinValue, int.MaxValue, out z, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                item.ZIndex = z;
            }

            // Required geometry & style
            JsonValue geom = obj.Get("geometry");
            if (geom == null || geom.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation object requires object 'geometry'.";
                return false;
            }
            JsonValue style = obj.Get("style");
            if (style == null || style.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation object requires object 'style'.";
                return false;
            }

            if (!ParseGeometry(kind, geom, imgW, imgH, item, out code, out error))
            {
                return false;
            }

            if (kind == AnnotationKind.Text)
            {
                JsonValue txtVal = obj.Get("text");
                if (txtVal == null || txtVal.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Text annotation requires string 'text'.";
                    return false;
                }
                if (txtVal.StringValue.Length < 1 || txtVal.StringValue.Length > ResourceBudgets.MaxTextLength)
                {
                    code = txtVal.StringValue.Length > ResourceBudgets.MaxTextLength
                        ? ErrorCodes.LIMIT_EXCEEDED
                        : ErrorCodes.INVALID_ARGUMENT;
                    error = "Text annotation length must be between 1 and "
                        + ResourceBudgets.MaxTextLength.ToString(CultureInfo.InvariantCulture) + " characters.";
                    return false;
                }
                item.Text = txtVal.StringValue;
            }
            else if (kind == AnnotationKind.Step)
            {
                int stepNum;
                if (!AnnotationPlanParser.TryGetRequiredBoundedInt(obj, "stepNumber", 1, 999, out stepNum, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                item.StepNumber = stepNum;
            }

            if (!ParseStyle(kind, style, edition, item, out code, out error))
            {
                return false;
            }

            result = item;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool ParseGeometry(
            AnnotationKind kind,
            JsonValue geom,
            int imgW,
            int imgH,
            AnnotationObject item,
            out string code,
            out string error)
        {
            switch (kind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Oval:
                case AnnotationKind.Pixelate:
                case AnnotationKind.Spotlight:
                case AnnotationKind.Redact:
                case AnnotationKind.Blur:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "x", "y", "width", "height" }, "geometry", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int x, y, w, h;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "x", 0, imgW, out x, out error)
                        || !AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "y", 0, imgH, out y, out error)
                        || !AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "width", 1, imgW, out w, out error)
                        || !AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "height", 1, imgH, out h, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!GeometryMath.TryValidateRectInImage(new IntRect(x, y, w, h), imgW, imgH, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.X = x;
                    item.Y = y;
                    item.Width = w;
                    item.Height = h;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "from", "to" }, "geometry", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int x1, y1, x2, y2;
                    if (!TryParsePointInBounds(geom.Get("from"), "geometry.from", imgW, imgH, out x1, out y1, out error)
                        || !TryParsePointInBounds(geom.Get("to"), "geometry.to", imgW, imgH, out x2, out y2, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.X1 = x1;
                    item.Y1 = y1;
                    item.X2 = x2;
                    item.Y2 = y2;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Brush:
                case AnnotationKind.Highlight:
                {
                    JsonValue ptsVal = geom.Get("points");
                    JsonValue segsVal = geom.Get("segments");
                    if ((ptsVal != null && segsVal != null) || (ptsVal == null && segsVal == null))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Stroke geometry must contain exactly one of 'points' or 'segments'.";
                        return false;
                    }
                    if (ptsVal != null)
                    {
                        if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "points" }, "geometry", out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        List<Point> pts;
                        if (!TryParsePointList(ptsVal, "geometry.points", 2, 10000, imgW, imgH, out pts, out code, out error))
                        {
                            return false;
                        }
                        item.Points = pts;
                        code = ErrorCodes.OK;
                        return true;
                    }
                    else
                    {
                        if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "segments" }, "geometry", out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        if (segsVal.Kind != JsonKind.Array)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "geometry.segments must be an array.";
                            return false;
                        }
                        if (segsVal.ArrayValue.Count < 1)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "geometry.segments must contain at least 1 segment.";
                            return false;
                        }
                        if (segsVal.ArrayValue.Count > 1000)
                        {
                            code = ErrorCodes.LIMIT_EXCEEDED;
                            error = "geometry.segments exceeds maximum of 1000 segments.";
                            return false;
                        }
                        List<List<Point>> segs = new List<List<Point>>(segsVal.ArrayValue.Count);
                        for (int i = 0; i < segsVal.ArrayValue.Count; i++)
                        {
                            List<Point> segPts;
                            if (!TryParsePointList(segsVal.ArrayValue[i], "geometry.segments[" + i.ToString(CultureInfo.InvariantCulture) + "]", 2, 10000, imgW, imgH, out segPts, out code, out error))
                            {
                                return false;
                            }
                            segs.Add(segPts);
                        }
                        item.Segments = segs;
                        code = ErrorCodes.OK;
                        return true;
                    }
                }

                case AnnotationKind.Text:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "x", "y", "width", "height" }, "geometry", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int x, y;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "x", 0, imgW, out x, out error)
                        || !AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "y", 0, imgH, out y, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.X = x;
                    item.Y = y;

                    JsonValue wVal = geom.Get("width");
                    JsonValue hVal = geom.Get("height");
                    if (wVal != null || hVal != null)
                    {
                        int w = 0;
                        int h = 0;
                        if (wVal != null)
                        {
                            if (!AnnotationPlanParser.TryGetBoundedInt(wVal, "geometry.width", 1, imgW, out w, out error))
                            {
                                code = ErrorCodes.INVALID_ARGUMENT;
                                return false;
                            }
                            if ((long)x + w > imgW)
                            {
                                code = ErrorCodes.INVALID_ARGUMENT;
                                error = "Text geometry x + width exceeds image width.";
                                return false;
                            }
                        }
                        if (hVal != null)
                        {
                            if (!AnnotationPlanParser.TryGetBoundedInt(hVal, "geometry.height", 1, imgH, out h, out error))
                            {
                                code = ErrorCodes.INVALID_ARGUMENT;
                                return false;
                            }
                            if ((long)y + h > imgH)
                            {
                                code = ErrorCodes.INVALID_ARGUMENT;
                                error = "Text geometry y + height exceeds image height.";
                                return false;
                            }
                        }
                        item.Width = w;
                        item.Height = h;
                        item.HasTextBoxSize = (w > 0 && h > 0);
                    }
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Step:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(geom, new string[] { "x", "y", "pointer" }, "geometry", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int x, y;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "x", 0, imgW, out x, out error)
                        || !AnnotationPlanParser.TryGetRequiredBoundedInt(geom, "y", 0, imgH, out y, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.X = x;
                    item.Y = y;

                    JsonValue ptrVal = geom.Get("pointer");
                    if (ptrVal != null && ptrVal.Kind != JsonKind.Null)
                    {
                        int px, py;
                        if (!TryParsePointInBounds(ptrVal, "geometry.pointer", imgW, imgH, out px, out py, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        item.HasPointer = true;
                        item.PointerX = px;
                        item.PointerY = py;
                    }
                    code = ErrorCodes.OK;
                    return true;
                }

                default:
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unsupported annotation kind.";
                    return false;
            }
        }

        private static bool ParseStyle(
            AnnotationKind kind,
            JsonValue style,
            EditionKind edition,
            AnnotationObject item,
            out string code,
            out string error)
        {
            switch (kind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Oval:
                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                case AnnotationKind.Brush:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color", "widthPx", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int widthPx;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(style, "widthPx", 1, 128, out widthPx, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.WidthPx = widthPx;

                    double opacity;
                    bool hasOp;
                    if (!TryParseOptionalOpacity(style, out opacity, out hasOp, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (edition == EditionKind.Basic && hasOp && opacity < 1.0)
                    {
                        code = ErrorCodes.UNSUPPORTED_FEATURE;
                        error = "Style 'opacity' < 1.0 is not supported in Basic edition. Basic allowed subset: "
                            + string.Join(", ", AnnotationKindHelper.BasicAllowedNames()) + " (opaque styles only).";
                        return false;
                    }
                    item.Opacity = opacity;
                    item.HasExplicitOpacity = hasOp;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Text:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color", "fontSizePx", "fontFamily", "background", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int fontSizePx;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(style, "fontSizePx", 6, 256, out fontSizePx, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.FontSizePx = fontSizePx;

                    JsonValue ffVal = style.Get("fontFamily");
                    if (ffVal != null && ffVal.Kind != JsonKind.Null)
                    {
                        if (ffVal.Kind != JsonKind.String || ffVal.StringValue.Length < 1 || ffVal.StringValue.Length > 128)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "style.fontFamily must be a string between 1 and 128 characters.";
                            return false;
                        }
                        item.FontFamily = ffVal.StringValue;
                    }

                    JsonValue bgVal = style.Get("background");
                    if (bgVal != null && bgVal.Kind != JsonKind.Null)
                    {
                        if (edition == EditionKind.Basic)
                        {
                            code = ErrorCodes.UNSUPPORTED_FEATURE;
                            error = "Text 'background' capsule is an Eccentric-only feature and is not supported in Basic edition. Basic allowed subset: "
                                + string.Join(", ", AnnotationKindHelper.BasicAllowedNames()) + " (plain text without background).";
                            return false;
                        }
                        if (bgVal.Kind != JsonKind.String)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "style.background must be a color string or null.";
                            return false;
                        }
                        int bgArgb;
                        bool bgHasAlpha;
                        if (!AnnotationPlanParser.ParseColorHex(bgVal.StringValue, out bgArgb, out bgHasAlpha, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        item.HasBackground = true;
                        item.BackgroundArgb = bgArgb;
                        item.BackgroundHex = bgVal.StringValue;
                    }

                    double opacity;
                    bool hasOp;
                    if (!TryParseOptionalOpacity(style, out opacity, out hasOp, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (edition == EditionKind.Basic && hasOp && opacity < 1.0)
                    {
                        code = ErrorCodes.UNSUPPORTED_FEATURE;
                        error = "Style 'opacity' < 1.0 is not supported in Basic edition. Basic allowed subset: "
                            + string.Join(", ", AnnotationKindHelper.BasicAllowedNames()) + ".";
                        return false;
                    }
                    item.Opacity = opacity;
                    item.HasExplicitOpacity = hasOp;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Pixelate:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "blockSize" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int blockSize;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(style, "blockSize", 2, 128, out blockSize, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.BlockSize = blockSize;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Highlight:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color", "widthPx", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int widthPx;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(style, "widthPx", 1, 128, out widthPx, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.WidthPx = widthPx;
                    double opacity;
                    bool hasOp;
                    if (!TryParseOptionalOpacity(style, out opacity, out hasOp, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.Opacity = hasOp ? opacity : 0.35;
                    item.HasExplicitOpacity = hasOp;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Step:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color", "background", "fontSizePx", "widthPx", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    JsonValue bgVal = style.Get("background");
                    if (bgVal != null && bgVal.Kind != JsonKind.Null)
                    {
                        if (bgVal.Kind != JsonKind.String)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "style.background must be a color hex string.";
                            return false;
                        }
                        int bgArgb;
                        bool bgHasAlpha;
                        if (!AnnotationPlanParser.ParseColorHex(bgVal.StringValue, out bgArgb, out bgHasAlpha, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        item.HasBackground = true;
                        item.BackgroundArgb = bgArgb;
                        item.BackgroundHex = bgVal.StringValue;
                    }
                    JsonValue fsVal = style.Get("fontSizePx");
                    if (fsVal != null)
                    {
                        int fs;
                        if (!AnnotationPlanParser.TryGetBoundedInt(fsVal, "style.fontSizePx", 8, 128, out fs, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        item.FontSizePx = fs;
                    }
                    else
                    {
                        item.FontSizePx = 14;
                    }
                    JsonValue wVal = style.Get("widthPx");
                    if (wVal != null)
                    {
                        int wpx;
                        if (!AnnotationPlanParser.TryGetBoundedInt(wVal, "style.widthPx", 12, 128, out wpx, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                        item.WidthPx = wpx;
                    }
                    else
                    {
                        item.WidthPx = 24;
                    }
                    double opacity;
                    bool hasOp;
                    if (!TryParseOptionalOpacity(style, out opacity, out hasOp, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.Opacity = opacity;
                    item.HasExplicitOpacity = hasOp;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Spotlight:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    JsonValue colVal = style.Get("color");
                    if (colVal != null)
                    {
                        if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                    }
                    else
                    {
                        item.ColorHex = "#000000";
                        item.ColorArgb = unchecked((int)0xFF000000);
                    }
                    JsonValue opVal = style.Get("opacity");
                    double op;
                    if (opVal == null || !opVal.AsDouble(out op) || op < 0.0 || op > 1.0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Spotlight style requires 'opacity' between 0.0 and 1.0.";
                        return false;
                    }
                    item.Opacity = op;
                    item.HasExplicitOpacity = true;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Redact:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "color" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (!TryParseRequiredColor(style, "color", out item.ColorArgb, out item.ColorHex, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int alpha = (item.ColorArgb >> 24) & 0xFF;
                    if (alpha != 255)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Redaction mask color must be fully opaque (alpha == 255).";
                        return false;
                    }
                    item.Opacity = 1.0;
                    code = ErrorCodes.OK;
                    return true;
                }

                case AnnotationKind.Blur:
                {
                    if (!AnnotationPlanParser.EnsureAllowedKeys(style, new string[] { "blurRadius", "opacity" }, "style", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    if (edition == EditionKind.Basic)
                    {
                        code = ErrorCodes.UNSUPPORTED_FEATURE;
                        error = "Style 'blurRadius' is not supported in Basic edition. Basic allowed subset: "
                            + string.Join(", ", AnnotationKindHelper.BasicAllowedNames()) + ".";
                        return false;
                    }
                    int blurRadius;
                    if (!AnnotationPlanParser.TryGetRequiredBoundedInt(style, "blurRadius", 1, 100, out blurRadius, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.BlurRadius = blurRadius;
                    double opacity;
                    bool hasOp;
                    if (!TryParseOptionalOpacity(style, out opacity, out hasOp, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    item.Opacity = opacity;
                    item.HasExplicitOpacity = hasOp;
                    code = ErrorCodes.OK;
                    return true;
                }

                default:
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unsupported annotation style.";
                    return false;
            }
        }

        private static bool TryParseRequiredColor(JsonValue style, string key, out int argb, out string hex, out string error)
        {
            argb = 0;
            hex = null;
            JsonValue val = style.Get(key);
            if (val == null || val.Kind != JsonKind.String)
            {
                error = "Style requires string '" + key + "'.";
                return false;
            }
            bool hasAlpha;
            if (!AnnotationPlanParser.ParseColorHex(val.StringValue, out argb, out hasAlpha, out error))
            {
                return false;
            }
            hex = val.StringValue;
            return true;
        }

        private static bool TryParseOptionalOpacity(JsonValue style, out double opacity, out bool hasExplicit, out string error)
        {
            opacity = 1.0;
            hasExplicit = false;
            JsonValue val = style.Get("opacity");
            if (val == null)
            {
                error = null;
                return true;
            }
            if (!val.AsDouble(out opacity) || opacity < 0.0 || opacity > 1.0)
            {
                error = "Style 'opacity' must be a number between 0.0 and 1.0.";
                return false;
            }
            hasExplicit = true;
            error = null;
            return true;
        }

        private static bool TryParsePointInBounds(JsonValue val, string name, int imgW, int imgH, out int x, out int y, out string error)
        {
            x = 0;
            y = 0;
            if (val == null || val.Kind != JsonKind.Array || val.ArrayValue.Count != 2)
            {
                error = name + " must be a 2-element integer array [x, y].";
                return false;
            }
            if (!AnnotationPlanParser.TryGetBoundedInt(val.ArrayValue[0], name + "[0]", 0, imgW, out x, out error)
                || !AnnotationPlanParser.TryGetBoundedInt(val.ArrayValue[1], name + "[1]", 0, imgH, out y, out error))
            {
                return false;
            }
            error = null;
            return true;
        }

        private static bool TryParsePointList(
            JsonValue val,
            string name,
            int minItems,
            int maxItems,
            int imgW,
            int imgH,
            out List<Point> points,
            out string code,
            out string error)
        {
            points = null;
            if (val == null || val.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = name + " must be an array of [x, y] points.";
                return false;
            }
            if (val.ArrayValue.Count < minItems)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = name + " must contain at least " + minItems.ToString(CultureInfo.InvariantCulture) + " points.";
                return false;
            }
            if (val.ArrayValue.Count > maxItems)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = name + " exceeds maximum of " + maxItems.ToString(CultureInfo.InvariantCulture) + " points.";
                return false;
            }

            points = new List<Point>(val.ArrayValue.Count);
            for (int i = 0; i < val.ArrayValue.Count; i++)
            {
                int px, py;
                if (!TryParsePointInBounds(val.ArrayValue[i], name + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", imgW, imgH, out px, out py, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                points.Add(new Point(px, py));
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static JsonValue PointToJson(int x, int y)
        {
            JsonValue arr = JsonValue.Array();
            arr.Add(JsonValue.FromInt(x));
            arr.Add(JsonValue.FromInt(y));
            return arr;
        }
    }

    public sealed class AnnotationPlan
    {
        public string SchemaVersion;
        public string CoordinateSpace;
        public List<AnnotationObject> Objects;

        public AnnotationPlan()
        {
            SchemaVersion = "1.0";
            CoordinateSpace = "image-local-physical-pixels";
            Objects = new List<AnnotationObject>();
        }
    }

    public static class AnnotationPlanParser
    {
        public const string ExpectedCoordinateSpace = "image-local-physical-pixels";

        public static bool ParseColorHex(string hex, out int argb, out bool hasAlpha, out string error)
        {
            argb = 0;
            hasAlpha = false;
            if (string.IsNullOrEmpty(hex) || hex[0] != '#')
            {
                error = "Color must be a #RRGGBB or #AARRGGBB hex string.";
                return false;
            }

            if (hex.Length == 7)
            {
                int rgb;
                if (!TryParseHexRange(hex, 1, 6, out rgb))
                {
                    error = "Invalid hex color '" + hex + "'.";
                    return false;
                }
                argb = unchecked((int)0xFF000000) | rgb;
                hasAlpha = false;
                error = null;
                return true;
            }

            if (hex.Length == 9)
            {
                int val;
                if (!TryParseHexRange(hex, 1, 8, out val))
                {
                    error = "Invalid hex color '" + hex + "'.";
                    return false;
                }
                argb = val;
                hasAlpha = true;
                error = null;
                return true;
            }

            error = "Color '" + hex + "' must be #RRGGBB or #AARRGGBB.";
            return false;
        }

        public static bool TryParsePlan(
            JsonValue root,
            EditionKind edition,
            int imageWidth,
            int imageHeight,
            out AnnotationPlan plan,
            out string code,
            out string error)
        {
            plan = null;
            if (root == null || root.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation plan root must be a JSON object.";
                return false;
            }

            if (!EnsureAllowedKeys(root, new string[] { "schemaVersion", "coordinateSpace", "objects" }, "annotationPlan", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue verVal = root.Get("schemaVersion");
            if (verVal == null || verVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation plan requires string 'schemaVersion'.";
                return false;
            }
            if (!string.Equals(verVal.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported annotation plan schemaVersion '" + verVal.StringValue + "'. Expected '1.0'.";
                return false;
            }

            JsonValue csVal = root.Get("coordinateSpace");
            if (csVal == null || csVal.Kind != JsonKind.String || !string.Equals(csVal.StringValue, ExpectedCoordinateSpace, StringComparison.Ordinal))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation plan 'coordinateSpace' must be '" + ExpectedCoordinateSpace + "'.";
                return false;
            }

            JsonValue objsVal = root.Get("objects");
            if (objsVal == null || objsVal.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Annotation plan requires array 'objects'.";
                return false;
            }

            if (objsVal.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Annotation plan object count " + objsVal.ArrayValue.Count.ToString(CultureInfo.InvariantCulture)
                    + " exceeds maximum allowed " + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            AnnotationPlan parsed = new AnnotationPlan();
            parsed.SchemaVersion = "1.0";
            parsed.CoordinateSpace = ExpectedCoordinateSpace;

            for (int i = 0; i < objsVal.ArrayValue.Count; i++)
            {
                AnnotationObject obj;
                if (!AnnotationObject.FromJson(objsVal.ArrayValue[i], edition, imageWidth, imageHeight, false, out obj, out code, out error))
                {
                    error = "objects[" + i.ToString(CultureInfo.InvariantCulture) + "]: " + error;
                    return false;
                }
                parsed.Objects.Add(obj);
            }

            plan = parsed;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        internal static bool EnsureAllowedKeys(JsonValue obj, string[] allowedKeys, string context, out string error)
        {
            for (int i = 0; i < obj.Keys.Count; i++)
            {
                string key = obj.Keys[i];
                bool found = false;
                for (int j = 0; j < allowedKeys.Length; j++)
                {
                    if (string.Equals(key, allowedKeys[j], StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    error = "Unknown property '" + key + "' in " + context + ". Allowed keys: " + string.Join(", ", allowedKeys) + ".";
                    return false;
                }
            }
            error = null;
            return true;
        }

        internal static bool TryGetRequiredBoundedInt(JsonValue obj, string key, int min, int max, out int value, out string error)
        {
            value = 0;
            JsonValue val = obj.Get(key);
            if (val == null)
            {
                error = "Missing required integer property '" + key + "'.";
                return false;
            }
            return TryGetBoundedInt(val, key, min, max, out value, out error);
        }

        internal static bool TryGetBoundedInt(JsonValue val, string name, int min, int max, out int value, out string error)
        {
            value = 0;
            long l;
            if (val == null || !val.AsInt(out l))
            {
                error = "Property '" + name + "' must be an integer.";
                return false;
            }
            if (l < min || l > max)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Property '{0}' value {1} is out of allowed range [{2}, {3}].",
                    name,
                    l,
                    min,
                    max);
                return false;
            }
            value = (int)l;
            error = null;
            return true;
        }

        private static bool TryParseHexRange(string s, int start, int length, out int result)
        {
            result = 0;
            for (int i = 0; i < length; i++)
            {
                char c = s[start + i];
                int digit;
                if (c >= '0' && c <= '9')
                {
                    digit = c - '0';
                }
                else if (c >= 'a' && c <= 'f')
                {
                    digit = 10 + (c - 'a');
                }
                else if (c >= 'A' && c <= 'F')
                {
                    digit = 10 + (c - 'A');
                }
                else
                {
                    return false;
                }
                result = (result << 4) | digit;
            }
            return true;
        }
    }
}
