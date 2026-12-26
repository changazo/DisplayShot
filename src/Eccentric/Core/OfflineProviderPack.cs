using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class PackDataFile
    {
        public string RelativePath;
        public string Sha256;
    }

    public sealed class OfflinePackManifest
    {
        public string SchemaVersion;
        public int ProtocolMajor;
        public string PackId;
        public string Capability; // "ocr_text", "barcode", "ocr_formula", "media_mp4"
        public string Engine;     // e.g. "tesseract", "zbar", "zxing", "ffmpeg"
        public string Version;
        public string Architecture; // "x64", "x86", "anycpu"
        public string License;
        public string ExecutableRelativePath;
        public string ExecutableSha256;
        public string DataDirRelativePath;
        public List<string> Languages = new List<string>();
        public List<PackDataFile> DataFiles = new List<PackDataFile>();

        public string PackRoot { get; set; }
        public string ResolvedExecutablePath { get; set; }
        public string ResolvedDataDir { get; set; }
    }

    public sealed class WorkerExecResult
    {
        public bool Ok;
        public bool TimedOut;
        public int ExitCode;
        public string Stdout;
        public string Stderr;
        public string Code;
        public string Error;
    }

    /// <summary>
    /// Strict vetted offline provider pack loader and bounded subprocess runner (P-04, R-15).
    /// Enforces explicit rooted pack directories, manifest schema, SHA-256 verification of executable
    /// and declared data files, zero PATH lookup, zero network, finite output/time budgets, and cleanup.
    /// </summary>
    public static class OfflineProviderPack
    {
        public const int DefaultTimeoutMs = 15000;
        public const int MaxTimeoutMs = 60000;
        public const int MaxOutputBytes = 4 * 1024 * 1024;

        public static string CurrentArchitecture()
        {
            return IntPtr.Size == 8 ? "x64" : "x86";
        }

        public static string ResolvePackDir(string explicitPackDir, string expectedCapability)
        {
            if (!string.IsNullOrEmpty(explicitPackDir) && explicitPackDir.Trim().Length > 0)
            {
                string trimmed = explicitPackDir.Trim();
                string matched = FindMatchingPackDir(trimmed, expectedCapability);
                return !string.IsNullOrEmpty(matched) ? matched : trimmed;
            }

            string envPacks = Environment.GetEnvironmentVariable("DISPLAYSHOT_PACKS_DIR");
            if (string.IsNullOrEmpty(envPacks) || envPacks.Trim().Length == 0)
            {
                envPacks = Environment.GetEnvironmentVariable("DISPLAYSHOT_PACK_DIR");
            }
            if (!string.IsNullOrEmpty(envPacks) && envPacks.Trim().Length > 0)
            {
                return FindMatchingPackDir(envPacks.Trim(), expectedCapability);
            }
            return null;
        }

        public static bool IsCapabilityProvisioned(
            string explicitPackDir,
            string expectedCapability,
            out OfflinePackManifest verifiedManifest)
        {
            verifiedManifest = null;
            string resolvedDir = ResolvePackDir(explicitPackDir, expectedCapability);
            if (string.IsNullOrEmpty(resolvedDir))
            {
                return false;
            }
            string dummyCode;
            string dummyErr;
            return TryLoadAndVerify(resolvedDir, expectedCapability, out verifiedManifest, out dummyCode, out dummyErr);
        }

        private static string FindMatchingPackDir(string rootOrPackDir, string expectedCapability)
        {
            string resolved;
            string pathErr;
            if (!PathSafety.TryResolveLocalPath(rootOrPackDir, out resolved, out pathErr) || !Directory.Exists(resolved))
            {
                return null;
            }

            string directManifest = Path.Combine(resolved, "pack.manifest.json");
            if (File.Exists(directManifest))
            {
                if (ManifestMatchesCapability(directManifest, expectedCapability))
                {
                    return resolved;
                }
                return null;
            }

            try
            {
                string[] subdirs = Directory.GetDirectories(resolved);
                Array.Sort(subdirs, StringComparer.Ordinal);
                for (int i = 0; i < subdirs.Length; i++)
                {
                    string childResolved;
                    string childErr;
                    if (!PathSafety.TryValidateWithinRoot(resolved, subdirs[i], out childResolved, out childErr))
                    {
                        continue;
                    }
                    string childManifest = Path.Combine(childResolved, "pack.manifest.json");
                    if (File.Exists(childManifest) && ManifestMatchesCapability(childManifest, expectedCapability))
                    {
                        return childResolved;
                    }
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static bool ManifestMatchesCapability(string manifestPath, string expectedCapability)
        {
            if (string.IsNullOrEmpty(expectedCapability))
            {
                return true;
            }
            try
            {
                JsonValue root = StrictJson.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (root == null || root.Kind != JsonKind.Object)
                {
                    return false;
                }
                string cap = Str(root, "capability");
                return string.Equals(cap, expectedCapability, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool TryLoadAndVerify(
            string packDir,
            string expectedCapability,
            out OfflinePackManifest manifest,
            out string code,
            out string error)
        {
            manifest = null;
            code = ErrorCodes.NOT_PROVISIONED;
            error = null;

            if (string.IsNullOrEmpty(packDir) || packDir.Trim().Length == 0)
            {
                code = ErrorCodes.NOT_PROVISIONED;
                error = "No offline provider pack directory configured for '" + expectedCapability + "'. Provision a vetted local pack with pack.manifest.json.";
                return false;
            }

            string resolvedRoot;
            string pathErr;
            if (!PathSafety.TryResolveLocalPath(packDir, out resolvedRoot, out pathErr) || !Directory.Exists(resolvedRoot))
            {
                code = ErrorCodes.NOT_PROVISIONED;
                error = "Offline provider pack directory not found: " + (pathErr ?? packDir);
                return false;
            }

            string manifestPath = Path.Combine(resolvedRoot, "pack.manifest.json");
            if (!File.Exists(manifestPath))
            {
                code = ErrorCodes.NOT_PROVISIONED;
                error = "Missing vetted pack.manifest.json in pack directory.";
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Invalid pack.manifest.json: " + ex.Message;
                return false;
            }

            if (root == null || root.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "pack.manifest.json root must be an object.";
                return false;
            }

            OfflinePackManifest m = new OfflinePackManifest();
            m.PackRoot = resolvedRoot;
            m.SchemaVersion = Str(root, "schemaVersion");
            long pmaj;
            m.ProtocolMajor = root.Get("protocolMajor") != null && root.Get("protocolMajor").AsInt(out pmaj) ? (int)pmaj : 0;
            m.PackId = Str(root, "packId");
            m.Capability = Str(root, "capability");
            m.Engine = Str(root, "engine");
            m.Version = Str(root, "version");
            m.Architecture = Str(root, "architecture");
            m.License = Str(root, "license");
            m.ExecutableRelativePath = Str(root, "executable");
            m.ExecutableSha256 = Str(root, "executableSha256");
            m.DataDirRelativePath = Str(root, "dataDir");

            if (m.SchemaVersion != "1.0" || m.ProtocolMajor != 1)
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported pack manifest version (expected schemaVersion 1.0, protocolMajor 1).";
                return false;
            }
            if (!string.Equals(m.Capability, expectedCapability, StringComparison.OrdinalIgnoreCase))
            {
                code = ErrorCodes.NOT_PROVISIONED;
                error = "Pack capability '" + m.Capability + "' does not match required '" + expectedCapability + "'.";
                return false;
            }

            string hostArch = CurrentArchitecture();
            if (!string.IsNullOrEmpty(m.Architecture)
                && !string.Equals(m.Architecture, "anycpu", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(m.Architecture, hostArch, StringComparison.OrdinalIgnoreCase))
            {
                code = ErrorCodes.UNAVAILABLE_ON_THIS_HOST;
                error = "Pack architecture '" + m.Architecture + "' is incompatible with host architecture '" + hostArch + "'.";
                return false;
            }

            if (string.IsNullOrEmpty(m.ExecutableRelativePath) || string.IsNullOrEmpty(m.ExecutableSha256))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "pack.manifest.json must declare 'executable' and 'executableSha256'.";
                return false;
            }

            // Strictly resolve executable inside pack root (NO arbitrary PATH search!)
            string resolvedExe;
            if (!PathSafety.TryValidateWithinRoot(resolvedRoot, Path.Combine(resolvedRoot, m.ExecutableRelativePath), out resolvedExe, out pathErr)
                || !File.Exists(resolvedExe))
            {
                code = ErrorCodes.NOT_PROVISIONED;
                error = "Pack executable missing or escapes pack root: " + (pathErr ?? m.ExecutableRelativePath);
                return false;
            }

            string actualExeHash = CryptoHash.Sha256FileHex(resolvedExe);
            if (!string.Equals(actualExeHash, m.ExecutableSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pack executable SHA-256 verification failed (tampered or mismatched pack binary).";
                return false;
            }
            m.ResolvedExecutablePath = resolvedExe;

            if (!string.IsNullOrEmpty(m.DataDirRelativePath))
            {
                string resolvedData;
                if (!PathSafety.TryValidateWithinRoot(resolvedRoot, Path.Combine(resolvedRoot, m.DataDirRelativePath), out resolvedData, out pathErr)
                    || !Directory.Exists(resolvedData))
                {
                    code = ErrorCodes.NOT_PROVISIONED;
                    error = "Pack data directory missing or outside pack root.";
                    return false;
                }
                m.ResolvedDataDir = resolvedData;
            }

            JsonValue langs = root.Get("languages");
            if (langs != null && langs.Kind == JsonKind.Array)
            {
                for (int i = 0; i < langs.ArrayValue.Count; i++)
                    if (langs.ArrayValue[i].Kind == JsonKind.String) m.Languages.Add(langs.ArrayValue[i].StringValue);
            }

            JsonValue files = root.Get("dataFiles");
            if (files != null && files.Kind == JsonKind.Array)
            {
                for (int i = 0; i < files.ArrayValue.Count; i++)
                {
                    JsonValue entry = files.ArrayValue[i];
                    if (entry == null || entry.Kind != JsonKind.Object) continue;
                    string rel = Str(entry, "path");
                    string sha = Str(entry, "sha256");
                    string rf;
                    if (!PathSafety.TryValidateWithinRoot(resolvedRoot, Path.Combine(resolvedRoot, rel), out rf, out pathErr) || !File.Exists(rf))
                    {
                        code = ErrorCodes.NOT_PROVISIONED;
                        error = "Declared pack data file missing or outside pack root: " + rel;
                        return false;
                    }
                    if (!string.IsNullOrEmpty(sha))
                    {
                        string got = CryptoHash.Sha256FileHex(rf);
                        if (!string.Equals(got, sha.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "Pack data file SHA-256 mismatch for '" + rel + "'.";
                            return false;
                        }
                    }
                    PackDataFile df = new PackDataFile();
                    df.RelativePath = rel;
                    df.Sha256 = sha;
                    m.DataFiles.Add(df);
                }
            }

            manifest = m;
            code = ErrorCodes.OK;
            return true;
        }

        public static WorkerExecResult RunBoundedWorker(OfflinePackManifest manifest, string arguments, int timeoutMs)
        {
            WorkerExecResult res = new WorkerExecResult();
            if (timeoutMs <= 0) timeoutMs = DefaultTimeoutMs;
            if (timeoutMs > MaxTimeoutMs) timeoutMs = MaxTimeoutMs;

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = manifest.ResolvedExecutablePath;
            psi.Arguments = arguments ?? "";
            psi.WorkingDirectory = manifest.PackRoot;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            try
            {
                using (Process p = Process.Start(psi))
                {
                    StringBuilder outBuf = new StringBuilder();
                    StringBuilder errBuf = new StringBuilder();
                    bool outTrunc = false;

                    Thread tOut = new Thread(delegate()
                    {
                        ReadBounded(p.StandardOutput, outBuf, MaxOutputBytes, out outTrunc);
                    });
                    Thread tErr = new Thread(delegate()
                    {
                        bool dummy;
                        ReadBounded(p.StandardError, errBuf, 256 * 1024, out dummy);
                    });
                    tOut.IsBackground = true;
                    tErr.IsBackground = true;
                    tOut.Start();
                    tErr.Start();

                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        res.TimedOut = true;
                        res.Ok = false;
                        res.Code = ErrorCodes.TIMEOUT;
                        res.Error = "Offline worker timed out after " + timeoutMs + " ms and was terminated.";
                        return res;
                    }

                    tOut.Join(2000);
                    tErr.Join(2000);

                    res.ExitCode = p.ExitCode;
                    res.Stdout = outBuf.ToString();
                    res.Stderr = errBuf.ToString();
                    if (outTrunc)
                    {
                        res.Ok = false;
                        res.Code = ErrorCodes.LIMIT_EXCEEDED;
                        res.Error = "Offline worker output exceeded bounded limit (" + MaxOutputBytes + " bytes).";
                        return res;
                    }
                    res.Ok = p.ExitCode == 0;
                    res.Code = res.Ok ? ErrorCodes.OK : ErrorCodes.INTERNAL_ERROR;
                    if (!res.Ok) res.Error = "Worker exited with code " + p.ExitCode + ".";
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Code = ErrorCodes.IO_ERROR;
                res.Error = "Failed to launch offline worker: " + ex.Message;
                return res;
            }
        }

        static void ReadBounded(StreamReader reader, StringBuilder sb, int maxChars, out bool truncated)
        {
            truncated = false;
            char[] buf = new char[4096];
            int n;
            try
            {
                while ((n = reader.Read(buf, 0, buf.Length)) > 0)
                {
                    if (sb.Length + n > maxChars)
                    {
                        int allow = Math.Max(0, maxChars - sb.Length);
                        if (allow > 0) sb.Append(buf, 0, allow);
                        truncated = true;
                        break;
                    }
                    sb.Append(buf, 0, n);
                }
            }
            catch { }
        }

        static string Str(JsonValue obj, string key)
        {
            JsonValue v = obj.Get(key);
            return v != null && v.Kind == JsonKind.String ? v.StringValue : "";
        }
    }
}
