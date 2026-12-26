using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;

namespace DisplayShot.Common
{
    public static class PathSafety
    {
        private static readonly string[] ReservedDeviceNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly char[] ExtraInvalidFileNameChars =
        {
            '<', '>', ':', '"', '/', '\\', '|', '?', '*'
        };

        public static bool IsUnsafeOrRemotePath(string path, out string reason)
        {
            if (string.IsNullOrEmpty(path) || path.Trim().Length == 0)
            {
                reason = "Path is null, empty, or whitespace.";
                return true;
            }

            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                if (c == '\0' || c < 0x20)
                {
                    reason = "Path contains NUL or invalid control character.";
                    return true;
                }
            }

            string trimmed = path.Trim();
            if (trimmed.StartsWith("\\\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                reason = "UNC and Win32 device paths are not permitted.";
                return true;
            }

            if (trimmed.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                reason = "URI scheme paths are not permitted.";
                return true;
            }

            int colonIdx = trimmed.IndexOf(':');
            if (colonIdx > 1)
            {
                int slashIdx = trimmed.IndexOfAny(new char[] { '\\', '/' });
                if (slashIdx < 0 || colonIdx < slashIdx)
                {
                    string prefix = trimmed.Substring(0, colonIdx);
                    if (IsSchemeLikePrefix(prefix))
                    {
                        reason = "URI scheme paths are not permitted.";
                        return true;
                    }
                }
            }

            string[] segments = trimmed.Split(new char[] { '\\', '/' });
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (string.IsNullOrEmpty(seg))
                {
                    continue;
                }
                if (seg.Length == 2 && char.IsLetter(seg[0]) && seg[1] == ':')
                {
                    continue;
                }

                string cleaned = seg.TrimEnd(' ', '.');
                if (cleaned.Length == 0)
                {
                    continue;
                }

                int dotIdx = cleaned.IndexOf('.');
                string baseName = (dotIdx >= 0 ? cleaned.Substring(0, dotIdx) : cleaned).TrimEnd(' ');
                if (IsReservedWindowsDeviceName(baseName))
                {
                    reason = "Path contains reserved Windows device name '" + baseName + "'.";
                    return true;
                }
            }

            reason = null;
            return false;
        }

        public static bool TryResolveLocalPath(string path, out string fullPath, out string error)
        {
            fullPath = null;
            string reason;
            if (IsUnsafeOrRemotePath(path, out reason))
            {
                error = reason;
                return false;
            }

            string resolved;
            try
            {
                resolved = Path.GetFullPath(path.Trim());
            }
            catch (ArgumentException ex)
            {
                error = "Invalid path: " + ex.Message;
                return false;
            }
            catch (NotSupportedException ex)
            {
                error = "Unsupported path format: " + ex.Message;
                return false;
            }
            catch (PathTooLongException ex)
            {
                error = "Path exceeds maximum length: " + ex.Message;
                return false;
            }
            catch (SecurityException ex)
            {
                error = "Path access denied: " + ex.Message;
                return false;
            }

            if (IsUnsafeOrRemotePath(resolved, out reason))
            {
                error = reason;
                return false;
            }

            if (!Path.IsPathRooted(resolved))
            {
                error = "Resolved path is not rooted: " + resolved;
                return false;
            }

            fullPath = TrimTrailingSeparators(resolved);
            error = null;
            return true;
        }

