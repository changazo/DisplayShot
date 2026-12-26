using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class BasicMigrationPreview
    {
        public string SourcePath;
        public string SaveFolder;
        public bool? CopyOnSave;
        public string HiddenButtons;
        public string[] ExcludedKeys;
    }

    /// <summary>
    /// Portable configuration for DisplayShot Eccentric (DisplayShot.Eccentric.ini).
    /// Completely isolated from Basic's DisplayShot.ini.
    /// </summary>
    public sealed class EccentricSettings
    {
        const string DefaultTemplate = "DisplayShot {yyyy}-{MM}-{dd} {HH}.{mm}.{ss}";
        const int DefaultColorRgb = 0xED1C24;
        public const int MaxRecentSaveFolders = 10;
        public const int DefaultPreviewDurationMs = 6000;
        public const int MinPreviewDurationMs = 1000;
        public const int MaxPreviewDurationMs = 30000;
        public const string DefaultToolbarOrder = "size,rect,oval,line,arrow,brush,text,pixelate,more,undo,close,copy,saveas,save";

        static readonly string[] CompatibleToolbarIds =
        {
            "size", "rect", "oval", "line", "arrow", "brush", "text", "pixelate",
            "undo", "close", "copy", "saveas", "save"
        };

        static readonly string[] MigrationExcludedKeys =
        {
            "GlobalHotkey",
            "Shortcuts",
            "StartWithWindows",
            "Hints",
            "History",
            "Providers",
            "AutomationGrants",
            "Consent"
        };

        static readonly string[] ValidClipboardModes =
        {
            "image", "file", "path", "path_powershell", "path_cmd", "path_posix"
        };

        static EccentricSettings _current;

        bool _selectionHintDone;
        bool _copyMessageHidden;
        bool _copyMessageOnTop;
        string _saveFolder;
        bool _copyOnSave;
        string _hiddenButtons;
        bool _globalHotkeyEnabled;
        int _globalHotkeyModifiers;
        int _globalHotkeyVk;
        string _globalHotkeyLabel;
        string _historyMode;
        string _defaultFormat;
        int _jpegQuality;
        int _lastColorRgb;
        int _lastPenWidth;
        string _dataRoot;
        string _filenameTemplate;
        Dictionary<string, string> _shortcutBindings;
        bool _rememberStylePerTool;
        Dictionary<string, int> _toolColors;
        Dictionary<string, int> _toolWidths;
        bool _persistLastCaptureRegion;
        IntRect? _lastCaptureRect;
        IntRect[] _lastCaptureTopology;
        string _preferredClipboardMode;
        List<string> _recentSaveFolders;
        int _previewDurationMs;
        bool _previewMuted;
        bool _previewHoverPause;
        string _toolbarOrder;
        string _toolbarCollapsedGroups;
        string _appearanceTheme;

        public static EccentricSettings Current
        {
            get
            {
                if (_current == null)
                {
                    _current = new EccentricSettings();
                }
                return _current;
            }
        }

        public static void SetCurrentProfileRoot(string profileRoot)
        {
            _current = new EccentricSettings(profileRoot);
        }

        public EccentricSettings()
            : this(DefaultProfileRoot())
        {
        }

        public EccentricSettings(string profileRoot)
        {
            ProfileRoot = string.IsNullOrEmpty(profileRoot) || profileRoot.Trim().Length == 0
                ? DefaultProfileRoot()
                : profileRoot.Trim();
            ConfigPath = Path.Combine(ProfileRoot, EditionProfile.Eccentric.IniFileName);
            ResetToDefaults();
            Load();
        }

        public string ProfileRoot { get; private set; }
        public string ConfigPath { get; private set; }

        public bool SelectionHintDone
        {
            get { return _selectionHintDone; }
            set { _selectionHintDone = value; }
        }

        public bool CopyMessageHidden
        {
            get { return _copyMessageHidden; }
            set { _copyMessageHidden = value; }
        }

        public bool CopyMessageOnTop
        {
            get { return _copyMessageOnTop; }
            set { _copyMessageOnTop = value; }
        }

        public string SaveFolder
        {
            get { return _saveFolder; }
            set { _saveFolder = value == null ? "" : value.Trim(); }
        }

        public bool CopyOnSave
        {
            get { return _copyOnSave; }
            set { _copyOnSave = value; }
        }

        public string HiddenButtons
        {
            get { return _hiddenButtons; }
            set { _hiddenButtons = value == null ? "" : value.Trim(); }
        }

        public bool GlobalHotkeyEnabled
        {
            get { return _globalHotkeyEnabled; }
            set { _globalHotkeyEnabled = value; }
        }

        public int GlobalHotkeyModifiers
        {
            get { return _globalHotkeyModifiers; }
            set { _globalHotkeyModifiers = value < 0 ? 0 : value; }
        }

        public int GlobalHotkeyVk
        {
            get { return _globalHotkeyVk; }
            set { _globalHotkeyVk = value < 0 ? 0 : value; }
        }

        public string GlobalHotkeyLabel
        {
            get { return _globalHotkeyLabel; }
            set { _globalHotkeyLabel = value == null ? "" : value.Trim(); }
        }

        public string HistoryMode
        {
            get { return _historyMode; }
            set { _historyMode = NormalizeHistoryMode(value); }
        }

        public string DefaultFormat
        {
            get { return _defaultFormat; }
            set { _defaultFormat = NormalizeFormat(value); }
        }

        public int JpegQuality
        {
            get { return _jpegQuality; }
            set { _jpegQuality = ClampJpegQuality(value); }
        }

        public int LastColorRgb
        {
            get { return _lastColorRgb; }
            set { _lastColorRgb = value & 0xFFFFFF; }
        }

        public int LastPenWidth
        {
            get { return _lastPenWidth; }
            set { _lastPenWidth = value > 0 ? value : 1; }
        }

        public string DataRoot
        {
            get { return _dataRoot; }
            set { _dataRoot = value == null ? "" : value.Trim(); }
        }

        public string FilenameTemplate
        {
            get { return _filenameTemplate; }
            set
            {
                _filenameTemplate = string.IsNullOrEmpty(value) || value.Trim().Length == 0
                    ? DefaultTemplate
                    : value.Trim();
            }
        }

        public Dictionary<string, string> ShortcutBindings
        {
            get { return _shortcutBindings; }
            set
            {
                _shortcutBindings = value == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
            }
        }

        public bool RememberStylePerTool
        {
            get { return _rememberStylePerTool; }
            set { _rememberStylePerTool = value; }
        }

        public Dictionary<string, int> ToolColors
        {
            get { return _toolColors; }
            set
            {
                _toolColors = value == null
                    ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(value, StringComparer.OrdinalIgnoreCase);
            }
        }

        public Dictionary<string, int> ToolWidths
        {
            get { return _toolWidths; }
            set
            {
                _toolWidths = value == null
                    ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(value, StringComparer.OrdinalIgnoreCase);
            }
        }

        public bool PersistLastCaptureRegion
        {
            get { return _persistLastCaptureRegion; }
            set { _persistLastCaptureRegion = value; }
        }

        public IntRect? LastCaptureRect
        {
            get { return _lastCaptureRect; }
            set { _lastCaptureRect = value; }
        }

        public IntRect[] LastCaptureTopology
        {
            get { return _lastCaptureTopology; }
            set { _lastCaptureTopology = value == null ? null : (IntRect[])value.Clone(); }
        }

        public string PreferredClipboardMode
        {
            get { return _preferredClipboardMode; }
            set { _preferredClipboardMode = NormalizeClipboardMode(value); }
        }

        public List<string> RecentSaveFolders
        {
            get { return new List<string>(_recentSaveFolders); }
            set { _recentSaveFolders = NormalizeRecentSaveFolders(value); }
        }

        public int PreviewDurationMs
        {
            get { return _previewDurationMs; }
            set { _previewDurationMs = NormalizePreviewDurationMs(value); }
        }

        public bool PreviewMuted
        {
            get { return _previewMuted; }
            set { _previewMuted = value; }
        }

        public string AppearanceTheme
        {
            get { return _appearanceTheme ?? "dark"; }
            set { _appearanceTheme = EccentricPalette.FormatMode(EccentricPalette.ParseMode(value)); }
        }

        public bool PreviewHoverPause
        {
            get { return _previewHoverPause; }
            set { _previewHoverPause = value; }
        }

        public string ToolbarOrder
        {
            get { return _toolbarOrder; }
            set { _toolbarOrder = NormalizeToolbarOrder(value); }
        }

        public string ToolbarCollapsedGroups
        {
            get { return _toolbarCollapsedGroups; }
            set { _toolbarCollapsedGroups = NormalizeCsvList(value); }
        }

        public bool AddRecentSaveFolder(string folder)
        {
            string error;
            return AddRecentSaveFolder(folder, out error);
        }

        public bool AddRecentSaveFolder(string folder, out string error)
        {
            string resolved;
            if (!PathSafety.TryResolveLocalPath(folder, out resolved, out error))
            {
                return false;
            }
            if (!PathSafety.TryEnsureWritableRoot(resolved, false, out error))
            {
                return false;
            }

            InsertRecentFolder(resolved);
            error = null;
            return true;
        }

        public bool SelectSaveFolder(string folder)
        {
            string error;
            return SelectSaveFolder(folder, out error);
        }

        public bool SelectSaveFolder(string folder, out string error)
        {
            string resolved;
            if (!PathSafety.TryResolveLocalPath(folder, out resolved, out error))
            {
                return false;
            }
            if (!PathSafety.TryEnsureWritableRoot(resolved, false, out error))
            {
                return false;
            }

            InsertRecentFolder(resolved);
            _saveFolder = resolved;
            error = null;
            return true;
        }

        public void ResetToolbarLayout()
        {
            _toolbarOrder = DefaultToolbarOrder;
            _toolbarCollapsedGroups = "";
            _hiddenButtons = "";
        }

        public int GetColorForTool(string toolId)
        {
            if (_rememberStylePerTool && !string.IsNullOrEmpty(toolId))
            {
                string key = toolId.Trim();
                int color;
                if (key.Length > 0 && _toolColors.TryGetValue(key, out color))
                {
                    return color & 0xFFFFFF;
                }
            }
            return _lastColorRgb;
        }

        public void SetColorForTool(string toolId, int rgb)
        {
            int cleanRgb = rgb & 0xFFFFFF;
            if (_rememberStylePerTool && !string.IsNullOrEmpty(toolId))
            {
                string key = toolId.Trim();
                if (key.Length > 0)
                {
                    _toolColors[key] = cleanRgb;
                    return;
                }
            }
            _lastColorRgb = cleanRgb;
        }

        public int GetWidthForTool(string toolId)
        {
            if (_rememberStylePerTool && !string.IsNullOrEmpty(toolId))
            {
                string key = toolId.Trim();
                int width;
                if (key.Length > 0 && _toolWidths.TryGetValue(key, out width) && width > 0)
                {
                    return width;
                }
            }
            return _lastPenWidth;
        }

        public void SetWidthForTool(string toolId, int width)
        {
            int cleanWidth = width > 0 ? width : 1;
            if (_rememberStylePerTool && !string.IsNullOrEmpty(toolId))
            {
                string key = toolId.Trim();
                if (key.Length > 0)
                {
                    _toolWidths[key] = cleanWidth;
                    return;
                }
            }
            _lastPenWidth = cleanWidth;
        }

        public void ResetToolStyles()
        {
            _toolColors.Clear();
            _toolWidths.Clear();
            _lastColorRgb = DefaultColorRgb;
            _lastPenWidth = 1;
        }

        public void ResetToDefaults()
        {
            _selectionHintDone = false;
            _copyMessageHidden = false;
            _copyMessageOnTop = false;
            _saveFolder = "";
            _copyOnSave = false;
            _hiddenButtons = "";
            _globalHotkeyEnabled = EditionProfile.Eccentric.DefaultHotkeyEnabled; // false per R-06
            _globalHotkeyModifiers = 0;
            _globalHotkeyVk = 0;
            _globalHotkeyLabel = EditionProfile.Eccentric.DefaultHotkeyLabel ?? "";
            _historyMode = "session";
            _defaultFormat = "png";
            _jpegQuality = 92;
            _lastColorRgb = DefaultColorRgb;
            _lastPenWidth = 1;
            _dataRoot = "";
            _filenameTemplate = DefaultTemplate;
            _shortcutBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _rememberStylePerTool = true;
            _toolColors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _toolWidths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _persistLastCaptureRegion = false;
            _lastCaptureRect = null;
            _lastCaptureTopology = null;
            _preferredClipboardMode = "image";
            _recentSaveFolders = new List<string>();
            _previewDurationMs = DefaultPreviewDurationMs;
            _previewMuted = false;
            _previewHoverPause = true;
            _toolbarOrder = DefaultToolbarOrder;
            _toolbarCollapsedGroups = "";
            _appearanceTheme = "dark";
        }

        public void Load()
        {
            ResetToDefaults();
            IniFile ini;
            try
            {
                ini = IniFile.Load(ConfigPath);
            }
            catch (Exception)
            {
                return;
            }

            _selectionHintDone = ini.GetBool("Hints", "SelectionHintDone", false);
            _copyMessageHidden = ini.GetBool("Hints", "CopyMessageHidden", false);
            _copyMessageOnTop = ini.GetBool("Hints", "CopyMessageOnTop", false);

            _saveFolder = (ini.GetString("Save", "Folder", "") ?? "").Trim();
            _copyOnSave = ini.GetBool("Save", "AlsoCopy", false);
            _defaultFormat = NormalizeFormat(ini.GetString("Save", "DefaultFormat", "png"));
            _jpegQuality = ClampJpegQuality(ini.GetInt("Save", "JpegQuality", 92));
            string tmpl = ini.GetString("Save", "FilenameTemplate", DefaultTemplate);
            _filenameTemplate = string.IsNullOrEmpty(tmpl) || tmpl.Trim().Length == 0 ? DefaultTemplate : tmpl.Trim();

            _hiddenButtons = (ini.GetString("Toolbar", "Hidden", "") ?? "").Trim();
            _toolbarOrder = NormalizeToolbarOrder(ini.GetString("Toolbar", "Order", DefaultToolbarOrder));
            _toolbarCollapsedGroups = NormalizeCsvList(ini.GetString("Toolbar", "CollapsedGroups", ""));
            _appearanceTheme = EccentricPalette.FormatMode(EccentricPalette.ParseMode(ini.GetString("Appearance", "Theme", "dark")));

            _previewDurationMs = NormalizePreviewDurationMs(ini.GetInt("Preview", "DurationMs", DefaultPreviewDurationMs));
            _previewMuted = ini.GetBool("Preview", "Muted", false);
            _previewHoverPause = ini.GetBool("Preview", "HoverPause", true);

            _globalHotkeyEnabled = ini.GetBool("Hotkey", "Enabled", false);
            int mods = ini.GetInt("Hotkey", "Modifiers", 0);
            _globalHotkeyModifiers = mods < 0 ? 0 : mods;
            int vk = ini.GetInt("Hotkey", "Vk", 0);
            _globalHotkeyVk = vk < 0 ? 0 : vk;
            _globalHotkeyLabel = (ini.GetString("Hotkey", "Label", "") ?? "").Trim();

            _historyMode = NormalizeHistoryMode(ini.GetString("History", "Mode", "session"));
            _lastColorRgb = ini.GetInt("Annotation", "LastColorRgb", DefaultColorRgb) & 0xFFFFFF;
            int pw = ini.GetInt("Annotation", "LastPenWidth", 1);
            _lastPenWidth = pw > 0 ? pw : 1;
            _rememberStylePerTool = ini.GetBool("Annotation", "RememberStylePerTool", true);

            _dataRoot = (ini.GetString("Storage", "DataRoot", "") ?? "").Trim();

            Dictionary<string, string> rawShortcuts = ReadIniSection(ini, "Shortcuts");
            foreach (KeyValuePair<string, string> kv in rawShortcuts)
            {
                if (!string.IsNullOrEmpty(kv.Key))
                {
                    _shortcutBindings[kv.Key] = kv.Value ?? "";
                }
            }

            Dictionary<string, string> rawColors = ReadIniSection(ini, "ToolColors");
            foreach (KeyValuePair<string, string> kv in rawColors)
            {
                int rgb;
                if (!string.IsNullOrEmpty(kv.Key) && TryParseColorInt(kv.Value, out rgb))
                {
                    _toolColors[kv.Key] = rgb & 0xFFFFFF;
                }
            }

            Dictionary<string, string> rawWidths = ReadIniSection(ini, "ToolWidths");
            foreach (KeyValuePair<string, string> kv in rawWidths)
            {
                int width;
                if (!string.IsNullOrEmpty(kv.Key)
                    && int.TryParse((kv.Value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
                    && width > 0)
                {
                    _toolWidths[kv.Key] = width;
                }
            }

            Dictionary<string, string> rawRecentFolders = ReadIniSection(ini, "RecentFolders");
            _recentSaveFolders = ParseRecentFoldersSection(rawRecentFolders);

            _preferredClipboardMode = NormalizeClipboardMode(ini.GetString("Clipboard", "PreferredMode", "image"));

            _persistLastCaptureRegion = ini.GetBool("Capture", "PersistLastRegion", false);
            if (_persistLastCaptureRegion)
            {
                IntRect rect;
                if (TryParseRect(ini.GetString("Capture", "LastRect", ""), out rect))
                {
                    _lastCaptureRect = rect;
                }
                IntRect[] topo;
                if (TryParseTopology(ini.GetString("Capture", "LastTopology", ""), out topo))
                {
                    _lastCaptureTopology = topo;
                }
            }
        }

        public bool TrySave(out string error)
        {
            string resolvedRoot;
            if (!PathSafety.TryResolveLocalPath(ProfileRoot, out resolvedRoot, out error))
            {
                return false;
            }

            try
            {
                if (!Directory.Exists(resolvedRoot))
                {
                    Directory.CreateDirectory(resolvedRoot);
                }
            }
            catch (Exception ex)
            {
                error = "Unable to prepare profile directory '" + resolvedRoot + "': " + ex.Message;
                return false;
            }

            string targetPath = Path.Combine(resolvedRoot, EditionProfile.Eccentric.IniFileName);
            IniFile ini;
            try
            {
                ini = IniFile.Load(targetPath);
            }
            catch (Exception)
            {
                ini = new IniFile();
            }

            ini.SetBool("Hints", "SelectionHintDone", _selectionHintDone);
            ini.SetBool("Hints", "CopyMessageHidden", _copyMessageHidden);
            ini.SetBool("Hints", "CopyMessageOnTop", _copyMessageOnTop);

            ini.SetString("Save", "Folder", _saveFolder ?? "");
            ini.SetBool("Save", "AlsoCopy", _copyOnSave);
            ini.SetString("Save", "DefaultFormat", _defaultFormat ?? "png");
            ini.SetInt("Save", "JpegQuality", _jpegQuality);
            ini.SetString("Save", "FilenameTemplate", _filenameTemplate ?? DefaultTemplate);

            ini.SetString("Toolbar", "Hidden", _hiddenButtons ?? "");
            ini.SetString("Toolbar", "Order", _toolbarOrder ?? DefaultToolbarOrder);
            ini.SetString("Toolbar", "CollapsedGroups", _toolbarCollapsedGroups ?? "");
            ini.SetString("Appearance", "Theme", _appearanceTheme ?? "dark");

            ini.SetInt("Preview", "DurationMs", _previewDurationMs);
            ini.SetBool("Preview", "Muted", _previewMuted);
            ini.SetBool("Preview", "HoverPause", _previewHoverPause);

            ini.SetBool("Hotkey", "Enabled", _globalHotkeyEnabled);
            ini.SetInt("Hotkey", "Modifiers", _globalHotkeyModifiers);
            ini.SetInt("Hotkey", "Vk", _globalHotkeyVk);
            ini.SetString("Hotkey", "Label", _globalHotkeyLabel ?? "");

            ini.SetString("History", "Mode", _historyMode ?? "session");
            ini.SetInt("Annotation", "LastColorRgb", _lastColorRgb);
            ini.SetInt("Annotation", "LastPenWidth", _lastPenWidth);
            ini.SetBool("Annotation", "RememberStylePerTool", _rememberStylePerTool);

            ini.SetString("Storage", "DataRoot", _dataRoot ?? "");

            SyncStringSection(ini, "Shortcuts", _shortcutBindings);
            SyncIntSection(ini, "ToolColors", _toolColors, true);
            SyncIntSection(ini, "ToolWidths", _toolWidths, false);

            Dictionary<string, string> recentMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _recentSaveFolders.Count && i < MaxRecentSaveFolders; i++)
            {
                recentMap[i.ToString(CultureInfo.InvariantCulture)] = _recentSaveFolders[i];
            }
            SyncStringSection(ini, "RecentFolders", recentMap);

            ini.SetString("Clipboard", "PreferredMode", _preferredClipboardMode ?? "image");

            ini.SetBool("Capture", "PersistLastRegion", _persistLastCaptureRegion);
            if (_persistLastCaptureRegion && _lastCaptureRect.HasValue && !_lastCaptureRect.Value.IsEmpty)
            {
                ini.SetString("Capture", "LastRect", FormatRect(_lastCaptureRect.Value));
                if (_lastCaptureTopology != null && _lastCaptureTopology.Length > 0)
                {
                    ini.SetString("Capture", "LastTopology", FormatTopology(_lastCaptureTopology));
                }
                else
                {
                    ini.RemoveKey("Capture", "LastTopology");
                }
            }
            else
            {
                ini.RemoveKey("Capture", "LastRect");
                ini.RemoveKey("Capture", "LastTopology");
            }

            return ini.TrySave(targetPath, out error);
        }

        public bool SaveBestEffort()
        {
            try
            {
                string error;
                return TrySave(out error);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string DefaultBasicIniPath()
        {
            return Path.Combine(DefaultProfileRoot(), EditionProfile.Basic.IniFileName);
        }

        public static BasicMigrationPreview PreviewMigrationFromBasic(string basicIniPath)
        {
            BasicMigrationPreview preview = new BasicMigrationPreview
            {
                SourcePath = basicIniPath ?? "",
                SaveFolder = null,
                CopyOnSave = null,
                HiddenButtons = null,
                ExcludedKeys = (string[])MigrationExcludedKeys.Clone()
            };

            if (string.IsNullOrEmpty(basicIniPath) || basicIniPath.Trim().Length == 0)
            {
                return preview;
            }

            string reason;
            if (PathSafety.IsUnsafeOrRemotePath(basicIniPath, out reason) || !File.Exists(basicIniPath))
            {
                return preview;
            }

            IniFile basicIni = LoadIniReadOnly(basicIniPath);
            if (basicIni == null)
            {
                return preview;
            }

            if (basicIni.HasKey("Save", "Folder"))
            {
                string folder = (basicIni.GetString("Save", "Folder", "") ?? "").Trim();
                string folderUnsafeReason;
                if (folder.Length == 0 || !PathSafety.IsUnsafeOrRemotePath(folder, out folderUnsafeReason))
                {
                    preview.SaveFolder = folder;
                }
            }

            if (basicIni.HasKey("Save", "AlsoCopy"))
            {
                string rawCopy = (basicIni.GetString("Save", "AlsoCopy", "") ?? "").Trim();
                bool parsedCopy;
                if (TryParseIniBool(rawCopy, out parsedCopy))
                {
                    preview.CopyOnSave = parsedCopy;
                }
            }

            if (basicIni.HasKey("Toolbar", "Hidden"))
            {
                string rawHidden = (basicIni.GetString("Toolbar", "Hidden", "") ?? "").Trim();
                preview.HiddenButtons = FilterCompatibleToolbarIds(rawHidden);
            }

            return preview;
        }

        public bool ApplyMigrationFromBasic(string basicIniPath, out string error)
        {
            if (string.IsNullOrEmpty(basicIniPath) || basicIniPath.Trim().Length == 0)
            {
                error = "Basic settings path cannot be empty.";
                return false;
            }

            string resolvedBasicPath;
            if (!PathSafety.TryResolveLocalPath(basicIniPath, out resolvedBasicPath, out error))
            {
                return false;
            }

            if (!File.Exists(resolvedBasicPath))
            {
                error = "Basic settings file not found: " + resolvedBasicPath;
                return false;
            }

            BasicMigrationPreview preview = PreviewMigrationFromBasic(resolvedBasicPath);
            if (preview.SaveFolder != null)
            {
                SaveFolder = preview.SaveFolder;
            }
            if (preview.CopyOnSave.HasValue)
            {
                CopyOnSave = preview.CopyOnSave.Value;
            }
            if (preview.HiddenButtons != null)
            {
                HiddenButtons = preview.HiddenButtons;
            }

            return TrySave(out error);
        }

        static IniFile LoadIniReadOnly(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(fs, new UTF8Encoding(false), true))
                {
                    return IniFile.Parse(reader.ReadToEnd());
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        static bool TryParseIniBool(string raw, out bool value)
        {
            value = false;
            if (string.IsNullOrEmpty(raw)) return false;
            string t = raw.Trim();
            if (string.Equals(t, "1", StringComparison.Ordinal) ||
                string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "yes", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "on", StringComparison.OrdinalIgnoreCase))
            {
                value = true;
                return true;
            }
            if (string.Equals(t, "0", StringComparison.Ordinal) ||
                string.Equals(t, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "no", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t, "off", StringComparison.OrdinalIgnoreCase))
            {
                value = false;
                return true;
            }
            return false;
        }

        static string FilterCompatibleToolbarIds(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            HashSet<string> allowed = new HashSet<string>(CompatibleToolbarIds, StringComparer.OrdinalIgnoreCase);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> kept = new List<string>();
            string[] parts = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string id = parts[i].Trim();
                if (id.Length == 0 || !allowed.Contains(id) || seen.Contains(id)) continue;
                seen.Add(id);
                kept.Add(id.ToLowerInvariant());
            }
            return string.Join(",", kept.ToArray());
        }

        static string NormalizeHistoryMode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "session";
            string t = raw.Trim().ToLowerInvariant();
            if (t == "off" || t == "session" || t == "durable") return t;
            return "session";
        }

        static string NormalizeFormat(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "png";
            string t = raw.Trim().ToLowerInvariant().TrimStart('.');
            if (t == "png" || t == "jpg" || t == "jpeg" || t == "bmp" || t == "gif" || t == "tif" || t == "tiff")
                return t;
            return "png";
        }

        static string NormalizeClipboardMode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "image";
            string t = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < ValidClipboardModes.Length; i++)
            {
                if (t == ValidClipboardModes[i]) return ValidClipboardModes[i];
            }
            return "image";
        }

        static Dictionary<string, string> ReadIniSection(IniFile ini, string sectionName)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ini == null || string.IsNullOrEmpty(sectionName)) return result;
            string serialized = ini.Serialize();
            if (string.IsNullOrEmpty(serialized)) return result;

            bool inSection = false;
            using (StringReader reader = new StringReader(serialized))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed[0] == ';' || trimmed[0] == '#') continue;
                    if (trimmed[0] == '[' && trimmed[trimmed.Length - 1] == ']' && trimmed.Length >= 3)
                    {
                        string sec = trimmed.Substring(1, trimmed.Length - 2).Trim();
                        inSection = string.Equals(sec, sectionName, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!inSection) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    if (key.Length == 0) continue;
                    string val = line.Substring(eq + 1).Trim();
                    result[key] = val;
                }
            }
            return result;
        }

        static void SyncStringSection(IniFile ini, string sectionName, Dictionary<string, string> values)
        {
            Dictionary<string, string> existing = ReadIniSection(ini, sectionName);
            foreach (string existingKey in existing.Keys)
            {
                if (values == null || !values.ContainsKey(existingKey))
                {
                    ini.RemoveKey(sectionName, existingKey);
                }
            }
            if (values == null) return;
            foreach (KeyValuePair<string, string> kv in values)
            {
                if (!string.IsNullOrEmpty(kv.Key) && kv.Key.Trim().Length > 0)
                {
                    ini.SetString(sectionName, kv.Key.Trim(), kv.Value ?? "");
                }
            }
        }

        static void SyncIntSection(IniFile ini, string sectionName, Dictionary<string, int> values, bool maskRgb)
        {
            Dictionary<string, string> existing = ReadIniSection(ini, sectionName);
            foreach (string existingKey in existing.Keys)
            {
                if (values == null || !values.ContainsKey(existingKey))
                {
                    ini.RemoveKey(sectionName, existingKey);
                }
            }
            if (values == null) return;
            foreach (KeyValuePair<string, int> kv in values)
            {
                if (!string.IsNullOrEmpty(kv.Key) && kv.Key.Trim().Length > 0)
                {
                    int val = maskRgb ? (kv.Value & 0xFFFFFF) : (kv.Value > 0 ? kv.Value : 1);
                    ini.SetInt(sectionName, kv.Key.Trim(), val);
                }
            }
        }

        static bool TryParseColorInt(string raw, out int rgb)
        {
            rgb = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            string t = raw.Trim();
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return int.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
            }
            if (t.StartsWith("#", StringComparison.Ordinal))
            {
                return int.TryParse(t.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
            }
            return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out rgb);
        }

        static string FormatRect(IntRect r)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0},{1},{2},{3}",
                r.X, r.Y, r.Width, r.Height);
        }

        static bool TryParseRect(string raw, out IntRect rect)
        {
            rect = IntRect.Empty;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Trim().Split(',');
            if (parts.Length != 4) return false;
            int x, y, w, h;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x)) return false;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y)) return false;
            if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)) return false;
            if (!int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (w <= 0 || h <= 0) return false;
            rect = new IntRect(x, y, w, h);
            return true;
        }

        static string FormatTopology(IntRect[] monitors)
        {
            if (monitors == null || monitors.Length == 0) return "";
            string[] parts = new string[monitors.Length];
            for (int i = 0; i < monitors.Length; i++)
            {
                parts[i] = FormatRect(monitors[i]);
            }
            return string.Join(";", parts);
        }

        static bool TryParseTopology(string raw, out IntRect[] monitors)
        {
            monitors = null;
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0) return false;
            string[] items = raw.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (items.Length == 0) return false;
            List<IntRect> list = new List<IntRect>(items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                IntRect r;
                if (!TryParseRect(items[i], out r)) return false;
                list.Add(r);
            }
            monitors = list.ToArray();
            return true;
        }

        static int ClampJpegQuality(int q)
        {
            if (q < 1) return 1;
            if (q > 100) return 100;
            return q;
        }

        internal static int NormalizePreviewDurationMs(int ms)
        {
            if (ms == 0) return 0;
            if (ms < 0) return DefaultPreviewDurationMs;
            if (ms < MinPreviewDurationMs) return MinPreviewDurationMs;
            if (ms > MaxPreviewDurationMs) return MaxPreviewDurationMs;
            return ms;
        }

        static string NormalizeToolbarOrder(string raw)
        {
            string cleaned = NormalizeCsvList(raw);
            return cleaned.Length == 0 ? DefaultToolbarOrder : cleaned;
        }

        static string NormalizeCsvList(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string[] parts = raw.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> items = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0 || seen.Contains(t)) continue;
                seen.Add(t);
                items.Add(t);
            }
            return string.Join(",", items.ToArray());
        }

        void InsertRecentFolder(string resolvedFolder)
        {
            StringComparison cmp = IsWindowsPlatform() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = _recentSaveFolders.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_recentSaveFolders[i], resolvedFolder, cmp))
                {
                    _recentSaveFolders.RemoveAt(i);
                }
            }
            _recentSaveFolders.Insert(0, resolvedFolder);
            while (_recentSaveFolders.Count > MaxRecentSaveFolders)
            {
                _recentSaveFolders.RemoveAt(_recentSaveFolders.Count - 1);
            }
        }

        static List<string> NormalizeRecentSaveFolders(IList<string> folders)
        {
            List<string> result = new List<string>();
            if (folders == null) return result;
            StringComparer cmp = IsWindowsPlatform() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            HashSet<string> seen = new HashSet<string>(cmp);
            for (int i = 0; i < folders.Count && result.Count < MaxRecentSaveFolders; i++)
            {
                string raw = folders[i];
                string resolved;
                string err;
                if (!PathSafety.TryResolveLocalPath(raw, out resolved, out err)) continue;
                if (seen.Contains(resolved)) continue;
                seen.Add(resolved);
                result.Add(resolved);
            }
            return result;
        }

        static List<string> ParseRecentFoldersSection(Dictionary<string, string> raw)
        {
            if (raw == null || raw.Count == 0) return new List<string>();
            List<KeyValuePair<int, string>> indexed = new List<KeyValuePair<int, string>>();
            foreach (KeyValuePair<string, string> kv in raw)
            {
                if (string.IsNullOrEmpty(kv.Value) || kv.Value.Trim().Length == 0) continue;
                int order;
                string key = (kv.Key ?? "").Trim();
                if (key.StartsWith("Folder", StringComparison.OrdinalIgnoreCase))
                {
                    key = key.Substring(6);
                }
                if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out order))
                {
                    order = int.MaxValue;
                }
                indexed.Add(new KeyValuePair<int, string>(order, kv.Value.Trim()));
            }
            indexed.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b)
            {
                return a.Key.CompareTo(b.Key);
            });
            List<string> paths = new List<string>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++)
            {
                paths.Add(indexed[i].Value);
            }
            return NormalizeRecentSaveFolders(paths);
        }

        static bool IsWindowsPlatform()
        {
            PlatformID platform = Environment.OSVersion.Platform;
            return platform == PlatformID.Win32NT
                || platform == PlatformID.Win32Windows
                || platform == PlatformID.Win32S
                || platform == PlatformID.WinCE;
        }

        static string DefaultProfileRoot()
        {
            Assembly entry = Assembly.GetEntryAssembly();
            string exe = entry != null ? entry.Location : null;
            string dir = string.IsNullOrEmpty(exe) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(exe);
            return string.IsNullOrEmpty(dir) ? "." : dir;
        }
    }
}
