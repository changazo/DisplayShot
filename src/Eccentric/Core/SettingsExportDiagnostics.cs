using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class ToolbarItemSpec
    {
        public ToolbarItemSpec()
        {
            Id = "";
            Label = "";
            Group = 0;
            DesignWidth = 32;
            Visible = true;
            Order = 0;
        }

        public ToolbarItemSpec(string id, string label, int group, int designWidth, bool visible, int order)
        {
            Id = id ?? "";
            Label = label ?? "";
            Group = group;
            DesignWidth = designWidth > 0 ? designWidth : 32;
            Visible = visible;
            Order = order;
        }

        public string Id { get; set; }
        public string Label { get; set; }
        public int Group { get; set; }
        public int DesignWidth { get; set; }
        public bool Visible { get; set; }
        public int Order { get; set; }

        public ToolbarItemSpec Clone()
        {
            return new ToolbarItemSpec(Id, Label, Group, DesignWidth, Visible, Order);
        }
    }

    public sealed class ToolbarLayoutPlan
    {
        public ToolbarLayoutPlan()
        {
            VisibleItems = new List<ToolbarItemSpec>();
            OverflowItems = new List<ToolbarItemSpec>();
            TotalWidthPx = 0;
            FitsAvailableWidth = true;
        }

        public List<ToolbarItemSpec> VisibleItems { get; set; }
        public List<ToolbarItemSpec> OverflowItems { get; set; }
        public int TotalWidthPx { get; set; }
        public bool FitsAvailableWidth { get; set; }
    }

    public static class ToolbarLayoutEngine
    {
        private static readonly string[] OverflowPriorityOrder =
        {
            // Lowest priority (evicted first on narrow/portrait screens) -> highest priority (kept longest)
            "size",
            "pixelate",
            "line",
            "oval",
            "brush",
            "text",
            "rect",
            "arrow",
            "undo",
            "copy",
            "save",
            "saveas",
            "close",
            "more"
        };

        public static List<ToolbarItemSpec> DefaultItems()
        {
            List<ToolbarItemSpec> items = new List<ToolbarItemSpec>(14);
            items.Add(new ToolbarItemSpec("size", "Size (W x H)", 0, 92, true, 0));
            items.Add(new ToolbarItemSpec("rect", "Rectangle", 1, 32, true, 1));
            items.Add(new ToolbarItemSpec("oval", "Oval", 1, 32, true, 2));
            items.Add(new ToolbarItemSpec("line", "Line", 1, 32, true, 3));
            items.Add(new ToolbarItemSpec("arrow", "Arrow", 1, 32, true, 4));
            items.Add(new ToolbarItemSpec("brush", "Brush", 1, 32, true, 5));
            items.Add(new ToolbarItemSpec("text", "Text", 1, 32, true, 6));
            items.Add(new ToolbarItemSpec("pixelate", "Pixelate", 1, 32, true, 7));
            items.Add(new ToolbarItemSpec("more", "More Tools", 1, 32, true, 8));
            items.Add(new ToolbarItemSpec("undo", "Undo", 2, 32, true, 9));
            items.Add(new ToolbarItemSpec("close", "Close", 2, 32, true, 10));
            items.Add(new ToolbarItemSpec("copy", "Copy", 3, 32, true, 11));
            items.Add(new ToolbarItemSpec("saveas", "Save as", 3, 32, true, 12));
            items.Add(new ToolbarItemSpec("save", "Save", 3, 39, true, 13));
            return items;
        }

        public static List<ToolbarItemSpec> ResetToDefault()
        {
            return DefaultItems();
        }

        public static List<ToolbarItemSpec> ResetToDefault(EccentricSettings settings)
        {
            if (settings != null)
            {
                settings.ResetToolbarLayout();
            }
            return DefaultItems();
        }

        public static List<ToolbarItemSpec> ApplyCustomization(
            IList<ToolbarItemSpec> defaults,
            string customOrderCsv,
            string hiddenCsv)
        {
            IList<ToolbarItemSpec> source = (defaults != null && defaults.Count > 0) ? defaults : DefaultItems();
            HashSet<string> hiddenSet = ParseIdSet(hiddenCsv);

            Dictionary<string, ToolbarItemSpec> byId = new Dictionary<string, ToolbarItemSpec>(StringComparer.OrdinalIgnoreCase);
            List<ToolbarItemSpec> sourceCopies = new List<ToolbarItemSpec>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                ToolbarItemSpec item = source[i];
                if (item == null || string.IsNullOrEmpty(item.Id))
                {
                    continue;
                }
                ToolbarItemSpec copy = item.Clone();
                sourceCopies.Add(copy);
                if (!byId.ContainsKey(copy.Id))
                {
                    byId[copy.Id] = copy;
                }
            }

            List<ToolbarItemSpec> ordered = new List<ToolbarItemSpec>(sourceCopies.Count);
            HashSet<string> placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(customOrderCsv))
            {
                string[] parts = customOrderCsv.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string id = parts[i].Trim();
                    ToolbarItemSpec found;
                    if (id.Length > 0 && !placed.Contains(id) && byId.TryGetValue(id, out found))
                    {
                        placed.Add(found.Id);
                        ordered.Add(found);
                    }
                }
            }

            for (int i = 0; i < sourceCopies.Count; i++)
            {
                ToolbarItemSpec item = sourceCopies[i];
                if (!placed.Contains(item.Id))
                {
                    placed.Add(item.Id);
                    ordered.Add(item);
                }
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].Order = i;
                ordered[i].Visible = !hiddenSet.Contains(ordered[i].Id);
            }

            return ordered;
        }

        public static ToolbarLayoutPlan LayoutForWidth(
            IList<ToolbarItemSpec> items,
            int availableScreenWidthPx,
            float dpiScale)
        {
            IList<ToolbarItemSpec> source = (items != null && items.Count > 0) ? items : DefaultItems();
            float effectiveScale = (float.IsNaN(dpiScale) || float.IsInfinity(dpiScale) || dpiScale <= 0.0f)
                ? 1.0f
                : Math.Max(0.5f, Math.Min(4.0f, dpiScale));
            int maxWidth = availableScreenWidthPx < 0 ? 0 : availableScreenWidthPx;

            List<ToolbarItemSpec> visible = new List<ToolbarItemSpec>();
            List<ToolbarItemSpec> overflow = new List<ToolbarItemSpec>();

            for (int i = 0; i < source.Count; i++)
            {
                ToolbarItemSpec item = source[i];
                if (item == null)
                {
                    continue;
                }
                ToolbarItemSpec copy = item.Clone();
                if (!copy.Visible)
                {
                    overflow.Add(copy);
                }
                else
                {
                    visible.Add(copy);
                }
            }

            while (visible.Count > 0 && ComputeToolbarWidthPx(visible, effectiveScale) > maxWidth)
            {
                int evictIdx = SelectLowestPriorityIndex(visible);
                ToolbarItemSpec evicted = visible[evictIdx];
                visible.RemoveAt(evictIdx);
                overflow.Add(evicted);
            }

            int totalWidth = ComputeToolbarWidthPx(visible, effectiveScale);
            ToolbarLayoutPlan plan = new ToolbarLayoutPlan();
            plan.VisibleItems = visible;
            plan.OverflowItems = overflow;
            plan.TotalWidthPx = totalWidth;
            plan.FitsAvailableWidth = totalWidth <= maxWidth;
            return plan;
        }

        private static int ComputeToolbarWidthPx(IList<ToolbarItemSpec> visibleItems, float scale)
        {
            int x = ScalePx(12, scale);
            int lastGroup = -1;
            for (int i = 0; i < visibleItems.Count; i++)
            {
                ToolbarItemSpec item = visibleItems[i];
                if (lastGroup >= 0 && item.Group != lastGroup)
                {
                    x += ScalePx(17, scale);
                }
                else if (lastGroup >= 0)
                {
                    x += ScalePx(8, scale);
                }
                x += ScalePx(item.DesignWidth > 0 ? item.DesignWidth : 32, scale);
                lastGroup = item.Group;
            }
            if (lastGroup >= 0)
            {
                x += ScalePx(17, scale);
            }
            // Gear / overflow button (32px) + trailing padding (10px)
            x += ScalePx(32, scale) + ScalePx(10, scale);
            return x;
        }

        private static int ScalePx(int designPx, float scale)
        {
            int scaled = (int)Math.Round(designPx * scale);
            return scaled > 0 ? scaled : 1;
        }

        private static int SelectLowestPriorityIndex(IList<ToolbarItemSpec> visibleItems)
        {
            int bestIdx = visibleItems.Count - 1;
            int bestRank = int.MaxValue;
            for (int i = 0; i < visibleItems.Count; i++)
            {
                int rank = GetEvictionRank(visibleItems[i].Id);
                if (rank < bestRank || (rank == bestRank && i > bestIdx))
                {
                    bestRank = rank;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private static int GetEvictionRank(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return 0;
            }
            for (int i = 0; i < OverflowPriorityOrder.Length; i++)
            {
                if (string.Equals(id, OverflowPriorityOrder[i], StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            // Custom unknown items evict after readout but before core primary tools
            return 1;
        }

        private static HashSet<string> ParseIdSet(string csv)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(csv))
            {
                return set;
            }
            string[] parts = csv.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (trimmed.Length > 0)
                {
                    set.Add(trimmed);
                }
            }
            return set;
        }
    }

    public sealed class PreferenceImportPreview
    {
        public PreferenceImportPreview()
        {
            SchemaVersion = "";
            Valid = false;
            Errors = new List<string>();
            Changes = new Dictionary<string, string>(StringComparer.Ordinal);
            ExcludedCategories = new string[0];
        }

        public string SchemaVersion { get; set; }
        public bool Valid { get; set; }
        public List<string> Errors { get; set; }
        public Dictionary<string, string> Changes { get; set; }
        public string[] ExcludedCategories { get; set; }
    }

    public static class PreferenceTransferService
    {
        public const string CurrentSchemaVersion = "1.0";

        private static readonly string[] BaseExcludedCategories =
        {
            "history",
            "screenshots",
            "grants",
            "sessions",
            "diagnostics",
            "secrets"
        };

        private static readonly string[] ForbiddenCategoryKeys =
        {
            "history",
            "screenshots",
            "grants",
            "sessions",
            "diagnostics",
            "secrets",
            "secret",
            "token",
            "password",
            "apikey",
            "api_key",
            "credential",
            "credentials",
            "privatekey",
            "private_key",
            "auth",
            "authorization",
            "cookie",
            "bearer",
            "ocrtext",
            "clipboard"
        };

        private static readonly string[] ValidFormats =
        {
            "png", "jpg", "jpeg", "bmp", "gif", "tif", "tiff"
        };

        private static readonly string[] ValidHistoryModes =
        {
            "off", "session", "durable"
        };

        private static readonly string[] ValidClipboardModes =
        {
            "image", "file", "path", "path_powershell", "path_cmd", "path_posix"
        };

        private static readonly string[] AllowedTopLevelKeys =
        {
            "schemaVersion", "edition", "kind", "preferences"
        };

        private static readonly string[] AllowedPreferenceKeys =
        {
            "selectionHintDone",
            "copyMessageHidden",
            "copyMessageOnTop",
            "copyOnSave",
            "hiddenButtons",
            "toolbarOrder",
            "toolbarCollapsedGroups",
            "defaultFormat",
            "jpegQuality",
            "filenameTemplate",
            "lastColorRgb",
            "lastPenWidth",
            "rememberStylePerTool",
            "toolColors",
            "toolWidths",
            "shortcutBindings",
            "preferredClipboardMode",
            "persistLastCaptureRegion",
            "previewDurationMs",
            "previewMuted",
            "previewHoverPause",
            "historyMode",
            "globalHotkeyEnabled",
            "globalHotkeyModifiers",
            "globalHotkeyVk",
            "globalHotkeyLabel",
            "saveFolder",
            "dataRoot",
            "recentSaveFolders"
        };

        private static readonly string[] MachineLocalPathKeys =
        {
            "saveFolder",
            "dataRoot",
            "recentSaveFolders"
        };

        public static string ExportPreferencesJson(EccentricSettings settings, bool includeLocalSavePaths)
        {
            EccentricSettings cfg = settings ?? new EccentricSettings("");
            JsonValue prefs = JsonValue.Object();

            prefs.Set("selectionHintDone", JsonValue.FromBool(cfg.SelectionHintDone));
            prefs.Set("copyMessageHidden", JsonValue.FromBool(cfg.CopyMessageHidden));
            prefs.Set("copyMessageOnTop", JsonValue.FromBool(cfg.CopyMessageOnTop));
            prefs.Set("copyOnSave", JsonValue.FromBool(cfg.CopyOnSave));
            prefs.Set("hiddenButtons", JsonValue.FromString(cfg.HiddenButtons ?? ""));
            prefs.Set("toolbarOrder", JsonValue.FromString(cfg.ToolbarOrder ?? EccentricSettings.DefaultToolbarOrder));
            prefs.Set("toolbarCollapsedGroups", JsonValue.FromString(cfg.ToolbarCollapsedGroups ?? ""));
            prefs.Set("defaultFormat", JsonValue.FromString(cfg.DefaultFormat ?? "png"));
            prefs.Set("jpegQuality", JsonValue.FromInt(cfg.JpegQuality));
            prefs.Set("filenameTemplate", JsonValue.FromString(cfg.FilenameTemplate ?? ""));
            prefs.Set("lastColorRgb", JsonValue.FromInt(cfg.LastColorRgb & 0xFFFFFF));
            prefs.Set("lastPenWidth", JsonValue.FromInt(cfg.LastPenWidth));
            prefs.Set("rememberStylePerTool", JsonValue.FromBool(cfg.RememberStylePerTool));

            prefs.Set("toolColors", IntDictionaryToJson(cfg.ToolColors));
            prefs.Set("toolWidths", IntDictionaryToJson(cfg.ToolWidths));
            prefs.Set("shortcutBindings", StringDictionaryToJson(cfg.ShortcutBindings));

            prefs.Set("preferredClipboardMode", JsonValue.FromString(cfg.PreferredClipboardMode ?? "image"));
            prefs.Set("persistLastCaptureRegion", JsonValue.FromBool(cfg.PersistLastCaptureRegion));
            prefs.Set("previewDurationMs", JsonValue.FromInt(cfg.PreviewDurationMs));
            prefs.Set("previewMuted", JsonValue.FromBool(cfg.PreviewMuted));
            prefs.Set("previewHoverPause", JsonValue.FromBool(cfg.PreviewHoverPause));
            prefs.Set("historyMode", JsonValue.FromString(cfg.HistoryMode ?? "session"));
            prefs.Set("globalHotkeyEnabled", JsonValue.FromBool(cfg.GlobalHotkeyEnabled));
            prefs.Set("globalHotkeyModifiers", JsonValue.FromInt(cfg.GlobalHotkeyModifiers));
            prefs.Set("globalHotkeyVk", JsonValue.FromInt(cfg.GlobalHotkeyVk));
            prefs.Set("globalHotkeyLabel", JsonValue.FromString(cfg.GlobalHotkeyLabel ?? ""));

            if (includeLocalSavePaths)
            {
                string reason;
                string saveFolder = cfg.SaveFolder ?? "";
                if (saveFolder.Length == 0 || !PathSafety.IsUnsafeOrRemotePath(saveFolder, out reason))
                {
                    prefs.Set("saveFolder", JsonValue.FromString(saveFolder));
                }
                string dataRoot = cfg.DataRoot ?? "";
                if (dataRoot.Length == 0 || !PathSafety.IsUnsafeOrRemotePath(dataRoot, out reason))
                {
                    prefs.Set("dataRoot", JsonValue.FromString(dataRoot));
                }
                JsonValue recentArr = JsonValue.Array();
                List<string> recents = cfg.RecentSaveFolders;
                if (recents != null)
                {
                    for (int i = 0; i < recents.Count && i < EccentricSettings.MaxRecentSaveFolders; i++)
                    {
                        string folder = recents[i];
                        if (!string.IsNullOrEmpty(folder) && !PathSafety.IsUnsafeOrRemotePath(folder, out reason))
                        {
                            recentArr.Add(JsonValue.FromString(folder));
                        }
                    }
                }
                prefs.Set("recentSaveFolders", recentArr);
            }

            JsonValue root = JsonValue.Object();
            root.Set("schemaVersion", JsonValue.FromString(CurrentSchemaVersion));
            root.Set("edition", JsonValue.FromString(EditionProfile.Eccentric.Id));
            root.Set("kind", JsonValue.FromString("displayshot.preferences"));
            root.Set("preferences", prefs);
            return StrictJson.Serialize(root, true);
        }

        public static bool PreviewImportPreferences(
            string json,
            EccentricSettings target,
            bool allowLocalPaths,
            out PreferenceImportPreview preview)
        {
            ParsedPreferences parsed;
            return ValidateAndParse(json, target, allowLocalPaths, out preview, out parsed);
        }

        public static bool ApplyImportPreferences(
            string json,
            EccentricSettings target,
            bool allowLocalPaths,
            out PreferenceImportPreview preview,
            out string error)
        {
            if (target == null)
            {
                preview = new PreferenceImportPreview();
                preview.Valid = false;
                preview.ExcludedCategories = BuildExcludedCategories(allowLocalPaths);
                preview.Errors.Add("Target settings instance cannot be null.");
                error = "Target settings instance cannot be null.";
                return false;
            }

            ParsedPreferences parsed;
            if (!ValidateAndParse(json, target, allowLocalPaths, out preview, out parsed))
            {
                error = preview.Errors.Count > 0
                    ? string.Join("; ", preview.Errors.ToArray())
                    : "Preference import validation failed.";
                return false;
            }

            ApplyParsedToTarget(parsed, target, allowLocalPaths);
            error = null;
            return true;
        }

        private sealed class ParsedPreferences
        {
            public bool? SelectionHintDone;
            public bool? CopyMessageHidden;
            public bool? CopyMessageOnTop;
            public bool? CopyOnSave;
            public string HiddenButtons;
            public string ToolbarOrder;
            public string ToolbarCollapsedGroups;
            public string DefaultFormat;
            public int? JpegQuality;
            public string FilenameTemplate;
            public int? LastColorRgb;
            public int? LastPenWidth;
            public bool? RememberStylePerTool;
            public Dictionary<string, int> ToolColors;
            public Dictionary<string, int> ToolWidths;
            public Dictionary<string, string> ShortcutBindings;
            public string PreferredClipboardMode;
            public bool? PersistLastCaptureRegion;
            public int? PreviewDurationMs;
            public bool? PreviewMuted;
            public bool? PreviewHoverPause;
            public string HistoryMode;
            public bool? GlobalHotkeyEnabled;
            public int? GlobalHotkeyModifiers;
            public int? GlobalHotkeyVk;
            public string GlobalHotkeyLabel;
            public string SaveFolder;
            public string DataRoot;
            public List<string> RecentSaveFolders;
        }

        private static bool ValidateAndParse(
            string json,
            EccentricSettings target,
            bool allowLocalPaths,
            out PreferenceImportPreview preview,
            out ParsedPreferences parsed)
        {
            preview = new PreferenceImportPreview();
            preview.ExcludedCategories = BuildExcludedCategories(allowLocalPaths);
            parsed = new ParsedPreferences();

            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
            {
                preview.Errors.Add("Preferences JSON payload cannot be empty.");
                preview.Valid = false;
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(json);
            }
            catch (JsonValidationException ex)
            {
                preview.Errors.Add(ex.Message);
                preview.Valid = false;
                return false;
            }

            if (root == null || root.Kind != JsonKind.Object)
            {
                preview.Errors.Add("Preferences payload must be a JSON object.");
                preview.Valid = false;
                return false;
            }

            for (int i = 0; i < root.Keys.Count; i++)
            {
                string topKey = root.Keys[i];
                if (IsForbiddenCategoryOrSecretKey(topKey))
                {
                    preview.Errors.Add("Excluded or secret key '" + topKey + "' is not allowed in preference import.");
                }
                else if (!ContainsOrdinal(AllowedTopLevelKeys, topKey))
                {
                    preview.Errors.Add("Unknown top-level preference key '" + topKey + "'.");
                }
            }

            JsonValue schemaVal = root.Get("schemaVersion");
            if (schemaVal == null || schemaVal.Kind != JsonKind.String)
            {
                preview.Errors.Add("Missing required string field 'schemaVersion'.");
            }
            else
            {
                preview.SchemaVersion = schemaVal.StringValue;
                if (!string.Equals(schemaVal.StringValue, CurrentSchemaVersion, StringComparison.Ordinal))
                {
                    preview.Errors.Add("Unsupported preferences schemaVersion '" + schemaVal.StringValue + "'. Expected '" + CurrentSchemaVersion + "'.");
                }
            }

            JsonValue editionVal = root.Get("edition");
            if (editionVal != null)
            {
                if (editionVal.Kind != JsonKind.String || !string.Equals(editionVal.StringValue, EditionProfile.Eccentric.Id, StringComparison.OrdinalIgnoreCase))
                {
                    preview.Errors.Add("Edition mismatch in preferences import; expected '" + EditionProfile.Eccentric.Id + "'.");
                }
            }

            JsonValue kindVal = root.Get("kind");
            if (kindVal != null)
            {
                if (kindVal.Kind != JsonKind.String || !string.Equals(kindVal.StringValue, "displayshot.preferences", StringComparison.Ordinal))
                {
                    preview.Errors.Add("Invalid preferences 'kind' field.");
                }
            }

            JsonValue prefsVal = root.Get("preferences");
            if (prefsVal == null || prefsVal.Kind != JsonKind.Object)
            {
                preview.Errors.Add("Missing required object field 'preferences'.");
                preview.Valid = false;
                return false;
            }

            for (int i = 0; i < prefsVal.Keys.Count; i++)
            {
                string key = prefsVal.Keys[i];
                JsonValue val = prefsVal.Get(key);

                if (IsForbiddenCategoryOrSecretKey(key))
                {
                    preview.Errors.Add("Excluded or secret key '" + key + "' is not permitted in preferences.");
                    continue;
                }

                if (!ContainsOrdinal(AllowedPreferenceKeys, key))
                {
                    preview.Errors.Add("Unknown preference key '" + key + "'.");
                    continue;
                }

                if (ContainsOrdinal(MachineLocalPathKeys, key))
                {
                    if (!allowLocalPaths)
                    {
                        continue;
                    }
                }

                ValidatePreferenceEntry(key, val, parsed, preview);
            }

            if (preview.Errors.Count == 0 && target != null)
            {
                PopulateDiffSummary(parsed, target, allowLocalPaths, preview.Changes);
            }

            preview.Valid = preview.Errors.Count == 0;
            return preview.Valid;
        }

        private static void ValidatePreferenceEntry(
            string key,
            JsonValue val,
            ParsedPreferences parsed,
            PreferenceImportPreview preview)
        {
            if (val == null || val.Kind == JsonKind.Null)
            {
                preview.Errors.Add("Preference '" + key + "' cannot be null.");
                return;
            }

            switch (key)
            {
                case "selectionHintDone":
                    bool b1;
                    if (!ExpectBool(key, val, preview.Errors, out b1)) return;
                    parsed.SelectionHintDone = b1;
                    return;
                case "copyMessageHidden":
                    bool b2;
                    if (!ExpectBool(key, val, preview.Errors, out b2)) return;
                    parsed.CopyMessageHidden = b2;
                    return;
                case "copyMessageOnTop":
                    bool b3;
                    if (!ExpectBool(key, val, preview.Errors, out b3)) return;
                    parsed.CopyMessageOnTop = b3;
                    return;
                case "copyOnSave":
                    bool b4;
                    if (!ExpectBool(key, val, preview.Errors, out b4)) return;
                    parsed.CopyOnSave = b4;
                    return;
                case "rememberStylePerTool":
                    bool b5;
                    if (!ExpectBool(key, val, preview.Errors, out b5)) return;
                    parsed.RememberStylePerTool = b5;
                    return;
                case "persistLastCaptureRegion":
                    bool b6;
                    if (!ExpectBool(key, val, preview.Errors, out b6)) return;
                    parsed.PersistLastCaptureRegion = b6;
                    return;
                case "previewMuted":
                    bool b7;
                    if (!ExpectBool(key, val, preview.Errors, out b7)) return;
                    parsed.PreviewMuted = b7;
                    return;
                case "previewHoverPause":
                    bool b8;
                    if (!ExpectBool(key, val, preview.Errors, out b8)) return;
                    parsed.PreviewHoverPause = b8;
                    return;
                case "globalHotkeyEnabled":
                    bool b9;
                    if (!ExpectBool(key, val, preview.Errors, out b9)) return;
                    parsed.GlobalHotkeyEnabled = b9;
                    return;

                case "hiddenButtons":
                    string s1;
                    if (!ExpectString(key, val, 1024, preview.Errors, out s1)) return;
                    parsed.HiddenButtons = s1.Trim();
                    return;
                case "toolbarOrder":
                    string s2;
                    if (!ExpectString(key, val, 1024, preview.Errors, out s2)) return;
                    parsed.ToolbarOrder = s2.Trim();
                    return;
                case "toolbarCollapsedGroups":
                    string s3;
                    if (!ExpectString(key, val, 1024, preview.Errors, out s3)) return;
                    parsed.ToolbarCollapsedGroups = s3.Trim();
                    return;
                case "filenameTemplate":
                    string s4;
                    if (!ExpectString(key, val, 256, preview.Errors, out s4)) return;
                    if (s4.Trim().Length == 0)
                    {
                        preview.Errors.Add("Preference 'filenameTemplate' cannot be empty.");
                        return;
                    }
                    parsed.FilenameTemplate = s4.Trim();
                    return;
                case "globalHotkeyLabel":
                    string s5;
                    if (!ExpectString(key, val, 128, preview.Errors, out s5)) return;
                    parsed.GlobalHotkeyLabel = s5.Trim();
                    return;

                case "defaultFormat":
                    string fmt;
                    if (!ExpectString(key, val, 16, preview.Errors, out fmt)) return;
                    string normFmt = fmt.Trim().ToLowerInvariant().TrimStart('.');
                    if (!ContainsOrdinal(ValidFormats, normFmt))
                    {
                        preview.Errors.Add("Invalid 'defaultFormat' value '" + fmt + "'.");
                        return;
                    }
                    parsed.DefaultFormat = normFmt;
                    return;

                case "historyMode":
                    string hMode;
                    if (!ExpectString(key, val, 32, preview.Errors, out hMode)) return;
                    string normHist = hMode.Trim().ToLowerInvariant();
                    if (!ContainsOrdinal(ValidHistoryModes, normHist))
                    {
                        preview.Errors.Add("Invalid 'historyMode' value '" + hMode + "'.");
                        return;
                    }
                    parsed.HistoryMode = normHist;
                    return;

                case "preferredClipboardMode":
                    string cMode;
                    if (!ExpectString(key, val, 32, preview.Errors, out cMode)) return;
                    string normClip = cMode.Trim().ToLowerInvariant();
                    if (!ContainsOrdinal(ValidClipboardModes, normClip))
                    {
                        preview.Errors.Add("Invalid 'preferredClipboardMode' value '" + cMode + "'.");
                        return;
                    }
                    parsed.PreferredClipboardMode = normClip;
                    return;

                case "jpegQuality":
                    int jq;
                    if (!ExpectIntRange(key, val, 1, 100, preview.Errors, out jq)) return;
                    parsed.JpegQuality = jq;
                    return;

                case "lastColorRgb":
                    int rgb;
                    if (!ExpectIntRange(key, val, 0, 0xFFFFFF, preview.Errors, out rgb)) return;
                    parsed.LastColorRgb = rgb;
                    return;

                case "lastPenWidth":
                    int pw;
                    if (!ExpectIntRange(key, val, 1, 256, preview.Errors, out pw)) return;
                    parsed.LastPenWidth = pw;
                    return;

                case "previewDurationMs":
                    long pd;
                    if (!val.AsInt(out pd) || (pd != 0 && (pd < EccentricSettings.MinPreviewDurationMs || pd > EccentricSettings.MaxPreviewDurationMs)))
                    {
                        preview.Errors.Add("Preference 'previewDurationMs' must be 0 or between 1000 and 30000.");
                        return;
                    }
                    parsed.PreviewDurationMs = (int)pd;
                    return;

                case "globalHotkeyModifiers":
                    int hm;
                    if (!ExpectIntRange(key, val, 0, 15, preview.Errors, out hm)) return;
                    parsed.GlobalHotkeyModifiers = hm;
                    return;

                case "globalHotkeyVk":
                    int hvk;
                    if (!ExpectIntRange(key, val, 0, 255, preview.Errors, out hvk)) return;
                    parsed.GlobalHotkeyVk = hvk;
                    return;

                case "toolColors":
                    if (val.Kind != JsonKind.Object)
                    {
                        preview.Errors.Add("Preference 'toolColors' must be a JSON object.");
                        return;
                    }
                    Dictionary<string, int> colors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < val.Keys.Count; i++)
                    {
                        string tk = val.Keys[i];
                        if (string.IsNullOrEmpty(tk) || IsForbiddenCategoryOrSecretKey(tk))
                        {
                            preview.Errors.Add("Invalid key '" + tk + "' in 'toolColors'.");
                            return;
                        }
                        int trgb;
                        if (!ExpectIntRange("toolColors." + tk, val.Get(tk), 0, 0xFFFFFF, preview.Errors, out trgb)) return;
                        colors[tk] = trgb;
                    }
                    parsed.ToolColors = colors;
                    return;

                case "toolWidths":
                    if (val.Kind != JsonKind.Object)
                    {
                        preview.Errors.Add("Preference 'toolWidths' must be a JSON object.");
                        return;
                    }
                    Dictionary<string, int> widths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < val.Keys.Count; i++)
                    {
                        string wk = val.Keys[i];
                        if (string.IsNullOrEmpty(wk) || IsForbiddenCategoryOrSecretKey(wk))
                        {
                            preview.Errors.Add("Invalid key '" + wk + "' in 'toolWidths'.");
                            return;
                        }
                        int tw;
                        if (!ExpectIntRange("toolWidths." + wk, val.Get(wk), 1, 256, preview.Errors, out tw)) return;
                        widths[wk] = tw;
                    }
                    parsed.ToolWidths = widths;
                    return;

                case "shortcutBindings":
                    if (val.Kind != JsonKind.Object)
                    {
                        preview.Errors.Add("Preference 'shortcutBindings' must be a JSON object.");
                        return;
                    }
                    Dictionary<string, string> bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < val.Keys.Count; i++)
                    {
                        string ak = val.Keys[i];
                        if (string.IsNullOrEmpty(ak) || IsForbiddenCategoryOrSecretKey(ak))
                        {
                            preview.Errors.Add("Invalid key '" + ak + "' in 'shortcutBindings'.");
                            return;
                        }
                        string combo;
                        if (!ExpectString("shortcutBindings." + ak, val.Get(ak), 64, preview.Errors, out combo)) return;
                        if (combo.Trim().Length > 0)
                        {
                            int m, vkCode;
                            string normCombo, parseErr;
                            if (!ShortcutParser.TryParseCombo(combo, false, out m, out vkCode, out normCombo, out parseErr))
                            {
                                preview.Errors.Add("Invalid shortcut combo for '" + ak + "': " + parseErr);
                                return;
                            }
                            bindings[ak] = normCombo;
                        }
                        else
                        {
                            bindings[ak] = "";
                        }
                    }
                    parsed.ShortcutBindings = bindings;
                    return;

                case "saveFolder":
                    string sf;
                    if (!ExpectString(key, val, 1024, preview.Errors, out sf)) return;
                    if (sf.Trim().Length > 0)
                    {
                        string unsafeReason;
                        if (PathSafety.IsUnsafeOrRemotePath(sf, out unsafeReason))
                        {
                            preview.Errors.Add("Unsafe 'saveFolder' path: " + unsafeReason);
                            return;
                        }
                    }
                    parsed.SaveFolder = sf.Trim();
                    return;

                case "dataRoot":
                    string dr;
                    if (!ExpectString(key, val, 1024, preview.Errors, out dr)) return;
                    if (dr.Trim().Length > 0)
                    {
                        string unsafeReason;
                        if (PathSafety.IsUnsafeOrRemotePath(dr, out unsafeReason))
                        {
                            preview.Errors.Add("Unsafe 'dataRoot' path: " + unsafeReason);
                            return;
                        }
                    }
                    parsed.DataRoot = dr.Trim();
                    return;

                case "recentSaveFolders":
                    if (val.Kind != JsonKind.Array)
                    {
                        preview.Errors.Add("Preference 'recentSaveFolders' must be an array.");
                        return;
                    }
                    if (val.ArrayValue.Count > EccentricSettings.MaxRecentSaveFolders)
                    {
                        preview.Errors.Add("Preference 'recentSaveFolders' exceeds maximum of 10 entries.");
                        return;
                    }
                    List<string> recentList = new List<string>(val.ArrayValue.Count);
                    for (int i = 0; i < val.ArrayValue.Count; i++)
                    {
                        string itemPath;
                        if (!ExpectString("recentSaveFolders[" + i.ToString(CultureInfo.InvariantCulture) + "]", val.ArrayValue[i], 1024, preview.Errors, out itemPath))
                        {
                            return;
                        }
                        string unsafeReason;
                        if (PathSafety.IsUnsafeOrRemotePath(itemPath, out unsafeReason))
                        {
                            preview.Errors.Add("Unsafe path in 'recentSaveFolders': " + unsafeReason);
                            return;
                        }
                        recentList.Add(itemPath.Trim());
                    }
                    parsed.RecentSaveFolders = recentList;
                    return;
            }
        }

        private static void PopulateDiffSummary(
            ParsedPreferences parsed,
            EccentricSettings target,
            bool allowLocalPaths,
            Dictionary<string, string> changes)
        {
            if (parsed.SelectionHintDone.HasValue && parsed.SelectionHintDone.Value != target.SelectionHintDone)
                changes["selectionHintDone"] = parsed.SelectionHintDone.Value ? "true" : "false";
            if (parsed.CopyMessageHidden.HasValue && parsed.CopyMessageHidden.Value != target.CopyMessageHidden)
                changes["copyMessageHidden"] = parsed.CopyMessageHidden.Value ? "true" : "false";
            if (parsed.CopyMessageOnTop.HasValue && parsed.CopyMessageOnTop.Value != target.CopyMessageOnTop)
                changes["copyMessageOnTop"] = parsed.CopyMessageOnTop.Value ? "true" : "false";
            if (parsed.CopyOnSave.HasValue && parsed.CopyOnSave.Value != target.CopyOnSave)
                changes["copyOnSave"] = parsed.CopyOnSave.Value ? "true" : "false";
            if (parsed.HiddenButtons != null && !string.Equals(parsed.HiddenButtons, target.HiddenButtons ?? "", StringComparison.Ordinal))
                changes["hiddenButtons"] = parsed.HiddenButtons;
            if (parsed.ToolbarOrder != null && !string.Equals(parsed.ToolbarOrder, target.ToolbarOrder ?? "", StringComparison.Ordinal))
                changes["toolbarOrder"] = parsed.ToolbarOrder;
            if (parsed.ToolbarCollapsedGroups != null && !string.Equals(parsed.ToolbarCollapsedGroups, target.ToolbarCollapsedGroups ?? "", StringComparison.Ordinal))
                changes["toolbarCollapsedGroups"] = parsed.ToolbarCollapsedGroups;
            if (parsed.DefaultFormat != null && !string.Equals(parsed.DefaultFormat, target.DefaultFormat ?? "png", StringComparison.OrdinalIgnoreCase))
                changes["defaultFormat"] = parsed.DefaultFormat;
            if (parsed.JpegQuality.HasValue && parsed.JpegQuality.Value != target.JpegQuality)
                changes["jpegQuality"] = parsed.JpegQuality.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.FilenameTemplate != null && !string.Equals(parsed.FilenameTemplate, target.FilenameTemplate ?? "", StringComparison.Ordinal))
                changes["filenameTemplate"] = parsed.FilenameTemplate;
            if (parsed.LastColorRgb.HasValue && parsed.LastColorRgb.Value != target.LastColorRgb)
                changes["lastColorRgb"] = parsed.LastColorRgb.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.LastPenWidth.HasValue && parsed.LastPenWidth.Value != target.LastPenWidth)
                changes["lastPenWidth"] = parsed.LastPenWidth.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.RememberStylePerTool.HasValue && parsed.RememberStylePerTool.Value != target.RememberStylePerTool)
                changes["rememberStylePerTool"] = parsed.RememberStylePerTool.Value ? "true" : "false";
            if (parsed.ToolColors != null)
                changes["toolColors"] = parsed.ToolColors.Count.ToString(CultureInfo.InvariantCulture) + " tool(s)";
            if (parsed.ToolWidths != null)
                changes["toolWidths"] = parsed.ToolWidths.Count.ToString(CultureInfo.InvariantCulture) + " tool(s)";
            if (parsed.ShortcutBindings != null)
                changes["shortcutBindings"] = parsed.ShortcutBindings.Count.ToString(CultureInfo.InvariantCulture) + " binding(s)";
            if (parsed.PreferredClipboardMode != null && !string.Equals(parsed.PreferredClipboardMode, target.PreferredClipboardMode ?? "image", StringComparison.OrdinalIgnoreCase))
                changes["preferredClipboardMode"] = parsed.PreferredClipboardMode;
            if (parsed.PersistLastCaptureRegion.HasValue && parsed.PersistLastCaptureRegion.Value != target.PersistLastCaptureRegion)
                changes["persistLastCaptureRegion"] = parsed.PersistLastCaptureRegion.Value ? "true" : "false";
            if (parsed.PreviewDurationMs.HasValue && parsed.PreviewDurationMs.Value != target.PreviewDurationMs)
                changes["previewDurationMs"] = parsed.PreviewDurationMs.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.PreviewMuted.HasValue && parsed.PreviewMuted.Value != target.PreviewMuted)
                changes["previewMuted"] = parsed.PreviewMuted.Value ? "true" : "false";
            if (parsed.PreviewHoverPause.HasValue && parsed.PreviewHoverPause.Value != target.PreviewHoverPause)
                changes["previewHoverPause"] = parsed.PreviewHoverPause.Value ? "true" : "false";
            if (parsed.HistoryMode != null && !string.Equals(parsed.HistoryMode, target.HistoryMode ?? "session", StringComparison.OrdinalIgnoreCase))
                changes["historyMode"] = parsed.HistoryMode;
            if (parsed.GlobalHotkeyEnabled.HasValue && parsed.GlobalHotkeyEnabled.Value != target.GlobalHotkeyEnabled)
                changes["globalHotkeyEnabled"] = parsed.GlobalHotkeyEnabled.Value ? "true" : "false";
            if (parsed.GlobalHotkeyModifiers.HasValue && parsed.GlobalHotkeyModifiers.Value != target.GlobalHotkeyModifiers)
                changes["globalHotkeyModifiers"] = parsed.GlobalHotkeyModifiers.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.GlobalHotkeyVk.HasValue && parsed.GlobalHotkeyVk.Value != target.GlobalHotkeyVk)
                changes["globalHotkeyVk"] = parsed.GlobalHotkeyVk.Value.ToString(CultureInfo.InvariantCulture);
            if (parsed.GlobalHotkeyLabel != null && !string.Equals(parsed.GlobalHotkeyLabel, target.GlobalHotkeyLabel ?? "", StringComparison.Ordinal))
                changes["globalHotkeyLabel"] = parsed.GlobalHotkeyLabel;

            if (allowLocalPaths)
            {
                if (parsed.SaveFolder != null && !string.Equals(parsed.SaveFolder, target.SaveFolder ?? "", StringComparison.Ordinal))
                    changes["saveFolder"] = parsed.SaveFolder;
                if (parsed.DataRoot != null && !string.Equals(parsed.DataRoot, target.DataRoot ?? "", StringComparison.Ordinal))
                    changes["dataRoot"] = parsed.DataRoot;
                if (parsed.RecentSaveFolders != null)
                    changes["recentSaveFolders"] = parsed.RecentSaveFolders.Count.ToString(CultureInfo.InvariantCulture) + " folder(s)";
            }
        }

        private static void ApplyParsedToTarget(ParsedPreferences parsed, EccentricSettings target, bool allowLocalPaths)
        {
            if (parsed.SelectionHintDone.HasValue) target.SelectionHintDone = parsed.SelectionHintDone.Value;
            if (parsed.CopyMessageHidden.HasValue) target.CopyMessageHidden = parsed.CopyMessageHidden.Value;
            if (parsed.CopyMessageOnTop.HasValue) target.CopyMessageOnTop = parsed.CopyMessageOnTop.Value;
            if (parsed.CopyOnSave.HasValue) target.CopyOnSave = parsed.CopyOnSave.Value;
            if (parsed.HiddenButtons != null) target.HiddenButtons = parsed.HiddenButtons;
            if (parsed.ToolbarOrder != null) target.ToolbarOrder = parsed.ToolbarOrder;
            if (parsed.ToolbarCollapsedGroups != null) target.ToolbarCollapsedGroups = parsed.ToolbarCollapsedGroups;
            if (parsed.DefaultFormat != null) target.DefaultFormat = parsed.DefaultFormat;
            if (parsed.JpegQuality.HasValue) target.JpegQuality = parsed.JpegQuality.Value;
            if (parsed.FilenameTemplate != null) target.FilenameTemplate = parsed.FilenameTemplate;
            if (parsed.LastColorRgb.HasValue) target.LastColorRgb = parsed.LastColorRgb.Value;
            if (parsed.LastPenWidth.HasValue) target.LastPenWidth = parsed.LastPenWidth.Value;
            if (parsed.RememberStylePerTool.HasValue) target.RememberStylePerTool = parsed.RememberStylePerTool.Value;
            if (parsed.ToolColors != null) target.ToolColors = parsed.ToolColors;
            if (parsed.ToolWidths != null) target.ToolWidths = parsed.ToolWidths;
            if (parsed.ShortcutBindings != null) target.ShortcutBindings = parsed.ShortcutBindings;
            if (parsed.PreferredClipboardMode != null) target.PreferredClipboardMode = parsed.PreferredClipboardMode;
            if (parsed.PersistLastCaptureRegion.HasValue) target.PersistLastCaptureRegion = parsed.PersistLastCaptureRegion.Value;
            if (parsed.PreviewDurationMs.HasValue) target.PreviewDurationMs = parsed.PreviewDurationMs.Value;
            if (parsed.PreviewMuted.HasValue) target.PreviewMuted = parsed.PreviewMuted.Value;
            if (parsed.PreviewHoverPause.HasValue) target.PreviewHoverPause = parsed.PreviewHoverPause.Value;
            if (parsed.HistoryMode != null) target.HistoryMode = parsed.HistoryMode;
            if (parsed.GlobalHotkeyEnabled.HasValue) target.GlobalHotkeyEnabled = parsed.GlobalHotkeyEnabled.Value;
            if (parsed.GlobalHotkeyModifiers.HasValue) target.GlobalHotkeyModifiers = parsed.GlobalHotkeyModifiers.Value;
            if (parsed.GlobalHotkeyVk.HasValue) target.GlobalHotkeyVk = parsed.GlobalHotkeyVk.Value;
            if (parsed.GlobalHotkeyLabel != null) target.GlobalHotkeyLabel = parsed.GlobalHotkeyLabel;

            if (allowLocalPaths)
            {
                if (parsed.SaveFolder != null) target.SaveFolder = parsed.SaveFolder;
                if (parsed.DataRoot != null) target.DataRoot = parsed.DataRoot;
                if (parsed.RecentSaveFolders != null) target.RecentSaveFolders = parsed.RecentSaveFolders;
            }
        }

        private static string[] BuildExcludedCategories(bool allowLocalPaths)
        {
            if (allowLocalPaths)
            {
                return (string[])BaseExcludedCategories.Clone();
            }
            string[] all = new string[BaseExcludedCategories.Length + 1];
            Array.Copy(BaseExcludedCategories, all, BaseExcludedCategories.Length);
            all[BaseExcludedCategories.Length] = "machineLocalPaths";
            return all;
        }

        private static bool IsForbiddenCategoryOrSecretKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string lower = key.Trim().ToLowerInvariant();
            for (int i = 0; i < ForbiddenCategoryKeys.Length; i++)
            {
                if (string.Equals(lower, ForbiddenCategoryKeys[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            if (lower.IndexOf("secret", StringComparison.Ordinal) >= 0
                || lower.IndexOf("password", StringComparison.Ordinal) >= 0
                || lower.IndexOf("token", StringComparison.Ordinal) >= 0
                || lower.IndexOf("apikey", StringComparison.Ordinal) >= 0
                || lower.IndexOf("credential", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
            return false;
        }

        private static bool ContainsOrdinal(string[] list, string item)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], item, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ExpectBool(string key, JsonValue val, List<string> errors, out bool result)
        {
            if (val.Kind != JsonKind.Bool)
            {
                errors.Add("Preference '" + key + "' must be a boolean.");
                result = false;
                return false;
            }
            result = val.BoolValue;
            return true;
        }

        private static bool ExpectString(string key, JsonValue val, int maxLen, List<string> errors, out string result)
        {
            if (val.Kind != JsonKind.String)
            {
                errors.Add("Preference '" + key + "' must be a string.");
                result = null;
                return false;
            }
            if (val.StringValue.Length > maxLen)
            {
                errors.Add("Preference '" + key + "' exceeds maximum length of " + maxLen.ToString(CultureInfo.InvariantCulture) + ".");
                result = null;
                return false;
            }
            result = val.StringValue;
            return true;
        }

        private static bool ExpectIntRange(string key, JsonValue val, int minVal, int maxVal, List<string> errors, out int result)
        {
            long raw;
            if (!val.AsInt(out raw) || raw < minVal || raw > maxVal)
            {
                errors.Add("Preference '" + key + "' must be an integer between "
                    + minVal.ToString(CultureInfo.InvariantCulture) + " and "
                    + maxVal.ToString(CultureInfo.InvariantCulture) + ".");
                result = 0;
                return false;
            }
            result = (int)raw;
            return true;
        }

        private static JsonValue IntDictionaryToJson(Dictionary<string, int> dict)
        {
            JsonValue obj = JsonValue.Object();
            if (dict == null || dict.Count == 0)
            {
                return obj;
            }
            List<string> keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                obj.Set(k, JsonValue.FromInt(dict[k]));
            }
            return obj;
        }

        private static JsonValue StringDictionaryToJson(Dictionary<string, string> dict)
        {
            JsonValue obj = JsonValue.Object();
            if (dict == null || dict.Count == 0)
            {
                return obj;
            }
            List<string> keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                obj.Set(k, JsonValue.FromString(dict[k] ?? ""));
            }
            return obj;
        }
    }

    public static class DiagnosticsReportBuilder
    {
        public static JsonValue BuildSanitizedReport(
            EccentricSettings settings,
            JsonValue capabilityManifest,
            IntRect[] monitors,
            float[] monitorScales,
            IList<string> recentErrorCodes,
            double? medianCaptureMs,
            long? privateMemoryBytes)
        {
            EditionProfile ed = EditionProfile.Eccentric;
            JsonValue root = JsonValue.Object();
            root.Set("schemaVersion", JsonValue.FromString("1.0"));
            root.Set("generatedAtUtc", JsonValue.FromString(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
            root.Set("version", JsonValue.FromString(ed.AppVersion));
            root.Set("edition", JsonValue.FromString(ed.Id));
            root.Set("protocolVersion", JsonValue.FromString(ed.ProtocolVersion));

            JsonValue env = JsonValue.Object();
            env.Set("osVersion", JsonValue.FromString(SanitizeString(Environment.OSVersion.VersionString)));
            env.Set("platform", JsonValue.FromString(Environment.OSVersion.Platform.ToString()));
            env.Set("architecture", JsonValue.FromString(IntPtr.Size == 8 ? "x64" : "x86"));
            env.Set("is64BitProcess", JsonValue.FromBool(Environment.Is64BitProcess));
            env.Set("is64BitOs", JsonValue.FromBool(Environment.Is64BitOperatingSystem));
            env.Set("clrVersion", JsonValue.FromString(Environment.Version.ToString()));
            env.Set("processorCount", JsonValue.FromInt(Environment.ProcessorCount));
            root.Set("environment", env);

            root.Set("capabilities", capabilityManifest != null ? SanitizeJsonValue(capabilityManifest, null) : JsonValue.Object());

            JsonValue monArr = JsonValue.Array();
            if (monitors != null)
            {
                for (int i = 0; i < monitors.Length; i++)
                {
                    IntRect m = monitors[i];
                    float scale = (monitorScales != null && i < monitorScales.Length && monitorScales[i] > 0.0f)
                        ? monitorScales[i]
                        : 1.0f;
                    JsonValue monObj = JsonValue.Object();
                    monObj.Set("index", JsonValue.FromInt(i));
                    monObj.Set("x", JsonValue.FromInt(m.X));
                    monObj.Set("y", JsonValue.FromInt(m.Y));
                    monObj.Set("widthPx", JsonValue.FromInt(m.Width));
                    monObj.Set("heightPx", JsonValue.FromInt(m.Height));
                    monObj.Set("scaleFactor", JsonValue.FromDouble(Math.Round((double)scale, 3)));
                    monArr.Add(monObj);
                }
            }
            root.Set("monitors", monArr);

            JsonValue prefs = JsonValue.Object();
            if (settings != null)
            {
                prefs.Set("defaultFormat", JsonValue.FromString(settings.DefaultFormat ?? "png"));
                prefs.Set("jpegQuality", JsonValue.FromInt(settings.JpegQuality));
                prefs.Set("copyOnSave", JsonValue.FromBool(settings.CopyOnSave));
                prefs.Set("historyMode", JsonValue.FromString(settings.HistoryMode ?? "session"));
                prefs.Set("rememberStylePerTool", JsonValue.FromBool(settings.RememberStylePerTool));
                prefs.Set("persistLastCaptureRegion", JsonValue.FromBool(settings.PersistLastCaptureRegion));
                prefs.Set("preferredClipboardMode", JsonValue.FromString(settings.PreferredClipboardMode ?? "image"));
                prefs.Set("globalHotkeyEnabled", JsonValue.FromBool(settings.GlobalHotkeyEnabled));
                prefs.Set("previewDurationMs", JsonValue.FromInt(settings.PreviewDurationMs));
                prefs.Set("previewMuted", JsonValue.FromBool(settings.PreviewMuted));
                prefs.Set("previewHoverPause", JsonValue.FromBool(settings.PreviewHoverPause));
                prefs.Set("hasCustomSaveFolder", JsonValue.FromBool(!string.IsNullOrEmpty(settings.SaveFolder)));
                prefs.Set("hasCustomDataRoot", JsonValue.FromBool(!string.IsNullOrEmpty(settings.DataRoot)));
                prefs.Set("recentSaveFolderCount", JsonValue.FromInt(settings.RecentSaveFolders != null ? settings.RecentSaveFolders.Count : 0));
            }
            root.Set("preferences", prefs);

            Dictionary<string, int> errorCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int totalErrors = 0;
            if (recentErrorCodes != null)
            {
                for (int i = 0; i < recentErrorCodes.Count; i++)
                {
                    string code = SanitizeErrorCode(recentErrorCodes[i]);
                    if (code.Length == 0)
                    {
                        continue;
                    }
                    int count;
                    errorCounts.TryGetValue(code, out count);
                    errorCounts[code] = count + 1;
                    totalErrors++;
                }
            }
            JsonValue errorObj = JsonValue.Object();
            errorObj.Set("total", JsonValue.FromInt(totalErrors));
            JsonValue countsObj = JsonValue.Object();
            List<string> sortedCodes = new List<string>(errorCounts.Keys);
            sortedCodes.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedCodes.Count; i++)
            {
                string k = sortedCodes[i];
                countsObj.Set(k, JsonValue.FromInt(errorCounts[k]));
            }
            errorObj.Set("counts", countsObj);
            root.Set("errorCodes", errorObj);

            JsonValue bench = JsonValue.Object();
            bench.Set("medianCaptureMs", medianCaptureMs.HasValue && !double.IsNaN(medianCaptureMs.Value) && !double.IsInfinity(medianCaptureMs.Value)
                ? JsonValue.FromDouble(Math.Round(medianCaptureMs.Value, 3))
                : JsonValue.Null());
            bench.Set("privateMemoryBytes", privateMemoryBytes.HasValue && privateMemoryBytes.Value >= 0
                ? JsonValue.FromInt(privateMemoryBytes.Value)
                : JsonValue.Null());
            root.Set("benchmarks", bench);

            return root;
        }

        public static bool ExportReportToFile(string targetPath, JsonValue report, bool allowOverwrite, out string error)
        {
            if (report == null)
            {
                error = "Diagnostics report cannot be null.";
                return false;
            }

            string json;
            try
            {
                json = StrictJson.Serialize(report, true);
            }
            catch (Exception ex)
            {
                error = "Unable to serialize diagnostics report: " + ex.Message;
                return false;
            }

            return PathSafety.AtomicWriteText(targetPath, json, allowOverwrite, out error);
        }

        private static JsonValue SanitizeJsonValue(JsonValue value, string keyHint)
        {
            if (value == null || value.Kind == JsonKind.Null)
            {
                return JsonValue.Null();
            }
            if (!string.IsNullOrEmpty(keyHint) && IsSensitiveKey(keyHint))
            {
                return JsonValue.FromString("<REDACTED>");
            }

            switch (value.Kind)
            {
                case JsonKind.Bool:
                    return JsonValue.FromBool(value.BoolValue);
                case JsonKind.Int:
                    return JsonValue.FromInt(value.IntValue);
                case JsonKind.Double:
                    return JsonValue.FromDouble(value.DoubleValue);
                case JsonKind.String:
                    return JsonValue.FromString(SanitizeString(value.StringValue));
                case JsonKind.Array:
                    JsonValue arr = JsonValue.Array();
                    if (value.ArrayValue != null)
                    {
                        for (int i = 0; i < value.ArrayValue.Count; i++)
                        {
                            arr.Add(SanitizeJsonValue(value.ArrayValue[i], keyHint));
                        }
                    }
                    return arr;
                case JsonKind.Object:
                    JsonValue obj = JsonValue.Object();
                    if (value.Keys != null)
                    {
                        for (int i = 0; i < value.Keys.Count; i++)
                        {
                            string k = value.Keys[i];
                            if (IsForbiddenDiagnosticsField(k))
                            {
                                continue;
                            }
                            obj.Set(k, SanitizeJsonValue(value.Get(k), k));
                        }
                    }
                    return obj;
                default:
                    return JsonValue.Null();
            }
        }

        private static bool IsForbiddenDiagnosticsField(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string lower = key.Trim().ToLowerInvariant();
            return lower == "screenshot"
                || lower == "screenshots"
                || lower == "ocrtext"
                || lower == "clipboard"
                || lower == "clipboardcontent"
                || lower == "imagebytes"
                || lower == "imagebase64"
                || lower == "rawbytes";
        }

        private static bool IsSensitiveKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string lower = key.Trim().ToLowerInvariant();
            return lower.IndexOf("secret", StringComparison.Ordinal) >= 0
                || lower.IndexOf("token", StringComparison.Ordinal) >= 0
                || lower.IndexOf("password", StringComparison.Ordinal) >= 0
                || lower.IndexOf("apikey", StringComparison.Ordinal) >= 0
                || lower.IndexOf("api_key", StringComparison.Ordinal) >= 0
                || lower.IndexOf("credential", StringComparison.Ordinal) >= 0
                || lower.IndexOf("authorization", StringComparison.Ordinal) >= 0
                || lower.IndexOf("cookie", StringComparison.Ordinal) >= 0
                || lower.IndexOf("privatekey", StringComparison.Ordinal) >= 0
                || lower.IndexOf("ocr", StringComparison.Ordinal) >= 0
                || lower.IndexOf("clipboard", StringComparison.Ordinal) >= 0;
        }

        internal static string SanitizeString(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return "";
            }

            string result = raw;
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile) && userProfile.Length > 2)
                {
                    result = ReplaceOrdinalIgnoreCase(result, userProfile, "<USER_PROFILE>");
                    string alt = userProfile.Replace('\\', '/');
                    if (!string.Equals(alt, userProfile, StringComparison.Ordinal))
                    {
                        result = ReplaceOrdinalIgnoreCase(result, alt, "<USER_PROFILE>");
                    }
                }
            }
            catch (Exception)
            {
            }

            result = RedactPathUserSegment(result, "\\Users\\", '\\');
            result = RedactPathUserSegment(result, "/Users/", '/');
            result = RedactPathUserSegment(result, "/home/", '/');

            string userName = "";
            try
            {
                userName = Environment.UserName ?? "";
            }
            catch (Exception)
            {
                userName = "";
            }
            if (userName.Length >= 3)
            {
                result = ReplaceOrdinalIgnoreCase(result, "\\" + userName + "\\", "\\<USER>\\");
                result = ReplaceOrdinalIgnoreCase(result, "/" + userName + "/", "/<USER>/");
            }

            result = RedactSecretMarkers(result);
            return result;
        }

        private static string RedactPathUserSegment(string input, string prefix, char sep)
        {
            if (string.IsNullOrEmpty(input)) return input;
            StringBuilder sb = new StringBuilder(input.Length);
            int idx = 0;
            while (idx < input.Length)
            {
                int hit = input.IndexOf(prefix, idx, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    sb.Append(input, idx, input.Length - idx);
                    break;
                }
                sb.Append(input, idx, hit - idx);
                sb.Append(prefix);
                int segStart = hit + prefix.Length;
                int segEnd = segStart;
                while (segEnd < input.Length && input[segEnd] != '\\' && input[segEnd] != '/' && input[segEnd] != '"' && input[segEnd] != '\'' && !char.IsWhiteSpace(input[segEnd]))
                {
                    segEnd++;
                }
                if (segEnd > segStart)
                {
                    sb.Append("<USER>");
                    idx = segEnd;
                }
                else
                {
                    idx = segStart;
                }
                if (idx < input.Length && input[idx] == sep)
                {
                    sb.Append(sep);
                    idx++;
                }
            }
            return sb.ToString();
        }

        private static string RedactSecretMarkers(string input)
        {
            string[] markers = { "token=", "secret=", "password=", "apikey=", "api_key=", "bearer " };
            string result = input;
            for (int m = 0; m < markers.Length; m++)
            {
                string marker = markers[m];
                int searchFrom = 0;
                while (searchFrom < result.Length)
                {
                    int hit = result.IndexOf(marker, searchFrom, StringComparison.OrdinalIgnoreCase);
                    if (hit < 0) break;
                    int valStart = hit + marker.Length;
                    int valEnd = valStart;
                    while (valEnd < result.Length && !char.IsWhiteSpace(result[valEnd]) && result[valEnd] != ';' && result[valEnd] != '&' && result[valEnd] != ',')
                    {
                        valEnd++;
                    }
                    result = result.Substring(0, valStart) + "<REDACTED>" + result.Substring(valEnd);
                    searchFrom = valStart + "<REDACTED>".Length;
                }
            }
            return result;
        }

        private static string ReplaceOrdinalIgnoreCase(string source, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(oldValue))
            {
                return source;
            }
            StringBuilder sb = new StringBuilder(source.Length);
            int idx = 0;
            while (idx < source.Length)
            {
                int hit = source.IndexOf(oldValue, idx, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    sb.Append(source, idx, source.Length - idx);
                    break;
                }
                sb.Append(source, idx, hit - idx);
                sb.Append(newValue);
                idx = hit + oldValue.Length;
            }
            return sb.ToString();
        }

        private static string SanitizeErrorCode(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return "";
            }
            string trimmed = SanitizeString(raw).Trim();
            if (trimmed.Length == 0)
            {
                return "";
            }
            StringBuilder sb = new StringBuilder(Math.Min(64, trimmed.Length));
            for (int i = 0; i < trimmed.Length && sb.Length < 64; i++)
            {
                char c = trimmed[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.')
                {
                    sb.Append(c);
                }
                else
                {
                    break;
                }
            }
            return sb.ToString();
        }
    }
}
