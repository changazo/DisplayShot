using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public static class LocalPipeIpc
    {
        public const string PipeNamePrefix = "DisplayShot.Eccentric.Ipc.v1.";
        public const int DefaultTimeoutMs = 15000;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static string BuildPipeName(string profileRoot)
        {
            string effectiveProfile = profileRoot;
            if (string.IsNullOrEmpty(effectiveProfile) || effectiveProfile.Trim().Length == 0)
            {
                effectiveProfile = DefaultProfileRootFallback();
            }

            string normalizedProfile = NormalizeProfileRootForPipe(effectiveProfile);
            string userName = Environment.UserName ?? "";
            if (CooperativeCaptureLease.IsWindowsPlatform())
            {
                normalizedProfile = normalizedProfile.ToLowerInvariant();
                userName = userName.ToLowerInvariant();
            }

            string seed = normalizedProfile + "|" + userName;
            string fullHash = CryptoHash.Sha256Hex(new UTF8Encoding(false).GetBytes(seed));
            string shortSha256 = fullHash.Substring(0, 16);
            return PipeNamePrefix + shortSha256;
        }

        public static JsonValue EnsureHandshakeFields(JsonValue message, string executablePath, string profileRoot)
        {
            if (message == null || message.Kind != JsonKind.Object)
            {
                message = JsonValue.Object();
            }

            EditionProfile profile = EditionProfile.Eccentric;
            if (message.Get("protocolMajor") == null)
            {
                message.Set("protocolMajor", JsonValue.FromInt(profile.ProtocolMajor));
            }
            if (message.Get("protocolMinor") == null)
            {
                message.Set("protocolMinor", JsonValue.FromInt(profile.ProtocolMinor));
            }
            if (message.Get("edition") == null)
            {
                message.Set("edition", JsonValue.FromString(profile.Id));
            }
            if (message.Get("executablePath") == null)
            {
                message.Set("executablePath", JsonValue.FromString(executablePath ?? ""));
            }
            if (message.Get("profileRoot") == null)
            {
                message.Set("profileRoot", JsonValue.FromString(profileRoot ?? ""));
            }
            return message;
        }

        internal static bool TryValidateHandshake(
            JsonValue message,
            string expectedExecutablePath,
            string expectedProfileRoot,
            bool requireIdentityPathsIfExpected,
            out string code,
            out string error)
        {
            if (message == null || message.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "IPC message must be a JSON object.";
                return false;
            }

            JsonValue majorVal = message.Get("protocolMajor");
            JsonValue minorVal = message.Get("protocolMinor");
            long remoteMajor;
            long remoteMinor;
            if (majorVal == null || !majorVal.AsInt(out remoteMajor)
                || minorVal == null || !minorVal.AsInt(out remoteMinor)
                || remoteMajor < int.MinValue || remoteMajor > int.MaxValue
                || remoteMinor < int.MinValue || remoteMinor > int.MaxValue)
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "IPC message is missing valid integer 'protocolMajor' / 'protocolMinor' fields.";
                return false;
            }

            EditionProfile localProfile = EditionProfile.Eccentric;
            if (!ProtocolCompatibility.IsCompatible(
                localProfile.ProtocolMajor,
                localProfile.ProtocolMinor,
                (int)remoteMajor,
                (int)remoteMinor,
                out code,
                out error))
            {
                return false;
            }

            JsonValue edVal = message.Get("edition");
            string remoteEdition = (edVal != null && edVal.Kind == JsonKind.String) ? edVal.StringValue : null;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, remoteEdition, out code, out error))
            {
                return false;
            }

            string msgExe = null;
            JsonValue exeVal = message.Get("executablePath");
            if (exeVal != null && exeVal.Kind != JsonKind.Null)
            {
                if (exeVal.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "IPC handshake field 'executablePath' must be a string.";
                    return false;
                }
                msgExe = exeVal.StringValue;
            }

            if (!string.IsNullOrEmpty(expectedExecutablePath))
            {
                if (!string.IsNullOrEmpty(msgExe))
                {
                    if (!InstanceIdentityGuard.PathsMatch(expectedExecutablePath, msgExe))
                    {
                        code = ErrorCodes.INSTANCE_CONFLICT;
                        error = "IPC executablePath mismatch: expected '" + expectedExecutablePath + "', got '" + msgExe + "'.";
                        return false;
                    }
                }
                else if (requireIdentityPathsIfExpected)
                {
                    code = ErrorCodes.INSTANCE_CONFLICT;
                    error = "IPC peer did not report 'executablePath' matching expected '" + expectedExecutablePath + "'.";
                    return false;
                }
            }

            string msgProf = null;
            JsonValue profVal = message.Get("profileRoot");
            if (profVal != null && profVal.Kind != JsonKind.Null)
            {
                if (profVal.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "IPC handshake field 'profileRoot' must be a string.";
                    return false;
                }
                msgProf = profVal.StringValue;
            }

            if (!string.IsNullOrEmpty(expectedProfileRoot))
            {
                if (!string.IsNullOrEmpty(msgProf))
                {
                    if (!InstanceIdentityGuard.PathsMatch(expectedProfileRoot, msgProf))
                    {
                        code = ErrorCodes.INSTANCE_CONFLICT;
                        error = "IPC profileRoot mismatch: expected '" + expectedProfileRoot + "', got '" + msgProf + "'.";
                        return false;
                    }
                }
                else if (requireIdentityPathsIfExpected)
                {
                    code = ErrorCodes.INSTANCE_CONFLICT;
                    error = "IPC peer did not report 'profileRoot' matching expected '" + expectedProfileRoot + "'.";
                    return false;
                }
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        internal static bool TrySerializeFrame(JsonValue value, out byte[] frameBytes, out string code, out string error)
        {
            frameBytes = null;
            string json;
            try
            {
                json = StrictJson.Serialize(value ?? JsonValue.Null(), false);
            }
            catch (JsonValidationException ex)
            {
                code = string.IsNullOrEmpty(ex.ErrorCode) ? ErrorCodes.INVALID_ARGUMENT : ex.ErrorCode;
                error = ex.Message;
                return false;
            }

            byte[] payload = StrictUtf8.GetBytes(json);
            if (payload.Length < 1 || payload.Length > ResourceBudgets.MaxRequestBytes)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "IPC payload length "
                    + payload.Length.ToString(CultureInfo.InvariantCulture)
                    + " bytes is outside [1, "
                    + ResourceBudgets.MaxRequestBytes.ToString(CultureInfo.InvariantCulture)
                    + "].";
                return false;
            }

            byte[] frame = new byte[4 + payload.Length];
            int len = payload.Length;
            frame[0] = (byte)(len & 0xFF);
            frame[1] = (byte)((len >> 8) & 0xFF);
            frame[2] = (byte)((len >> 16) & 0xFF);
            frame[3] = (byte)((len >> 24) & 0xFF);
            Buffer.BlockCopy(payload, 0, frame, 4, len);

            frameBytes = frame;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        internal static bool TryWriteFrame(Stream stream, JsonValue value, out string code, out string error)
        {
            byte[] frame;
            if (!TrySerializeFrame(value, out frame, out code, out error))
            {
                return false;
            }

            stream.Write(frame, 0, frame.Length);
            stream.Flush();
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        internal static bool TryReadFrame(
            Stream stream,
            out JsonValue value,
            out bool readAnyBytes,
            out string code,
            out string error)
        {
            value = null;
            readAnyBytes = false;

            byte[] lenBuf = new byte[4];
            int headerRead = 0;
            while (headerRead < 4)
            {
                int n = stream.Read(lenBuf, headerRead, 4 - headerRead);
                if (n <= 0)
                {
                    if (headerRead > 0)
                    {
                        readAnyBytes = true;
                    }
                    code = ErrorCodes.OUTCOME_UNKNOWN;
                    error = "IPC pipe closed before complete 4-byte frame length header was received.";
                    return false;
                }
                readAnyBytes = true;
                headerRead += n;
            }

            int payloadLen = lenBuf[0]
                | (lenBuf[1] << 8)
                | (lenBuf[2] << 16)
                | (lenBuf[3] << 24);

            if (payloadLen < 1 || payloadLen > ResourceBudgets.MaxRequestBytes)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "IPC frame length "
                    + payloadLen.ToString(CultureInfo.InvariantCulture)
                    + " is outside allowed range [1, "
                    + ResourceBudgets.MaxRequestBytes.ToString(CultureInfo.InvariantCulture)
                    + "].";
                return false;
            }

            byte[] payloadBuf = new byte[payloadLen];
            int payloadRead = 0;
            while (payloadRead < payloadLen)
            {
                int n = stream.Read(payloadBuf, payloadRead, payloadLen - payloadRead);
                if (n <= 0)
                {
                    code = ErrorCodes.OUTCOME_UNKNOWN;
                    error = "IPC pipe closed mid-frame ("
                        + payloadRead.ToString(CultureInfo.InvariantCulture)
                        + " of "
                        + payloadLen.ToString(CultureInfo.InvariantCulture)
                        + " bytes received).";
                    return false;
                }
                payloadRead += n;
            }

            string jsonText;
            try
            {
                jsonText = StrictUtf8.GetString(payloadBuf);
            }
            catch (DecoderFallbackException ex)
            {
                code = ErrorCodes.CORRUPT_OR_TRUNCATED_INPUT;
                error = "IPC frame contains invalid UTF-8: " + ex.Message;
                return false;
            }

            try
            {
                value = StrictJson.Parse(jsonText, ResourceBudgets.MaxRequestBytes, ResourceBudgets.MaxJsonDepth);
            }
            catch (JsonValidationException ex)
            {
                code = string.IsNullOrEmpty(ex.ErrorCode) ? ErrorCodes.INVALID_ARGUMENT : ex.ErrorCode;
                error = ex.Message;
                return false;
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        internal static JsonValue BuildErrorResponse(
            string requestId,
            string code,
            string subcode,
            string message,
            string executablePath,
            string profileRoot)
        {
            CommandEnvelope env = CommandEnvelope.Error(
                requestId,
                EditionProfile.Eccentric,
                code,
                subcode,
                message);
            JsonValue json = env.ToJson();
            return EnsureHandshakeFields(json, executablePath, profileRoot);
        }

        internal static bool IsSafeLocalPipeName(string pipeName, out string error)
        {
            if (string.IsNullOrEmpty(pipeName) || pipeName.Trim().Length == 0)
            {
                error = "Pipe name cannot be empty.";
                return false;
            }

            string trimmed = pipeName.Trim();
            if (trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf('/') >= 0)
            {
                error = "Pipe name must be a local pipe name without path separators.";
                return false;
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == '\0' || c < 0x20)
                {
                    error = "Pipe name contains invalid control characters.";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private static string NormalizeProfileRootForPipe(string profileRoot)
        {
            string trimmed = profileRoot.Trim();
            try
            {
                string full = Path.GetFullPath(trimmed);
                string root = Path.GetPathRoot(full);
                int minLen = string.IsNullOrEmpty(root) ? 0 : root.Length;
                while (full.Length > minLen
                    && (full[full.Length - 1] == Path.DirectorySeparatorChar || full[full.Length - 1] == Path.AltDirectorySeparatorChar))
                {
                    full = full.Substring(0, full.Length - 1);
                }
                return full;
            }
            catch (Exception)
            {
                return trimmed;
            }
        }

        private static string DefaultProfileRootFallback()
        {
            System.Reflection.Assembly entry = System.Reflection.Assembly.GetEntryAssembly();
            string exe = entry != null ? entry.Location : null;
            string dir = string.IsNullOrEmpty(exe) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(exe);
            return string.IsNullOrEmpty(dir) ? "." : dir;
        }
    }

    public sealed class LocalPipeServer : IDisposable
    {
        public const int MaxConcurrentConnections = 4;
        public const int DefaultRequestTimeoutMs = 15000;

        private readonly string _pipeName;
        private readonly string _executablePath;
        private readonly string _profileRoot;
        private readonly Func<JsonValue, JsonValue> _handler;
        private readonly int _requestTimeoutMs;
        private readonly object _sync = new object();
        private readonly object _slotSync = new object();
        private readonly HashSet<NamedPipeServerStream> _activeClientStreams = new HashSet<NamedPipeServerStream>();

        private int _activeSlots;
        private NamedPipeServerStream _listeningStream;
        private Thread _acceptThread;
        private int _started;
        private int _disposed;

        public LocalPipeServer(string pipeName, Func<JsonValue, JsonValue> handler)
            : this(pipeName, "", "", handler, DefaultRequestTimeoutMs)
        {
        }

        public LocalPipeServer(
            string pipeName,
            string executablePath,
            string profileRoot,
            Func<JsonValue, JsonValue> handler)
            : this(pipeName, executablePath, profileRoot, handler, DefaultRequestTimeoutMs)
        {
        }

        public LocalPipeServer(
            string pipeName,
            string executablePath,
            string profileRoot,
            Func<JsonValue, JsonValue> handler,
            int requestTimeoutMs)
        {
            string pipeErr;
            if (!LocalPipeIpc.IsSafeLocalPipeName(pipeName, out pipeErr))
            {
                throw new ArgumentException(pipeErr, "pipeName");
            }
            if (handler == null)
            {
                throw new ArgumentNullException("handler");
            }
            if (requestTimeoutMs <= 0)
            {
                throw new ArgumentOutOfRangeException("requestTimeoutMs");
            }

            _pipeName = pipeName.Trim();
            _executablePath = executablePath ?? "";
            _profileRoot = profileRoot ?? "";
            _handler = handler;
            _requestTimeoutMs = requestTimeoutMs;
        }

        public string PipeName { get { return _pipeName; } }
        public string ExecutablePath { get { return _executablePath; } }
        public string ProfileRoot { get { return _profileRoot; } }
        public bool IsRunning { get { return _started != 0 && _disposed == 0; } }

        public void Start()
        {
            if (_disposed != 0)
            {
                throw new ObjectDisposedException("LocalPipeServer");
            }
            if (Interlocked.Exchange(ref _started, 1) != 0)
            {
                return;
            }

            // Create the initial server pipe instance synchronously so the pipe
            // is immediately ready for client connections when Start() returns.
            if (!TryAcquireSlotImmediate())
            {
                throw new InvalidOperationException("Unable to acquire initial IPC listener slot.");
            }

            NamedPipeServerStream initialStream;
            try
            {
                initialStream = CreateServerStream();
            }
            catch
            {
                ReleaseSlot();
                throw;
            }

            lock (_sync)
            {
                if (_disposed != 0)
                {
                    SafeDisposeStream(initialStream);
                    ReleaseSlot();
                    return;
                }
                _listeningStream = initialStream;
            }

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "DisplayShot.Eccentric.LocalPipeServer";
            _acceptThread.Start(initialStream);
        }

        private bool TryAcquireSlotImmediate()
        {
            lock (_slotSync)
            {
                if (_disposed != 0 || _activeSlots >= MaxConcurrentConnections)
                {
                    return false;
                }
                _activeSlots++;
                return true;
            }
        }

        private bool WaitAndAcquireSlot()
        {
            lock (_slotSync)
            {
                while (_disposed == 0 && _activeSlots >= MaxConcurrentConnections)
                {
                    Monitor.Wait(_slotSync);
                }
                if (_disposed != 0)
                {
                    return false;
                }
                _activeSlots++;
                return true;
            }
        }

        private void ReleaseSlot()
        {
            lock (_slotSync)
            {
                if (_activeSlots > 0)
                {
                    _activeSlots--;
                }
                Monitor.PulseAll(_slotSync);
            }
        }

        private void AcceptLoop(object initialState)
        {
            NamedPipeServerStream nextStream = initialState as NamedPipeServerStream;

            while (_disposed == 0)
            {
                if (nextStream == null)
                {
                    if (!WaitAndAcquireSlot())
                    {
                        break;
                    }

                    try
                    {
                        nextStream = CreateServerStream();
                    }
                    catch (Exception)
                    {
                        ReleaseSlot();
                        if (_disposed != 0)
                        {
                            break;
                        }
                        Thread.Sleep(25);
                        continue;
                    }

                    lock (_sync)
                    {
                        if (_disposed != 0)
                        {
                            SafeDisposeStream(nextStream);
                            ReleaseSlot();
                            break;
                        }
                        _listeningStream = nextStream;
                    }
                }

                NamedPipeServerStream current = nextStream;
                nextStream = null;

                bool connected = false;
                try
                {
                    current.WaitForConnection();
                    connected = _disposed == 0;
                }
                catch (ObjectDisposedException)
                {
                    connected = false;
                }
                catch (IOException)
                {
                    connected = false;
                }
                catch (Exception)
                {
                    connected = false;
                }

                lock (_sync)
                {
                    if (_listeningStream == current)
                    {
                        _listeningStream = null;
                    }
                    if (connected && _disposed == 0)
                    {
                        _activeClientStreams.Add(current);
                    }
                }

                if (!connected || _disposed != 0)
                {
                    SafeDisposeStream(current);
                    ReleaseSlot();
                    if (_disposed != 0)
                    {
                        break;
                    }
                    continue;
                }

                ThreadPool.QueueUserWorkItem(HandleClientWorker, current);
            }
        }

        private void HandleClientWorker(object state)
        {
            NamedPipeServerStream stream = (NamedPipeServerStream)state;
            int timedOut = 0;
            Timer deadlineTimer = new Timer(delegate(object timerState)
            {
                if (Interlocked.Exchange(ref timedOut, 1) == 0)
                {
                    SafeDisposeStream(stream);
                }
            }, null, _requestTimeoutMs, Timeout.Infinite);

            try
            {
                JsonValue requestJson;
                bool readAnyBytes;
                string frameCode;
                string frameErr;
                bool readOk = false;

                try
                {
                    readOk = LocalPipeIpc.TryReadFrame(stream, out requestJson, out readAnyBytes, out frameCode, out frameErr);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (IOException)
                {
                    return;
                }

                try { deadlineTimer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch (Exception) { }

                if (timedOut != 0 || _disposed != 0)
                {
                    return;
                }

                JsonValue responseJson;
                if (!readOk)
                {
                    responseJson = LocalPipeIpc.BuildErrorResponse(
                        null,
                        frameCode,
                        null,
                        frameErr,
                        _executablePath,
                        _profileRoot);
                }
                else
                {
                    string reqId = ExtractRequestId(requestJson);
                    string hsCode;
                    string hsErr;
                    if (!LocalPipeIpc.TryValidateHandshake(
                        requestJson,
                        _executablePath,
                        _profileRoot,
                        false,
                        out hsCode,
                        out hsErr))
                    {
                        responseJson = LocalPipeIpc.BuildErrorResponse(
                            reqId,
                            hsCode,
                            hsCode,
                            hsErr,
                            _executablePath,
                            _profileRoot);
                    }
                    else
                    {
                        try
                        {
                            responseJson = _handler(requestJson);
                            if (responseJson == null || responseJson.Kind != JsonKind.Object)
                            {
                                responseJson = LocalPipeIpc.BuildErrorResponse(
                                    reqId,
                                    ErrorCodes.INTERNAL_ERROR,
                                    null,
                                    "IPC handler returned a null or non-object response.",
                                    _executablePath,
                                    _profileRoot);
                            }
                            else
                            {
                                LocalPipeIpc.EnsureHandshakeFields(responseJson, _executablePath, _profileRoot);
                            }
                        }
                        catch (Exception ex)
                        {
                            responseJson = LocalPipeIpc.BuildErrorResponse(
                                reqId,
                                ErrorCodes.INTERNAL_ERROR,
                                null,
                                "IPC handler error: " + ex.Message,
                                _executablePath,
                                _profileRoot);
                        }
                    }
                }

                try
                {
                    string writeCode;
                    string writeErr;
                    if (!LocalPipeIpc.TryWriteFrame(stream, responseJson, out writeCode, out writeErr))
                    {
                        JsonValue fallback = LocalPipeIpc.BuildErrorResponse(
                            ExtractRequestId(requestJson),
                            string.IsNullOrEmpty(writeCode) ? ErrorCodes.INTERNAL_ERROR : writeCode,
                            null,
                            "IPC response frame write failed: " + (writeErr ?? "unknown error"),
                            _executablePath,
                            _profileRoot);
                        string fc, fe;
                        LocalPipeIpc.TryWriteFrame(stream, fallback, out fc, out fe);
                    }
                    if (CooperativeCaptureLease.IsWindowsPlatform())
                    {
                        try { stream.WaitForPipeDrain(); }
                        catch (Exception) { }
                    }
                }
                catch (Exception)
                {
                }
            }
            finally
            {
                try { deadlineTimer.Dispose(); }
                catch (Exception) { }

                lock (_sync)
                {
                    _activeClientStreams.Remove(stream);
                }

                if (CooperativeCaptureLease.IsWindowsPlatform())
                {
                    try
                    {
                        if (stream.IsConnected)
                        {
                            stream.Disconnect();
                        }
                    }
                    catch (Exception)
                    {
                    }
                }

                SafeDisposeStream(stream);
                ReleaseSlot();
            }
        }

        private NamedPipeServerStream CreateServerStream()
        {
            if (CooperativeCaptureLease.IsWindowsPlatform())
            {
                PipeSecurity security = CreateSameUserPipeSecurity();
                return new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    MaxConcurrentConnections,
                    PipeTransmissionMode.Byte,
                    PipeOptions.None,
                    65536,
                    65536,
                    security);
            }

            return new NamedPipeServerStream(
                _pipeName,
                PipeDirection.InOut,
                MaxConcurrentConnections,
                PipeTransmissionMode.Byte,
                PipeOptions.None);
        }

        private static PipeSecurity CreateSameUserPipeSecurity()
        {
            PipeSecurity security = new PipeSecurity();
            using (WindowsIdentity current = WindowsIdentity.GetCurrent())
            {
                if (current == null || current.User == null)
                {
                    throw new InvalidOperationException("Unable to determine current Windows user SID for named-pipe ACL.");
                }

                security.SetAccessRuleProtection(true, false);
                security.AddAccessRule(new PipeAccessRule(
                    current.User,
                    PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
                    AccessControlType.Allow));
            }
            return security;
        }

        private static string ExtractRequestId(JsonValue request)
        {
            if (request == null || request.Kind != JsonKind.Object)
            {
                return null;
            }
            JsonValue val = request.Get("requestId");
            if (val != null && val.Kind == JsonKind.String && val.StringValue.Length > 0)
            {
                return val.StringValue;
            }
            return null;
        }

        private static void SafeDisposeStream(NamedPipeServerStream stream)
        {
            if (stream != null)
            {
                try { stream.Dispose(); }
                catch (Exception) { }
            }
        }

        public void Stop()
        {
            Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            lock (_slotSync)
            {
                Monitor.PulseAll(_slotSync);
            }

            NamedPipeServerStream listening;
            List<NamedPipeServerStream> activeCopy;
            lock (_sync)
            {
                listening = _listeningStream;
                _listeningStream = null;
                activeCopy = new List<NamedPipeServerStream>(_activeClientStreams);
                _activeClientStreams.Clear();
            }

            SafeDisposeStream(listening);
            for (int i = 0; i < activeCopy.Count; i++)
            {
                SafeDisposeStream(activeCopy[i]);
            }

            Thread accept = _acceptThread;
            _acceptThread = null;
            if (accept != null && accept != Thread.CurrentThread)
            {
                try { accept.Join(2000); }
                catch (Exception) { }
            }
        }
    }

    public static class LocalPipeClient
    {
        public static bool TrySendRequest(
            string pipeName,
            JsonValue request,
            int timeoutMs,
            out JsonValue response,
            out string code,
            out string error)
        {
            response = null;

            string pipeErr;
            if (!LocalPipeIpc.IsSafeLocalPipeName(pipeName, out pipeErr))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = pipeErr;
                return false;
            }

            if (request == null || request.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "IPC request must be a JSON object.";
                return false;
            }

            if (timeoutMs <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "IPC timeoutMs must be positive.";
                return false;
            }

            byte[] frameBytes;
            if (!LocalPipeIpc.TrySerializeFrame(request, out frameBytes, out code, out error))
            {
                return false;
            }

            DateTime deadlineUtc = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            NamedPipeClientStream client = null;
            Timer deadlineTimer = null;
            int timedOut = 0;
            bool readAnyBytes = false;
            bool writeStarted = false;

            try
            {
                // Local machine ONLY (".") — never accepts a remote server name.
                client = new NamedPipeClientStream(".", pipeName.Trim(), PipeDirection.InOut, PipeOptions.None);

                try
                {
                    int connectTimeoutMs = timeoutMs < 3000 ? timeoutMs : 3000;
                    client.Connect(connectTimeoutMs);
                }
                catch (TimeoutException)
                {
                    code = ErrorCodes.GUI_NOT_FOUND;
                    error = "Timed out connecting to local DisplayShot Eccentric pipe '" + pipeName.Trim() + "'.";
                    return false;
                }
                catch (UnauthorizedAccessException ex)
                {
                    code = ErrorCodes.APPROVAL_DENIED;
                    error = "Access denied connecting to local pipe '" + pipeName.Trim() + "': " + ex.Message;
                    return false;
                }
                catch (IOException ex)
                {
                    code = ErrorCodes.GUI_NOT_FOUND;
                    error = "Unable to connect to local pipe '" + pipeName.Trim() + "': " + ex.Message;
                    return false;
                }

                int remainingMs = (int)Math.Ceiling((deadlineUtc - DateTime.UtcNow).TotalMilliseconds);
                if (remainingMs < 1)
                {
                    remainingMs = 1;
                }

                NamedPipeClientStream streamToCancel = client;
                deadlineTimer = new Timer(delegate(object state)
                {
                    if (Interlocked.Exchange(ref timedOut, 1) == 0)
                    {
                        try { streamToCancel.Dispose(); }
                        catch (Exception) { }
                    }
                }, null, remainingMs, Timeout.Infinite);

                writeStarted = true;
                client.Write(frameBytes, 0, frameBytes.Length);
                client.Flush();

                JsonValue respJson;
                string readCode;
                string readErr;
                bool readOk = LocalPipeIpc.TryReadFrame(client, out respJson, out readAnyBytes, out readCode, out readErr);

                try { deadlineTimer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch (Exception) { }

                if (timedOut != 0)
                {
                    if (readAnyBytes)
                    {
                        code = ErrorCodes.OUTCOME_UNKNOWN;
                        error = "IPC response timed out mid-response; outcome is unknown.";
                    }
                    else
                    {
                        code = ErrorCodes.TIMEOUT;
                        error = "Timed out waiting for IPC response.";
                    }
                    return false;
                }

                if (!readOk)
                {
                    code = readCode;
                    error = readErr;
                    return false;
                }

                string expectedExe = GetOptionalString(request, "executablePath");
                string expectedProfile = GetOptionalString(request, "profileRoot");
                string hsCode;
                string hsErr;
                if (!LocalPipeIpc.TryValidateHandshake(
                    respJson,
                    expectedExe,
                    expectedProfile,
                    true,
                    out hsCode,
                    out hsErr))
                {
                    code = hsCode;
                    error = hsErr;
                    return false;
                }

                response = respJson;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            catch (ObjectDisposedException)
            {
                if (timedOut != 0)
                {
                    code = readAnyBytes ? ErrorCodes.OUTCOME_UNKNOWN : ErrorCodes.TIMEOUT;
                    error = readAnyBytes
                        ? "IPC response timed out mid-response; outcome is unknown."
                        : "Timed out waiting for IPC response.";
                    return false;
                }
                code = ErrorCodes.OUTCOME_UNKNOWN;
                error = "IPC connection was closed unexpectedly; outcome is unknown.";
                return false;
            }
            catch (IOException ex)
            {
                if (timedOut != 0)
                {
                    code = readAnyBytes ? ErrorCodes.OUTCOME_UNKNOWN : ErrorCodes.TIMEOUT;
                    error = readAnyBytes
                        ? "IPC response timed out mid-response; outcome is unknown."
                        : "Timed out waiting for IPC response.";
                    return false;
                }
                code = writeStarted ? ErrorCodes.OUTCOME_UNKNOWN : ErrorCodes.IO_ERROR;
                error = "IPC pipe I/O failure: " + ex.Message;
                return false;
            }
            finally
            {
                if (deadlineTimer != null)
                {
                    try { deadlineTimer.Dispose(); }
                    catch (Exception) { }
                }
                if (client != null)
                {
                    try { client.Dispose(); }
                    catch (Exception) { }
                }
            }
        }

        private static string GetOptionalString(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object)
            {
                return null;
            }
            JsonValue val = obj.Get(key);
            if (val != null && val.Kind == JsonKind.String && val.StringValue.Length > 0)
            {
                return val.StringValue;
            }
            return null;
        }
    }
}
