using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DisplayShot.Common
{
    public enum EditionKind
    {
        Basic = 1,
        Eccentric = 2
    }

    public sealed class EditionProfile
    {
        private readonly EditionKind _kind;
        private readonly string _id;
        private readonly string _displayName;
        private readonly string _exeName;
        private readonly string _cliExeName;
        private readonly string _iniFileName;
        private readonly string _runValueName;
        private readonly string _overlayTitle;
        private readonly string _backgroundWindowTitle;
        private readonly string _singleInstanceMutex;
        private readonly string _backgroundMutex;
        private readonly string _ipcPipePrefix;
        private readonly string _defaultHotkeyLabel;
        private readonly bool _defaultHotkeyEnabled;
        private readonly int _protocolMajor;
        private readonly int _protocolMinor;
        private readonly string _protocolVersion;
        private readonly string _appVersion;

        public const string CurrentAppVersion = "0.1.0";
        public const string CurrentAssemblyVersion = "0.1.0.0";

        public static readonly EditionProfile Basic = new EditionProfile(
            EditionKind.Basic,
            "basic",
            "DisplayShot",
            "DisplayShot.exe",
            "DisplayShot.Basic.Cli.exe",
            "DisplayShot.ini",
            "DisplayShot",
            "DisplayShot.Overlay",
            "DisplayShot.Background",
            "DisplayShot.SingleInstance",
            "DisplayShot.Background",
            "",
            "Ctrl+Alt+X",
            true,
            1,
            0,
            "1.0",
            CurrentAppVersion);

        public static readonly EditionProfile Eccentric = new EditionProfile(
            EditionKind.Eccentric,
            "eccentric",
            "DisplayShot Eccentric",
            "DisplayShot.Eccentric.exe",
            "DisplayShot.Eccentric.Cli.exe",
            "DisplayShot.Eccentric.ini",
            "DisplayShot.Eccentric",
            "DisplayShot.Eccentric.Overlay",
            "DisplayShot.Eccentric.Background",
            "Local\\DisplayShot.Eccentric.SingleInstance",
            "Local\\DisplayShot.Eccentric.Background",
            "DisplayShot.Eccentric.Ipc",
            "",
            false,
            1,
            0,
            "1.0",
            CurrentAppVersion);

        private EditionProfile(
            EditionKind kind,
            string id,
            string displayName,
            string exeName,
            string cliExeName,
            string iniFileName,
            string runValueName,
            string overlayTitle,
            string backgroundWindowTitle,
            string singleInstanceMutex,
            string backgroundMutex,
            string ipcPipePrefix,
            string defaultHotkeyLabel,
            bool defaultHotkeyEnabled,
            int protocolMajor,
            int protocolMinor,
            string protocolVersion,
            string appVersion)
        {
            _kind = kind;
            _id = id;
            _displayName = displayName;
            _exeName = exeName;
            _cliExeName = cliExeName;
            _iniFileName = iniFileName;
            _runValueName = runValueName;
            _overlayTitle = overlayTitle;
            _backgroundWindowTitle = backgroundWindowTitle;
            _singleInstanceMutex = singleInstanceMutex;
            _backgroundMutex = backgroundMutex;
            _ipcPipePrefix = ipcPipePrefix;
            _defaultHotkeyLabel = defaultHotkeyLabel;
            _defaultHotkeyEnabled = defaultHotkeyEnabled;
            _protocolMajor = protocolMajor;
            _protocolMinor = protocolMinor;
            _protocolVersion = protocolVersion;
            _appVersion = appVersion;
        }

        public EditionKind Kind { get { return _kind; } }
        public string Id { get { return _id; } }
        public string DisplayName { get { return _displayName; } }
        public string ExeName { get { return _exeName; } }
        public string CliExeName { get { return _cliExeName; } }
        public string IniFileName { get { return _iniFileName; } }
        public string RunValueName { get { return _runValueName; } }
        public string OverlayTitle { get { return _overlayTitle; } }
        public string BackgroundWindowTitle { get { return _backgroundWindowTitle; } }
        public string SingleInstanceMutex { get { return _singleInstanceMutex; } }
        public string BackgroundMutex { get { return _backgroundMutex; } }
        public string IpcPipePrefix { get { return _ipcPipePrefix; } }
        public string DefaultHotkeyLabel { get { return _defaultHotkeyLabel; } }
        public bool DefaultHotkeyEnabled { get { return _defaultHotkeyEnabled; } }
        public int ProtocolMajor { get { return _protocolMajor; } }
        public int ProtocolMinor { get { return _protocolMinor; } }
        public string ProtocolVersion { get { return _protocolVersion; } }
        public string AppVersion { get { return _appVersion; } }

        public static EditionProfile FromId(string id)
        {
            EditionProfile profile;
            if (!TryFromId(id, out profile))
            {
                throw new ArgumentException("Unknown edition id: '" + (id ?? "<null>") + "'.", "id");
            }
            return profile;
        }

        public static bool TryFromId(string id, out EditionProfile profile)
        {
            profile = null;
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            string trimmed = id.Trim();
            if (string.Equals(trimmed, Basic.Id, StringComparison.OrdinalIgnoreCase))
            {
                profile = Basic;
                return true;
            }
            if (string.Equals(trimmed, Eccentric.Id, StringComparison.OrdinalIgnoreCase))
            {
                profile = Eccentric;
                return true;
            }
            return false;
        }

        public static EditionProfile FromKind(EditionKind kind)
        {
            if (kind == EditionKind.Basic)
            {
                return Basic;
            }
            if (kind == EditionKind.Eccentric)
            {
                return Eccentric;
            }
            throw new ArgumentOutOfRangeException("kind");
        }
    }

    public static class ProtocolCompatibility
    {
        public static bool IsCompatible(
            int localMajor,
            int localMinor,
            int remoteMajor,
            int remoteMinor,
            out string errorCode,
            out string reason)
        {
            if (localMajor < 0 || remoteMajor < 0 || localMinor < 0 || remoteMinor < 0)
            {
                errorCode = "VERSION_MISMATCH";
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Invalid protocol version: local {0}.{1}, remote {2}.{3}.",
                    localMajor,
                    localMinor,
                    remoteMajor,
                    remoteMinor);
                return false;
            }

            if (localMajor != remoteMajor)
            {
                errorCode = "VERSION_MISMATCH";
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Protocol major version mismatch: local {0}.{1}, remote {2}.{3}.",
                    localMajor,
                    localMinor,
                    remoteMajor,
                    remoteMinor);
                return false;
            }

            errorCode = null;
            reason = null;
            return true;
        }

        public static bool EditionMatches(
            EditionKind expected,
            string actualEditionId,
            out string errorCode,
            out string reason)
        {
            EditionProfile expectedProfile;
            try
            {
                expectedProfile = EditionProfile.FromKind(expected);
            }
            catch (ArgumentOutOfRangeException)
            {
                errorCode = "EDITION_MISMATCH";
                reason = "Expected edition kind is invalid.";
                return false;
            }

            EditionProfile actualProfile;
            if (!EditionProfile.TryFromId(actualEditionId, out actualProfile))
            {
                errorCode = "EDITION_MISMATCH";
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected edition '{0}', but got unrecognized edition '{1}'.",
                    expectedProfile.Id,
                    actualEditionId ?? "<null>");
                return false;
            }

            if (actualProfile.Kind != expectedProfile.Kind)
            {
                errorCode = "EDITION_MISMATCH";
                reason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected edition '{0}', but target is '{1}'.",
                    expectedProfile.Id,
                    actualProfile.Id);
                return false;
            }

            errorCode = null;
            reason = null;
            return true;
        }
    }

    public sealed class CooperativeCaptureLease : IDisposable
    {
        public const string DefaultMutexName = "Local\\DisplayShot.DesktopCaptureLease.v1";

        private Mutex _mutex;
        private int _disposed;

        private CooperativeCaptureLease(Mutex mutex, string ownerEdition, DateTime acquiredAtUtc)
        {
            _mutex = mutex;
            OwnerEdition = ownerEdition ?? "";
            AcquiredAtUtc = acquiredAtUtc;
        }

        public string OwnerEdition { get; private set; }
        public DateTime AcquiredAtUtc { get; private set; }

        public static bool TryAcquire(
            string ownerEdition,
            out CooperativeCaptureLease lease,
            out bool reclaimedAbandoned)
        {
            return TryAcquire(ownerEdition, DefaultMutexName, out lease, out reclaimedAbandoned);
        }

        public static bool TryAcquire(
            string ownerEdition,
            string customMutexName,
            out CooperativeCaptureLease lease,
            out bool reclaimedAbandoned)
        {
            lease = null;
            reclaimedAbandoned = false;

            string rawName = string.IsNullOrEmpty(customMutexName) ? DefaultMutexName : customMutexName.Trim();
            if (rawName.Length == 0)
            {
                rawName = DefaultMutexName;
            }

            string mutexName = SanitizeMutexNameForPlatform(rawName);
            Mutex mutex = null;
            bool acquired = false;
            try
            {
                mutex = new Mutex(false, mutexName);
                try
                {
                    acquired = mutex.WaitOne(0, false);
                }
                catch (AbandonedMutexException)
                {
                    reclaimedAbandoned = true;
                    acquired = true;
                }

                if (!acquired)
                {
                    mutex.Close();
                    return false;
                }

                lease = new CooperativeCaptureLease(mutex, ownerEdition, DateTime.UtcNow);
                mutex = null;
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                if (mutex != null)
                {
                    try { mutex.Close(); }
                    catch (Exception) { }
                }
                return false;
            }
            catch (Exception)
            {
                if (mutex != null)
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); }
                        catch (Exception) { }
                    }
                    try { mutex.Close(); }
                    catch (Exception) { }
                }
                throw;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            Mutex m = _mutex;
            _mutex = null;
            if (m != null)
            {
                try
                {
                    m.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
                catch (ObjectDisposedException)
                {
                }

                try
                {
                    m.Close();
                }
                catch (Exception)
                {
                }
            }
        }

        private static string SanitizeMutexNameForPlatform(string name)
        {
            if (IsWindowsPlatform())
            {
                return name;
            }
            return name.Replace('\\', '_').Replace('/', '_');
        }

        internal static bool IsWindowsPlatform()
        {
            PlatformID platform = Environment.OSVersion.Platform;
            return platform == PlatformID.Win32NT
                || platform == PlatformID.Win32Windows
                || platform == PlatformID.Win32S
                || platform == PlatformID.WinCE;
        }
    }

    public static class InstanceIdentityGuard
    {
        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public static bool PathsMatch(string expectedPath, string actualPath)
        {
            if (string.IsNullOrEmpty(expectedPath) || string.IsNullOrEmpty(actualPath))
            {
                return false;
            }
            if (expectedPath.Trim().Length == 0 || actualPath.Trim().Length == 0)
            {
                return false;
            }

            string normExpected = NormalizePathForComparison(expectedPath);
            string normActual = NormalizePathForComparison(actualPath);
            if (normExpected == null || normActual == null)
            {
                return false;
            }

            StringComparison comparison = CooperativeCaptureLease.IsWindowsPlatform()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(normExpected, normActual, comparison);
        }

        public static string TryGetProcessExecutablePath(int pid)
        {
            if (pid <= 0 || !CooperativeCaptureLease.IsWindowsPlatform())
            {
                return null;
            }

            IntPtr hProcess = IntPtr.Zero;
            try
            {
                hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProcess == IntPtr.Zero)
                {
                    return null;
                }

                int capacity = 1024;
                while (capacity <= 32768)
                {
                    StringBuilder sb = new StringBuilder(capacity);
                    int size = sb.Capacity;
                    if (QueryFullProcessImageName(hProcess, 0, sb, ref size))
                    {
                        if (size > 0 && size <= sb.Length)
                        {
                            return sb.ToString(0, size);
                        }
                        return sb.ToString();
                    }

                    int err = Marshal.GetLastWin32Error();
                    if (err == 122) // ERROR_INSUFFICIENT_BUFFER
                    {
                        capacity *= 2;
                        continue;
                    }
                    return null;
                }
                return null;
            }
            catch (DllNotFoundException)
            {
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (hProcess != IntPtr.Zero)
                {
                    try { CloseHandle(hProcess); }
                    catch (Exception) { }
                }
            }
        }

        private static string NormalizePathForComparison(string path)
        {
            try
            {
                string full = Path.GetFullPath(path.Trim());
                string root = Path.GetPathRoot(full);
                int minLen = string.IsNullOrEmpty(root) ? 0 : root.Length;
                while (full.Length > minLen && (full[full.Length - 1] == Path.DirectorySeparatorChar || full[full.Length - 1] == Path.AltDirectorySeparatorChar))
                {
                    full = full.Substring(0, full.Length - 1);
                }
                return full;
            }
            catch (Exception)
            {
                return null;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
