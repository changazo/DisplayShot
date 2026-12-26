using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class ComposeBackgroundSpec
    {
        public string Kind;
        public string ColorHex;
        public string GradientStartHex;
        public string GradientEndHex;
        public List<string> GradientColorsHex;
        public double GradientAngleDeg;
        public string PresetName;

        public ComposeBackgroundSpec()
        {
            Kind = "transparent";
            GradientColorsHex = new List<string>();
            GradientAngleDeg = 135.0;
        }

        public static string[] GetPresetNames()
        {
            return new string[]
            {
                "displayshot_grape",
                "midnight_slate",
                "lavender_mist",
                "sunset_blush",
                "clean_light",
                "clean_dark"
            };
        }

        public static bool TryFromPreset(string presetName, out ComposeBackgroundSpec spec)
        {
            spec = null;
            if (string.IsNullOrEmpty(presetName))
            {
                return false;
            }

            string key = presetName.Trim().ToLowerInvariant();
            ComposeBackgroundSpec bg = new ComposeBackgroundSpec();
            bg.PresetName = key;

            switch (key)
            {
                case "displayshot_grape":
                    bg.Kind = "gradient";
                    bg.GradientStartHex = "#6D28D9";
                    bg.GradientEndHex = "#EC4899";
                    bg.GradientColorsHex.Add("#6D28D9");
                    bg.GradientColorsHex.Add("#EC4899");
                    bg.GradientAngleDeg = 135.0;
                    spec = bg;
                    return true;

                case "midnight_slate":
                    bg.Kind = "gradient";
                    bg.GradientStartHex = "#0F172A";
                    bg.GradientEndHex = "#334155";
                    bg.GradientColorsHex.Add("#0F172A");
                    bg.GradientColorsHex.Add("#334155");
                    bg.GradientAngleDeg = 135.0;
                    spec = bg;
                    return true;

                case "lavender_mist":
                    bg.Kind = "gradient";
                    bg.GradientStartHex = "#EDE9FE";
                    bg.GradientEndHex = "#DDD6FE";
                    bg.GradientColorsHex.Add("#EDE9FE");
                    bg.GradientColorsHex.Add("#DDD6FE");
                    bg.GradientAngleDeg = 135.0;
                    spec = bg;
                    return true;

                case "sunset_blush":
                    bg.Kind = "gradient";
                    bg.GradientStartHex = "#F97316";
                    bg.GradientEndHex = "#EC4899";
                    bg.GradientColorsHex.Add("#F97316");
                    bg.GradientColorsHex.Add("#EC4899");
                    bg.GradientAngleDeg = 135.0;
                    spec = bg;
                    return true;

                case "clean_light":
                    bg.Kind = "solid";
                    bg.ColorHex = "#F8FAFC";
                    spec = bg;
                    return true;

                case "clean_dark":
                    bg.Kind = "solid";
                    bg.ColorHex = "#111827";
                    spec = bg;
                    return true;

                default:
                    return false;
            }
        }
    }

    public sealed class ComposeShadowSpec
    {
        public bool Enabled;
        public int BlurRadiusPx;
        public int OffsetX;
        public int OffsetY;
        public string ColorHex;
        public double Opacity;

        public ComposeShadowSpec()
        {
            Enabled = false;
            BlurRadiusPx = 16;
            OffsetX = 0;
            OffsetY = 8;
            ColorHex = "#000000";
            Opacity = 0.35;
        }
    }

    public sealed class ComposeWatermarkSpec
    {
        public string Mode;
        public string Text;
        public string Position;
        public string FontFamily;
        public int FontSizePx;
        public string ColorHex;
        public string BackgroundHex;
        public double Opacity;
        public double AngleDeg;

        public ComposeWatermarkSpec()
        {
            Mode = "none";
            Text = null;
            Position = "bottom_right";
            FontFamily = null;
            FontSizePx = 16;
            ColorHex = "#FFFFFF";
            BackgroundHex = null;
            Opacity = 0.35;
            AngleDeg = -30.0;
        }
    }

    public sealed class ComposeLabelsSpec
    {
        public bool Enabled;
        public List<string> Items;
        public string Position;
        public int FontSizePx;
        public string ColorHex;
        public string BackgroundHex;

        public ComposeLabelsSpec()
        {
            Enabled = false;
            Items = new List<string>();
            Position = "bottom";
            FontSizePx = 14;
            ColorHex = null;
            BackgroundHex = null;
        }
    }

    public sealed class ComposeSpec
    {
        public string SchemaVersion;
        public string Layout;
        public int Columns;
        public int GapPx;
        public string Alignment;
        public int RoundedCornersPx;
        public int PadTop;
        public int PadRight;
        public int PadBottom;
        public int PadLeft;
        public ComposeShadowSpec Shadow;
        public ComposeBackgroundSpec Background;
        public ComposeWatermarkSpec Watermark;
        public string AspectRatio;
        public List<string> Labels;
        public ComposeLabelsSpec LabelsSpec;
        public double Scale;
        public int JpegQuality;
        public string OutputFormat;
        public string FilenameTemplate;

        public ComposeSpec()
        {
            SchemaVersion = "1.0";
            Layout = "single";
            Columns = 2;
            GapPx = 16;
            Alignment = "center";
            RoundedCornersPx = 0;
            PadTop = 0;
            PadRight = 0;
            PadBottom = 0;
            PadLeft = 0;
            Shadow = new ComposeShadowSpec();
            Background = new ComposeBackgroundSpec();
            Watermark = new ComposeWatermarkSpec();
            AspectRatio = "auto";
            Labels = new List<string>();
            LabelsSpec = null;
            Scale = 1.0;
            JpegQuality = 90;
            OutputFormat = "png";
            FilenameTemplate = null;
        }

        public static bool TryParse(JsonValue obj, out ComposeSpec spec, out string code, out string error)
        {
            spec = null;
            if (obj == null || obj.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Compose specification must be a JSON object.";
                return false;
            }

            string[] allowedTopKeys = new string[]
            {
                "schemaVersion",
                "layout",
                "columns",
                "gapPx",
                "alignment",
                "roundedCornersPx",
                "padding",
                "shadow",
                "background",
                "watermark",
                "aspectRatio",
                "labels",
                "scale",
                "jpegQuality",
                "outputFormat",
                "filenameTemplate"
            };
            if (!EnsureAllowedKeys(obj, allowedTopKeys, "composeSpec", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue verVal = obj.Get("schemaVersion");
            if (verVal == null || verVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Compose specification requires string 'schemaVersion'.";
                return false;
            }
            if (!string.Equals(verVal.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported composeSpec schemaVersion '" + verVal.StringValue + "'. Expected '1.0'.";
                return false;
            }

            JsonValue layoutVal = obj.Get("layout");
            if (layoutVal == null || layoutVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Compose specification requires string 'layout'.";
                return false;
            }
            if (!IsOneOf(layoutVal.StringValue, new string[] { "single", "horizontal", "vertical", "grid" }))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Invalid composeSpec 'layout' value '" + layoutVal.StringValue + "'. Allowed: single, horizontal, vertical, grid.";
                return false;
            }

            ComposeSpec parsed = new ComposeSpec();
            parsed.SchemaVersion = "1.0";
            parsed.Layout = layoutVal.StringValue;

            JsonValue colsVal = obj.Get("columns");
            if (colsVal != null)
            {
                int cols;
                if (!TryGetBoundedInt(colsVal, "columns", 1, 16, out cols, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.Columns = cols;
            }

            JsonValue gapVal = obj.Get("gapPx");
            if (gapVal != null)
            {
                int gap;
                if (!TryGetBoundedInt(gapVal, "gapPx", 0, 512, out gap, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.GapPx = gap;
            }

            JsonValue alignVal = obj.Get("alignment");
            if (alignVal != null)
            {
                if (alignVal.Kind != JsonKind.String || !IsOneOf(alignVal.StringValue, new string[] { "start", "center", "end", "stretch" }))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Property 'alignment' must be one of: start, center, end, stretch.";
                    return false;
                }
                parsed.Alignment = alignVal.StringValue;
            }

            JsonValue cornersVal = obj.Get("roundedCornersPx");
            if (cornersVal != null)
            {
                int corners;
                if (!TryGetBoundedInt(cornersVal, "roundedCornersPx", 0, 256, out corners, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.RoundedCornersPx = corners;
            }

            JsonValue padVal = obj.Get("padding");
            if (padVal != null)
            {
                if (padVal.Kind == JsonKind.Int)
                {
                    int uniformPad;
                    if (!TryGetBoundedInt(padVal, "padding", 0, 512, out uniformPad, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    parsed.PadTop = uniformPad;
                    parsed.PadRight = uniformPad;
                    parsed.PadBottom = uniformPad;
                    parsed.PadLeft = uniformPad;
                }
                else if (padVal.Kind == JsonKind.Object)
                {
                    if (!EnsureAllowedKeys(padVal, new string[] { "top", "right", "bottom", "left" }, "padding", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    int pt, pr, pb, pl;
                    if (!TryGetRequiredBoundedInt(padVal, "top", 0, 512, out pt, out error)
                        || !TryGetRequiredBoundedInt(padVal, "right", 0, 512, out pr, out error)
                        || !TryGetRequiredBoundedInt(padVal, "bottom", 0, 512, out pb, out error)
                        || !TryGetRequiredBoundedInt(padVal, "left", 0, 512, out pl, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    parsed.PadTop = pt;
                    parsed.PadRight = pr;
                    parsed.PadBottom = pb;
                    parsed.PadLeft = pl;
                }
                else
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Property 'padding' must be an integer [0..512] or an object with top, right, bottom, left.";
                    return false;
                }
            }

            JsonValue shadowVal = obj.Get("shadow");
            if (shadowVal != null)
            {
                ComposeShadowSpec shadowSpec;
                if (!TryParseShadow(shadowVal, out shadowSpec, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.Shadow = shadowSpec;
            }

            JsonValue bgVal = obj.Get("background");
            if (bgVal != null)
            {
                ComposeBackgroundSpec bgSpec;
                if (!TryParseBackground(bgVal, out bgSpec, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.Background = bgSpec;
            }

            JsonValue wmVal = obj.Get("watermark");
            if (wmVal != null)
            {
                ComposeWatermarkSpec wmSpec;
                if (!TryParseWatermark(wmVal, out wmSpec, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.Watermark = wmSpec;
            }

            JsonValue arVal = obj.Get("aspectRatio");
            if (arVal != null)
            {
                string arStr;
                if (!TryParseAspectRatio(arVal, out arStr, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.AspectRatio = arStr;
            }

            JsonValue labelsVal = obj.Get("labels");
            if (labelsVal != null)
            {
                ComposeLabelsSpec labelsSpec;
                if (!TryParseLabels(labelsVal, out labelsSpec, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.LabelsSpec = labelsSpec;
                if (labelsSpec != null && labelsSpec.Enabled && labelsSpec.Items != null)
                {
                    parsed.Labels = new List<string>(labelsSpec.Items);
                }
            }

            JsonValue scaleVal = obj.Get("scale");
            if (scaleVal != null)
            {
                double scale;
                if (!scaleVal.AsDouble(out scale) || double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0.0 || scale > 4.0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Property 'scale' must be a finite number in (0.0, 4.0].";
                    return false;
                }
                parsed.Scale = scale;
            }

            JsonValue jqVal = obj.Get("jpegQuality");
            if (jqVal != null)
            {
                int jq;
                if (!TryGetBoundedInt(jqVal, "jpegQuality", 1, 100, out jq, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                parsed.JpegQuality = jq;
            }

            JsonValue fmtVal = obj.Get("outputFormat");
            if (fmtVal != null)
            {
                if (fmtVal.Kind != JsonKind.String || !IsOneOf(fmtVal.StringValue, new string[] { "png", "jpg", "jpeg", "bmp", "gif", "tiff" }))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Property 'outputFormat' must be one of: png, jpg, jpeg, bmp, gif, tiff.";
                    return false;
                }
                parsed.OutputFormat = fmtVal.StringValue;
            }

            JsonValue tmplVal = obj.Get("filenameTemplate");
            if (tmplVal != null)
            {
                if (tmplVal.Kind != JsonKind.String || tmplVal.StringValue.Length < 1 || tmplVal.StringValue.Length > 256)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Property 'filenameTemplate' must be a string between 1 and 256 characters.";
                    return false;
                }
                parsed.FilenameTemplate = tmplVal.StringValue;
            }

            spec = parsed;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool TryParseShadow(JsonValue val, out ComposeShadowSpec shadow, out string error)
        {
            shadow = new ComposeShadowSpec();
            if (val.Kind == JsonKind.Bool)
            {
                shadow.Enabled = val.BoolValue;
                error = null;
                return true;
            }
            if (val.Kind != JsonKind.Object)
            {
                error = "Property 'shadow' must be a boolean or an object.";
                return false;
            }

            string[] allowed = new string[] { "enabled", "blurPx", "offsetX", "offsetY", "color", "opacity" };
            if (!EnsureAllowedKeys(val, allowed, "shadow", out error))
            {
                return false;
            }

            JsonValue enVal = val.Get("enabled");
            if (enVal == null || enVal.Kind != JsonKind.Bool)
            {
                error = "Property 'shadow.enabled' is required and must be a boolean.";
                return false;
            }
            shadow.Enabled = enVal.BoolValue;

            JsonValue blurVal = val.Get("blurPx");
            if (blurVal != null)
            {
                int blur;
                if (!TryGetBoundedInt(blurVal, "shadow.blurPx", 0, 128, out blur, out error))
                {
                    return false;
                }
                shadow.BlurRadiusPx = blur;
            }

            JsonValue oxVal = val.Get("offsetX");
            if (oxVal != null)
            {
                int ox;
                if (!TryGetBoundedInt(oxVal, "shadow.offsetX", -128, 128, out ox, out error))
                {
                    return false;
                }
                shadow.OffsetX = ox;
            }

            JsonValue oyVal = val.Get("offsetY");
            if (oyVal != null)
            {
                int oy;
                if (!TryGetBoundedInt(oyVal, "shadow.offsetY", -128, 128, out oy, out error))
                {
                    return false;
                }
                shadow.OffsetY = oy;
            }

            JsonValue colVal = val.Get("color");
            if (colVal != null)
            {
                if (colVal.Kind != JsonKind.String)
                {
                    error = "Property 'shadow.color' must be a #RRGGBB or #AARRGGBB color string.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(colVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                shadow.ColorHex = colVal.StringValue;
            }

            JsonValue opVal = val.Get("opacity");
            if (opVal != null)
            {
                double op;
                if (!opVal.AsDouble(out op) || double.IsNaN(op) || double.IsInfinity(op) || op < 0.0 || op > 1.0)
                {
                    error = "Property 'shadow.opacity' must be between 0.0 and 1.0.";
                    return false;
                }
                shadow.Opacity = op;
            }

            error = null;
            return true;
        }

        private static bool TryParseBackground(JsonValue val, out ComposeBackgroundSpec bg, out string error)
        {
            bg = new ComposeBackgroundSpec();
            if (val.Kind == JsonKind.String)
            {
                string raw = val.StringValue != null ? val.StringValue.Trim() : "";
                if (string.Equals(raw, "transparent", StringComparison.OrdinalIgnoreCase))
                {
                    bg.Kind = "transparent";
                    error = null;
                    return true;
                }
                if (raw.StartsWith("#", StringComparison.Ordinal))
                {
                    int argb;
                    bool hasAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(raw, out argb, out hasAlpha, out error))
                    {
                        return false;
                    }
                    bg.Kind = "solid";
                    bg.ColorHex = raw;
                    error = null;
                    return true;
                }
                ComposeBackgroundSpec presetFromStr;
                if (ComposeBackgroundSpec.TryFromPreset(raw, out presetFromStr))
                {
                    bg = presetFromStr;
                    error = null;
                    return true;
                }
                error = "Unknown background preset '" + raw + "'. Use a preset name (e.g. displayshot_grape, midnight, sunset, sky, emerald, slate, paper), #RRGGBB, 'transparent', or an object {mode:...}.";
                return false;
            }
            if (val.Kind != JsonKind.Object)
            {
                error = "Property 'background' must be a preset string or JSON object.";
                return false;
            }

            JsonValue modeVal = val.Get("mode");
            JsonValue directPresetVal = val.Get("preset");
            if (modeVal == null && directPresetVal != null && directPresetVal.Kind == JsonKind.String)
            {
                if (!EnsureAllowedKeys(val, new string[] { "preset" }, "background(preset)", out error))
                {
                    return false;
                }
                ComposeBackgroundSpec presetOnly;
                if (!ComposeBackgroundSpec.TryFromPreset(directPresetVal.StringValue, out presetOnly))
                {
                    error = "Unknown background preset '" + directPresetVal.StringValue + "'.";
                    return false;
                }
                bg = presetOnly;
                error = null;
                return true;
            }
            if (modeVal == null || modeVal.Kind != JsonKind.String)
            {
                error = "Property 'background.mode' is required and must be a string (transparent, solid, gradient, or preset).";
                return false;
            }

            string mode = modeVal.StringValue;
            if (string.Equals(mode, "preset", StringComparison.Ordinal))
            {
                if (!EnsureAllowedKeys(val, new string[] { "mode", "preset", "name" }, "background(preset)", out error))
                {
                    return false;
                }
                JsonValue pVal = val.Get("preset") ?? val.Get("name");
                if (pVal == null || pVal.Kind != JsonKind.String || pVal.StringValue.Trim().Length == 0)
                {
                    error = "Preset background requires string 'background.preset'.";
                    return false;
                }
                ComposeBackgroundSpec presetObj;
                if (!ComposeBackgroundSpec.TryFromPreset(pVal.StringValue.Trim(), out presetObj))
                {
                    error = "Unknown background preset '" + pVal.StringValue + "'.";
                    return false;
                }
                bg = presetObj;
                error = null;
                return true;
            }
            if (string.Equals(mode, "transparent", StringComparison.Ordinal))
            {
                if (!EnsureAllowedKeys(val, new string[] { "mode" }, "background(transparent)", out error))
                {
                    return false;
                }
                bg.Kind = "transparent";
                error = null;
                return true;
            }

            if (string.Equals(mode, "solid", StringComparison.Ordinal))
            {
                if (!EnsureAllowedKeys(val, new string[] { "mode", "color" }, "background(solid)", out error))
                {
                    return false;
                }
                JsonValue colVal = val.Get("color");
                if (colVal == null || colVal.Kind != JsonKind.String)
                {
                    error = "Solid background requires string 'background.color'.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(colVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                bg.Kind = "solid";
                bg.ColorHex = colVal.StringValue;
                error = null;
                return true;
            }

            if (string.Equals(mode, "gradient", StringComparison.Ordinal))
            {
                if (!EnsureAllowedKeys(val, new string[] { "mode", "colors", "angleDeg" }, "background(gradient)", out error))
                {
                    return false;
                }
                JsonValue colorsVal = val.Get("colors");
                if (colorsVal == null || colorsVal.Kind != JsonKind.Array)
                {
                    error = "Gradient background requires array 'background.colors'.";
                    return false;
                }
                if (colorsVal.ArrayValue.Count < 2 || colorsVal.ArrayValue.Count > 8)
                {
                    error = "Gradient 'background.colors' must contain between 2 and 8 color stops.";
                    return false;
                }
                bg.Kind = "gradient";
                for (int i = 0; i < colorsVal.ArrayValue.Count; i++)
                {
                    JsonValue stop = colorsVal.ArrayValue[i];
                    if (stop == null || stop.Kind != JsonKind.String)
                    {
                        error = "Gradient color stop at index " + i.ToString(CultureInfo.InvariantCulture) + " must be a color string.";
                        return false;
                    }
                    int argb;
                    bool hasAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(stop.StringValue, out argb, out hasAlpha, out error))
                    {
                        return false;
                    }
                    bg.GradientColorsHex.Add(stop.StringValue);
                }
                bg.GradientStartHex = bg.GradientColorsHex[0];
                bg.GradientEndHex = bg.GradientColorsHex[bg.GradientColorsHex.Count - 1];

                JsonValue angleVal = val.Get("angleDeg");
                if (angleVal != null)
                {
                    double angle;
                    if (!angleVal.AsDouble(out angle) || double.IsNaN(angle) || double.IsInfinity(angle) || angle < 0.0 || angle > 360.0)
                    {
                        error = "Property 'background.angleDeg' must be between 0 and 360.";
                        return false;
                    }
                    bg.GradientAngleDeg = angle;
                }
                else
                {
                    bg.GradientAngleDeg = 135.0;
                }

                error = null;
                return true;
            }

            error = "Invalid 'background.mode' value '" + mode + "'. Allowed: transparent, solid, gradient, preset.";
            return false;
        }

        private static bool TryParseWatermark(JsonValue val, out ComposeWatermarkSpec wm, out string error)
        {
            wm = new ComposeWatermarkSpec();
            if (val.Kind == JsonKind.Null)
            {
                wm.Mode = "none";
                error = null;
                return true;
            }
            if (val.Kind != JsonKind.Object)
            {
                error = "Property 'watermark' must be an object or null.";
                return false;
            }

            string[] allowed = new string[] { "mode", "text", "position", "fontFamily", "fontSizePx", "color", "background", "opacity" };
            if (!EnsureAllowedKeys(val, allowed, "watermark", out error))
            {
                return false;
            }

            JsonValue modeVal = val.Get("mode");
            if (modeVal == null || modeVal.Kind != JsonKind.String)
            {
                error = "Property 'watermark.mode' is required and must be a string.";
                return false;
            }
            if (!IsOneOf(modeVal.StringValue, new string[] { "none", "text", "badge", "tiled" }))
            {
                error = "Invalid 'watermark.mode' value '" + modeVal.StringValue + "'. Allowed: none, text, badge, tiled.";
                return false;
            }
            wm.Mode = modeVal.StringValue;

            JsonValue textVal = val.Get("text");
            if (textVal != null)
            {
                if (textVal.Kind != JsonKind.String || textVal.StringValue.Length > 256)
                {
                    error = "Property 'watermark.text' must be a string with length <= 256.";
                    return false;
                }
                wm.Text = textVal.StringValue;
            }

            JsonValue posVal = val.Get("position");
            if (posVal != null)
            {
                if (posVal.Kind != JsonKind.String || !IsOneOf(posVal.StringValue, new string[] { "top_left", "top_right", "bottom_left", "bottom_right", "center", "tiled" }))
                {
                    error = "Invalid 'watermark.position'. Allowed: top_left, top_right, bottom_left, bottom_right, center, tiled.";
                    return false;
                }
                wm.Position = posVal.StringValue;
            }

            JsonValue ffVal = val.Get("fontFamily");
            if (ffVal != null)
            {
                if (ffVal.Kind != JsonKind.String || ffVal.StringValue.Length < 1 || ffVal.StringValue.Length > 128)
                {
                    error = "Property 'watermark.fontFamily' must be a string between 1 and 128 characters.";
                    return false;
                }
                wm.FontFamily = ffVal.StringValue;
            }

            JsonValue fsVal = val.Get("fontSizePx");
            if (fsVal != null)
            {
                int fs;
                if (!TryGetBoundedInt(fsVal, "watermark.fontSizePx", 6, 256, out fs, out error))
                {
                    return false;
                }
                wm.FontSizePx = fs;
            }

            JsonValue colVal = val.Get("color");
            if (colVal != null)
            {
                if (colVal.Kind != JsonKind.String)
                {
                    error = "Property 'watermark.color' must be a #RRGGBB or #AARRGGBB color string.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(colVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                wm.ColorHex = colVal.StringValue;
            }

            JsonValue bgVal = val.Get("background");
            if (bgVal != null && bgVal.Kind != JsonKind.Null)
            {
                if (bgVal.Kind != JsonKind.String)
                {
                    error = "Property 'watermark.background' must be a color string or null.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(bgVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                wm.BackgroundHex = bgVal.StringValue;
            }

            JsonValue opVal = val.Get("opacity");
            if (opVal != null)
            {
                double op;
                if (!opVal.AsDouble(out op) || double.IsNaN(op) || double.IsInfinity(op) || op < 0.0 || op > 1.0)
                {
                    error = "Property 'watermark.opacity' must be between 0.0 and 1.0.";
                    return false;
                }
                wm.Opacity = op;
            }

            error = null;
            return true;
        }

        private static bool TryParseAspectRatio(JsonValue val, out string aspectRatio, out string error)
        {
            aspectRatio = "auto";
            if (val.Kind == JsonKind.Null)
            {
                error = null;
                return true;
            }
            if (val.Kind == JsonKind.String)
            {
                string raw = val.StringValue;
                if (string.Equals(raw, "auto", StringComparison.Ordinal) || string.Equals(raw, "original", StringComparison.Ordinal))
                {
                    aspectRatio = raw;
                    error = null;
                    return true;
                }
                int rw, rh;
                if (!TryParseRatioPair(raw, out rw, out rh, out error))
                {
                    return false;
                }
                aspectRatio = raw;
                error = null;
                return true;
            }
            if (val.Kind == JsonKind.Object)
            {
                if (!EnsureAllowedKeys(val, new string[] { "width", "height" }, "aspectRatio", out error))
                {
                    return false;
                }
                int rw, rh;
                if (!TryGetRequiredBoundedInt(val, "width", 1, int.MaxValue, out rw, out error)
                    || !TryGetRequiredBoundedInt(val, "height", 1, int.MaxValue, out rh, out error))
                {
                    return false;
                }
                aspectRatio = rw.ToString(CultureInfo.InvariantCulture) + ":" + rh.ToString(CultureInfo.InvariantCulture);
                error = null;
                return true;
            }

            error = "Property 'aspectRatio' must be null, 'auto', 'original', 'W:H', or {width, height}.";
            return false;
        }

        private static bool TryParseLabels(JsonValue val, out ComposeLabelsSpec labels, out string error)
        {
            labels = null;
            if (val.Kind == JsonKind.Null)
            {
                error = null;
                return true;
            }
            if (val.Kind != JsonKind.Object)
            {
                error = "Property 'labels' must be an object or null.";
                return false;
            }

            string[] allowed = new string[] { "enabled", "items", "position", "fontSizePx", "color", "background" };
            if (!EnsureAllowedKeys(val, allowed, "labels", out error))
            {
                return false;
            }

            JsonValue enVal = val.Get("enabled");
            if (enVal == null || enVal.Kind != JsonKind.Bool)
            {
                error = "Property 'labels.enabled' is required and must be a boolean.";
                return false;
            }

            ComposeLabelsSpec parsed = new ComposeLabelsSpec();
            parsed.Enabled = enVal.BoolValue;

            JsonValue itemsVal = val.Get("items");
            if (itemsVal != null)
            {
                if (itemsVal.Kind != JsonKind.Array)
                {
                    error = "Property 'labels.items' must be an array of strings.";
                    return false;
                }
                for (int i = 0; i < itemsVal.ArrayValue.Count; i++)
                {
                    JsonValue item = itemsVal.ArrayValue[i];
                    if (item == null || item.Kind != JsonKind.String || item.StringValue.Length > 256)
                    {
                        error = "Property 'labels.items[" + i.ToString(CultureInfo.InvariantCulture) + "]' must be a string with length <= 256.";
                        return false;
                    }
                    parsed.Items.Add(item.StringValue);
                }
            }

            JsonValue posVal = val.Get("position");
            if (posVal != null)
            {
                if (posVal.Kind != JsonKind.String || !IsOneOf(posVal.StringValue, new string[] { "top", "bottom", "overlay_top_left", "overlay_bottom_left" }))
                {
                    error = "Invalid 'labels.position'. Allowed: top, bottom, overlay_top_left, overlay_bottom_left.";
                    return false;
                }
                parsed.Position = posVal.StringValue;
            }

            JsonValue fsVal = val.Get("fontSizePx");
            if (fsVal != null)
            {
                int fs;
                if (!TryGetBoundedInt(fsVal, "labels.fontSizePx", 6, 128, out fs, out error))
                {
                    return false;
                }
                parsed.FontSizePx = fs;
            }

            JsonValue colVal = val.Get("color");
            if (colVal != null)
            {
                if (colVal.Kind != JsonKind.String)
                {
                    error = "Property 'labels.color' must be a color string.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(colVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                parsed.ColorHex = colVal.StringValue;
            }

            JsonValue bgVal = val.Get("background");
            if (bgVal != null && bgVal.Kind != JsonKind.Null)
            {
                if (bgVal.Kind != JsonKind.String)
                {
                    error = "Property 'labels.background' must be a color string or null.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(bgVal.StringValue, out argb, out hasAlpha, out error))
                {
                    return false;
                }
                parsed.BackgroundHex = bgVal.StringValue;
            }

            labels = parsed;
            error = null;
            return true;
        }

        internal static bool TryParseRatioPair(string raw, out int w, out int h, out string error)
        {
            w = 0;
            h = 0;
            if (string.IsNullOrEmpty(raw))
            {
                error = "Aspect ratio cannot be empty.";
                return false;
            }
            int colon = raw.IndexOf(':');
            if (colon <= 0 || colon == raw.Length - 1 || raw.IndexOf(':', colon + 1) >= 0)
            {
                error = "Aspect ratio '" + raw + "' must be 'auto', 'original', or 'W:H' with positive integers.";
                return false;
            }
            string left = raw.Substring(0, colon);
            string right = raw.Substring(colon + 1);
            if (!IsStrictPositiveDigits(left) || !IsStrictPositiveDigits(right))
            {
                error = "Aspect ratio '" + raw + "' must use positive integers without leading zeros.";
                return false;
            }
            if (!int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out w)
                || !int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out h)
                || w <= 0 || h <= 0)
            {
                error = "Aspect ratio '" + raw + "' values must be positive 32-bit integers.";
                return false;
            }
            error = null;
            return true;
        }

        private static bool IsStrictPositiveDigits(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] < '1' || s[0] > '9')
            {
                return false;
            }
            for (int i = 1; i < s.Length; i++)
            {
                if (s[i] < '0' || s[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsOneOf(string val, string[] allowed)
        {
            for (int i = 0; i < allowed.Length; i++)
            {
                if (string.Equals(val, allowed[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool EnsureAllowedKeys(JsonValue obj, string[] allowedKeys, string context, out string error)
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
                    error = "Unknown property '" + key + "' in " + context + ".";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool TryGetRequiredBoundedInt(JsonValue obj, string key, int min, int max, out int value, out string error)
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

        private static bool TryGetBoundedInt(JsonValue val, string name, int min, int max, out int value, out string error)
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
    }

    public sealed class ComposeResult : IDisposable
    {
        public Bitmap Image;
        public int OutputWidthPx;
        public int OutputHeightPx;
        public List<SourceToOutputTransform> InputTransforms;
        public List<string> Warnings;
        public string CompositorOrderSummary;

        public ComposeResult()
        {
            InputTransforms = new List<SourceToOutputTransform>();
            Warnings = new List<string>();
        }

        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
        }
    }

    public static class BeautifyComposeEngine
    {
        public const int MaxCollageInputs = 64;
        public const string WatermarkNonRedactionWarning = "Watermark is cosmetic only and is not secure redaction.";
        public const string PipelineOrderSummary = "rounded_corners -> panel_layout -> aspect_framing_and_padding -> background_fill -> drop_shadow -> panel_composite_and_labels -> watermark -> explicit_scale";

        private sealed class LayoutPlan
        {
            public List<Rectangle> PanelRects;
            public int ContentWidth;
            public int ContentHeight;
            public int TopLabelBandPx;
            public int BottomLabelBandPx;
            public int BaseWidth;
            public int BaseHeight;
            public int FramedWidth;
            public int FramedHeight;
            public int OutputWidth;
            public int OutputHeight;
            public List<string> ActiveLabels;
            public string LabelPosition;
            public int LabelFontSizePx;
            public string LabelColorHex;
            public string LabelBackgroundHex;
        }

        public static bool TryComputeOutputDimensions(
            IList<Size> inputSizes,
            ComposeSpec spec,
            out int outW,
            out int outH,
            out string code,
            out string error)
        {
            outW = 0;
            outH = 0;
            LayoutPlan plan;
            if (!TryBuildLayoutPlan(inputSizes, spec, out plan, out code, out error))
            {
                return false;
            }
            outW = plan.OutputWidth;
            outH = plan.OutputHeight;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool TryCompose(
            IList<Bitmap> inputs,
            ComposeSpec spec,
            out ComposeResult result,
            out string code,
            out string error)
        {
            result = null;

            if (inputs == null || inputs.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Compose requires at least 1 input bitmap.";
                return false;
            }

            List<Size> sizes = new List<Size>(inputs.Count);
            for (int i = 0; i < inputs.Count; i++)
            {
                Bitmap bmp = inputs[i];
                if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Input bitmap at index " + i.ToString(CultureInfo.InvariantCulture) + " is null or has non-positive dimensions.";
                    return false;
                }
                sizes.Add(new Size(bmp.Width, bmp.Height));
            }

            ComposeSpec effectiveSpec = spec ?? new ComposeSpec();

            ComposeBackgroundSpec resolvedBg;
            if (!TryResolveBackground(effectiveSpec.Background, out resolvedBg, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            LayoutPlan plan;
            if (!TryBuildLayoutPlan(sizes, effectiveSpec, out plan, out code, out error))
            {
                return false;
            }

            List<string> warnings = new List<string>();
            bool isOpaqueOutput = IsOpaqueOutputFormat(effectiveSpec.OutputFormat);
            string normFormat = string.IsNullOrEmpty(effectiveSpec.OutputFormat)
                ? "png"
                : effectiveSpec.OutputFormat.Trim().ToLowerInvariant();

            // Stage 1: Rounded-corner alpha mask per panel (preserving alpha cleanly)
            List<Bitmap> preparedPanels = new List<Bitmap>(inputs.Count);
            List<Bitmap> ownedPanels = new List<Bitmap>(inputs.Count);
            Bitmap workingCanvas = null;
            Bitmap finalCanvas = null;

            try
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (effectiveSpec.RoundedCornersPx <= 0 && inputs[i].PixelFormat == PixelFormat.Format32bppArgb)
                    {
                        preparedPanels.Add(inputs[i]);
                    }
                    else
                    {
                        Bitmap clean = ImageFileCodec.CloneClean32bppArgb(inputs[i]);
                        ownedPanels.Add(clean);
                        if (effectiveSpec.RoundedCornersPx > 0)
                        {
                            ApplyRoundedCornerMaskLockBits(clean, effectiveSpec.RoundedCornersPx);
                        }
                        preparedPanels.Add(clean);
                    }
                }

                // Allocate unscaled working canvas (framedWidth x framedHeight)
                workingCanvas = new Bitmap(plan.FramedWidth, plan.FramedHeight, PixelFormat.Format32bppArgb);

                // Stage 4: Fast LockBits background fill (avoids GDI+ LinearGradientBrush CPU bottleneck)
                FillCanvasBackgroundLockBits(workingCanvas, resolvedBg, isOpaqueOutput, normFormat, warnings);

                // Stage 5: Drop shadow (separable Gaussian blur of panel alpha mask, never clipped)
                if (effectiveSpec.Shadow != null && effectiveSpec.Shadow.Enabled)
                {
                    RenderUnclippedDropShadow(workingCanvas, preparedPanels, plan.PanelRects, effectiveSpec.Shadow);
                }

                // Stage 6: Composite rounded panels + optional per-panel labels + watermark
                bool hasWatermark = effectiveSpec.Watermark != null && !string.IsNullOrEmpty(effectiveSpec.Watermark.Mode)
                    && !string.Equals(effectiveSpec.Watermark.Mode, "none", StringComparison.Ordinal);
                bool needGraphics = (plan.ActiveLabels != null) || hasWatermark;
                if (!needGraphics)
                {
                    for (int i = 0; i < preparedPanels.Count; i++)
                    {
                        Rectangle dr = plan.PanelRects[i];
                        Bitmap pnl = preparedPanels[i];
                        if (dr.Width != pnl.Width || dr.Height != pnl.Height)
                        {
                            needGraphics = true;
                            break;
                        }
                    }
                }

                if (!needGraphics)
                {
                    for (int i = 0; i < preparedPanels.Count; i++)
                    {
                        Rectangle destRect = plan.PanelRects[i];
                        CompositeSourceOver1To1LockBits(workingCanvas, preparedPanels[i], destRect.X, destRect.Y);
                    }
                }
                else
                {
                    using (Graphics g = Graphics.FromImage(workingCanvas))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                        for (int i = 0; i < preparedPanels.Count; i++)
                        {
                            Rectangle destRect = plan.PanelRects[i];
                            Bitmap panel = preparedPanels[i];
                            if (destRect.Width == panel.Width && destRect.Height == panel.Height)
                            {
                                g.Flush();
                                CompositeSourceOver1To1LockBits(workingCanvas, panel, destRect.X, destRect.Y);
                            }
                            else
                            {
                                g.CompositingMode = CompositingMode.SourceOver;
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.DrawImage(panel, destRect, 0, 0, panel.Width, panel.Height, GraphicsUnit.Pixel);
                            }

                            if (plan.ActiveLabels != null && i < plan.ActiveLabels.Count && !string.IsNullOrEmpty(plan.ActiveLabels[i]))
                            {
                                DrawPanelLabel(g, plan, destRect, plan.ActiveLabels[i], resolvedBg);
                            }
                        }

                        // Stage 7: Watermark (never treated as redaction)
                        if (hasWatermark)
                        {
                            RenderWatermark(g, plan.FramedWidth, plan.FramedHeight, effectiveSpec.Watermark, warnings);
                        }

                        g.Flush();
                    }
                }

                // Stage 8: Explicit Scale (only resamples when scale != 1.0)
                bool isIdentityScale = Math.Abs(effectiveSpec.Scale - 1.0) <= 1e-6;
                if (isIdentityScale)
                {
                    finalCanvas = workingCanvas;
                    workingCanvas = null;
                }
                else
                {
                    finalCanvas = new Bitmap(plan.OutputWidth, plan.OutputHeight, PixelFormat.Format32bppArgb);
                    using (Graphics sg = Graphics.FromImage(finalCanvas))
                    {
                        sg.CompositingMode = CompositingMode.SourceCopy;
                        sg.CompositingQuality = CompositingQuality.HighQuality;
                        sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        sg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        sg.SmoothingMode = SmoothingMode.HighQuality;
                        sg.DrawImage(
                            workingCanvas,
                            new Rectangle(0, 0, plan.OutputWidth, plan.OutputHeight),
                            0,
                            0,
                            plan.FramedWidth,
                            plan.FramedHeight,
                            GraphicsUnit.Pixel);
                    }
                }

                double scaleXOut = isIdentityScale ? 1.0 : ((double)plan.OutputWidth / (double)plan.FramedWidth);
                double scaleYOut = isIdentityScale ? 1.0 : ((double)plan.OutputHeight / (double)plan.FramedHeight);

                List<SourceToOutputTransform> transforms = new List<SourceToOutputTransform>(inputs.Count);
                for (int i = 0; i < inputs.Count; i++)
                {
                    Rectangle r = plan.PanelRects[i];
                    Size srcSize = sizes[i];
                    double panelScaleX = (double)r.Width / (double)srcSize.Width;
                    double panelScaleY = (double)r.Height / (double)srcSize.Height;

                    SourceToOutputTransform tr = new SourceToOutputTransform(
                        r.X * scaleXOut,
                        r.Y * scaleYOut,
                        panelScaleX * scaleXOut,
                        panelScaleY * scaleYOut,
                        srcSize.Width,
                        srcSize.Height,
                        plan.OutputWidth,
                        plan.OutputHeight);
                    transforms.Add(tr);
                }

                ComposeResult res = new ComposeResult();
                res.Image = finalCanvas;
                finalCanvas = null;
                res.OutputWidthPx = plan.OutputWidth;
                res.OutputHeightPx = plan.OutputHeight;
                res.InputTransforms = transforms;
                res.Warnings = warnings;
                res.CompositorOrderSummary = PipelineOrderSummary;

                result = res;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            finally
            {
                for (int i = 0; i < ownedPanels.Count; i++)
                {
                    if (ownedPanels[i] != null)
                    {
                        ownedPanels[i].Dispose();
                    }
                }
                if (workingCanvas != null)
                {
                    workingCanvas.Dispose();
                }
                if (finalCanvas != null)
                {
                    finalCanvas.Dispose();
                }
            }
        }

        private static bool TryBuildLayoutPlan(
            IList<Size> inputSizes,
            ComposeSpec spec,
            out LayoutPlan plan,
            out string code,
            out string error)
        {
            plan = null;

            if (spec == null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Compose specification cannot be null.";
                return false;
            }

            if (inputSizes == null || inputSizes.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "At least one input image is required.";
                return false;
            }

            string layout = string.IsNullOrEmpty(spec.Layout) ? "single" : spec.Layout;
            if (string.Equals(layout, "single", StringComparison.Ordinal))
            {
                if (inputSizes.Count != 1)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Layout 'single' requires exactly 1 input image (got " + inputSizes.Count.ToString(CultureInfo.InvariantCulture) + ").";
                    return false;
                }
            }
            else if (string.Equals(layout, "horizontal", StringComparison.Ordinal)
                || string.Equals(layout, "vertical", StringComparison.Ordinal)
                || string.Equals(layout, "grid", StringComparison.Ordinal))
            {
                if (inputSizes.Count < 1 || inputSizes.Count > MaxCollageInputs)
                {
                    code = inputSizes.Count > MaxCollageInputs ? ErrorCodes.LIMIT_EXCEEDED : ErrorCodes.INVALID_ARGUMENT;
                    error = "Layout '" + layout + "' supports between 1 and " + MaxCollageInputs.ToString(CultureInfo.InvariantCulture) + " inputs.";
                    return false;
                }
            }
            else
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Unsupported layout '" + layout + "'.";
                return false;
            }

            for (int i = 0; i < inputSizes.Count; i++)
            {
                if (inputSizes[i].Width <= 0 || inputSizes[i].Height <= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Input image at index " + i.ToString(CultureInfo.InvariantCulture) + " has non-positive dimensions.";
                    return false;
                }
            }

            if (spec.Columns < 1 || spec.Columns > 16)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Columns must be between 1 and 16.";
                return false;
            }
            if (spec.GapPx < 0 || spec.GapPx > 512)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "GapPx must be between 0 and 512.";
                return false;
            }

            string alignment = string.IsNullOrEmpty(spec.Alignment) ? "center" : spec.Alignment;
            if (!string.Equals(alignment, "start", StringComparison.Ordinal)
                && !string.Equals(alignment, "center", StringComparison.Ordinal)
                && !string.Equals(alignment, "end", StringComparison.Ordinal)
                && !string.Equals(alignment, "stretch", StringComparison.Ordinal))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Alignment must be 'start', 'center', 'end', or 'stretch'.";
                return false;
            }

            if (spec.RoundedCornersPx < 0 || spec.RoundedCornersPx > 256)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "RoundedCornersPx must be between 0 and 256.";
                return false;
            }
            if (spec.PadTop < 0 || spec.PadTop > 512
                || spec.PadRight < 0 || spec.PadRight > 512
                || spec.PadBottom < 0 || spec.PadBottom > 512
                || spec.PadLeft < 0 || spec.PadLeft > 512)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Padding values must be between 0 and 512.";
                return false;
            }

            if (double.IsNaN(spec.Scale) || double.IsInfinity(spec.Scale) || spec.Scale <= 0.0 || spec.Scale > 4.0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Scale must be a finite number in (0.0, 4.0].";
                return false;
            }
            if (spec.JpegQuality < 1 || spec.JpegQuality > 100)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "JpegQuality must be between 1 and 100.";
                return false;
            }

            if (spec.Shadow != null && spec.Shadow.Enabled)
            {
                if (spec.Shadow.BlurRadiusPx < 0 || spec.Shadow.BlurRadiusPx > 128)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Shadow BlurRadiusPx must be between 0 and 128.";
                    return false;
                }
                if (spec.Shadow.OffsetX < -128 || spec.Shadow.OffsetX > 128
                    || spec.Shadow.OffsetY < -128 || spec.Shadow.OffsetY > 128)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Shadow offsets must be between -128 and 128.";
                    return false;
                }
                if (double.IsNaN(spec.Shadow.Opacity) || double.IsInfinity(spec.Shadow.Opacity)
                    || spec.Shadow.Opacity < 0.0 || spec.Shadow.Opacity > 1.0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Shadow opacity must be between 0.0 and 1.0.";
                    return false;
                }
                if (!string.IsNullOrEmpty(spec.Shadow.ColorHex))
                {
                    int dummyArgb;
                    bool dummyAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(spec.Shadow.ColorHex, out dummyArgb, out dummyAlpha, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                }
            }

            if (spec.Watermark != null && !string.IsNullOrEmpty(spec.Watermark.Mode)
                && !string.Equals(spec.Watermark.Mode, "none", StringComparison.Ordinal))
            {
                if (!string.Equals(spec.Watermark.Mode, "text", StringComparison.Ordinal)
                    && !string.Equals(spec.Watermark.Mode, "badge", StringComparison.Ordinal)
                    && !string.Equals(spec.Watermark.Mode, "tiled", StringComparison.Ordinal))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Watermark mode must be 'none', 'text', 'badge', or 'tiled'.";
                    return false;
                }
                if (string.IsNullOrEmpty(spec.Watermark.Text))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Watermark text cannot be empty when watermark mode is '" + spec.Watermark.Mode + "'.";
                    return false;
                }
                if (spec.Watermark.FontSizePx < 6 || spec.Watermark.FontSizePx > 256)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Watermark FontSizePx must be between 6 and 256.";
                    return false;
                }
                if (double.IsNaN(spec.Watermark.Opacity) || double.IsInfinity(spec.Watermark.Opacity)
                    || spec.Watermark.Opacity < 0.0 || spec.Watermark.Opacity > 1.0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Watermark opacity must be between 0.0 and 1.0.";
                    return false;
                }
                if (!string.IsNullOrEmpty(spec.Watermark.ColorHex))
                {
                    int dummyArgb;
                    bool dummyAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(spec.Watermark.ColorHex, out dummyArgb, out dummyAlpha, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                }
                if (!string.IsNullOrEmpty(spec.Watermark.BackgroundHex))
                {
                    int dummyArgb;
                    bool dummyAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(spec.Watermark.BackgroundHex, out dummyArgb, out dummyAlpha, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                }
            }

            // Resolve active labels
            List<string> activeLabels = null;
            string labelPos = "bottom";
            int labelFontSize = 14;
            string labelColorHex = null;
            string labelBgHex = null;

            if (spec.LabelsSpec != null)
            {
                if (spec.LabelsSpec.Enabled)
                {
                    activeLabels = (spec.Labels != null && spec.Labels.Count > 0) ? spec.Labels : spec.LabelsSpec.Items;
                    labelPos = string.IsNullOrEmpty(spec.LabelsSpec.Position) ? "bottom" : spec.LabelsSpec.Position;
                    labelFontSize = spec.LabelsSpec.FontSizePx >= 6 ? spec.LabelsSpec.FontSizePx : 14;
                    labelColorHex = spec.LabelsSpec.ColorHex;
                    labelBgHex = spec.LabelsSpec.BackgroundHex;
                }
            }
            else if (spec.Labels != null && spec.Labels.Count > 0)
            {
                activeLabels = spec.Labels;
            }

            bool hasAnyNonEmptyLabel = false;
            if (activeLabels != null)
            {
                int checkCount = Math.Min(activeLabels.Count, inputSizes.Count);
                for (int i = 0; i < checkCount; i++)
                {
                    if (!string.IsNullOrEmpty(activeLabels[i]))
                    {
                        hasAnyNonEmptyLabel = true;
                        break;
                    }
                }
            }

            int topLabelBand = 0;
            int bottomLabelBand = 0;
            if (hasAnyNonEmptyLabel)
            {
                int band = Math.Max(22, labelFontSize + 12);
                if (string.Equals(labelPos, "top", StringComparison.Ordinal))
                {
                    topLabelBand = band;
                }
                else if (string.Equals(labelPos, "bottom", StringComparison.Ordinal))
                {
                    bottomLabelBand = band;
                }
            }

            // Compute panel layout in content-local space
            List<Rectangle> localRects = new List<Rectangle>(inputSizes.Count);
            long contentW = 0L;
            long contentH = 0L;

            if (string.Equals(layout, "single", StringComparison.Ordinal))
            {
                Size s = inputSizes[0];
                localRects.Add(new Rectangle(0, topLabelBand, s.Width, s.Height));
                contentW = s.Width;
                contentH = (long)s.Height + topLabelBand + bottomLabelBand;
            }
            else if (string.Equals(layout, "horizontal", StringComparison.Ordinal))
            {
                int maxH = 0;
                for (int i = 0; i < inputSizes.Count; i++)
                {
                    if (inputSizes[i].Height > maxH) maxH = inputSizes[i].Height;
                }

                long curX = 0L;
                for (int i = 0; i < inputSizes.Count; i++)
                {
                    int pw = inputSizes[i].Width;
                    int ph = string.Equals(alignment, "stretch", StringComparison.Ordinal) ? maxH : inputSizes[i].Height;
                    int py;
                    if (string.Equals(alignment, "start", StringComparison.Ordinal) || string.Equals(alignment, "stretch", StringComparison.Ordinal))
                    {
                        py = topLabelBand;
                    }
                    else if (string.Equals(alignment, "end", StringComparison.Ordinal))
                    {
                        py = topLabelBand + (maxH - ph);
                    }
                    else
                    {
                        py = topLabelBand + (maxH - ph) / 2;
                    }

                    if (curX > int.MaxValue)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Horizontal layout width overflows 32-bit integer bounds.";
                        return false;
                    }
                    localRects.Add(new Rectangle((int)curX, py, pw, ph));
                    curX += pw;
                    if (i < inputSizes.Count - 1)
                    {
                        curX += spec.GapPx;
                    }
                }
                contentW = curX;
                contentH = (long)maxH + topLabelBand + bottomLabelBand;
            }
            else if (string.Equals(layout, "vertical", StringComparison.Ordinal))
            {
                int maxW = 0;
                for (int i = 0; i < inputSizes.Count; i++)
                {
                    if (inputSizes[i].Width > maxW) maxW = inputSizes[i].Width;
                }

                long curY = 0L;
                for (int i = 0; i < inputSizes.Count; i++)
                {
                    int pw = string.Equals(alignment, "stretch", StringComparison.Ordinal) ? maxW : inputSizes[i].Width;
                    int ph = inputSizes[i].Height;
                    int px;
                    if (string.Equals(alignment, "start", StringComparison.Ordinal) || string.Equals(alignment, "stretch", StringComparison.Ordinal))
                    {
                        px = 0;
                    }
                    else if (string.Equals(alignment, "end", StringComparison.Ordinal))
                    {
                        px = maxW - pw;
                    }
                    else
                    {
                        px = (maxW - pw) / 2;
                    }

                    long panelY = curY + topLabelBand;
                    if (panelY > int.MaxValue)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Vertical layout height overflows 32-bit integer bounds.";
                        return false;
                    }
                    localRects.Add(new Rectangle(px, (int)panelY, pw, ph));
                    curY += (long)topLabelBand + ph + bottomLabelBand;
                    if (i < inputSizes.Count - 1)
                    {
                        curY += spec.GapPx;
                    }
                }
                contentW = maxW;
                contentH = curY;
            }
            else // grid
            {
                int effCols = Math.Min(spec.Columns, inputSizes.Count);
                int rows = (inputSizes.Count + effCols - 1) / effCols;
                int[] colWidths = new int[effCols];
                int[] rowHeights = new int[rows];

                for (int i = 0; i < inputSizes.Count; i++)
                {
                    int r = i / effCols;
                    int c = i % effCols;
                    if (inputSizes[i].Width > colWidths[c]) colWidths[c] = inputSizes[i].Width;
                    if (inputSizes[i].Height > rowHeights[r]) rowHeights[r] = inputSizes[i].Height;
                }

                long[] colX = new long[effCols];
                long curX = 0L;
                for (int c = 0; c < effCols; c++)
                {
                    colX[c] = curX;
                    curX += colWidths[c];
                    if (c < effCols - 1) curX += spec.GapPx;
                }

                long[] rowY = new long[rows];
                long curY = 0L;
                for (int r = 0; r < rows; r++)
                {
                    rowY[r] = curY;
                    curY += (long)topLabelBand + rowHeights[r] + bottomLabelBand;
                    if (r < rows - 1) curY += spec.GapPx;
                }

                for (int i = 0; i < inputSizes.Count; i++)
                {
                    int r = i / effCols;
                    int c = i % effCols;
                    int cw = colWidths[c];
                    int rh = rowHeights[r];
                    int pw = string.Equals(alignment, "stretch", StringComparison.Ordinal) ? cw : inputSizes[i].Width;
                    int ph = string.Equals(alignment, "stretch", StringComparison.Ordinal) ? rh : inputSizes[i].Height;

                    int dx;
                    int dy;
                    if (string.Equals(alignment, "start", StringComparison.Ordinal) || string.Equals(alignment, "stretch", StringComparison.Ordinal))
                    {
                        dx = 0;
                        dy = 0;
                    }
                    else if (string.Equals(alignment, "end", StringComparison.Ordinal))
                    {
                        dx = cw - pw;
                        dy = rh - ph;
                    }
                    else
                    {
                        dx = (cw - pw) / 2;
                        dy = (rh - ph) / 2;
                    }

                    long px = colX[c] + dx;
                    long py = rowY[r] + topLabelBand + dy;
                    if (px > int.MaxValue || py > int.MaxValue)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Grid layout dimensions overflow 32-bit integer bounds.";
                        return false;
                    }
                    localRects.Add(new Rectangle((int)px, (int)py, pw, ph));
                }

                contentW = curX;
                contentH = curY;
            }

            // Compute unclipped drop-shadow margin + padding
            int shadowLeft = 0;
            int shadowRight = 0;
            int shadowTop = 0;
            int shadowBottom = 0;
            if (spec.Shadow != null && spec.Shadow.Enabled)
            {
                int blurExtent = spec.Shadow.BlurRadiusPx;
                shadowLeft = Math.Max(0, blurExtent - spec.Shadow.OffsetX);
                shadowRight = Math.Max(0, blurExtent + spec.Shadow.OffsetX);
                shadowTop = Math.Max(0, blurExtent - spec.Shadow.OffsetY);
                shadowBottom = Math.Max(0, blurExtent + spec.Shadow.OffsetY);
            }

            int marginLeft = Math.Max(spec.PadLeft, shadowLeft);
            int marginRight = Math.Max(spec.PadRight, shadowRight);
            int marginTop = Math.Max(spec.PadTop, shadowTop);
            int marginBottom = Math.Max(spec.PadBottom, shadowBottom);

            long baseW = marginLeft + contentW + marginRight;
            long baseH = marginTop + contentH + marginBottom;

            // AspectRatio framing without distortion
            long framedW = baseW;
            long framedH = baseH;
            string ar = string.IsNullOrEmpty(spec.AspectRatio) ? "auto" : spec.AspectRatio.Trim();
            if (!string.Equals(ar, "auto", StringComparison.Ordinal))
            {
                int ratioW;
                int ratioH;
                if (string.Equals(ar, "original", StringComparison.Ordinal))
                {
                    if (inputSizes.Count == 1)
                    {
                        ratioW = inputSizes[0].Width;
                        ratioH = inputSizes[0].Height;
                    }
                    else
                    {
                        ratioW = (int)Math.Min(int.MaxValue, Math.Max(1L, contentW));
                        ratioH = (int)Math.Min(int.MaxValue, Math.Max(1L, contentH));
                    }
                }
                else
                {
                    if (!ComposeSpec.TryParseRatioPair(ar, out ratioW, out ratioH, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                }

                long g = Gcd(ratioW, ratioH);
                long rw = ratioW / g;
                long rh = ratioH / g;

                long kx = (baseW + rw - 1L) / rw;
                long ky = (baseH + rh - 1L) / rh;
                long k = Math.Max(kx, ky);

                try
                {
                    checked
                    {
                        framedW = k * rw;
                        framedH = k * rh;
                    }
                }
                catch (OverflowException)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Aspect ratio expansion overflowed 64-bit integer bounds.";
                    return false;
                }
            }

            if (framedW > int.MaxValue || framedH > int.MaxValue)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Working canvas dimensions exceed 32-bit integer limits.";
                return false;
            }

            // Check working canvas pixel/byte budget BEFORE allocation
            long dummyPixels;
            long dummyBytes;
            if (!GeometryMath.TryComputePixelBytes(
                (int)framedW,
                (int)framedH,
                4,
                ResourceBudgets.MaxDecodedPixels,
                ResourceBudgets.MaxDecodedBytes,
                out dummyPixels,
                out dummyBytes,
                out error))
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                return false;
            }

            // Compute final scaled dimensions & check budget BEFORE allocation
            bool isIdentityScale = Math.Abs(spec.Scale - 1.0) <= 1e-6;
            long outWLong = isIdentityScale ? framedW : Math.Max(1L, (long)Math.Round(framedW * spec.Scale));
            long outHLong = isIdentityScale ? framedH : Math.Max(1L, (long)Math.Round(framedH * spec.Scale));

            if (outWLong > int.MaxValue || outHLong > int.MaxValue)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Scaled output dimensions exceed 32-bit integer limits.";
                return false;
            }

            if (!GeometryMath.TryComputePixelBytes(
                (int)outWLong,
                (int)outHLong,
                4,
                ResourceBudgets.MaxDecodedPixels,
                ResourceBudgets.MaxDecodedBytes,
                out dummyPixels,
                out dummyBytes,
                out error))
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                return false;
            }

            long aspectOffsetX = (framedW - baseW) / 2L;
            long aspectOffsetY = (framedH - baseH) / 2L;
            long totalShiftX = aspectOffsetX + marginLeft;
            long totalShiftY = aspectOffsetY + marginTop;

            List<Rectangle> canvasRects = new List<Rectangle>(localRects.Count);
            for (int i = 0; i < localRects.Count; i++)
            {
                Rectangle lr = localRects[i];
                canvasRects.Add(new Rectangle(
                    (int)(lr.X + totalShiftX),
                    (int)(lr.Y + totalShiftY),
                    lr.Width,
                    lr.Height));
            }

            LayoutPlan built = new LayoutPlan();
            built.PanelRects = canvasRects;
            built.ContentWidth = (int)contentW;
            built.ContentHeight = (int)contentH;
            built.TopLabelBandPx = topLabelBand;
            built.BottomLabelBandPx = bottomLabelBand;
            built.BaseWidth = (int)baseW;
            built.BaseHeight = (int)baseH;
            built.FramedWidth = (int)framedW;
            built.FramedHeight = (int)framedH;
            built.OutputWidth = (int)outWLong;
            built.OutputHeight = (int)outHLong;
            built.ActiveLabels = hasAnyNonEmptyLabel ? activeLabels : null;
            built.LabelPosition = labelPos;
            built.LabelFontSizePx = labelFontSize;
            built.LabelColorHex = labelColorHex;
            built.LabelBackgroundHex = labelBgHex;

            plan = built;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool TryResolveBackground(
            ComposeBackgroundSpec bg,
            out ComposeBackgroundSpec resolved,
            out string error)
        {
            if (bg == null)
            {
                resolved = new ComposeBackgroundSpec();
                error = null;
                return true;
            }

            // If PresetName is specified and Kind is transparent/unset without explicit colors, apply preset
            if (!string.IsNullOrEmpty(bg.PresetName)
                && (string.IsNullOrEmpty(bg.Kind) || string.Equals(bg.Kind, "transparent", StringComparison.Ordinal))
                && string.IsNullOrEmpty(bg.ColorHex)
                && string.IsNullOrEmpty(bg.GradientStartHex)
                && (bg.GradientColorsHex == null || bg.GradientColorsHex.Count == 0))
            {
                ComposeBackgroundSpec preset;
                if (!ComposeBackgroundSpec.TryFromPreset(bg.PresetName, out preset))
                {
                    resolved = null;
                    error = "Unknown background preset '" + bg.PresetName + "'.";
                    return false;
                }
                resolved = preset;
                error = null;
                return true;
            }

            string kind = string.IsNullOrEmpty(bg.Kind) ? "transparent" : bg.Kind;
            ComposeBackgroundSpec copy = new ComposeBackgroundSpec();
            copy.Kind = kind;
            copy.PresetName = bg.PresetName;
            copy.GradientAngleDeg = bg.GradientAngleDeg;

            if (string.Equals(kind, "transparent", StringComparison.Ordinal))
            {
                resolved = copy;
                error = null;
                return true;
            }

            if (string.Equals(kind, "solid", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(bg.ColorHex))
                {
                    resolved = null;
                    error = "Solid background requires ColorHex.";
                    return false;
                }
                int argb;
                bool hasAlpha;
                if (!AnnotationPlanParser.ParseColorHex(bg.ColorHex, out argb, out hasAlpha, out error))
                {
                    resolved = null;
                    return false;
                }
                copy.ColorHex = bg.ColorHex;
                resolved = copy;
                error = null;
                return true;
            }

            if (string.Equals(kind, "gradient", StringComparison.Ordinal))
            {
                if (double.IsNaN(bg.GradientAngleDeg) || double.IsInfinity(bg.GradientAngleDeg)
                    || bg.GradientAngleDeg < 0.0 || bg.GradientAngleDeg > 360.0)
                {
                    resolved = null;
                    error = "GradientAngleDeg must be between 0 and 360.";
                    return false;
                }

                List<string> stops = new List<string>();
                if (bg.GradientColorsHex != null && bg.GradientColorsHex.Count >= 2)
                {
                    for (int i = 0; i < bg.GradientColorsHex.Count; i++)
                    {
                        stops.Add(bg.GradientColorsHex[i]);
                    }
                }
                else
                {
                    if (string.IsNullOrEmpty(bg.GradientStartHex) || string.IsNullOrEmpty(bg.GradientEndHex))
                    {
                        resolved = null;
                        error = "Gradient background requires GradientColorsHex (2..8 stops) or GradientStartHex and GradientEndHex.";
                        return false;
                    }
                    stops.Add(bg.GradientStartHex);
                    stops.Add(bg.GradientEndHex);
                }

                if (stops.Count < 2 || stops.Count > 8)
                {
                    resolved = null;
                    error = "Gradient background must have between 2 and 8 color stops.";
                    return false;
                }

                for (int i = 0; i < stops.Count; i++)
                {
                    int argb;
                    bool hasAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(stops[i], out argb, out hasAlpha, out error))
                    {
                        resolved = null;
                        return false;
                    }
                }

                copy.GradientColorsHex = stops;
                copy.GradientStartHex = stops[0];
                copy.GradientEndHex = stops[stops.Count - 1];
                resolved = copy;
                error = null;
                return true;
            }

            resolved = null;
            error = "Unsupported background kind '" + kind + "'.";
            return false;
        }

        private static bool IsOpaqueOutputFormat(string format)
        {
            if (string.IsNullOrEmpty(format))
            {
                return false;
            }
            string norm = format.Trim().ToLowerInvariant();
            return string.Equals(norm, "jpeg", StringComparison.Ordinal)
                || string.Equals(norm, "jpg", StringComparison.Ordinal)
                || string.Equals(norm, "bmp", StringComparison.Ordinal);
        }

        private static void FillSolidLockBits(Bitmap canvas, byte b, byte g, byte r, byte a)
        {
            int w = canvas.Width;
            int h = canvas.Height;
            int rowBytes = w * 4;
            int stripRows = Math.Min(16, h);
            byte[] strip = new byte[stripRows * rowBytes];

            if (b != 0 || g != 0 || r != 0 || a != 0)
            {
                strip[0] = b; strip[1] = g; strip[2] = r; strip[3] = a;
                int filled = 4;
                while (filled < rowBytes)
                {
                    int copy = Math.Min(filled, rowBytes - filled);
                    Buffer.BlockCopy(strip, 0, strip, filled, copy);
                    filled += copy;
                }
                for (int ry = 1; ry < stripRows; ry++)
                {
                    Buffer.BlockCopy(strip, 0, strip, ry * rowBytes, rowBytes);
                }
            }

            BitmapData bd = canvas.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rawStride = bd.Stride;
                long basePtr = bd.Scan0.ToInt64();
                bool contiguous = rawStride > 0 && rawStride == rowBytes;
                for (int y0 = 0; y0 < h; y0 += stripRows)
                {
                    int rows = Math.Min(stripRows, h - y0);
                    if (contiguous)
                    {
                        Marshal.Copy(strip, 0, new IntPtr(basePtr + (long)y0 * rawStride), rows * rowBytes);
                    }
                    else
                    {
                        for (int ry = 0; ry < rows; ry++)
                        {
                            Marshal.Copy(strip, ry * rowBytes, new IntPtr(basePtr + (long)(y0 + ry) * rawStride), rowBytes);
                        }
                    }
                }
            }
            finally
            {
                canvas.UnlockBits(bd);
            }
        }

        private static void FillCanvasBackgroundLockBits(
            Bitmap canvas,
            ComposeBackgroundSpec bg,
            bool isOpaqueOutput,
            string normFormat,
            List<string> warnings)
        {
            int w = canvas.Width;
            int h = canvas.Height;

            if (string.Equals(bg.Kind, "transparent", StringComparison.Ordinal))
            {
                if (isOpaqueOutput)
                {
                    FillSolidLockBits(canvas, 255, 255, 255, 255);
                    AddUniqueWarning(
                        warnings,
                        "Transparent background was flattened onto explicit opaque #FFFFFF because output format '" + normFormat + "' does not support alpha transparency.");
                }
                else
                {
                    FillSolidLockBits(canvas, 0, 0, 0, 0);
                }
                return;
            }

            if (string.Equals(bg.Kind, "solid", StringComparison.Ordinal))
            {
                int argb;
                bool hasAlpha;
                string err;
                AnnotationPlanParser.ParseColorHex(bg.ColorHex, out argb, out hasAlpha, out err);
                Color c = Color.FromArgb(argb);
                if (isOpaqueOutput && c.A < 255)
                {
                    int sa = c.A;
                    int inv = 255 - sa;
                    byte fr = (byte)((c.R * sa + 255 * inv + 127) / 255);
                    byte fg = (byte)((c.G * sa + 255 * inv + 127) / 255);
                    byte fb = (byte)((c.B * sa + 255 * inv + 127) / 255);
                    FillSolidLockBits(canvas, fb, fg, fr, 255);
                    AddUniqueWarning(
                        warnings,
                        "Translucent solid background was flattened onto #FFFFFF because output format '" + normFormat + "' does not support alpha transparency.");
                }
                else
                {
                    FillSolidLockBits(canvas, c.B, c.G, c.R, c.A);
                }
                return;
            }

            // Gradient: precompute 1024-entry BGRA LUT and fill via fast fixed-point LockBits strips
            int stopCount = bg.GradientColorsHex.Count;
            Color[] colors = new Color[stopCount];
            bool anyAlpha = false;
            for (int i = 0; i < stopCount; i++)
            {
                int argb;
                bool hasAlpha;
                string err;
                AnnotationPlanParser.ParseColorHex(bg.GradientColorsHex[i], out argb, out hasAlpha, out err);
                Color c = Color.FromArgb(argb);
                if (c.A < 255) anyAlpha = true;
                colors[i] = c;
            }

            bool flattenOnWhite = isOpaqueOutput && anyAlpha;
            if (flattenOnWhite)
            {
                AddUniqueWarning(
                    warnings,
                    "Translucent gradient background was flattened onto #FFFFFF because output format '" + normFormat + "' does not support alpha transparency.");
            }

            const int lutCount = 1024;
            byte[] lut = new byte[lutCount * 4];
            int segments = stopCount - 1;
            for (int i = 0; i < lutCount; i++)
            {
                double segPos = ((double)i / (double)(lutCount - 1)) * segments;
                int segIdx = (int)segPos;
                double frac;
                if (segIdx >= segments)
                {
                    segIdx = segments - 1;
                    frac = 1.0;
                }
                else
                {
                    frac = segPos - segIdx;
                }

                Color c0 = colors[segIdx];
                Color c1 = colors[segIdx + 1];
                int ca = (int)Math.Round(c0.A + (c1.A - c0.A) * frac);
                int cr = (int)Math.Round(c0.R + (c1.R - c0.R) * frac);
                int cg = (int)Math.Round(c0.G + (c1.G - c0.G) * frac);
                int cb = (int)Math.Round(c0.B + (c1.B - c0.B) * frac);

                if (flattenOnWhite && ca < 255)
                {
                    int inv = 255 - ca;
                    cr = (cr * ca + 255 * inv + 127) / 255;
                    cg = (cg * ca + 255 * inv + 127) / 255;
                    cb = (cb * ca + 255 * inv + 127) / 255;
                    ca = 255;
                }

                int lo = i << 2;
                lut[lo] = (byte)cb;
                lut[lo + 1] = (byte)cg;
                lut[lo + 2] = (byte)cr;
                lut[lo + 3] = (byte)ca;
            }

            double rad = bg.GradientAngleDeg * (Math.PI / 180.0);
            double dx = Math.Cos(rad);
            double dy = Math.Sin(rad);
            double denom = Math.Abs(dx) + Math.Abs(dy);
            if (denom < 1e-9) denom = 1.0;
            double invSpan = 1.0 / denom;

            double dtDx = (dx * invSpan) / w;
            double dtDy = (dy * invSpan) / h;
            double tOrigin = 0.5 + ((0.5 / w - 0.5) * dx + (0.5 / h - 0.5) * dy) * invSpan;
            const double lutScale = (lutCount - 1) * 65536.0;
            int stepX = (int)Math.Round(dtDx * lutScale);

            int rowBytes = w * 4;
            int stripRows = Math.Min(16, h);
            byte[] strip = new byte[stripRows * rowBytes];

            BitmapData bd = canvas.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rawStride = bd.Stride;
                long basePtr = bd.Scan0.ToInt64();
                bool contiguous = rawStride > 0 && rawStride == rowBytes;

                for (int y0 = 0; y0 < h; y0 += stripRows)
                {
                    int rows = Math.Min(stripRows, h - y0);
                    for (int ry = 0; ry < rows; ry++)
                    {
                        int y = y0 + ry;
                        int rowDst = ry * rowBytes;
                        int tf = (int)Math.Round((tOrigin + y * dtDy) * lutScale);
                        if (stepX == 0)
                        {
                            int idx = tf >> 16;
                            if (idx < 0) idx = 0;
                            else if (idx >= lutCount) idx = lutCount - 1;
                            int lo = idx << 2;
                            strip[rowDst] = lut[lo];
                            strip[rowDst + 1] = lut[lo + 1];
                            strip[rowDst + 2] = lut[lo + 2];
                            strip[rowDst + 3] = lut[lo + 3];
                            int filled = 4;
                            while (filled < rowBytes)
                            {
                                int copy = Math.Min(filled, rowBytes - filled);
                                Buffer.BlockCopy(strip, rowDst, strip, rowDst + filled, copy);
                                filled += copy;
                            }
                        }
                        else
                        {
                            int dst = rowDst;
                            for (int x = 0; x < w; x++, dst += 4)
                            {
                                int idx = tf >> 16;
                                if (idx < 0) idx = 0;
                                else if (idx >= lutCount) idx = lutCount - 1;
                                int lo = idx << 2;
                                strip[dst] = lut[lo];
                                strip[dst + 1] = lut[lo + 1];
                                strip[dst + 2] = lut[lo + 2];
                                strip[dst + 3] = lut[lo + 3];
                                tf += stepX;
                            }
                        }
                    }

                    if (contiguous)
                    {
                        Marshal.Copy(strip, 0, new IntPtr(basePtr + (long)y0 * rawStride), rows * rowBytes);
                    }
                    else
                    {
                        for (int ry = 0; ry < rows; ry++)
                        {
                            Marshal.Copy(strip, ry * rowBytes, new IntPtr(basePtr + (long)(y0 + ry) * rawStride), rowBytes);
                        }
                    }
                }
            }
            finally
            {
                canvas.UnlockBits(bd);
            }
        }

        static readonly int[][] CachedShadowKernelsQ16 = new int[65][];

        static int[] GetShadowKernelQ16(int radius)
        {
            if (radius >= 1 && radius < CachedShadowKernelsQ16.Length)
            {
                int[] cached = CachedShadowKernelsQ16[radius];
                if (cached != null) return cached;
            }

            int size = radius * 2 + 1;
            double[] raw = new double[size];
            double sigma = Math.Max(0.8, radius * 0.5);
            double twoSigmaSq = 2.0 * sigma * sigma;
            double sum = 0.0;
            for (int i = -radius; i <= radius; i++)
            {
                double val = Math.Exp(-(i * i) / twoSigmaSq);
                raw[i + radius] = val;
                sum += val;
            }

            int[] q16 = new int[size];
            int qSum = 0;
            for (int i = 0; i < size; i++)
            {
                int v = (int)Math.Round((raw[i] / sum) * 65536.0);
                q16[i] = v;
                qSum += v;
            }
            q16[radius] += (65536 - qSum);

            if (radius >= 1 && radius < CachedShadowKernelsQ16.Length)
                CachedShadowKernelsQ16[radius] = q16;
            return q16;
        }

        private static void ApplyRoundedCornerMaskLockBits(Bitmap bmp, int cornerRadiusPx)
        {
            if (bmp == null || cornerRadiusPx <= 0)
            {
                return;
            }

            int w = bmp.Width;
            int h = bmp.Height;
            double r = Math.Min((double)cornerRadiusPx, Math.Min(w, h) * 0.5);
            if (r <= 0.0)
            {
                return;
            }

            int rCeil = (int)Math.Ceiling(r) + 1;
            if (rCeil > w) rCeil = w;
            if (rCeil > h) rCeil = h;

            Rectangle rect = new Rectangle(0, 0, w, h);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                long baseScan0 = data.Scan0.ToInt64();
                int stride = data.Stride;
                int leftEnd = Math.Min(rCeil, w);
                int rightStart = Math.Max(leftEnd, w - rCeil);
                int leftBytes = leftEnd * 4;
                int rightCount = w - rightStart;
                int rightBytes = rightCount * 4;
                byte[] cornerBuf = new byte[Math.Max(leftBytes, rightBytes)];

                for (int y = 0; y < h; y++)
                {
                    if (y >= rCeil && y < h - rCeil)
                    {
                        y = h - rCeil - 1;
                        continue;
                    }

                    double py = y + 0.5;
                    double cy = 0.0;
                    if (py < r) cy = r - py;
                    else if (py > h - r) cy = py - (h - r);
                    if (cy <= 0.0) continue;

                    double cySq = cy * cy;
                    long rowBase = baseScan0 + (long)y * stride;

                    // Left corner slice only (avoids copying the untouched middle of the scanline)
                    if (leftBytes > 0)
                    {
                        IntPtr lp = new IntPtr(rowBase);
                        Marshal.Copy(lp, cornerBuf, 0, leftBytes);
                        bool dirty = false;
                        for (int x = 0; x < leftEnd; x++)
                        {
                            double px = x + 0.5;
                            double cx = px < r ? (r - px) : (px > w - r ? px - (w - r) : 0.0);
                            if (cx <= 0.0) continue;
                            double dist = Math.Sqrt(cx * cx + cySq) - r;
                            double coverage = dist <= -0.5 ? 1.0 : (dist >= 0.5 ? 0.0 : 0.5 - dist);
                            if ((x == 0 || x == w - 1) && (y == 0 || y == h - 1) && dist > 0.0) coverage = 0.0;
                            if (coverage >= 1.0) continue;
                            dirty = true;
                            int idx = x * 4;
                            if (coverage <= 0.0)
                            {
                                cornerBuf[idx] = 0; cornerBuf[idx + 1] = 0; cornerBuf[idx + 2] = 0; cornerBuf[idx + 3] = 0;
                            }
                            else
                            {
                                byte newA = ClampByte(cornerBuf[idx + 3] * coverage);
                                cornerBuf[idx + 3] = newA;
                                if (newA == 0) { cornerBuf[idx] = 0; cornerBuf[idx + 1] = 0; cornerBuf[idx + 2] = 0; }
                            }
                        }
                        if (dirty) Marshal.Copy(cornerBuf, 0, lp, leftBytes);
                    }

                    // Right corner slice only
                    if (rightBytes > 0)
                    {
                        IntPtr rp = new IntPtr(rowBase + (long)rightStart * 4);
                        Marshal.Copy(rp, cornerBuf, 0, rightBytes);
                        bool dirty = false;
                        for (int i = 0; i < rightCount; i++)
                        {
                            int x = rightStart + i;
                            double px = x + 0.5;
                            double cx = px > w - r ? (px - (w - r)) : (px < r ? r - px : 0.0);
                            if (cx <= 0.0) continue;
                            double dist = Math.Sqrt(cx * cx + cySq) - r;
                            double coverage = dist <= -0.5 ? 1.0 : (dist >= 0.5 ? 0.0 : 0.5 - dist);
                            if ((x == 0 || x == w - 1) && (y == 0 || y == h - 1) && dist > 0.0) coverage = 0.0;
                            if (coverage >= 1.0) continue;
                            dirty = true;
                            int idx = i * 4;
                            if (coverage <= 0.0)
                            {
                                cornerBuf[idx] = 0; cornerBuf[idx + 1] = 0; cornerBuf[idx + 2] = 0; cornerBuf[idx + 3] = 0;
                            }
                            else
                            {
                                byte newA = ClampByte(cornerBuf[idx + 3] * coverage);
                                cornerBuf[idx + 3] = newA;
                                if (newA == 0) { cornerBuf[idx] = 0; cornerBuf[idx + 1] = 0; cornerBuf[idx + 2] = 0; }
                            }
                        }
                        if (dirty) Marshal.Copy(cornerBuf, 0, rp, rightBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void RenderUnclippedDropShadow(
            Bitmap canvas,
            IList<Bitmap> panels,
            IList<Rectangle> panelRects,
            ComposeShadowSpec shadow)
        {
            if (shadow == null || !shadow.Enabled || shadow.Opacity <= 0.0)
            {
                return;
            }

            int argb = unchecked((int)0xFF000000);
            if (!string.IsNullOrEmpty(shadow.ColorHex))
            {
                bool hasAlpha;
                string err;
                AnnotationPlanParser.ParseColorHex(shadow.ColorHex, out argb, out hasAlpha, out err);
            }

            Color shadowBase = Color.FromArgb(argb);
            double effectiveOpacity = (shadowBase.A / 255.0) * shadow.Opacity;
            if (effectiveOpacity <= 0.0)
            {
                return;
            }
            if (effectiveOpacity > 1.0)
            {
                effectiveOpacity = 1.0;
            }

            int w = canvas.Width;
            int h = canvas.Height;
            long pixelCount = (long)w * (long)h;
            // Fixed-point 0..65535 alpha field (4x smaller than double[], fits L3 cache with zero banding)
            ushort[] alphaField = new ushort[pixelCount];

            int stampMinX = w;
            int stampMaxX = -1;
            int stampMinY = h;
            int stampMaxY = -1;

            // Stamp each panel's alpha mask at its shifted shadow offset (supporting stretched panels too)
            for (int i = 0; i < panels.Count; i++)
            {
                Bitmap panel = panels[i];
                Rectangle pr = panelRects[i];
                int sx = pr.X + shadow.OffsetX;
                int sy = pr.Y + shadow.OffsetY;

                int x0 = Math.Max(0, sx);
                int y0 = Math.Max(0, sy);
                int x1 = Math.Min(w - 1, sx + pr.Width - 1);
                int y1 = Math.Min(h - 1, sy + pr.Height - 1);
                if (x0 > x1 || y0 > y1) continue;
                if (x0 < stampMinX) stampMinX = x0;
                if (x1 > stampMaxX) stampMaxX = x1;
                if (y0 < stampMinY) stampMinY = y0;
                if (y1 > stampMaxY) stampMaxY = y1;

                if (pr.Width == panel.Width && pr.Height == panel.Height)
                {
                    StampAlpha1To1(alphaField, w, h, panel, sx, sy);
                }
                else
                {
                    using (Bitmap scaledMask = new Bitmap(pr.Width, pr.Height, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics mg = Graphics.FromImage(scaledMask))
                        {
                            mg.CompositingMode = CompositingMode.SourceCopy;
                            mg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            mg.DrawImage(panel, new Rectangle(0, 0, pr.Width, pr.Height), 0, 0, panel.Width, panel.Height, GraphicsUnit.Pixel);
                        }
                        StampAlpha1To1(alphaField, w, h, scaledMask, sx, sy);
                    }
                }
            }

            if (stampMinX > stampMaxX || stampMinY > stampMaxY)
            {
                return;
            }

            int r = shadow.BlurRadiusPx > 0 ? shadow.BlurRadiusPx : 0;
            int blurMinX = Math.Max(0, stampMinX - r);
            int blurMaxX = Math.Min(w - 1, stampMaxX + r);
            int blurMinY = Math.Max(0, stampMinY - r);
            int blurMaxY = Math.Min(h - 1, stampMaxY + r);
            int blurW = blurMaxX - blurMinX + 1;

            // Exact separable Gaussian blur on the shadow alpha field with O(1) constant-run & identical-row skipping
            if (r > 0)
            {
                int[] kernel = GetShadowKernelQ16(r);
                int kSize = kernel.Length;
                ushort[] temp = new ushort[pixelCount];

                // Horizontal pass: only rows in [stampMinY..stampMaxY] have any non-zero pixels
                int seedStart = Math.Max(0, blurMinX - r);
                int seedEnd = Math.Min(w - 1, blurMinX + r - 1);
                for (int y = stampMinY; y <= stampMaxY; y++)
                {
                    int rowOffset = y * w;
                    int streak = 0;
                    int lastVal = -1;
                    for (int sx = seedStart; sx <= seedEnd; sx++)
                    {
                        ushort v = alphaField[rowOffset + sx];
                        if (v == lastVal) streak++;
                        else { lastVal = v; streak = 1; }
                    }

                    for (int x = blurMinX; x <= blurMaxX; x++)
                    {
                        int rxRight = x + r;
                        if (rxRight < w)
                        {
                            ushort v = alphaField[rowOffset + rxRight];
                            if (v == lastVal) streak++;
                            else { lastVal = v; streak = 1; }
                        }
                        else
                        {
                            lastVal = -1;
                            streak = 0;
                        }

                        if (x >= r && rxRight < w && streak >= kSize)
                        {
                            temp[rowOffset + x] = (ushort)lastVal;
                            continue;
                        }

                        long sum = 32768L;
                        int kStart = x < r ? (r - x) : 0;
                        int kEnd = rxRight >= w ? (w - 1 - x + r) : (kSize - 1);
                        int srcIdx = rowOffset + x - r + kStart;
                        for (int k = kStart; k <= kEnd; k++, srcIdx++)
                        {
                            sum += (long)alphaField[srcIdx] * kernel[k];
                        }
                        temp[rowOffset + x] = (ushort)(sum >> 16);
                    }
                }

                // Identify consecutive identical rows in temp so interior panel rows copy in O(1) via BlockCopy
                int[] rowEqStreak = new int[h];
                for (int y = blurMinY; y <= blurMaxY; y++)
                {
                    if (y == blurMinY)
                    {
                        rowEqStreak[y] = 1;
                    }
                    else
                    {
                        int curBase = y * w + blurMinX;
                        int prevBase = (y - 1) * w + blurMinX;
                        bool same = true;
                        for (int i = 0; i < blurW; i++)
                        {
                            if (temp[curBase + i] != temp[prevBase + i]) { same = false; break; }
                        }
                        rowEqStreak[y] = same ? rowEqStreak[y - 1] + 1 : 1;
                    }
                }

                // Vertical pass (row-major L1-cached accumulation for border rows, BlockCopy for identical interior rows)
                long[] accum = new long[blurW];
                int copyBytes = blurW * 2;
                for (int y = blurMinY; y <= blurMaxY; y++)
                {
                    int dstBase = y * w + blurMinX;
                    if (y >= r && y + r < h && rowEqStreak[y + r] >= kSize)
                    {
                        Buffer.BlockCopy(temp, dstBase * 2, alphaField, dstBase * 2, copyBytes);
                        continue;
                    }

                    for (int i = 0; i < blurW; i++) accum[i] = 32768L;
                    int kStart = y < r ? (r - y) : 0;
                    int kEnd = (y + r >= h) ? (h - 1 - y + r) : (kSize - 1);
                    for (int k = kStart; k <= kEnd; k++)
                    {
                        int sy = y + k - r;
                        if (sy < stampMinY || sy > stampMaxY) continue;
                        int wgt = kernel[k];
                        int srcBase = sy * w + blurMinX;
                        for (int i = 0; i < blurW; i++)
                        {
                            accum[i] += (long)temp[srcBase + i] * wgt;
                        }
                    }

                    for (int i = 0; i < blurW; i++)
                    {
                        alphaField[dstBase + i] = (ushort)(accum[i] >> 16);
                    }
                }
            }

            // Composite blurred shadow onto canvas (SourceOver) within tight dirty bounds
            Rectangle canvasRect = new Rectangle(0, 0, w, h);
            BitmapData dstData = canvas.LockBits(canvasRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int sliceBytes = blurW * 4;
                byte[] dstRow = new byte[sliceBytes];
                byte sr = shadowBase.R;
                byte sg = shadowBase.G;
                byte sb = shadowBase.B;
                long baseScan0 = dstData.Scan0.ToInt64();
                int stride = dstData.Stride;
                long xByteOffset = (long)blurMinX * 4;
                int opQ16 = (int)Math.Round(effectiveOpacity * 65536.0);

                for (int y = blurMinY; y <= blurMaxY; y++)
                {
                    int fieldBase = y * w + blurMinX;
                    IntPtr dstPtr = new IntPtr(baseScan0 + (long)y * stride + xByteOffset);
                    Marshal.Copy(dstPtr, dstRow, 0, sliceBytes);

                    bool dirty = false;
                    for (int i = 0; i < blurW; i++)
                    {
                        ushort af = alphaField[fieldBase + i];
                        if (af == 0) continue;

                        // a16 in [0..65536]
                        int a16 = (int)(((long)af * opQ16 + 32767L) / 65535L);
                        if (a16 <= 32) continue;
                        if (a16 > 65536) a16 = 65536;

                        dirty = true;
                        int idx = i << 2;
                        byte dstAByte = dstRow[idx + 3];
                        if (dstAByte == 255)
                        {
                            // Fast exact integer SourceOver onto opaque background (99% of cases)
                            dstRow[idx] = (byte)(dstRow[idx] + (((sb - dstRow[idx]) * a16 + 32768) >> 16));
                            dstRow[idx + 1] = (byte)(dstRow[idx + 1] + (((sg - dstRow[idx + 1]) * a16 + 32768) >> 16));
                            dstRow[idx + 2] = (byte)(dstRow[idx + 2] + (((sr - dstRow[idx + 2]) * a16 + 32768) >> 16));
                        }
                        else if (dstAByte == 0)
                        {
                            dstRow[idx] = sb;
                            dstRow[idx + 1] = sg;
                            dstRow[idx + 2] = sr;
                            dstRow[idx + 3] = (byte)((a16 * 255 + 32768) >> 16);
                        }
                        else
                        {
                            double a = a16 * (1.0 / 65536.0);
                            double dstA = dstAByte * (1.0 / 255.0);
                            double invA = 1.0 - a;
                            double outA = a + dstA * invA;
                            double dstWeight = dstA * invA;
                            double invOutA = 1.0 / outA;
                            dstRow[idx] = ClampByte((sb * a + dstRow[idx] * dstWeight) * invOutA);
                            dstRow[idx + 1] = ClampByte((sg * a + dstRow[idx + 1] * dstWeight) * invOutA);
                            dstRow[idx + 2] = ClampByte((sr * a + dstRow[idx + 2] * dstWeight) * invOutA);
                            dstRow[idx + 3] = ClampByte(outA * 255.0);
                        }
                    }

                    if (dirty)
                    {
                        Marshal.Copy(dstRow, 0, dstPtr, sliceBytes);
                    }
                }
            }
            finally
            {
                canvas.UnlockBits(dstData);
            }
        }

        private static void StampAlpha1To1(ushort[] alphaField, int canvasW, int canvasH, Bitmap panel, int destX, int destY)
        {
            Rectangle srcBounds = new Rectangle(0, 0, panel.Width, panel.Height);
            BitmapData srcData = panel.LockBits(srcBounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int startX = destX < 0 ? -destX : 0;
                int endX = Math.Min(panel.Width, canvasW - destX);
                if (startX >= endX) return;

                int copyW = endX - startX;
                int copyBytes = copyW * 4;
                byte[] srcRow = new byte[copyBytes];
                long baseScan0 = srcData.Scan0.ToInt64();
                int stride = srcData.Stride;
                long xOff = (long)startX * 4;

                int startY = destY < 0 ? -destY : 0;
                int endY = Math.Min(panel.Height, canvasH - destY);
                for (int y = startY; y < endY; y++)
                {
                    IntPtr srcPtr = new IntPtr(baseScan0 + (long)y * stride + xOff);
                    Marshal.Copy(srcPtr, srcRow, 0, copyBytes);

                    int dstBase = (destY + y) * canvasW + destX + startX;
                    for (int x = 0; x < copyW; x++)
                    {
                        byte aByte = srcRow[(x << 2) + 3];
                        if (aByte == 0) continue;
                        ushort a = (ushort)(aByte * 257);
                        if (a > alphaField[dstBase + x])
                        {
                            alphaField[dstBase + x] = a;
                        }
                    }
                }
            }
            finally
            {
                panel.UnlockBits(srcData);
            }
        }

        private static void CompositeSourceOver1To1LockBits(Bitmap target, Bitmap panel, int destX, int destY)
        {
            Rectangle clippedDest = Rectangle.Intersect(
                new Rectangle(destX, destY, panel.Width, panel.Height),
                new Rectangle(0, 0, target.Width, target.Height));
            if (clippedDest.Width <= 0 || clippedDest.Height <= 0)
            {
                return;
            }

            Rectangle fullDstRect = new Rectangle(0, 0, target.Width, target.Height);
            Rectangle fullSrcRect = new Rectangle(0, 0, panel.Width, panel.Height);

            BitmapData dstData = target.LockBits(fullDstRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            BitmapData srcData = panel.LockBits(fullSrcRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int w = clippedDest.Width;
                int h = clippedDest.Height;
                int srcStartX = clippedDest.X - destX;
                int srcStartY = clippedDest.Y - destY;
                int rowBytes = w * 4;
                byte[] dstRow = new byte[rowBytes];
                byte[] srcRow = new byte[rowBytes];
                long dstBase = dstData.Scan0.ToInt64() + (long)clippedDest.X * 4;
                long srcBase = srcData.Scan0.ToInt64() + (long)srcStartX * 4;
                int dstStride = dstData.Stride;
                int srcStride = srcData.Stride;

                for (int y = 0; y < h; y++)
                {
                    IntPtr dstPtr = new IntPtr(dstBase + (long)(clippedDest.Y + y) * dstStride);
                    IntPtr srcPtr = new IntPtr(srcBase + (long)(srcStartY + y) * srcStride);
                    Marshal.Copy(srcPtr, srcRow, 0, rowBytes);

                    // Fast check: if the entire scanline is fully opaque (95%+ of rows), copy directly without reading dst!
                    bool allOpaque = true;
                    for (int idx = 3; idx < rowBytes; idx += 4)
                    {
                        if (srcRow[idx] != 255) { allOpaque = false; break; }
                    }
                    if (allOpaque)
                    {
                        Marshal.Copy(srcRow, 0, dstPtr, rowBytes);
                        continue;
                    }

                    Marshal.Copy(dstPtr, dstRow, 0, rowBytes);

                    for (int idx = 0; idx < rowBytes; idx += 4)
                    {
                        byte saByte = srcRow[idx + 3];
                        if (saByte == 0) continue;
                        if (saByte == 255)
                        {
                            dstRow[idx] = srcRow[idx];
                            dstRow[idx + 1] = srcRow[idx + 1];
                            dstRow[idx + 2] = srcRow[idx + 2];
                            dstRow[idx + 3] = 255;
                            continue;
                        }

                        byte dstAByte = dstRow[idx + 3];
                        if (dstAByte == 255)
                        {
                            int a = saByte;
                            dstRow[idx] = (byte)(dstRow[idx] + (((srcRow[idx] - dstRow[idx]) * a + 127) / 255));
                            dstRow[idx + 1] = (byte)(dstRow[idx + 1] + (((srcRow[idx + 1] - dstRow[idx + 1]) * a + 127) / 255));
                            dstRow[idx + 2] = (byte)(dstRow[idx + 2] + (((srcRow[idx + 2] - dstRow[idx + 2]) * a + 127) / 255));
                        }
                        else if (dstAByte == 0)
                        {
                            dstRow[idx] = srcRow[idx];
                            dstRow[idx + 1] = srcRow[idx + 1];
                            dstRow[idx + 2] = srcRow[idx + 2];
                            dstRow[idx + 3] = saByte;
                        }
                        else
                        {
                            double a = saByte * (1.0 / 255.0);
                            double dstA = dstAByte * (1.0 / 255.0);
                            double invA = 1.0 - a;
                            double outA = a + dstA * invA;
                            double dstWeight = dstA * invA;
                            double invOutA = 1.0 / outA;
                            dstRow[idx] = ClampByte((srcRow[idx] * a + dstRow[idx] * dstWeight) * invOutA);
                            dstRow[idx + 1] = ClampByte((srcRow[idx + 1] * a + dstRow[idx + 1] * dstWeight) * invOutA);
                            dstRow[idx + 2] = ClampByte((srcRow[idx + 2] * a + dstRow[idx + 2] * dstWeight) * invOutA);
                            dstRow[idx + 3] = ClampByte(outA * 255.0);
                        }
                    }

                    Marshal.Copy(dstRow, 0, dstPtr, rowBytes);
                }
            }
            finally
            {
                panel.UnlockBits(srcData);
                target.UnlockBits(dstData);
            }
        }

        private static void DrawPanelLabel(
            Graphics g,
            LayoutPlan plan,
            Rectangle panelRect,
            string labelText,
            ComposeBackgroundSpec bg)
        {
            using (Font font = CommonRenderer.ResolveFont(null, plan.LabelFontSizePx))
            {
                bool isOverlay = string.Equals(plan.LabelPosition, "overlay_top_left", StringComparison.Ordinal)
                    || string.Equals(plan.LabelPosition, "overlay_bottom_left", StringComparison.Ordinal);

                Color fgColor;
                if (!string.IsNullOrEmpty(plan.LabelColorHex))
                {
                    int argb;
                    bool hasAlpha;
                    string err;
                    AnnotationPlanParser.ParseColorHex(plan.LabelColorHex, out argb, out hasAlpha, out err);
                    fgColor = Color.FromArgb(argb);
                }
                else
                {
                    fgColor = isOverlay ? Color.White : ChooseDefaultLabelTextColor(bg);
                }

                bool hasBg = !string.IsNullOrEmpty(plan.LabelBackgroundHex) || isOverlay;
                Color bgColor = Color.Empty;
                if (!string.IsNullOrEmpty(plan.LabelBackgroundHex))
                {
                    int argb;
                    bool hasAlpha;
                    string err;
                    AnnotationPlanParser.ParseColorHex(plan.LabelBackgroundHex, out argb, out hasAlpha, out err);
                    bgColor = Color.FromArgb(argb);
                }
                else if (isOverlay)
                {
                    bgColor = Color.FromArgb(196, 15, 23, 42);
                }

                if (isOverlay)
                {
                    SizeF measured = g.MeasureString(labelText, font);
                    float padX = 8f;
                    float padY = 4f;
                    float bw = Math.Min(panelRect.Width - 16f, measured.Width + padX * 2f);
                    float bh = measured.Height + padY * 2f;
                    if (bw < 12f) bw = Math.Min(panelRect.Width, measured.Width + padX * 2f);
                    float bx = panelRect.X + 8f;
                    float by = string.Equals(plan.LabelPosition, "overlay_top_left", StringComparison.Ordinal)
                        ? panelRect.Y + 8f
                        : panelRect.Bottom - bh - 8f;

                    RectangleF pillRect = new RectangleF(bx, by, bw, bh);
                    if (hasBg)
                    {
                        using (GraphicsPath path = CreateRoundedRectPath(pillRect.X, pillRect.Y, pillRect.Width, pillRect.Height, Math.Min(8f, bh * 0.4f)))
                        using (SolidBrush bgBrush = new SolidBrush(bgColor))
                        {
                            g.FillPath(bgBrush, path);
                        }
                    }
                    using (SolidBrush fgBrush = new SolidBrush(fgColor))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.Trimming = StringTrimming.EllipsisCharacter;
                        sf.FormatFlags = StringFormatFlags.NoWrap;
                        g.DrawString(labelText, font, fgBrush, pillRect, sf);
                    }
                }
                else
                {
                    int bandH = string.Equals(plan.LabelPosition, "top", StringComparison.Ordinal)
                        ? plan.TopLabelBandPx
                        : plan.BottomLabelBandPx;
                    int bandY = string.Equals(plan.LabelPosition, "top", StringComparison.Ordinal)
                        ? panelRect.Y - bandH
                        : panelRect.Bottom;

                    RectangleF bandRect = new RectangleF(panelRect.X, bandY, panelRect.Width, bandH);
                    if (hasBg)
                    {
                        SizeF measured = g.MeasureString(labelText, font);
                        float pw = Math.Min(panelRect.Width, measured.Width + 16f);
                        float ph = Math.Min(bandH - 2f, measured.Height + 6f);
                        float px = panelRect.X + (panelRect.Width - pw) * 0.5f;
                        float py = bandY + (bandH - ph) * 0.5f;
                        using (GraphicsPath path = CreateRoundedRectPath(px, py, pw, ph, Math.Min(8f, ph * 0.4f)))
                        using (SolidBrush bgBrush = new SolidBrush(bgColor))
                        {
                            g.FillPath(bgBrush, path);
                        }
                    }

                    using (SolidBrush fgBrush = new SolidBrush(fgColor))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.Trimming = StringTrimming.EllipsisCharacter;
                        sf.FormatFlags = StringFormatFlags.NoWrap;
                        g.DrawString(labelText, font, fgBrush, bandRect, sf);
                    }
                }
            }
        }

        private static Color ChooseDefaultLabelTextColor(ComposeBackgroundSpec bg)
        {
            if (bg == null || string.Equals(bg.Kind, "transparent", StringComparison.Ordinal))
            {
                return Color.FromArgb(255, 17, 24, 39);
            }
            string hex = null;
            if (string.Equals(bg.Kind, "solid", StringComparison.Ordinal))
            {
                hex = bg.ColorHex;
            }
            else if (bg.GradientColorsHex != null && bg.GradientColorsHex.Count > 0)
            {
                hex = bg.GradientColorsHex[0];
            }
            if (!string.IsNullOrEmpty(hex))
            {
                int argb;
                bool hasAlpha;
                string err;
                if (AnnotationPlanParser.ParseColorHex(hex, out argb, out hasAlpha, out err))
                {
                    Color c = Color.FromArgb(argb);
                    double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                    return lum > 150.0 ? Color.FromArgb(255, 17, 24, 39) : Color.White;
                }
            }
            return Color.FromArgb(255, 17, 24, 39);
        }

        private static void RenderWatermark(
            Graphics g,
            int canvasW,
            int canvasH,
            ComposeWatermarkSpec wm,
            List<string> warnings)
        {
            AddUniqueWarning(warnings, WatermarkNonRedactionWarning);

            if (wm == null || string.IsNullOrEmpty(wm.Text) || wm.Opacity <= 0.0)
            {
                return;
            }

            int fgArgb = unchecked((int)0xFFFFFFFF);
            if (!string.IsNullOrEmpty(wm.ColorHex))
            {
                bool hasAlpha;
                string err;
                AnnotationPlanParser.ParseColorHex(wm.ColorHex, out fgArgb, out hasAlpha, out err);
            }
            Color fgRaw = Color.FromArgb(fgArgb);
            Color fgColor = ApplyOpacity(fgRaw, wm.Opacity);
            if (fgColor.A == 0)
            {
                return;
            }

            int fontSize = wm.FontSizePx >= 6 ? wm.FontSizePx : 16;
            string effectiveMode = wm.Mode;
            if (string.Equals(wm.Position, "tiled", StringComparison.Ordinal))
            {
                effectiveMode = "tiled";
            }

            using (Font font = CommonRenderer.ResolveFont(wm.FontFamily, fontSize))
            {
                SizeF textSize = g.MeasureString(wm.Text, font);

                if (string.Equals(effectiveMode, "tiled", StringComparison.Ordinal))
                {
                    float angle = (float)wm.AngleDeg;
                    float stepX = Math.Max(48f, textSize.Width + Math.Max(40f, fontSize * 2.5f));
                    float stepY = Math.Max(48f, textSize.Height + Math.Max(40f, fontSize * 2.5f));
                    float diag = (float)Math.Sqrt((double)canvasW * canvasW + (double)canvasH * canvasH);
                    float half = diag * 0.65f;

                    GraphicsState state = g.Save();
                    try
                    {
                        g.TranslateTransform(canvasW * 0.5f, canvasH * 0.5f);
                        g.RotateTransform(angle);

                        using (SolidBrush fgBrush = new SolidBrush(fgColor))
                        {
                            for (float y = -half; y <= half; y += stepY)
                            {
                                for (float x = -half; x <= half; x += stepX)
                                {
                                    g.DrawString(wm.Text, font, fgBrush, x, y);
                                }
                            }
                        }
                    }
                    finally
                    {
                        g.Restore(state);
                    }
                    return;
                }

                float margin = Math.Max(12f, fontSize * 0.75f);
                string pos = string.IsNullOrEmpty(wm.Position) ? "bottom_right" : wm.Position;

                if (string.Equals(effectiveMode, "badge", StringComparison.Ordinal))
                {
                    float padX = Math.Max(10f, fontSize * 0.6f);
                    float padY = Math.Max(5f, fontSize * 0.35f);
                    float bw = textSize.Width + padX * 2f;
                    float bh = textSize.Height + padY * 2f;

                    PointF origin = ComputeWatermarkAnchor(canvasW, canvasH, bw, bh, margin, pos);
                    Color bgRaw = Color.FromArgb(196, 15, 23, 42);
                    if (!string.IsNullOrEmpty(wm.BackgroundHex))
                    {
                        int bgArgb;
                        bool hasAlpha;
                        string err;
                        if (AnnotationPlanParser.ParseColorHex(wm.BackgroundHex, out bgArgb, out hasAlpha, out err))
                        {
                            bgRaw = Color.FromArgb(bgArgb);
                        }
                    }
                    Color bgColor = ApplyOpacity(bgRaw, wm.Opacity);

                    float radius = Math.Min(bh * 0.5f, 12f);
                    using (GraphicsPath pill = CreateRoundedRectPath(origin.X, origin.Y, bw, bh, radius))
                    using (SolidBrush bgBrush = new SolidBrush(bgColor))
                    {
                        g.FillPath(bgBrush, pill);
                    }

                    using (SolidBrush fgBrush = new SolidBrush(fgColor))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(wm.Text, font, fgBrush, new RectangleF(origin.X, origin.Y, bw, bh), sf);
                    }
                    return;
                }

                // "text"
                PointF textOrigin = ComputeWatermarkAnchor(canvasW, canvasH, textSize.Width, textSize.Height, margin, pos);
                if (!string.IsNullOrEmpty(wm.BackgroundHex))
                {
                    int bgArgb;
                    bool hasAlpha;
                    string err;
                    if (AnnotationPlanParser.ParseColorHex(wm.BackgroundHex, out bgArgb, out hasAlpha, out err))
                    {
                        Color bgColor = ApplyOpacity(Color.FromArgb(bgArgb), wm.Opacity);
                        using (SolidBrush bgBrush = new SolidBrush(bgColor))
                        {
                            g.FillRectangle(bgBrush, textOrigin.X - 4f, textOrigin.Y - 2f, textSize.Width + 8f, textSize.Height + 4f);
                        }
                    }
                }
                using (SolidBrush fgBrush = new SolidBrush(fgColor))
                {
                    g.DrawString(wm.Text, font, fgBrush, textOrigin);
                }
            }
        }

        private static PointF ComputeWatermarkAnchor(int canvasW, int canvasH, float itemW, float itemH, float margin, string pos)
        {
            switch (pos)
            {
                case "top_left":
                    return new PointF(margin, margin);
                case "top_right":
                    return new PointF(Math.Max(0f, canvasW - itemW - margin), margin);
                case "bottom_left":
                    return new PointF(margin, Math.Max(0f, canvasH - itemH - margin));
                case "center":
                    return new PointF(Math.Max(0f, (canvasW - itemW) * 0.5f), Math.Max(0f, (canvasH - itemH) * 0.5f));
                case "bottom_right":
                default:
                    return new PointF(Math.Max(0f, canvasW - itemW - margin), Math.Max(0f, canvasH - itemH - margin));
            }
        }

        private static GraphicsPath CreateRoundedRectPath(float x, float y, float width, float height, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0.5f || d > width || d > height)
            {
                path.AddRectangle(new RectangleF(x, y, width, height));
                path.CloseFigure();
                return path;
            }

            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + width - d, y, d, d, 270f, 90f);
            path.AddArc(x + width - d, y + height - d, d, d, 0f, 90f);
            path.AddArc(x, y + height - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private static Color ApplyOpacity(Color c, double opacity)
        {
            if (opacity >= 1.0)
            {
                return c;
            }
            if (opacity <= 0.0)
            {
                return Color.FromArgb(0, c.R, c.G, c.B);
            }
            int a = (int)Math.Round(c.A * opacity);
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private static byte ClampByte(double val)
        {
            int n = (int)Math.Round(val);
            if (n < 0) return 0;
            if (n > 255) return 255;
            return (byte)n;
        }

        private static long Gcd(long a, long b)
        {
            if (a < 0) a = -a;
            if (b < 0) b = -b;
            while (b != 0L)
            {
                long t = a % b;
                a = b;
                b = t;
            }
            return a == 0L ? 1L : a;
        }

        private static void AddUniqueWarning(List<string> warnings, string warning)
        {
            if (warnings == null || string.IsNullOrEmpty(warning))
            {
                return;
            }
            for (int i = 0; i < warnings.Count; i++)
            {
                if (string.Equals(warnings[i], warning, StringComparison.Ordinal))
                {
                    return;
                }
            }
            warnings.Add(warning);
        }
    }
}
