using System;
using System.IO;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum PathQuoteStyle
    {
        None = 0,
        PowerShell = 1,
        Cmd = 2,
        Posix = 3
    }

    public static class ClipboardFormatting
    {
        static readonly string[] ConcreteModes =
        {
            "image", "file", "path", "path_powershell", "path_cmd", "path_posix"
        };

        public static string FormatPathForShell(string absolutePath, PathQuoteStyle style)
        {
            if (string.IsNullOrEmpty(absolutePath) || absolutePath.Trim().Length == 0)
            {
                throw new ArgumentException("Path cannot be null or empty.", "absolutePath");
            }

            for (int i = 0; i < absolutePath.Length; i++)
            {
                char c = absolutePath[i];
                if (c == '\0' || c < 0x20 || c == 0x7F)
                {
                    throw new ArgumentException("Path contains control characters or newlines.", "absolutePath");
                }
            }

            string reason;
            if (PathSafety.IsUnsafeOrRemotePath(absolutePath, out reason))
            {
                throw new ArgumentException(reason, "absolutePath");
            }

            string trimmed = absolutePath.Trim();
            bool isWinDriveRooted = trimmed.Length >= 3
                && char.IsLetter(trimmed[0])
                && trimmed[1] == ':'
                && (trimmed[2] == '\\' || trimmed[2] == '/');
            bool isPosixRooted = trimmed[0] == '/';
            if (!isWinDriveRooted && !isPosixRooted)
            {
                throw new ArgumentException("Path must be an absolute local path.", "absolutePath");
            }

            switch (style)
            {
                case PathQuoteStyle.None:
                    return trimmed;

                case PathQuoteStyle.PowerShell:
                    return "'" + trimmed.Replace("'", "''") + "'";

                case PathQuoteStyle.Cmd:
                    // Windows filenames cannot contain '"'; sanitize any stray '"' so it cannot break cmd quoting.
                    return "\"" + trimmed.Replace("\"", "_") + "\"";

                case PathQuoteStyle.Posix:
                    return "'" + trimmed.Replace("'", "'\\''") + "'";

                default:
                    throw new ArgumentOutOfRangeException("style");
            }
        }

        public static bool TryParseQuoteStyle(string name, out PathQuoteStyle style)
        {
            style = PathQuoteStyle.None;
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0)
            {
                return false;
            }

            string t = name.Trim().ToLowerInvariant();
            if (t == "none" || t == "raw" || t == "path")
            {
                style = PathQuoteStyle.None;
                return true;
            }
            if (t == "powershell" || t == "ps" || t == "pwsh" || t == "path_powershell")
            {
                style = PathQuoteStyle.PowerShell;
                return true;
            }
            if (t == "cmd" || t == "path_cmd")
            {
                style = PathQuoteStyle.Cmd;
                return true;
            }
            if (t == "posix" || t == "sh" || t == "bash" || t == "zsh" || t == "path_posix")
            {
                style = PathQuoteStyle.Posix;
                return true;
            }
            return false;
        }

        public static bool TryNormalizeClipboardMode(string rawMode, out string normalizedMode)
        {
            normalizedMode = null;
            if (string.IsNullOrEmpty(rawMode) || rawMode.Trim().Length == 0)
            {
                return false;
            }

            string t = rawMode.Trim().ToLowerInvariant();
            for (int i = 0; i < ConcreteModes.Length; i++)
            {
                if (t == ConcreteModes[i])
                {
                    normalizedMode = ConcreteModes[i];
                    return true;
                }
            }
            return false;
        }

        public static bool TryGetQuoteStyleForMode(string mode, out PathQuoteStyle style)
        {
            style = PathQuoteStyle.None;
            string norm;
            if (!TryNormalizeClipboardMode(mode, out norm))
            {
                return false;
            }

            if (norm == "path")
            {
                style = PathQuoteStyle.None;
                return true;
            }
            if (norm == "path_powershell")
            {
                style = PathQuoteStyle.PowerShell;
                return true;
            }
            if (norm == "path_cmd")
            {
                style = PathQuoteStyle.Cmd;
                return true;
            }
            if (norm == "path_posix")
            {
                style = PathQuoteStyle.Posix;
                return true;
            }
            return false;
        }

        public static string ResolveDestinationFormat(string explicitMode, string configuredPreference, string foregroundProcessHint)
        {
            string resolved;
            if (TryNormalizeClipboardMode(explicitMode, out resolved))
            {
                return resolved;
            }

            if (TryNormalizeClipboardMode(configuredPreference, out resolved))
            {
                return resolved;
            }

            string hinted = ResolveTerminalHint(foregroundProcessHint);
            if (!string.IsNullOrEmpty(hinted))
            {
                return hinted;
            }

            return "image";
        }

        static string ResolveTerminalHint(string foregroundProcessHint)
        {
            if (string.IsNullOrEmpty(foregroundProcessHint) || foregroundProcessHint.Trim().Length == 0)
            {
                return null;
            }

            string name = foregroundProcessHint.Trim();
            int lastSlash = name.LastIndexOfAny(new char[] { '\\', '/' });
            if (lastSlash >= 0 && lastSlash + 1 < name.Length)
            {
                name = name.Substring(lastSlash + 1);
            }

            string lower = name.ToLowerInvariant();
            if (lower.EndsWith(".exe", StringComparison.Ordinal))
            {
                lower = lower.Substring(0, lower.Length - 4);
            }

            if (lower == "powershell" || lower == "pwsh" || lower == "wt" || lower == "windowsterminal")
            {
                return "path_powershell";
            }
            if (lower == "cmd")
            {
                return "path_cmd";
            }
            if (lower == "bash" || lower == "sh" || lower == "zsh" || lower == "fish"
                || lower == "wsl" || lower == "git-bash" || lower == "mintty")
            {
                return "path_posix";
            }

            return null;
        }
    }
}
