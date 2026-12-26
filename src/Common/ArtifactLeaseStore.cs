using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DisplayShot.Common
{
    public sealed class LeaseEntry
    {
        public string ArtifactId;
        public string Path;
        public string Kind;
        public string MimeType;
        public int WidthPx;
        public int HeightPx;
        public long Bytes;
        public string Sha256;
        public string Edition;
        public string CreatedAtUtc;
        public string ExpiresAtUtc;
        public bool Redacted;
        public bool Released;

        public ArtifactReceipt ToReceipt()
        {
            ArtifactReceipt r = new ArtifactReceipt();
            r.ArtifactId = ArtifactId;
            r.Kind = Kind;
            r.MimeType = MimeType;
            r.Path = Path;
            r.WidthPx = WidthPx > 0 ? (int?)WidthPx : null;
            r.HeightPx = HeightPx > 0 ? (int?)HeightPx : null;
            r.Bytes = Bytes;
            r.Sha256 = Sha256;
            r.DocumentRevision = null;
            r.Transform = (WidthPx > 0 && HeightPx > 0)
                ? SourceToOutputTransform.Identity(WidthPx, HeightPx)
                : null;
            r.Ownership = "lease";
            r.ExpiresAtUtc = ExpiresAtUtc;
            r.DisclosureMode = Redacted ? "redacted_derivative" : "metadata_ref";
            r.Redacted = Redacted;
            return r;
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("artifactId", JsonValue.FromString(ArtifactId));
            obj.Set("path", JsonValue.FromString(Path));
            obj.Set("kind", JsonValue.FromString(Kind));
            obj.Set("mimeType", JsonValue.FromString(MimeType));
            obj.Set("widthPx", JsonValue.FromInt(WidthPx));
            obj.Set("heightPx", JsonValue.FromInt(HeightPx));
            obj.Set("bytes", JsonValue.FromInt(Bytes));
            obj.Set("sha256", JsonValue.FromString(Sha256));
            obj.Set("edition", JsonValue.FromString(Edition ?? ""));
            obj.Set("createdAtUtc", JsonValue.FromString(CreatedAtUtc));
            obj.Set("expiresAtUtc", JsonValue.FromString(ExpiresAtUtc));
            obj.Set("redacted", JsonValue.FromBool(Redacted));
            obj.Set("released", JsonValue.FromBool(Released));
            return obj;
        }

        public static bool TryFromJson(JsonValue json, out LeaseEntry entry)
        {
            entry = null;
            if (json == null || json.Kind != JsonKind.Object)
            {
                return false;
            }

            JsonValue idV = json.Get("artifactId");
            JsonValue pathV = json.Get("path");
            JsonValue kindV = json.Get("kind");
            JsonValue mimeV = json.Get("mimeType");
            JsonValue wV = json.Get("widthPx");
            JsonValue hV = json.Get("heightPx");
            JsonValue bytesV = json.Get("bytes");
            JsonValue shaV = json.Get("sha256");
            JsonValue edV = json.Get("edition");
            JsonValue createdV = json.Get("createdAtUtc");
            JsonValue expiresV = json.Get("expiresAtUtc");
            JsonValue redV = json.Get("redacted");
            JsonValue relV = json.Get("released");

            long w, h, b;
            if (idV == null || idV.Kind != JsonKind.String
                || pathV == null || pathV.Kind != JsonKind.String
                || kindV == null || kindV.Kind != JsonKind.String
                || mimeV == null || mimeV.Kind != JsonKind.String
                || wV == null || !wV.AsInt(out w)
                || hV == null || !hV.AsInt(out h)
                || bytesV == null || !bytesV.AsInt(out b)
                || shaV == null || shaV.Kind != JsonKind.String
                || createdV == null || createdV.Kind != JsonKind.String
                || expiresV == null || expiresV.Kind != JsonKind.String
                || redV == null || redV.Kind != JsonKind.Bool
                || relV == null || relV.Kind != JsonKind.Bool)
            {
                return false;
            }

            LeaseEntry e = new LeaseEntry();
            e.ArtifactId = idV.StringValue;
            e.Path = pathV.StringValue;
            e.Kind = kindV.StringValue;
            e.MimeType = mimeV.StringValue;
            e.WidthPx = (int)w;
            e.HeightPx = (int)h;
            e.Bytes = b;
            e.Sha256 = shaV.StringValue;
            e.Edition = (edV != null && edV.Kind == JsonKind.String) ? edV.StringValue : "";
            e.CreatedAtUtc = createdV.StringValue;
            e.ExpiresAtUtc = expiresV.StringValue;
            e.Redacted = redV.BoolValue;
            e.Released = relV.BoolValue;
            entry = e;
            return true;
        }
    }

    public sealed class ArtifactLeaseStore
    {
        private readonly string _cacheRoot;
        private readonly object _sync = new object();

        public ArtifactLeaseStore(string cacheRoot)
        {
            _cacheRoot = cacheRoot;
        }

        public string CacheRoot { get { return _cacheRoot; } }

        public bool CreateLeasedArtifact(
            byte[] data,
            string extension,
            string kind,
            string mimeType,
            int widthPx,
            int heightPx,
            string edition,
            int ttlMinutes,
            bool redacted,
            out LeaseEntry entry,
            out string code,
            out string error)
        {
            entry = null;

            if (data == null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Artifact data buffer cannot be null.";
                return false;
            }
            if (ttlMinutes < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Lease TTL minutes cannot be negative.";
                return false;
            }

            int effectiveTtl = ttlMinutes == 0 ? ResourceBudgets.DefaultLeaseMinutes : ttlMinutes;

            string resolvedCacheRoot;
            if (!ValidateCacheRoot(out resolvedCacheRoot, out code, out error))
            {
                return false;
            }

            string safeExt = NormalizeExtension(extension);
            string artifactId = "art_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            string fileName = artifactId + safeExt;
            string candidatePath = Path.Combine(resolvedCacheRoot, fileName);

            string resolvedFilePath;
            if (!PathSafety.TryValidateWithinRoot(resolvedCacheRoot, candidatePath, out resolvedFilePath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            if (!PathSafety.AtomicWriteBytes(resolvedFilePath, data, false, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string sha256 = CryptoHash.Sha256Hex(data);
            DateTime now = DateTime.UtcNow;
            DateTime expires = now.AddMinutes(effectiveTtl);

            LeaseEntry created = new LeaseEntry();
            created.ArtifactId = artifactId;
            created.Path = resolvedFilePath;
            created.Kind = string.IsNullOrEmpty(kind) ? "image" : kind;
            created.MimeType = string.IsNullOrEmpty(mimeType) ? "application/octet-stream" : mimeType;
            created.WidthPx = widthPx;
            created.HeightPx = heightPx;
            created.Bytes = data.LongLength;
            created.Sha256 = sha256;
            created.Edition = edition ?? "";
            created.CreatedAtUtc = now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            created.ExpiresAtUtc = expires.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            created.Redacted = redacted;
            created.Released = false;

            lock (_sync)
            {
                List<LeaseEntry> entries;
                if (!LoadManifestLocked(resolvedCacheRoot, out entries, out error))
                {
                    TryDeleteIfInsideRoot(resolvedCacheRoot, resolvedFilePath);
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }
                entries.Add(created);
                if (!SaveManifestLocked(resolvedCacheRoot, entries, out error))
                {
                    TryDeleteIfInsideRoot(resolvedCacheRoot, resolvedFilePath);
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }
            }

            entry = created;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool TryGetActive(
            string artifactId,
            string edition,
            out LeaseEntry entry,
            out string code,
            out string error)
        {
            entry = null;
            if (string.IsNullOrEmpty(artifactId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Artifact ID cannot be empty.";
                return false;
            }

            string resolvedCacheRoot;
            if (!ValidateCacheRoot(out resolvedCacheRoot, out code, out error))
            {
                return false;
            }

            lock (_sync)
            {
                List<LeaseEntry> entries;
                if (!LoadManifestLocked(resolvedCacheRoot, out entries, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                LeaseEntry found = FindById(entries, artifactId);
                if (found == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Artifact lease '" + artifactId + "' was not found.";
                    return false;
                }

                if (!string.IsNullOrEmpty(edition)
                    && !string.IsNullOrEmpty(found.Edition)
                    && !string.Equals(found.Edition, edition, StringComparison.OrdinalIgnoreCase))
                {
                    code = ErrorCodes.EDITION_MISMATCH;
                    error = "Artifact lease '" + artifactId + "' belongs to edition '" + found.Edition + "', not '" + edition + "'.";
                    return false;
                }

                if (found.Released)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Artifact lease '" + artifactId + "' has already been released.";
                    return false;
                }

                DateTime expiresUtc;
                if (!TryParseUtc(found.ExpiresAtUtc, out expiresUtc) || DateTime.UtcNow > expiresUtc)
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Artifact lease '" + artifactId + "' has expired.";
                    return false;
                }

                string resolvedArtifactPath;
                if (!PathSafety.TryValidateWithinRoot(resolvedCacheRoot, found.Path, out resolvedArtifactPath, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                if (!File.Exists(resolvedArtifactPath))
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Leased artifact file no longer exists on disk: " + resolvedArtifactPath;
                    return false;
                }

                entry = found;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool RetainToUserExport(
            string artifactId,
            string edition,
            string workspaceRoot,
            string destinationPath,
            bool allowOverwrite,
            out ArtifactReceipt exportReceipt,
            out string code,
            out string error)
        {
            exportReceipt = null;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string resolvedDest;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, destinationPath, out resolvedDest, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            LeaseEntry active;
            if (!TryGetActive(artifactId, edition, out active, out code, out error))
            {
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(active.Path);
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read leased artifact '" + active.Path + "': " + ex.Message;
                return false;
            }

            if (!PathSafety.AtomicWriteBytes(resolvedDest, bytes, allowOverwrite, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            exportReceipt = new ArtifactReceipt();
            exportReceipt.ArtifactId = "art_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            exportReceipt.Kind = active.Kind;
            exportReceipt.MimeType = active.MimeType;
            exportReceipt.Path = resolvedDest;
            exportReceipt.WidthPx = active.WidthPx > 0 ? (int?)active.WidthPx : null;
            exportReceipt.HeightPx = active.HeightPx > 0 ? (int?)active.HeightPx : null;
            exportReceipt.Bytes = bytes.LongLength;
            exportReceipt.Sha256 = CryptoHash.Sha256Hex(bytes);
            exportReceipt.DocumentRevision = null;
            exportReceipt.Transform = (active.WidthPx > 0 && active.HeightPx > 0)
                ? SourceToOutputTransform.Identity(active.WidthPx, active.HeightPx)
                : null;
            exportReceipt.Ownership = "user_export";
            exportReceipt.ExpiresAtUtc = null;
            exportReceipt.DisclosureMode = active.Redacted ? "redacted_derivative" : "metadata_ref";
            exportReceipt.Redacted = active.Redacted;

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool Release(string artifactId, string edition, out string code, out string error)
        {
            if (string.IsNullOrEmpty(artifactId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Artifact ID cannot be empty.";
                return false;
            }

            string resolvedCacheRoot;
            if (!ValidateCacheRoot(out resolvedCacheRoot, out code, out error))
            {
                return false;
            }

            lock (_sync)
            {
                List<LeaseEntry> entries;
                if (!LoadManifestLocked(resolvedCacheRoot, out entries, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                LeaseEntry found = FindById(entries, artifactId);
                if (found == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Artifact lease '" + artifactId + "' was not found.";
                    return false;
                }

                if (!string.IsNullOrEmpty(edition)
                    && !string.IsNullOrEmpty(found.Edition)
                    && !string.Equals(found.Edition, edition, StringComparison.OrdinalIgnoreCase))
                {
                    code = ErrorCodes.EDITION_MISMATCH;
                    error = "Artifact lease '" + artifactId + "' belongs to edition '" + found.Edition + "', not '" + edition + "'.";
                    return false;
                }

                TryDeleteIfInsideRoot(resolvedCacheRoot, found.Path);
                found.Released = true;

                if (!SaveManifestLocked(resolvedCacheRoot, entries, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public void SweepExpired(out int removedCount)
        {
            removedCount = 0;

            string resolvedCacheRoot;
            string code;
            string error;
            if (!ValidateCacheRoot(out resolvedCacheRoot, out code, out error))
            {
                return;
            }

            lock (_sync)
            {
                List<LeaseEntry> entries;
                if (!LoadManifestLocked(resolvedCacheRoot, out entries, out error))
                {
                    return;
                }

                DateTime now = DateTime.UtcNow;
                List<LeaseEntry> kept = new List<LeaseEntry>(entries.Count);
                bool changed = false;

                for (int i = 0; i < entries.Count; i++)
                {
                    LeaseEntry e = entries[i];
                    DateTime expiresUtc;
                    bool expired = !TryParseUtc(e.ExpiresAtUtc, out expiresUtc) || now >= expiresUtc;
                    if (e.Released || expired)
                    {
                        TryDeleteIfInsideRoot(resolvedCacheRoot, e.Path);
                        removedCount++;
                        changed = true;
                    }
                    else
                    {
                        kept.Add(e);
                    }
                }

                if (changed)
                {
                    string saveErr;
                    SaveManifestLocked(resolvedCacheRoot, kept, out saveErr);
                }
            }
        }

        private bool ValidateCacheRoot(out string resolvedCacheRoot, out string code, out string error)
        {
            resolvedCacheRoot = null;
            if (string.IsNullOrEmpty(_cacheRoot) || _cacheRoot.Trim().Length == 0)
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                error = "Cache root path is required and cannot be empty.";
                return false;
            }
            if (!PathSafety.TryResolveLocalPath(_cacheRoot, out resolvedCacheRoot, out error))
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                return false;
            }
            if (!Directory.Exists(resolvedCacheRoot))
            {
                string parentDir = Path.GetDirectoryName(resolvedCacheRoot);
                string resolvedParent;
                string parentErr;
                if (!string.IsNullOrEmpty(parentDir)
                    && Directory.Exists(parentDir)
                    && PathSafety.TryResolveLocalPath(parentDir, out resolvedParent, out parentErr))
                {
                    try
                    {
                        Directory.CreateDirectory(resolvedCacheRoot);
                    }
                    catch (Exception ex)
                    {
                        code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                        error = "Unable to create cache root directory: " + ex.Message;
                        return false;
                    }
                }
            }
            if (!PathSafety.TryEnsureWritableRoot(resolvedCacheRoot, out error))
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                return false;
            }
            code = ErrorCodes.OK;
            return true;
        }

        private static string GetManifestPath(string resolvedCacheRoot)
        {
            return Path.Combine(resolvedCacheRoot, "leases.json");
        }

        private static bool LoadManifestLocked(string resolvedCacheRoot, out List<LeaseEntry> entries, out string error)
        {
            entries = new List<LeaseEntry>();
            string manifestPath = GetManifestPath(resolvedCacheRoot);
            if (!File.Exists(manifestPath))
            {
                error = null;
                return true;
            }

            try
            {
                string json = File.ReadAllText(manifestPath, new UTF8Encoding(false));
                if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
                {
                    error = null;
                    return true;
                }

                JsonValue root = StrictJson.Parse(json);
                if (root.Kind != JsonKind.Object)
                {
                    error = "leases.json must be a JSON object.";
                    return false;
                }

                JsonValue arr = root.Get("leases");
                if (arr == null || arr.Kind != JsonKind.Array)
                {
                    error = "leases.json requires array 'leases'.";
                    return false;
                }

                for (int i = 0; i < arr.ArrayValue.Count; i++)
                {
                    LeaseEntry parsed;
                    if (LeaseEntry.TryFromJson(arr.ArrayValue[i], out parsed))
                    {
                        entries.Add(parsed);
                    }
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Unable to load leases.json: " + ex.Message;
                return false;
            }
        }

        private static bool SaveManifestLocked(string resolvedCacheRoot, List<LeaseEntry> entries, out string error)
        {
            JsonValue root = JsonValue.Object();
            root.Set("schemaVersion", JsonValue.FromString("1.0"));
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < entries.Count; i++)
            {
                arr.Add(entries[i].ToJson());
            }
            root.Set("leases", arr);
            string json = StrictJson.Serialize(root, true);
            return PathSafety.AtomicWriteText(GetManifestPath(resolvedCacheRoot), json, true, out error);
        }

        private static LeaseEntry FindById(List<LeaseEntry> entries, string artifactId)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].ArtifactId, artifactId, StringComparison.Ordinal))
                {
                    return entries[i];
                }
            }
            return null;
        }

        private static void TryDeleteIfInsideRoot(string resolvedCacheRoot, string candidatePath)
        {
            if (string.IsNullOrEmpty(candidatePath))
            {
                return;
            }
            try
            {
                string resolvedPath;
                string err;
                if (PathSafety.TryValidateWithinRoot(resolvedCacheRoot, candidatePath, out resolvedPath, out err))
                {
                    if (File.Exists(resolvedPath))
                    {
                        File.Delete(resolvedPath);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static string NormalizeExtension(string extension)
        {
            if (string.IsNullOrEmpty(extension) || extension.Trim().Length == 0)
            {
                return ".bin";
            }
            string t = extension.Trim();
            if (t[0] != '.')
            {
                t = "." + t;
            }
            string safe = PathSafety.SanitizeFileName("x" + t);
            int dotIdx = safe.IndexOf('.');
            return dotIdx >= 0 ? safe.Substring(dotIdx) : ".bin";
        }

        private static bool TryParseUtc(string isoUtc, out DateTime dt)
        {
            if (string.IsNullOrEmpty(isoUtc))
            {
                dt = DateTime.MinValue;
                return false;
            }
            return DateTime.TryParse(
                isoUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out dt);
        }
    }
}
