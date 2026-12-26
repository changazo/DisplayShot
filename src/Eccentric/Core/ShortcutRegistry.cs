using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DisplayShot.Eccentric.Core
{
    public sealed class ShortcutBinding
    {
        public string ActionId { get; set; }
        public string Label { get; set; }
        public bool IsGlobal { get; set; }
        public bool Enabled { get; set; }
        public int Modifiers { get; set; }
        public int VirtualKey { get; set; }
        public string DisplayCombo { get; set; }
        public bool RegistrationConflict { get; set; }
        public string ConflictMessage { get; set; }
    }

    public static class ShortcutParser
    {
        public const int ModAlt = 1;
        public const int ModControl = 2;
        public const int ModShift = 4;
        public const int ModWin = 8;

        public const int VkBackspace = 0x08;
        public const int VkTab = 0x09;
        public const int VkEnter = 0x0D;
        public const int VkEscape = 0x1B;
        public const int VkSpace = 0x20;
        public const int VkEnd = 0x23;
        public const int VkHome = 0x24;
        public const int VkLeft = 0x25;
        public const int VkUp = 0x26;
        public const int VkRight = 0x27;
        public const int VkDown = 0x28;
        public const int VkPrintScreen = 0x2C;
        public const int VkInsert = 0x2D;
        public const int VkDelete = 0x2E;

        public static bool TryParseCombo(string combo, out int modifiers, out int vk, out string normalized, out string error)
        {
            return TryParseCombo(combo, false, out modifiers, out vk, out normalized, out error);
        }

        public static bool TryParseCombo(string combo, bool isGlobal, out int modifiers, out int vk, out string normalized, out string error)
        {
            modifiers = 0;
            vk = 0;
            normalized = "";

            if (string.IsNullOrEmpty(combo) || combo.Trim().Length == 0)
            {
                error = "Shortcut combo cannot be empty.";
                return false;
            }

            string trimmed = combo.Trim();
            string[] tokens = trimmed.Split('+');
            int parsedMods = 0;
            int parsedVk = 0;

            for (int i = 0; i < tokens.Length; i++)
            {
                string rawToken = tokens[i].Trim();
                if (rawToken.Length == 0)
                {
                    error = "Shortcut combo contains an empty segment: '" + combo + "'.";
                    return false;
                }

                int modBit;
                if (TryParseModifierToken(rawToken, out modBit))
                {
                    if ((parsedMods & modBit) != 0)
                    {
                        error = "Duplicate modifier '" + rawToken + "' in shortcut combo.";
                        return false;
                    }
                    parsedMods |= modBit;
                    continue;
                }

                int keyVk;
                if (TryParseKeyToken(rawToken, out keyVk))
                {
                    if (parsedVk != 0)
                    {
                        error = "Shortcut combo cannot specify multiple non-modifier keys.";
                        return false;
                    }
                    parsedVk = keyVk;
                    continue;
                }

                error = "Unrecognized key or modifier '" + rawToken + "' in shortcut combo.";
                return false;
            }

            if (parsedVk == 0)
            {
                error = "Shortcut combo must specify a primary key.";
                return false;
            }

            if (isGlobal && !IsAllowedForGlobalHotkey(parsedMods, parsedVk, out error))
            {
                return false;
            }

            modifiers = parsedMods;
            vk = parsedVk;
            normalized = FormatCombo(parsedMods, parsedVk);
            error = null;
            return true;
        }

        public static bool IsAllowedForGlobalHotkey(int modifiers, int vk, out string error)
        {
            if (modifiers == 0)
            {
                bool allowedBare = vk == VkPrintScreen || (vk >= 0x70 && vk <= 0x7B);
                if (!allowedBare)
                {
                    error = "Global hotkeys cannot use a bare unmodified key (use Ctrl, Alt, Shift, or Win, or a function/PrintScreen key).";
                    return false;
                }
            }
            error = null;
            return true;
        }

        public static bool IsReservedTextEditingChord(int modifiers, int vk)
        {
            if (vk == VkEscape)
            {
                return false;
            }

            if (vk == VkLeft || vk == VkRight || vk == VkUp || vk == VkDown)
            {
                return true;
            }

            if (modifiers == ModControl)
            {
                if (vk == 'C' || vk == 'V' || vk == 'X' || vk == 'A' || vk == 'Y')
                {
                    return true;
                }
                if (vk == VkHome || vk == VkEnd || vk == VkDelete || vk == VkInsert || vk == VkBackspace)
                {
                    return true;
                }
                return false;
            }

            if ((modifiers & (ModControl | ModAlt | ModWin)) != 0)
            {
                return false;
            }

            // Unmodified or Shift-modified typing/navigation keys inside text edit box
            if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9'))
            {
                return true;
            }

            if (vk == VkSpace || vk == VkTab || vk == VkEnter || vk == VkBackspace
                || vk == VkDelete || vk == VkInsert || vk == VkHome || vk == VkEnd)
            {
                return true;
            }

            return false;
        }

        public static string FormatCombo(int modifiers, int vk)
        {
            if (vk <= 0)
            {
                return "";
            }

            StringBuilder sb = new StringBuilder();
            if ((modifiers & ModControl) != 0) sb.Append("Ctrl+");
            if ((modifiers & ModAlt) != 0) sb.Append("Alt+");
            if ((modifiers & ModShift) != 0) sb.Append("Shift+");
            if ((modifiers & ModWin) != 0) sb.Append("Win+");
            sb.Append(FormatKeyName(vk));
            return sb.ToString();
        }

        static bool TryParseModifierToken(string token, out int modBit)
        {
            modBit = 0;
            string upper = token.ToUpperInvariant();
            if (upper == "CTRL" || upper == "CONTROL")
            {
                modBit = ModControl;
                return true;
            }
            if (upper == "ALT")
            {
                modBit = ModAlt;
                return true;
            }
            if (upper == "SHIFT")
            {
                modBit = ModShift;
                return true;
            }
            if (upper == "WIN" || upper == "WINDOWS")
            {
                modBit = ModWin;
                return true;
            }
            return false;
        }

        static bool TryParseKeyToken(string token, out int vk)
        {
            vk = 0;
            string upper = token.ToUpperInvariant();
            if (upper.Length == 1)
            {
                char c = upper[0];
                if (c >= 'A' && c <= 'Z')
                {
                    vk = (int)c;
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    vk = (int)c;
                    return true;
                }
            }

            if (upper.StartsWith("F", StringComparison.Ordinal) && upper.Length >= 2 && upper.Length <= 3)
            {
                int fn;
                if (int.TryParse(upper.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out fn)
                    && fn >= 1 && fn <= 12)
                {
                    vk = 0x70 + (fn - 1);
                    return true;
                }
            }

            if (upper == "PRINTSCREEN" || upper == "PRTSC" || upper == "PRTSCN" || upper == "SNAPSHOT")
            {
                vk = VkPrintScreen;
                return true;
            }
            if (upper == "ESCAPE" || upper == "ESC")
            {
                vk = VkEscape;
                return true;
            }
            if (upper == "ENTER" || upper == "RETURN")
            {
                vk = VkEnter;
                return true;
            }
            if (upper == "SPACE" || upper == "SPACEBAR")
            {
                vk = VkSpace;
                return true;
            }
            if (upper == "TAB")
            {
                vk = VkTab;
                return true;
            }
            if (upper == "DELETE" || upper == "DEL")
            {
                vk = VkDelete;
                return true;
            }
            if (upper == "INSERT" || upper == "INS")
            {
                vk = VkInsert;
                return true;
            }
            if (upper == "HOME")
            {
                vk = VkHome;
                return true;
            }
            if (upper == "END")
            {
                vk = VkEnd;
                return true;
            }
            if (upper == "LEFT")
            {
                vk = VkLeft;
                return true;
            }
            if (upper == "UP")
            {
                vk = VkUp;
                return true;
            }
            if (upper == "RIGHT")
            {
                vk = VkRight;
                return true;
            }
            if (upper == "DOWN")
            {
                vk = VkDown;
                return true;
            }
            if (upper == "BACKSPACE" || upper == "BACK")
            {
                vk = VkBackspace;
                return true;
            }

            return false;
        }

        static string FormatKeyName(int vk)
        {
            if (vk >= 'A' && vk <= 'Z')
            {
                return ((char)vk).ToString();
            }
            if (vk >= '0' && vk <= '9')
            {
                return ((char)vk).ToString();
            }
            if (vk >= 0x70 && vk <= 0x7B)
            {
                return "F" + ((vk - 0x70) + 1).ToString(CultureInfo.InvariantCulture);
            }

            switch (vk)
            {
                case VkPrintScreen: return "PrintScreen";
                case VkEscape: return "Escape";
                case VkEnter: return "Enter";
                case VkSpace: return "Space";
                case VkTab: return "Tab";
                case VkDelete: return "Delete";
                case VkInsert: return "Insert";
                case VkHome: return "Home";
                case VkEnd: return "End";
                case VkLeft: return "Left";
                case VkUp: return "Up";
                case VkRight: return "Right";
                case VkDown: return "Down";
                case VkBackspace: return "Backspace";
                default: return "VK_" + vk.ToString("X2", CultureInfo.InvariantCulture);
            }
        }
    }

    public sealed class ShortcutRegistry
    {
        readonly List<ShortcutBinding> _ordered = new List<ShortcutBinding>();
        readonly Dictionary<string, ShortcutBinding> _byId = new Dictionary<string, ShortcutBinding>(StringComparer.OrdinalIgnoreCase);

        public ShortcutRegistry()
        {
            RegisterDefaults();
        }

        public void RegisterDefaults()
        {
            _ordered.Clear();
            _byId.Clear();

            // Global capture hotkeys: disabled by default so zero conflict with DisplayShot Basic (Ctrl+Alt+X)
            AddDefault("capture.interactive", "Interactive Capture", true, false, "");
            AddDefault("capture.delay", "Delayed Capture", true, false, "");
            AddDefault("capture.repeat", "Repeat Last Region", true, false, "");
            AddDefault("capture.monitor", "Capture Monitor", true, false, "");

            // Canvas shortcuts: familiar Basic defaults
            AddDefault("canvas.undo", "Undo", false, true, "Ctrl+Z");
            AddDefault("canvas.redo", "Redo", false, true, "Ctrl+Y");
            AddDefault("canvas.copy", "Copy to Clipboard", false, true, "Ctrl+C");
            AddDefault("canvas.save", "Quick Save", false, true, "Ctrl+S");
            AddDefault("canvas.saveas", "Save As", false, true, "Ctrl+Shift+S");
            AddDefault("canvas.cancel", "Cancel / Close", false, true, "Escape");
            AddDefault("canvas.confirm", "Confirm / Quick Save", false, true, "Enter");
            AddDefault("canvas.pin", "Pin / Float Capture", false, false, "");
        }

        void AddDefault(string actionId, string label, bool isGlobal, bool enabled, string combo)
        {
            int mods = 0;
            int vk = 0;
            string norm = "";
            if (!string.IsNullOrEmpty(combo))
            {
                string err;
                if (!ShortcutParser.TryParseCombo(combo, isGlobal, out mods, out vk, out norm, out err))
                {
                    mods = 0;
                    vk = 0;
                    norm = "";
                    enabled = false;
                }
            }

            ShortcutBinding binding = new ShortcutBinding
            {
                ActionId = actionId,
                Label = label,
                IsGlobal = isGlobal,
                Enabled = enabled,
                Modifiers = mods,
                VirtualKey = vk,
                DisplayCombo = norm,
                RegistrationConflict = false,
                ConflictMessage = ""
            };
            _ordered.Add(binding);
            _byId[actionId] = binding;
        }

        public ShortcutBinding GetBinding(string actionId)
        {
            if (string.IsNullOrEmpty(actionId)) return null;
            ShortcutBinding binding;
            if (_byId.TryGetValue(actionId.Trim(), out binding))
            {
                return binding;
            }
            return null;
        }

        public ShortcutBinding[] GetAllBindings()
        {
            return _ordered.ToArray();
        }

        public ShortcutBinding FindEnabledBinding(bool isGlobal, int modifiers, int vk)
        {
            for (int i = 0; i < _ordered.Count; i++)
            {
                ShortcutBinding b = _ordered[i];
                if (b.IsGlobal == isGlobal && b.Enabled && b.Modifiers == modifiers && b.VirtualKey == vk)
                {
                    return b;
                }
            }
            return null;
        }

        public bool SetBinding(string actionId, bool enabled, string combo, out string error)
        {
            if (string.IsNullOrEmpty(actionId) || actionId.Trim().Length == 0)
            {
                error = "Action ID cannot be empty.";
                return false;
            }

            ShortcutBinding target = GetBinding(actionId);
            if (target == null)
            {
                error = "Unknown shortcut action: '" + actionId + "'.";
                return false;
            }

            string cleanCombo = combo == null ? "" : combo.Trim();
            if (!enabled)
            {
                if (cleanCombo.Length == 0)
                {
                    target.Enabled = false;
                    target.Modifiers = 0;
                    target.VirtualKey = 0;
                    target.DisplayCombo = "";
                    target.RegistrationConflict = false;
                    target.ConflictMessage = "";
                    error = null;
                    return true;
                }

                int disMods, disVk;
                string disNorm;
                if (!ShortcutParser.TryParseCombo(cleanCombo, target.IsGlobal, out disMods, out disVk, out disNorm, out error))
                {
                    return false;
                }

                target.Enabled = false;
                target.Modifiers = disMods;
                target.VirtualKey = disVk;
                target.DisplayCombo = disNorm;
                target.RegistrationConflict = false;
                target.ConflictMessage = "";
                error = null;
                return true;
            }

            if (cleanCombo.Length == 0)
            {
                error = "An enabled shortcut binding requires a valid key combo.";
                return false;
            }

            int mods, vk;
            string norm;
            if (!ShortcutParser.TryParseCombo(cleanCombo, target.IsGlobal, out mods, out vk, out norm, out error))
            {
                return false;
            }

            for (int i = 0; i < _ordered.Count; i++)
            {
                ShortcutBinding other = _ordered[i];
                if (other.IsGlobal != target.IsGlobal || !other.Enabled)
                {
                    continue;
                }
                if (string.Equals(other.ActionId, target.ActionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (other.Modifiers == mods && other.VirtualKey == vk)
                {
                    error = "Shortcut '" + norm + "' conflicts with already enabled action '" + other.ActionId + "'.";
                    return false;
                }
            }

            target.Enabled = true;
            target.Modifiers = mods;
            target.VirtualKey = vk;
            target.DisplayCombo = norm;
            target.RegistrationConflict = false;
            target.ConflictMessage = "";
            error = null;
            return true;
        }

        public void RecordExternalConflict(string actionId, string reason)
        {
            ShortcutBinding target = GetBinding(actionId);
            if (target == null)
            {
                return;
            }

            target.RegistrationConflict = true;
            string comboLabel = string.IsNullOrEmpty(target.DisplayCombo)
                ? target.ActionId
                : target.DisplayCombo;
            string detail = string.IsNullOrEmpty(reason) || reason.Trim().Length == 0
                ? "The operating system could not register this shortcut because it may already be claimed."
                : reason.Trim();

            target.ConflictMessage = comboLabel + " failed global registration (" + detail + "). Use the DisplayShot Eccentric tray icon or menu instead.";
        }

        public void ClearConflict(string actionId)
        {
            ShortcutBinding target = GetBinding(actionId);
            if (target == null)
            {
                return;
            }
            target.RegistrationConflict = false;
            target.ConflictMessage = "";
        }

        public bool ShouldIgnoreDuringTextEdit(int modifiers, int vk)
        {
            return ShortcutParser.IsReservedTextEditingChord(modifiers, vk);
        }

        public void LoadFromSettings(EccentricSettings settings)
        {
            RegisterDefaults();
            if (settings == null || settings.ShortcutBindings == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> kv in settings.ShortcutBindings)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                ShortcutBinding existing = GetBinding(kv.Key);
                if (existing == null) continue;

                string raw = kv.Value ?? "";
                int pipe = raw.IndexOf('|');
                bool enabled = false;
                string combo = "";
                if (pipe >= 0)
                {
                    string flag = raw.Substring(0, pipe).Trim();
                    enabled = flag == "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase);
                    combo = raw.Substring(pipe + 1).Trim();
                }
                else
                {
                    combo = raw.Trim();
                    enabled = combo.Length > 0;
                }

                string err;
                if (!SetBinding(existing.ActionId, enabled, combo, out err))
                {
                    existing.Enabled = false;
                    existing.RegistrationConflict = true;
                    existing.ConflictMessage = err ?? "Invalid or conflicting shortcut configuration.";
                }
            }
        }

        public void SaveToSettings(EccentricSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            if (settings.ShortcutBindings == null)
            {
                settings.ShortcutBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                settings.ShortcutBindings.Clear();
            }

            for (int i = 0; i < _ordered.Count; i++)
            {
                ShortcutBinding b = _ordered[i];
                settings.ShortcutBindings[b.ActionId] = (b.Enabled ? "1|" : "0|") + (b.DisplayCombo ?? "");
            }

            ShortcutBinding interactive = GetBinding("capture.interactive");
            if (interactive != null)
            {
                settings.GlobalHotkeyEnabled = interactive.Enabled;
                settings.GlobalHotkeyModifiers = interactive.Modifiers;
                settings.GlobalHotkeyVk = interactive.VirtualKey;
                settings.GlobalHotkeyLabel = interactive.DisplayCombo ?? "";
            }
        }
    }
}
