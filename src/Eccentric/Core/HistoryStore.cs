using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum HistoryRetentionMode
    {
        Off = 0,
        SessionOnly = 1,
        Durable = 2
    }

    public sealed class HistoryEntry
    {
        public string EntryId { get; set; }
        public string CapturedAtUtc { get; set; }
        public int WidthPx { get; set; }
        public int HeightPx { get; set; }
        public long Bytes { get; set; }
        public string Sha256 { get; set; }
        public string MimeType { get; set; }
        public string ImagePath { get; set; }
        public string ThumbnailPath { get; set; }
        public string ProjectPath { get; set; }
        public bool Redacted { get; set; }
        public bool Kept { get; set; }
        public string Label { get; set; }
        public int ShelfOrder { get; set; }

        public HistoryEntry Clone()
        {
            HistoryEntry copy = new HistoryEntry();
            copy.EntryId = EntryId;
            copy.CapturedAtUtc = CapturedAtUtc;
            copy.WidthPx = WidthPx;
            copy.HeightPx = HeightPx;
            copy.Bytes = Bytes;
            copy.Sha256 = Sha256;
            copy.MimeType = MimeType;
            copy.ImagePath = ImagePath;
            copy.ThumbnailPath = ThumbnailPath;
            copy.ProjectPath = ProjectPath;
            copy.Redacted = Redacted;
            copy.Kept = Kept;
            copy.Label = Label;
            copy.ShelfOrder = ShelfOrder;
            return copy;
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("entryId", JsonValue.FromString(EntryId ?? ""));
            obj.Set("capturedAtUtc", JsonValue.FromString(CapturedAtUtc ?? ""));
            obj.Set("widthPx", JsonValue.FromInt(WidthPx));
            obj.Set("heightPx", JsonValue.FromInt(HeightPx));
            obj.Set("bytes", JsonValue.FromInt(Bytes));
            obj.Set("sha256", JsonValue.FromString(Sha256 ?? ""));
            obj.Set("mimeType", JsonValue.FromString(MimeType ?? "image/png"));
            obj.Set("imagePath", ImagePath != null ? JsonValue.FromString(ImagePath) : JsonValue.Null());
            obj.Set("thumbnailPath", ThumbnailPath != null ? JsonValue.FromString(ThumbnailPath) : JsonValue.Null());
            obj.Set("projectPath", ProjectPath != null ? JsonValue.FromString(ProjectPath) : JsonValue.Null());
            obj.Set("redacted", JsonValue.FromBool(Redacted));
            obj.Set("kept", JsonValue.FromBool(Kept));
            obj.Set("label", JsonValue.FromString(Label ?? ""));
            obj.Set("shelfOrder", JsonValue.FromInt(ShelfOrder));
            return obj;
        }

        public static bool TryFromJson(JsonValue json, out HistoryEntry entry)
        {
            entry = null;
            if (json == null || json.Kind != JsonKind.Object)
            {
                return false;
            }

            JsonValue idV = json.Get("entryId");
            JsonValue capV = json.Get("capturedAtUtc");
            JsonValue wV = json.Get("widthPx");
            JsonValue hV = json.Get("heightPx");
            JsonValue bytesV = json.Get("bytes");
            JsonValue shaV = json.Get("sha256");
            JsonValue mimeV = json.Get("mimeType");
            JsonValue imgV = json.Get("imagePath");
            JsonValue thumbV = json.Get("thumbnailPath");
            JsonValue projV = json.Get("projectPath");
            JsonValue redV = json.Get("redacted");
            JsonValue keptV = json.Get("kept");
            JsonValue labelV = json.Get("label");
            JsonValue orderV = json.Get("shelfOrder");

            long w, h, b, order;
            if (idV == null || idV.Kind != JsonKind.String || idV.StringValue.Length == 0
                || capV == null || capV.Kind != JsonKind.String
                || wV == null || !wV.AsInt(out w)
                || hV == null || !hV.AsInt(out h)
                || bytesV == null || !bytesV.AsInt(out b)
                || shaV == null || shaV.Kind != JsonKind.String
                || mimeV == null || mimeV.Kind != JsonKind.String
                || redV == null || redV.Kind != JsonKind.Bool
                || keptV == null || keptV.Kind != JsonKind.Bool
                || orderV == null || !orderV.AsInt(out order))
            {
                return false;
            }

            string imgPath = null;
            if (imgV != null && imgV.Kind != JsonKind.Null)
            {
                if (imgV.Kind != JsonKind.String) return false;
                imgPath = imgV.StringValue;
            }

            string thumbPath = null;
            if (thumbV != null && thumbV.Kind != JsonKind.Null)
            {
                if (thumbV.Kind != JsonKind.String) return false;
                thumbPath = thumbV.StringValue;
            }

            string projPath = null;
            if (projV != null && projV.Kind != JsonKind.Null)
            {
                if (projV.Kind != JsonKind.String) return false;
                projPath = projV.StringValue;
            }

            HistoryEntry e = new HistoryEntry();
            e.EntryId = idV.StringValue;
            e.CapturedAtUtc = capV.StringValue;
            e.WidthPx = (int)w;
            e.HeightPx = (int)h;
            e.Bytes = b;
            e.Sha256 = shaV.StringValue;
            e.MimeType = mimeV.StringValue;
            e.ImagePath = imgPath;
            e.ThumbnailPath = thumbPath;
            e.ProjectPath = projPath;
            e.Redacted = redV.BoolValue;
            e.Kept = keptV.BoolValue;
            e.Label = (labelV != null && labelV.Kind == JsonKind.String) ? labelV.StringValue : "";
            e.ShelfOrder = (int)order;
            entry = e;
            return true;
        }
    }

    public sealed class HistoryStore
    {
        public const int DefaultMaxRecentCount = 50;
        public const long DefaultMaxRecentBytes = 128L * 1024L * 1024L;
        public const int DefaultMaxRecentAgeHours = 24;
        public const int DefaultMaxKeptCount = 100;
        public const long DefaultMaxKeptBytes = 512L * 1024L * 1024L;
        public const int DefaultThumbnailMaxSide = 256;

        private const string SpoolManifestFileName = "history-spool.json";
        private const string KeptManifestFileName = "history-kept.json";

        private readonly object _sync = new object();
        private readonly string _spoolRoot;
        private readonly string _keptRoot;
        private readonly List<HistoryEntry> _entries = new List<HistoryEntry>();

        private HistoryRetentionMode _mode;
        private int _maxRecentCount;
        private long _maxRecentBytes;
        private int _maxRecentAgeHours;
        private int _maxKeptCount;
        private long _maxKeptBytes;
        private int _nextEntrySeq;
        private int _nextShelfOrder;

        public HistoryStore(string spoolRoot, string keptRoot)
            : this(spoolRoot, keptRoot, HistoryRetentionMode.SessionOnly)
        {
        }

        public HistoryStore(string spoolRoot, string keptRoot, HistoryRetentionMode mode)
        {
            _spoolRoot = spoolRoot;
            _keptRoot = keptRoot;
            _mode = mode;
            _maxRecentCount = DefaultMaxRecentCount;
            _maxRecentBytes = DefaultMaxRecentBytes;
            _maxRecentAgeHours = DefaultMaxRecentAgeHours;
            _maxKeptCount = DefaultMaxKeptCount;
            _maxKeptBytes = DefaultMaxKeptBytes;

            LoadExistingPersistedState();
        }

        public object SyncRoot { get { return _sync; } }
        public string SpoolRoot { get { return _spoolRoot; } }
        public string KeptRoot { get { return _keptRoot; } }

        public HistoryRetentionMode Mode
        {
            get { lock (_sync) { return _mode; } }
            set { lock (_sync) { _mode = value; } }
        }

        public int MaxRecentCount
        {
            get { lock (_sync) { return _maxRecentCount; } }
            set { lock (_sync) { _maxRecentCount = value < 0 ? 0 : value; } }
        }

        public long MaxRecentBytes
        {
            get { lock (_sync) { return _maxRecentBytes; } }
            set { lock (_sync) { _maxRecentBytes = value < 0L ? 0L : value; } }
        }

        public int MaxRecentAgeHours
        {
            get { lock (_sync) { return _maxRecentAgeHours; } }
            set { lock (_sync) { _maxRecentAgeHours = value < 0 ? 0 : value; } }
        }

        public int MaxKeptCount
        {
            get { lock (_sync) { return _maxKeptCount; } }
            set { lock (_sync) { _maxKeptCount = value < 0 ? 0 : value; } }
        }

        public long MaxKeptBytes
        {
            get { lock (_sync) { return _maxKeptBytes; } }
            set { lock (_sync) { _maxKeptBytes = value < 0L ? 0L : value; } }
        }

        public bool AddCapture(
            byte[] pngBytes,
            int widthPx,
            int heightPx,
            bool redacted,
            string label,
            string optionalProjectPath,
            out HistoryEntry entry,
            out string code,
            out string error)
        {
            entry = null;

            HistoryRetentionMode currentMode;
            lock (_sync)
            {
                currentMode = _mode;
            }

            if (currentMode == HistoryRetentionMode.Off)
            {
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            if (pngBytes == null || pngBytes.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture PNG byte buffer cannot be null or empty.";
                return false;
            }

            if (widthPx <= 0 || heightPx <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture dimensions must be positive.";
                return false;
            }

            string resolvedProjectPath = null;
            if (!string.IsNullOrEmpty(optionalProjectPath))
            {
                if (!PathSafety.TryResolveLocalPath(optionalProjectPath, out resolvedProjectPath, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid project path: " + error;
                    return false;
                }
            }

            string resolvedSpoolRoot;
            if (!EnsureValidRoot(_spoolRoot, true, out resolvedSpoolRoot, out code, out error))
            {
                return false;
            }

            lock (_sync)
            {
                if (_mode == HistoryRetentionMode.Off)
                {
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }

                if (_maxRecentCount <= 0 || pngBytes.LongLength > _maxRecentBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Capture size ({0} bytes) exceeds recent history quota ({1} items, {2} bytes).",
                        pngBytes.LongLength,
                        _maxRecentCount,
                        _maxRecentBytes);
                    return false;
                }

                PruneExpiredRecentLocked(resolvedSpoolRoot);
                EvictRecentForQuotaLocked(resolvedSpoolRoot, pngBytes.LongLength);

                _nextEntrySeq++;
                _nextShelfOrder++;
                string entryId = "his_" + _nextEntrySeq.ToString(CultureInfo.InvariantCulture);
                string candidateImagePath = Path.Combine(resolvedSpoolRoot, entryId + ".png");

                string resolvedImagePath;
                if (!PathSafety.TryValidateWithinRoot(resolvedSpoolRoot, candidateImagePath, out resolvedImagePath, out error))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }

                if (!PathSafety.AtomicWriteBytes(resolvedImagePath, pngBytes, true, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                HistoryEntry created = new HistoryEntry();
                created.EntryId = entryId;
                created.CapturedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                created.WidthPx = widthPx;
                created.HeightPx = heightPx;
                created.Bytes = pngBytes.LongLength;
                created.Sha256 = CryptoHash.Sha256Hex(pngBytes);
                created.MimeType = "image/png";
                created.ImagePath = resolvedImagePath;
                created.ThumbnailPath = null;
                created.ProjectPath = resolvedProjectPath;
                created.Redacted = redacted;
                created.Kept = false;
                created.Label = label ?? "";
                created.ShelfOrder = _nextShelfOrder;

                _entries.Add(created);

                if (!SaveSpoolManifestLocked(resolvedSpoolRoot, out error))
                {
                    _entries.Remove(created);
                    TryDeleteIfInsideRoot(resolvedSpoolRoot, resolvedImagePath);
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                entry = created.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public string GetOrCreateThumbnail(string entryId, int maxSide = DefaultThumbnailMaxSide)
        {
            string thumbPath;
            string code;
            string error;
            if (TryGetOrCreateThumbnail(entryId, maxSide, out thumbPath, out code, out error))
            {
                return thumbPath;
            }
            return null;
        }

        public bool TryGetOrCreateThumbnail(
            string entryId,
            int maxSide,
            out string thumbnailPath,
            out string code,
            out string error)
        {
            thumbnailPath = null;

            if (string.IsNullOrEmpty(entryId) || entryId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Entry ID cannot be empty.";
                return false;
            }

            int effectiveMaxSide = maxSide <= 0 ? DefaultThumbnailMaxSide : Math.Max(16, Math.Min(maxSide, 1024));
            string normalizedId = entryId.Trim();

            string sourceImagePath;
            string owningRoot;
            bool isKept;
            bool isRedacted;
            string existingThumb;

            lock (_sync)
            {
                HistoryEntry target = FindByIdLocked(normalizedId);
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "History entry '" + normalizedId + "' was not found.";
                    return false;
                }

                isKept = target.Kept;
                isRedacted = target.Redacted;
                sourceImagePath = target.ImagePath;
                existingThumb = target.ThumbnailPath;
                owningRoot = isKept ? _keptRoot : _spoolRoot;
            }

            string resolvedOwningRoot;
            if (!EnsureValidRoot(owningRoot, true, out resolvedOwningRoot, out code, out error))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(existingThumb))
            {
                string validatedExisting;
                string errIgnored;
                if (PathSafety.TryValidateWithinRoot(resolvedOwningRoot, existingThumb, out validatedExisting, out errIgnored)
                    && File.Exists(validatedExisting))
                {
                    thumbnailPath = validatedExisting;
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
            }

            string validatedSource;
            if (!PathSafety.TryValidateWithinRoot(resolvedOwningRoot, sourceImagePath, out validatedSource, out error))
            {
                code = ErrorCodes.PATH_OUT_OF_SCOPE;
                return false;
            }

            if (!File.Exists(validatedSource))
            {
                code = ErrorCodes.IO_ERROR;
                error = "History image file does not exist: " + validatedSource;
                return false;
            }

            Bitmap decoded = null;
            Bitmap thumb = null;
            try
            {
                ImageHeaderInfo header;
                if (!ImageFileCodec.TryLoadBitmapBounded(validatedSource, out decoded, out header, out code, out error))
                {
                    return false;
                }

                int tw = decoded.Width;
                int th = decoded.Height;
                if (tw > effectiveMaxSide || th > effectiveMaxSide)
                {
                    double scale = Math.Min((double)effectiveMaxSide / (double)decoded.Width, (double)effectiveMaxSide / (double)decoded.Height);
                    tw = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                    th = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                }

                thumb = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(thumb))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (ImageAttributes attrs = new ImageAttributes())
                    {
                        attrs.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(
                            decoded,
                            new Rectangle(0, 0, tw, th),
                            0,
                            0,
                            decoded.Width,
                            decoded.Height,
                            GraphicsUnit.Pixel,
                            attrs);
                    }
                }

                string candidateThumb = Path.Combine(resolvedOwningRoot, normalizedId + "_thumb.png");
                string resolvedThumb;
                if (!PathSafety.TryValidateWithinRoot(resolvedOwningRoot, candidateThumb, out resolvedThumb, out error))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }

                ArtifactReceipt receipt;
                if (!ImageFileCodec.TrySaveBitmapAtomic(
                    thumb,
                    resolvedThumb,
                    "png",
                    90,
                    true,
                    true,
                    isKept ? "user_kept_history" : "app_spool_thumbnail",
                    null,
                    isRedacted,
                    null,
                    null,
                    out receipt,
                    out code,
                    out error))
                {
                    return false;
                }

                lock (_sync)
                {
                    HistoryEntry target = FindByIdLocked(normalizedId);
                    if (target == null)
                    {
                        TryDeleteIfInsideRoot(resolvedOwningRoot, resolvedThumb);
                        code = ErrorCodes.STALE_HANDLE;
                        error = "History entry '" + normalizedId + "' no longer exists.";
                        return false;
                    }

                    target.ThumbnailPath = resolvedThumb;
                    string saveErr;
                    if (target.Kept)
                    {
                        SaveKeptManifestLocked(resolvedOwningRoot, out saveErr);
                    }
                    else
                    {
                        SaveSpoolManifestLocked(resolvedOwningRoot, out saveErr);
                    }
                }

                thumbnailPath = resolvedThumb;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            finally
            {
                if (thumb != null)
                {
                    thumb.Dispose();
                }
                if (decoded != null)
                {
                    decoded.Dispose();
                }
            }
        }

        public bool KeepEntry(string entryId, out HistoryEntry keptEntry, out string code, out string error)
        {
            keptEntry = null;

            if (string.IsNullOrEmpty(entryId) || entryId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Entry ID cannot be empty.";
                return false;
            }

            string resolvedKeptRoot;
            if (!EnsureValidRoot(_keptRoot, true, out resolvedKeptRoot, out code, out error))
            {
                return false;
            }

            string normalizedId = entryId.Trim();

            lock (_sync)
            {
                HistoryEntry target = FindByIdLocked(normalizedId);
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "History entry '" + normalizedId + "' was not found.";
                    return false;
                }

                if (target.Kept)
                {
                    keptEntry = target.Clone();
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }

                int currentKeptCount = 0;
                long currentKeptBytes = 0L;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Kept)
                    {
                        currentKeptCount++;
                        currentKeptBytes += _entries[i].Bytes;
                    }
                }

                if (currentKeptCount + 1 > _maxKeptCount || currentKeptBytes + target.Bytes > _maxKeptBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Kept history quota exceeded ({0}/{1} items, {2}/{3} bytes). Please free space in Kept items or adjust kept limits before keeping '{4}'.",
                        currentKeptCount,
                        _maxKeptCount,
                        currentKeptBytes,
                        _maxKeptBytes,
                        normalizedId);
                    return false;
                }

                string resolvedSpoolRoot;
                if (!EnsureValidRoot(_spoolRoot, false, out resolvedSpoolRoot, out code, out error))
                {
                    return false;
                }

                string validatedSpoolImage;
                if (!PathSafety.TryValidateWithinRoot(resolvedSpoolRoot, target.ImagePath, out validatedSpoolImage, out error))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }

                if (!File.Exists(validatedSpoolImage))
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Spool image file no longer exists: " + validatedSpoolImage;
                    return false;
                }

                byte[] imageBytes;
                try
                {
                    imageBytes = File.ReadAllBytes(validatedSpoolImage);
                }
                catch (Exception ex)
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Unable to read spool image file '" + validatedSpoolImage + "': " + ex.Message;
                    return false;
                }

                string candidateKeptImage = Path.Combine(resolvedKeptRoot, target.EntryId + ".png");
                string resolvedKeptImage;
                if (!PathSafety.TryValidateWithinRoot(resolvedKeptRoot, candidateKeptImage, out resolvedKeptImage, out error))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }

                if (!PathSafety.AtomicWriteBytes(resolvedKeptImage, imageBytes, true, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                string oldSpoolThumb = target.ThumbnailPath;
                string newKeptThumb = null;
                if (!string.IsNullOrEmpty(oldSpoolThumb))
                {
                    string validatedSpoolThumb;
                    string thumbErr;
                    if (PathSafety.TryValidateWithinRoot(resolvedSpoolRoot, oldSpoolThumb, out validatedSpoolThumb, out thumbErr)
                        && File.Exists(validatedSpoolThumb))
                    {
                        string candidateKeptThumb = Path.Combine(resolvedKeptRoot, target.EntryId + "_thumb.png");
                        string resolvedKeptThumb;
                        if (PathSafety.TryValidateWithinRoot(resolvedKeptRoot, candidateKeptThumb, out resolvedKeptThumb, out thumbErr))
                        {
                            try
                            {
                                byte[] thumbBytes = File.ReadAllBytes(validatedSpoolThumb);
                                if (PathSafety.AtomicWriteBytes(resolvedKeptThumb, thumbBytes, true, out thumbErr))
                                {
                                    newKeptThumb = resolvedKeptThumb;
                                }
                            }
                            catch (Exception)
                            {
                            }
                        }
                    }
                }

                string prevImagePath = target.ImagePath;
                string prevThumbPath = target.ThumbnailPath;

                target.Kept = true;
                target.ImagePath = resolvedKeptImage;
                target.ThumbnailPath = newKeptThumb;

                if (!SaveKeptManifestLocked(resolvedKeptRoot, out error))
                {
                    target.Kept = false;
                    target.ImagePath = prevImagePath;
                    target.ThumbnailPath = prevThumbPath;
                    TryDeleteIfInsideRoot(resolvedKeptRoot, resolvedKeptImage);
                    TryDeleteIfInsideRoot(resolvedKeptRoot, newKeptThumb);
                    code = ErrorCodes.IO_ERROR;
                    return false;
                }

                string spoolSaveErr;
                SaveSpoolManifestLocked(resolvedSpoolRoot, out spoolSaveErr);

                TryDeleteIfInsideRoot(resolvedSpoolRoot, validatedSpoolImage);
                if (!string.IsNullOrEmpty(oldSpoolThumb))
                {
                    TryDeleteIfInsideRoot(resolvedSpoolRoot, oldSpoolThumb);
                }

                keptEntry = target.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool DeleteEntry(string entryId, bool allowDeleteKept, out string code, out string error)
        {
            if (string.IsNullOrEmpty(entryId) || entryId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Entry ID cannot be empty.";
                return false;
            }

            string normalizedId = entryId.Trim();

            lock (_sync)
            {
                HistoryEntry target = FindByIdLocked(normalizedId);
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "History entry '" + normalizedId + "' was not found.";
                    return false;
                }

                if (target.Kept && !allowDeleteKept)
                {
                    code = ErrorCodes.APPROVAL_DENIED;
                    error = "Cannot delete user-kept history entry '" + normalizedId + "' without explicit confirmation.";
                    return false;
                }

                string owningRoot = target.Kept ? _keptRoot : _spoolRoot;
                string resolvedRoot;
                if (!EnsureValidRoot(owningRoot, false, out resolvedRoot, out code, out error))
                {
                    return false;
                }

                if (!string.IsNullOrEmpty(target.ImagePath))
                {
                    string resolvedImg;
                    if (!PathSafety.TryValidateWithinRoot(resolvedRoot, target.ImagePath, out resolvedImg, out error))
                    {
                        code = ErrorCodes.PATH_OUT_OF_SCOPE;
                        error = "Refusing to delete history file outside app-owned root: " + error;
                        return false;
                    }
                    TryDeleteIfInsideRoot(resolvedRoot, resolvedImg);
                }

                if (!string.IsNullOrEmpty(target.ThumbnailPath))
                {
                    string resolvedThumb;
                    if (!PathSafety.TryValidateWithinRoot(resolvedRoot, target.ThumbnailPath, out resolvedThumb, out error))
                    {
                        code = ErrorCodes.PATH_OUT_OF_SCOPE;
                        error = "Refusing to delete thumbnail outside app-owned root: " + error;
                        return false;
                    }
                    TryDeleteIfInsideRoot(resolvedRoot, resolvedThumb);
                }

                bool wasKept = target.Kept;
                _entries.Remove(target);

                string saveErr;
                if (wasKept)
                {
                    SaveKeptManifestLocked(resolvedRoot, out saveErr);
                }
                else
                {
                    SaveSpoolManifestLocked(resolvedRoot, out saveErr);
                }
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public int ClearRecent()
        {
            int removed = 0;

            lock (_sync)
            {
                string resolvedSpoolRoot = null;
                string err;
                if (!string.IsNullOrEmpty(_spoolRoot) && Directory.Exists(_spoolRoot))
                {
                    PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out err);
                }

                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    HistoryEntry e = _entries[i];
                    if (e.Kept)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(resolvedSpoolRoot))
                    {
                        TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ImagePath);
                        TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ThumbnailPath);
                    }
                    _entries.RemoveAt(i);
                    removed++;
                }

                if (!string.IsNullOrEmpty(resolvedSpoolRoot))
                {
                    SaveSpoolManifestLocked(resolvedSpoolRoot, out err);
                }
            }

            return removed;
        }

        public List<HistoryEntry> ListForHumanUi()
        {
            List<HistoryEntry> list = new List<HistoryEntry>();
            lock (_sync)
            {
                string resolvedSpoolRoot = null;
                string err;
                if (!string.IsNullOrEmpty(_spoolRoot) && Directory.Exists(_spoolRoot))
                {
                    if (PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out err))
                    {
                        PruneExpiredRecentLocked(resolvedSpoolRoot);
                    }
                }

                List<HistoryEntry> sorted = new List<HistoryEntry>(_entries.Count);
                for (int i = 0; i < _entries.Count; i++)
                {
                    sorted.Add(_entries[i]);
                }
                sorted.Sort(CompareForShelf);

                for (int i = 0; i < sorted.Count; i++)
                {
                    list.Add(sorted[i].Clone());
                }
            }
            return list;
        }

        public List<HistoryEntry> SelectEntriesForAgent(string[] humanSelectedIds)
        {
            List<HistoryEntry> selected = new List<HistoryEntry>();
            if (humanSelectedIds == null || humanSelectedIds.Length == 0)
            {
                return selected;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            lock (_sync)
            {
                for (int i = 0; i < humanSelectedIds.Length; i++)
                {
                    string rawId = humanSelectedIds[i];
                    if (string.IsNullOrEmpty(rawId))
                    {
                        continue;
                    }
                    string id = rawId.Trim();
                    if (id.Length == 0 || seen.Contains(id))
                    {
                        continue;
                    }

                    HistoryEntry found = FindByIdLocked(id);
                    if (found != null)
                    {
                        seen.Add(id);
                        selected.Add(found.Clone());
                    }
                }
            }

            return selected;
        }

        public void ReorderShelf(string[] orderedEntryIds)
        {
            string code;
            string error;
            ReorderShelf(orderedEntryIds, out code, out error);
        }

        public bool ReorderShelf(string[] orderedEntryIds, out string code, out string error)
        {
            lock (_sync)
            {
                Dictionary<string, int> explicitOrder = new Dictionary<string, int>(StringComparer.Ordinal);
                int nextOrder = 0;

                if (orderedEntryIds != null)
                {
                    for (int i = 0; i < orderedEntryIds.Length; i++)
                    {
                        string raw = orderedEntryIds[i];
                        if (string.IsNullOrEmpty(raw))
                        {
                            continue;
                        }
                        string id = raw.Trim();
                        if (id.Length == 0 || explicitOrder.ContainsKey(id))
                        {
                            continue;
                        }
                        if (FindByIdLocked(id) != null)
                        {
                            explicitOrder[id] = nextOrder++;
                        }
                    }
                }

                List<HistoryEntry> remaining = new List<HistoryEntry>();
                for (int i = 0; i < _entries.Count; i++)
                {
                    HistoryEntry e = _entries[i];
                    int pos;
                    if (explicitOrder.TryGetValue(e.EntryId, out pos))
                    {
                        e.ShelfOrder = pos;
                    }
                    else
                    {
                        remaining.Add(e);
                    }
                }

                remaining.Sort(CompareForShelf);
                for (int i = 0; i < remaining.Count; i++)
                {
                    remaining[i].ShelfOrder = nextOrder++;
                }

                _nextShelfOrder = Math.Max(_nextShelfOrder, nextOrder);

                string errIgnored;
                string resolvedSpoolRoot;
                if (!string.IsNullOrEmpty(_spoolRoot) && Directory.Exists(_spoolRoot)
                    && PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out errIgnored))
                {
                    SaveSpoolManifestLocked(resolvedSpoolRoot, out errIgnored);
                }

                string resolvedKeptRoot;
                if (!string.IsNullOrEmpty(_keptRoot) && Directory.Exists(_keptRoot)
                    && PathSafety.TryResolveLocalPath(_keptRoot, out resolvedKeptRoot, out errIgnored))
                {
                    SaveKeptManifestLocked(resolvedKeptRoot, out errIgnored);
                }
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public int CleanupSessionSpool()
        {
            int deletedFiles = 0;

            lock (_sync)
            {
                string resolvedSpoolRoot;
                string err;
                if (!string.IsNullOrEmpty(_spoolRoot)
                    && Directory.Exists(_spoolRoot)
                    && PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out err))
                {
                    List<HistoryEntry> diskManifest;
                    if (LoadManifestFileLocked(Path.Combine(resolvedSpoolRoot, SpoolManifestFileName), out diskManifest, out err))
                    {
                        for (int i = 0; i < diskManifest.Count; i++)
                        {
                            HistoryEntry me = diskManifest[i];
                            if (me.Kept)
                            {
                                continue;
                            }
                            if (TryDeleteIfInsideRoot(resolvedSpoolRoot, me.ImagePath))
                            {
                                deletedFiles++;
                            }
                            if (TryDeleteIfInsideRoot(resolvedSpoolRoot, me.ThumbnailPath))
                            {
                                deletedFiles++;
                            }
                        }
                    }

                    for (int i = _entries.Count - 1; i >= 0; i--)
                    {
                        HistoryEntry e = _entries[i];
                        if (e.Kept)
                        {
                            continue;
                        }
                        if (TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ImagePath))
                        {
                            deletedFiles++;
                        }
                        if (TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ThumbnailPath))
                        {
                            deletedFiles++;
                        }
                        _entries.RemoveAt(i);
                    }

                    TryDeleteIfInsideRoot(resolvedSpoolRoot, Path.Combine(resolvedSpoolRoot, SpoolManifestFileName));
                }
                else
                {
                    for (int i = _entries.Count - 1; i >= 0; i--)
                    {
                        if (!_entries[i].Kept)
                        {
                            _entries.RemoveAt(i);
                        }
                    }
                }
            }

            return deletedFiles;
        }

        public int RecoverAndSweepOrphanedSpool()
        {
            int sweptFiles = 0;

            lock (_sync)
            {
                if (string.IsNullOrEmpty(_spoolRoot) || !Directory.Exists(_spoolRoot))
                {
                    return 0;
                }

                string resolvedSpoolRoot;
                string err;
                if (!PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out err))
                {
                    return 0;
                }

                string manifestPath = Path.Combine(resolvedSpoolRoot, SpoolManifestFileName);
                if (!File.Exists(manifestPath))
                {
                    return 0;
                }

                List<HistoryEntry> orphaned;
                if (LoadManifestFileLocked(manifestPath, out orphaned, out err))
                {
                    for (int i = 0; i < orphaned.Count; i++)
                    {
                        HistoryEntry oe = orphaned[i];
                        if (oe.Kept)
                        {
                            continue;
                        }
                        if (TryDeleteIfInsideRoot(resolvedSpoolRoot, oe.ImagePath))
                        {
                            sweptFiles++;
                        }
                        if (TryDeleteIfInsideRoot(resolvedSpoolRoot, oe.ThumbnailPath))
                        {
                            sweptFiles++;
                        }
                    }
                }

                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    if (!_entries[i].Kept)
                    {
                        _entries.RemoveAt(i);
                    }
                }

                TryDeleteIfInsideRoot(resolvedSpoolRoot, manifestPath);
            }

            return sweptFiles;
        }

        private void LoadExistingPersistedState()
        {
            lock (_sync)
            {
                string err;
                int maxSeq = 0;
                int maxOrder = 0;

                if (!string.IsNullOrEmpty(_keptRoot) && Directory.Exists(_keptRoot))
                {
                    string resolvedKeptRoot;
                    if (PathSafety.TryResolveLocalPath(_keptRoot, out resolvedKeptRoot, out err))
                    {
                        List<HistoryEntry> keptEntries;
                        if (LoadManifestFileLocked(Path.Combine(resolvedKeptRoot, KeptManifestFileName), out keptEntries, out err))
                        {
                            for (int i = 0; i < keptEntries.Count; i++)
                            {
                                HistoryEntry ke = keptEntries[i];
                                ke.Kept = true;
                                _entries.Add(ke);
                                maxSeq = Math.Max(maxSeq, ParseEntrySeq(ke.EntryId));
                                maxOrder = Math.Max(maxOrder, ke.ShelfOrder);
                            }
                        }
                    }
                }

                if (_mode == HistoryRetentionMode.Durable && !string.IsNullOrEmpty(_spoolRoot) && Directory.Exists(_spoolRoot))
                {
                    string resolvedSpoolRoot;
                    if (PathSafety.TryResolveLocalPath(_spoolRoot, out resolvedSpoolRoot, out err))
                    {
                        List<HistoryEntry> spoolEntries;
                        if (LoadManifestFileLocked(Path.Combine(resolvedSpoolRoot, SpoolManifestFileName), out spoolEntries, out err))
                        {
                            for (int i = 0; i < spoolEntries.Count; i++)
                            {
                                HistoryEntry se = spoolEntries[i];
                                if (se.Kept || FindByIdLocked(se.EntryId) != null)
                                {
                                    continue;
                                }
                                se.Kept = false;
                                _entries.Add(se);
                                maxSeq = Math.Max(maxSeq, ParseEntrySeq(se.EntryId));
                                maxOrder = Math.Max(maxOrder, se.ShelfOrder);
                            }

                            PruneExpiredRecentLocked(resolvedSpoolRoot);
                        }
                    }
                }

                _nextEntrySeq = maxSeq;
                _nextShelfOrder = maxOrder;
            }
        }

        private void PruneExpiredRecentLocked(string resolvedSpoolRoot)
        {
            if (_maxRecentAgeHours <= 0)
            {
                return;
            }

            DateTime cutoff = DateTime.UtcNow.AddHours(-_maxRecentAgeHours);
            bool changed = false;

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                HistoryEntry e = _entries[i];
                if (e.Kept)
                {
                    continue;
                }

                DateTime capturedUtc;
                if (!TryParseUtc(e.CapturedAtUtc, out capturedUtc) || capturedUtc < cutoff)
                {
                    TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ImagePath);
                    TryDeleteIfInsideRoot(resolvedSpoolRoot, e.ThumbnailPath);
                    _entries.RemoveAt(i);
                    changed = true;
                }
            }

            if (changed && !string.IsNullOrEmpty(resolvedSpoolRoot))
            {
                string err;
                SaveSpoolManifestLocked(resolvedSpoolRoot, out err);
            }
        }

        private void EvictRecentForQuotaLocked(string resolvedSpoolRoot, long incomingBytes)
        {
            List<HistoryEntry> recent = new List<HistoryEntry>();
            long recentBytes = 0L;

            for (int i = 0; i < _entries.Count; i++)
            {
                HistoryEntry e = _entries[i];
                if (!e.Kept)
                {
                    recent.Add(e);
                    recentBytes += e.Bytes;
                }
            }

            recent.Sort(CompareOldestFirst);

            int idx = 0;
            bool changed = false;
            while (idx < recent.Count && (recent.Count - idx >= _maxRecentCount || recentBytes + incomingBytes > _maxRecentBytes))
            {
                HistoryEntry victim = recent[idx];
                idx++;
                recentBytes -= victim.Bytes;
                TryDeleteIfInsideRoot(resolvedSpoolRoot, victim.ImagePath);
                TryDeleteIfInsideRoot(resolvedSpoolRoot, victim.ThumbnailPath);
                _entries.Remove(victim);
                changed = true;
            }

            if (changed && !string.IsNullOrEmpty(resolvedSpoolRoot))
            {
                string err;
                SaveSpoolManifestLocked(resolvedSpoolRoot, out err);
            }
        }

        private HistoryEntry FindByIdLocked(string entryId)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].EntryId, entryId, StringComparison.Ordinal))
                {
                    return _entries[i];
                }
            }
            return null;
        }

        private bool SaveSpoolManifestLocked(string resolvedSpoolRoot, out string error)
        {
            List<HistoryEntry> recent = new List<HistoryEntry>();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (!_entries[i].Kept)
                {
                    recent.Add(_entries[i]);
                }
            }
            string manifestPath = Path.Combine(resolvedSpoolRoot, SpoolManifestFileName);
            return SaveManifestFileLocked(resolvedSpoolRoot, manifestPath, recent, out error);
        }

        private bool SaveKeptManifestLocked(string resolvedKeptRoot, out string error)
        {
            List<HistoryEntry> kept = new List<HistoryEntry>();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Kept)
                {
                    kept.Add(_entries[i]);
                }
            }
            string manifestPath = Path.Combine(resolvedKeptRoot, KeptManifestFileName);
            return SaveManifestFileLocked(resolvedKeptRoot, manifestPath, kept, out error);
        }

        private static bool SaveManifestFileLocked(
            string resolvedRoot,
            string manifestPath,
            List<HistoryEntry> entries,
            out string error)
        {
            string validatedManifest;
            if (!PathSafety.TryValidateWithinRoot(resolvedRoot, manifestPath, out validatedManifest, out error))
            {
                return false;
            }

            JsonValue root = JsonValue.Object();
            root.Set("schemaVersion", JsonValue.FromString("1.0"));
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < entries.Count; i++)
            {
                arr.Add(entries[i].ToJson());
            }
            root.Set("entries", arr);
            string json = StrictJson.Serialize(root, true);
            return PathSafety.AtomicWriteText(validatedManifest, json, true, out error);
        }

        private static bool LoadManifestFileLocked(string manifestPath, out List<HistoryEntry> entries, out string error)
        {
            entries = new List<HistoryEntry>();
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
                    error = "History manifest must be a JSON object.";
                    return false;
                }

                JsonValue arr = root.Get("entries");
                if (arr == null || arr.Kind != JsonKind.Array)
                {
                    error = "History manifest requires array 'entries'.";
                    return false;
                }

                for (int i = 0; i < arr.ArrayValue.Count; i++)
                {
                    HistoryEntry parsed;
                    if (HistoryEntry.TryFromJson(arr.ArrayValue[i], out parsed))
                    {
                        entries.Add(parsed);
                    }
                }

                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "Unable to load history manifest '" + manifestPath + "': " + ex.Message;
                return false;
            }
        }

        private static bool EnsureValidRoot(
            string rootPath,
            bool createIfMissing,
            out string resolvedRoot,
            out string code,
            out string error)
        {
            resolvedRoot = null;
            if (string.IsNullOrEmpty(rootPath) || rootPath.Trim().Length == 0)
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                error = "History storage root path is required and cannot be empty.";
                return false;
            }

            if (!PathSafety.TryEnsureWritableRoot(rootPath, createIfMissing, out error))
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                return false;
            }

            if (!PathSafety.TryResolveLocalPath(rootPath, out resolvedRoot, out error))
            {
                code = ErrorCodes.NEEDS_WRITABLE_ROOT;
                return false;
            }

            code = ErrorCodes.OK;
            return true;
        }

        private static bool TryDeleteIfInsideRoot(string resolvedRoot, string candidatePath)
        {
            if (string.IsNullOrEmpty(resolvedRoot) || string.IsNullOrEmpty(candidatePath))
            {
                return false;
            }
            try
            {
                string resolvedPath;
                string err;
                if (PathSafety.TryValidateWithinRoot(resolvedRoot, candidatePath, out resolvedPath, out err))
                {
                    if (File.Exists(resolvedPath))
                    {
                        File.Delete(resolvedPath);
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        private static int CompareForShelf(HistoryEntry a, HistoryEntry b)
        {
            int c = a.ShelfOrder.CompareTo(b.ShelfOrder);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.CapturedAtUtc ?? "", b.CapturedAtUtc ?? "");
            if (c != 0) return c;
            return ParseEntrySeq(a.EntryId).CompareTo(ParseEntrySeq(b.EntryId));
        }

        private static int CompareOldestFirst(HistoryEntry a, HistoryEntry b)
        {
            DateTime ta;
            DateTime tb;
            bool okA = TryParseUtc(a.CapturedAtUtc, out ta);
            bool okB = TryParseUtc(b.CapturedAtUtc, out tb);
            if (okA && okB)
            {
                int tc = ta.CompareTo(tb);
                if (tc != 0) return tc;
            }
            return ParseEntrySeq(a.EntryId).CompareTo(ParseEntrySeq(b.EntryId));
        }

        private static int ParseEntrySeq(string entryId)
        {
            if (string.IsNullOrEmpty(entryId) || !entryId.StartsWith("his_", StringComparison.Ordinal))
            {
                return 0;
            }
            int val;
            if (int.TryParse(entryId.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                return val;
            }
            return 0;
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