        public static bool TryValidateWithinRoot(string rootDir, string candidatePath, out string resolvedPath, out string error)
        {
            resolvedPath = null;

            string resolvedRoot;
            if (!TryResolveLocalPath(rootDir, out resolvedRoot, out error))
            {
                return false;
            }

            string unsafeReason;
            if (IsUnsafeOrRemotePath(candidatePath, out unsafeReason))
            {
                error = unsafeReason;
                return false;
            }

            string trimmedCandidate = candidatePath.Trim();
            string combined;
            try
            {
                combined = Path.IsPathRooted(trimmedCandidate)
                    ? trimmedCandidate
                    : Path.Combine(resolvedRoot, trimmedCandidate);
            }
            catch (ArgumentException ex)
            {
                error = "Invalid candidate path: " + ex.Message;
                return false;
            }

            string resolvedCandidate;
            if (!TryResolveLocalPath(combined, out resolvedCandidate, out error))
            {
                return false;
            }

            StringComparison cmp = CooperativeCaptureLease.IsWindowsPlatform()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            bool isSame = string.Equals(resolvedCandidate, resolvedRoot, cmp);
            if (!isSame)
            {
                string rootWithSep = EndsWithDirectorySeparator(resolvedRoot)
                    ? resolvedRoot
                    : resolvedRoot + Path.DirectorySeparatorChar;
                if (!resolvedCandidate.StartsWith(rootWithSep, cmp))
                {
                    error = "Path escapes allowed root directory.";
                    return false;
                }
            }

            if (!CheckNoReparsePoint(resolvedRoot, out error))
            {
                return false;
            }

            if (!isSame)
            {
                string relative = resolvedCandidate.Substring(resolvedRoot.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (relative.Length > 0)
                {
                    string[] parts = relative.Split(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                    string current = resolvedRoot;
                    for (int i = 0; i < parts.Length; i++)
                    {
                        current = Path.Combine(current, parts[i]);
                        if (!CheckNoReparsePoint(current, out error))
                        {
                            return false;
                        }
                    }
                }
            }

            resolvedPath = resolvedCandidate;
            error = null;
            return true;
        }

        public static bool TryEnsureWritableRoot(string dir, out string error)
        {
            return TryEnsureWritableRoot(dir, false, out error);
        }

        public static bool TryEnsureWritableRoot(string dir, bool createIfMissing, out string error)
        {
            string fullDir;
            if (!TryResolveLocalPath(dir, out fullDir, out error))
            {
                return false;
            }

            if (File.Exists(fullDir))
            {
                error = "Target root path is an existing file, not a directory: " + fullDir;
                return false;
            }

            if (!Directory.Exists(fullDir))
            {
                if (!createIfMissing)
                {
                    error = "Directory does not exist: " + fullDir;
                    return false;
                }

                try
                {
                    Directory.CreateDirectory(fullDir);
                }
                catch (Exception ex)
                {
                    error = "Unable to create directory '" + fullDir + "': " + ex.Message;
                    return false;
                }
            }

            if (!CheckNoReparsePoint(fullDir, out error))
            {
                return false;
            }

            string probePath = Path.Combine(fullDir, ".ds_write_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Flush();
                }
            }
            catch (Exception ex)
            {
                error = "Directory is not writable '" + fullDir + "': " + ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(probePath))
                    {
                        File.Delete(probePath);
                    }
                }
                catch (Exception)
                {
                }
            }

            error = null;
            return true;
        }

        public static bool AtomicWriteBytes(string targetPath, byte[] data, bool allowOverwrite, out string error)
        {
            if (data == null)
            {
                error = "Data buffer cannot be null.";
                return false;
            }

            string fullPath;
            if (!TryResolveLocalPath(targetPath, out fullPath, out error))
            {
                return false;
            }

            string parentDir = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
            {
                error = "Parent directory does not exist for target path: " + fullPath;
                return false;
            }

            if (!CheckNoReparsePoint(parentDir, out error) || !CheckNoReparsePoint(fullPath, out error))
            {
                return false;
            }

            if (Directory.Exists(fullPath))
            {
                error = "Target path is an existing directory: " + fullPath;
                return false;
            }

            if (File.Exists(fullPath) && !allowOverwrite)
            {
                error = "Target file already exists and overwrite is disallowed: " + fullPath;
                return false;
            }

            string tempPath = Path.Combine(parentDir, ".ds_tmp_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (FileStream fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (data.Length > 0)
                    {
                        fs.Write(data, 0, data.Length);
                    }
                    fs.Flush(true);
                }

                if (File.Exists(fullPath))
                {
                    if (!allowOverwrite)
                    {
                        error = "Target file already exists and overwrite is disallowed: " + fullPath;
                        return false;
                    }
                    File.Replace(tempPath, fullPath, null, true);
                }
                else
                {
                    File.Move(tempPath, fullPath);
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Atomic write failed for '" + fullPath + "': " + ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        public static bool AtomicWriteText(string targetPath, string utf8Text, bool allowOverwrite, out string error)
        {
            if (utf8Text == null)
            {
                error = "Text content cannot be null.";
                return false;
            }
            byte[] bytes = new UTF8Encoding(false).GetBytes(utf8Text);
            return AtomicWriteBytes(targetPath, bytes, allowOverwrite, out error);
        }

        public static string UniquePath(string folder, string baseName, string ext)
        {
            if (string.IsNullOrEmpty(folder) || folder.Trim().Length == 0)
            {
                throw new ArgumentException("Folder cannot be empty.", "folder");
            }

            string safeBase = SanitizeFileName(baseName);
            string safeExt = "";
            if (!string.IsNullOrEmpty(ext))
            {
                string trimmedExt = ext.Trim();
                if (trimmedExt.Length > 0)
                {
                    if (trimmedExt[0] != '.')
                    {
                        trimmedExt = "." + trimmedExt;
                    }
                    string extBody = SanitizeFileName("x" + trimmedExt);
                    int dotPos = extBody.IndexOf('.');
                    safeExt = dotPos >= 0 ? extBody.Substring(dotPos) : "";
                }
            }

            string candidate = Path.Combine(folder, safeBase + safeExt);
            for (int i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
            {
                candidate = Path.Combine(folder, safeBase + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + safeExt);
            }
            return candidate;
        }

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "capture";
            }

            char[] osInvalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c < 0x20 || c == 0x7F || Array.IndexOf(osInvalid, c) >= 0 || Array.IndexOf(ExtraInvalidFileNameChars, c) >= 0)
                {
                    sb.Append('_');
                }
                else
                {
                    sb.Append(c);
                }
            }

            string cleaned = sb.ToString().Trim(' ', '.', '\t', '\r', '\n');
            if (cleaned.Length == 0)
            {
                return "capture";
            }

            int dotIdx = cleaned.IndexOf('.');
            string basePart = (dotIdx >= 0 ? cleaned.Substring(0, dotIdx) : cleaned).TrimEnd(' ');
            if (IsReservedWindowsDeviceName(basePart))
            {
                cleaned = "_" + cleaned;
            }

            return cleaned;
        }

        public static string ExpandFilenameTemplate(
            string template,
            DateTime timestamp,
            int widthPx,
            int heightPx,
            int sequence,
            string edition)
        {
            string effective = string.IsNullOrEmpty(template) || template.Trim().Length == 0
                ? "DisplayShot_{date}_{time}"
                : template;

            string editionPart = string.IsNullOrEmpty(edition) || edition.Trim().Length == 0
                ? "basic"
                : edition.Trim();

            string wStr = widthPx.ToString(CultureInfo.InvariantCulture);
            string hStr = heightPx.ToString(CultureInfo.InvariantCulture);

            StringBuilder sb = new StringBuilder(effective);
            sb.Replace("{yyyy}", timestamp.ToString("yyyy", CultureInfo.InvariantCulture));
            sb.Replace("{MM}", timestamp.ToString("MM", CultureInfo.InvariantCulture));
            sb.Replace("{dd}", timestamp.ToString("dd", CultureInfo.InvariantCulture));
            sb.Replace("{HH}", timestamp.ToString("HH", CultureInfo.InvariantCulture));
            sb.Replace("{mm}", timestamp.ToString("mm", CultureInfo.InvariantCulture));
            sb.Replace("{ss}", timestamp.ToString("ss", CultureInfo.InvariantCulture));
            sb.Replace("{date}", timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            sb.Replace("{time}", timestamp.ToString("HH.mm.ss", CultureInfo.InvariantCulture));
            sb.Replace("{width}", wStr);
            sb.Replace("{height}", hStr);
            sb.Replace("{w}", wStr);
            sb.Replace("{h}", hStr);
            sb.Replace("{seq}", sequence.ToString(CultureInfo.InvariantCulture));
            sb.Replace("{edition}", editionPart);

            return SanitizeFileName(sb.ToString());
        }

        private static bool CheckNoReparsePoint(string path, out string error)
        {
            try
            {
                FileAttributes attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    error = "Symlink or reparse point is not allowed in path: " + path;
                    return false;
                }
                error = null;
                return true;
            }
            catch (FileNotFoundException)
            {
                error = null;
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Unable to inspect path attributes for '" + path + "': " + ex.Message;
                return false;
            }
        }

        private static string TrimTrailingSeparators(string path)
        {
            string root = Path.GetPathRoot(path);
            int minLen = string.IsNullOrEmpty(root) ? 0 : root.Length;
            while (path.Length > minLen && (path[path.Length - 1] == Path.DirectorySeparatorChar || path[path.Length - 1] == Path.AltDirectorySeparatorChar))
            {
                path = path.Substring(0, path.Length - 1);
            }
            return path;
        }

        private static bool EndsWithDirectorySeparator(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            char last = path[path.Length - 1];
            return last == Path.DirectorySeparatorChar || last == Path.AltDirectorySeparatorChar;
        }

        private static bool IsReservedWindowsDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            for (int i = 0; i < ReservedDeviceNames.Length; i++)
            {
                if (string.Equals(name, ReservedDeviceNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsSchemeLikePrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix))
            {
                return false;
            }
            if (!char.IsLetter(prefix[0]))
            {
                return false;
            }
            for (int i = 1; i < prefix.Length; i++)
            {
                char c = prefix[i];
                if (!(char.IsLetterOrDigit(c) || c == '+' || c == '-' || c == '.'))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
