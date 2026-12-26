using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DisplayShot.Common;

namespace DisplayShot.BasicCli
{
    internal static class BasicCliProgram
    {
        private static readonly string[] EccentricOnlyCommands = new string[]
        {
            "image.compose",
            "capture.delay",
            "capture.repeat",
            "capture.monitor",
            "capture.scroll",
            "session.request",
            "session.status",
            "session.end",
            "document.import",
            "document.info",
            "document.apply",
            "document.undo",
            "document.redo",
            "document.render",
            "document.close",
            "pin.create",
            "pin.list",
            "pin.update",
            "pin.show",
            "pin.hide",
            "pin.close",
            "history.select",
            "history.open",
            "history.keep",
            "history.delete",
            "ocr.extract",
            "ocr.table",
            "ocr.formula",
            "ocr.translate",
            "barcode.decode",
            "redact.propose",
            "redact.apply",
            "recording.request",
            "recording.status",
            "recording.stop",
            "recording.trim",
            "recording.crop",
            "recording.convert",
            "clipboard.write_file",
            "clipboard.write_path",
            "job.status",
            "job.wait",
            "job.cancel",
            "settings.inspect_safe",
            "settings.diagnostics",
            "settings.export",
            "settings.import_preview",
            "settings.appearance",
            "pointing.status",
            "pointing.start"
        };

        private static readonly string[] EccentricExportParameterKeys = new string[]
        {
            "cornerRadiusPx",
            "shadow",
            "padding",
            "background",
            "watermark",
            "aspectRatio",
            "scale",
            "filenameTemplate",
            "inputs",
            "layout"
        };

        private sealed class ParsedArgs
        {
            public bool JsonMode;
            public bool HelpMode;
            public string Edition;
            public string RequestFile;
            public string RequestId;
            public bool HasRequestId;

            public string Workspace;
            public bool HasWorkspace;
            public string CacheRoot;
            public bool HasCacheRoot;
            public string Input;
            public bool HasInput;
            public string Output;
            public bool HasOutput;
            public string Plan;
            public bool HasPlan;
            public string Project;
            public bool HasProject;
            public string Ops;
            public bool HasOps;
            public string Format;
            public bool HasFormat;
            public int? Quality;
            public bool HasQuality;
            public int? X;
            public bool HasX;
            public int? Y;
            public bool HasY;
            public int? ExpectedRevision;
            public bool HasExpectedRevision;
            public string ArtifactId;
            public bool HasArtifactId;
            public string AppPath;
            public bool HasAppPath;
            public string Label;
            public bool HasLabel;
            public int? TimeoutSeconds;
            public bool HasTimeoutSeconds;
            public bool Sensitive;
            public bool HasSensitive;
            public bool Overwrite;
            public bool HasOverwrite;

            public List<string> Positionals = new List<string>();
            public List<string> EccentricFlags = new List<string>();
        }

        private static void ConfigureUtf8Console()
        {
            UTF8Encoding utf8 = new UTF8Encoding(false);
            try
            {
                Console.OutputEncoding = utf8;
            }
            catch
            {
                try
                {
                    StreamWriter sw = new StreamWriter(Console.OpenStandardOutput(), utf8);
                    sw.AutoFlush = true;
                    Console.SetOut(sw);
                }
                catch { }
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            ConfigureUtf8Console();

            if (args == null || args.Length == 0)
            {
                PrintHelp(null);
                return ExitCodes.Ok;
            }

            ParsedArgs cli;
            string parseCode;
            string parseSubcode;
            string parseErr;
            if (!TryParseArgs(args, out cli, out parseCode, out parseSubcode, out parseErr))
            {
                return EmitEnvelope(CommandEnvelope.Error(null, EditionProfile.Basic, parseCode, parseSubcode, parseErr));
            }

            if (cli.HelpMode && !cli.JsonMode)
            {
                PrintHelp(cli.Positionals);
                return ExitCodes.Ok;
            }

            if (!string.IsNullOrEmpty(cli.Edition))
            {
                string edCode;
                string edErr;
                if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, cli.Edition, out edCode, out edErr))
                {
                    return EmitEnvelope(CommandEnvelope.Error(
                        cli.HasRequestId ? cli.RequestId : null,
                        EditionProfile.Basic,
                        ErrorCodes.EDITION_MISMATCH,
                        ErrorCodes.EDITION_MISMATCH,
                        edErr,
                        ExitCodes.VersionOrEditionMismatch));
                }
            }

            if (cli.HelpMode && cli.JsonMode && cli.Positionals.Count == 0 && string.IsNullOrEmpty(cli.RequestFile))
            {
                return EmitEnvelope(CommandEnvelope.Error(
                    cli.HasRequestId ? cli.RequestId : null,
                    EditionProfile.Basic,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.UNKNOWN_COMMAND,
                    "No command specified. Omit --json with --help for usage text."));
            }

            string effectiveRequestId = cli.HasRequestId ? cli.RequestId : null;
            string canonicalCommand = null;
            JsonValue reqParams = JsonValue.Object();

            if (!string.IsNullOrEmpty(cli.RequestFile))
            {
                string reqCode;
                string reqSubcode;
                string reqErr;
                string reqIdFromEnvelope;
                string cmdFromEnvelope;
                string sessionIdFromEnvelope;
                JsonValue paramsFromEnvelope;
                if (!TryLoadAndValidateRequestEnvelope(
                    cli.RequestFile,
                    out reqIdFromEnvelope,
                    out cmdFromEnvelope,
                    out sessionIdFromEnvelope,
                    out paramsFromEnvelope,
                    out reqCode,
                    out reqSubcode,
                    out reqErr))
                {
                    return EmitEnvelope(CommandEnvelope.Error(effectiveRequestId, EditionProfile.Basic, reqCode, reqSubcode, reqErr));
                }

                if (cli.HasRequestId && !string.Equals(cli.RequestId, reqIdFromEnvelope, StringComparison.Ordinal))
                {
                    return EmitEnvelope(CommandEnvelope.Error(
                        cli.RequestId,
                        EditionProfile.Basic,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.SCHEMA_VALIDATION_FAILED,
                        "Conflicting requestId: CLI --request-id differs from request envelope 'requestId'."));
                }

                effectiveRequestId = reqIdFromEnvelope;
                canonicalCommand = cmdFromEnvelope;
                reqParams = paramsFromEnvelope ?? JsonValue.Object();

                if (!string.IsNullOrEmpty(sessionIdFromEnvelope))
                {
                    return EmitEnvelope(CommandEnvelope.Error(
                        effectiveRequestId,
                        EditionProfile.Basic,
                        ErrorCodes.UNSUPPORTED_FEATURE,
                        ErrorCodes.NOT_IN_EDITION,
                        "DisplayShot Basic does not support live sessions ('sessionId')."));
                }

                if (cli.Positionals.Count > 0)
                {
                    string cliCommand;
                    string cliCmdCode;
                    string cliCmdSubcode;
                    string cliCmdErr;
                    if (!TryResolvePositionalCommand(cli.Positionals, out cliCommand, out cliCmdCode, out cliCmdSubcode, out cliCmdErr))
                    {
                        return EmitEnvelope(CommandEnvelope.Error(effectiveRequestId, EditionProfile.Basic, cliCmdCode, cliCmdSubcode, cliCmdErr));
                    }
                    if (!string.Equals(cliCommand, canonicalCommand, StringComparison.Ordinal))
                    {
                        return EmitEnvelope(CommandEnvelope.Error(
                            effectiveRequestId,
                            EditionProfile.Basic,
                            ErrorCodes.INVALID_ARGUMENT,
                            ErrorCodes.SCHEMA_VALIDATION_FAILED,
                            "Conflicting command: CLI verb '" + cliCommand + "' differs from request envelope command '" + canonicalCommand + "'."));
                    }
                }
            }
            else
            {
                if (cli.Positionals.Count == 0)
                {
                    return EmitEnvelope(CommandEnvelope.Error(
                        effectiveRequestId,
                        EditionProfile.Basic,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.UNKNOWN_COMMAND,
                        "No command specified."));
                }

                string cliCmdCode;
                string cliCmdSubcode;
                string cliCmdErr;
                if (!TryResolvePositionalCommand(cli.Positionals, out canonicalCommand, out cliCmdCode, out cliCmdSubcode, out cliCmdErr))
                {
                    return EmitEnvelope(CommandEnvelope.Error(effectiveRequestId, EditionProfile.Basic, cliCmdCode, cliCmdSubcode, cliCmdErr));
                }
            }

            if (IsEccentricOnlyCommand(canonicalCommand))
            {
                return EmitEnvelope(CommandEnvelope.Error(
                    effectiveRequestId,
                    EditionProfile.Basic,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.NOT_IN_EDITION,
                    "Command '" + canonicalCommand + "' is only available in DisplayShot Eccentric. DisplayShot Basic does not include this feature and never falls back to Eccentric."));
            }

            CommandEnvelope result;
            try
            {
                result = ExecuteCommand(effectiveRequestId, canonicalCommand, cli, reqParams);
            }
            catch (Exception ex)
            {
                result = CommandEnvelope.Error(
                    effectiveRequestId,
                    EditionProfile.Basic,
                    ErrorCodes.INTERNAL_ERROR,
                    null,
                    "Unexpected internal error: " + ex.Message);
            }

            return EmitEnvelope(result);
        }

        private static int EmitEnvelope(CommandEnvelope env)
        {
            CommandEnvelope safe = env ?? CommandEnvelope.Error(null, EditionProfile.Basic, ErrorCodes.INTERNAL_ERROR, null, "Null response envelope.");
            string json = StrictJson.Serialize(safe.ToJson(), false);
            Console.Out.Write(json + "\n");
            Console.Out.Flush();
            return safe.ExitCode;
        }

        private static void PrintHelp(List<string> positionals)
        {
            string topic = "";
            if (positionals != null && positionals.Count > 0)
            {
                topic = string.Join(" ", positionals.ToArray()).Trim().ToLowerInvariant();
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("DisplayShot.Basic.Cli.exe (DisplayShot Basic v" + EditionProfile.Basic.AppVersion + ", protocol v" + EditionProfile.Basic.ProtocolVersion + ")");
            if (topic.StartsWith("image render") || topic.StartsWith("image.render"))
            {
                sb.AppendLine("Usage: DisplayShot.Basic.Cli.exe image render --workspace <dir> --input <file> --plan <plan.json> --output <file> [--overwrite] [--json]");
                sb.AppendLine("Allowed Basic kinds: rectangle, oval, line, arrow, brush, text, pixelate");
                sb.AppendLine("Minimal plan JSON:");
                sb.AppendLine("  {\"schemaVersion\":\"1.0\",\"coordinateSpace\":\"image-local-physical-pixels\",\"objects\":[{\"id\":\"r1\",\"kind\":\"rectangle\",\"geometry\":{\"x\":10,\"y\":10,\"width\":80,\"height\":40},\"style\":{\"color\":\"#FF3B30\",\"widthPx\":3}}]}");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("project apply") || topic.StartsWith("project.apply"))
            {
                sb.AppendLine("Usage: DisplayShot.Basic.Cli.exe project apply --workspace <dir> --project <file.dsproj.json> --expected-revision <int> --ops <ops.json> [--request-id <id>] [--json]");
                sb.AppendLine("Minimal ops JSON:");
                sb.AppendLine("  [{\"op\":\"add\",\"object\":{\"id\":\"r1\",\"kind\":\"rectangle\",\"geometry\":{\"x\":10,\"y\":10,\"width\":80,\"height\":40},\"style\":{\"color\":\"#FF3B30\",\"widthPx\":3}}}]");
                sb.AppendLine("  Ops: add (object), update (id, object), delete (id), clear, duplicate (id, newId)");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("project"))
            {
                sb.AppendLine("Project commands (always pass --workspace <dir> and --project <file.dsproj.json>):");
                sb.AppendLine("  project create --workspace <dir> --project <file> --input <file> [--sensitive] [--overwrite]");
                sb.AppendLine("  project info   --workspace <dir> --project <file>");
                sb.AppendLine("  project apply  --workspace <dir> --project <file> --expected-revision <int> --ops <ops.json> [--request-id <id>]");
                sb.AppendLine("  project undo|redo --workspace <dir> --project <file> --expected-revision <int>");
                sb.AppendLine("  project render --workspace <dir> --project <file> --output <file> [--overwrite]");
                sb.AppendLine("  project close  --workspace <dir> --project <file>");
                Console.Out.Write(sb.ToString());
                return;
            }

            sb.AppendLine("Usage:");
            sb.AppendLine("  DisplayShot.Basic.Cli.exe <command> [options] [--json]");
            sb.AppendLine("  DisplayShot.Basic.Cli.exe <command> --help");
            sb.AppendLine("  DisplayShot.Basic.Cli.exe --request <envelope.json> [--json]");
            sb.AppendLine();
            sb.AppendLine("Commands:");
            sb.AppendLine("  system version | capabilities | doctor [--workspace <dir>] [--cache-root <dir>]");
            sb.AppendLine("  image inspect --input <file> [--workspace <dir>]");
            sb.AppendLine("  image render --input <file> --plan <plan.json> --output <file> [--workspace <dir>] [--overwrite]");
            sb.AppendLine("  image export --input <file> --output <file> [--format png|jpg|bmp|gif|tiff] [--quality 1..100] [--workspace <dir>] [--overwrite]");
            sb.AppendLine("  color sample --input <file> --x <int> --y <int> [--workspace <dir>]");
            sb.AppendLine("  project create|info|apply|undo|redo|render|close --workspace <dir> --project <file> [...]");
            sb.AppendLine("  artifact info|retain|release --cache-root <dir> --id <artifactId> [...]");
            sb.AppendLine("  capture interactive [--output <file> | --cache-root <dir>] [--workspace <dir>] [--app <DisplayShot.exe>] [--label <text>] [--timeout <sec>] [--overwrite]");
            sb.AppendLine("  clipboard write-image --input <file> [--workspace <dir>]");
            sb.AppendLine();
            sb.AppendLine("Minimal annotationPlan object: {\"id\":\"r1\",\"kind\":\"rectangle\",\"geometry\":{\"x\":10,\"y\":10,\"width\":80,\"height\":40},\"style\":{\"color\":\"#FF3B30\",\"widthPx\":3}}");
            Console.Out.Write(sb.ToString());
        }

        private static bool TryParseArgs(
            string[] args,
            out ParsedArgs cli,
            out string code,
            out string subcode,
            out string error)
        {
            cli = new ParsedArgs();
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null)
                {
                    continue;
                }

                if (a == "--help" || a == "-h")
                {
                    cli.HelpMode = true;
                    continue;
                }
                if (a == "--json")
                {
                    cli.JsonMode = true;
                    continue;
                }
                if (a == "--sensitive")
                {
                    cli.Sensitive = true;
                    cli.HasSensitive = true;
                    continue;
                }
                if (a == "--overwrite")
                {
                    cli.Overwrite = true;
                    cli.HasOverwrite = true;
                    continue;
                }

                if (a.StartsWith("--"))
                {
                    string key;
                    string inlineVal = null;
                    bool hasInline = false;
                    int eqIdx = a.IndexOf('=');
                    if (eqIdx > 2)
                    {
                        key = a.Substring(0, eqIdx);
                        inlineVal = a.Substring(eqIdx + 1);
                        hasInline = true;
                    }
                    else
                    {
                        key = a;
                    }

                    if (IsEccentricExportCliFlag(key))
                    {
                        if (!hasInline && i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        {
                            i++;
                        }
                        cli.EccentricFlags.Add(key);
                        continue;
                    }

                    if (!IsKnownValueFlag(key))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                        error = "Unknown CLI option '" + key + "'.";
                        return false;
                    }

                    string val;
                    if (hasInline)
                    {
                        val = inlineVal;
                    }
                    else
                    {
                        if (i + 1 >= args.Length)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                            error = "Missing value for CLI option '" + key + "'.";
                            return false;
                        }
                        val = args[++i];
                    }

                    if (!AssignCliFlag(cli, key, val, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                        return false;
                    }
                    continue;
                }

                if (a.StartsWith("-") && a.Length > 1)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Unknown CLI option '" + a + "'.";
                    return false;
                }

                cli.Positionals.Add(a);
            }

            return true;
        }

        private static bool IsKnownValueFlag(string key)
        {
            return key == "--edition"
                || key == "--request"
                || key == "--request-id"
                || key == "--workspace"
                || key == "--cache-root"
                || key == "--input"
                || key == "--output"
                || key == "--plan"
                || key == "--project"
                || key == "--ops"
                || key == "--format"
                || key == "--quality"
                || key == "--x"
                || key == "--y"
                || key == "--expected-revision"
                || key == "--id"
                || key == "--app"
                || key == "--label"
                || key == "--timeout";
        }

        private static bool IsEccentricExportCliFlag(string key)
        {
            return key == "--corner-radius"
                || key == "--shadow"
                || key == "--padding"
                || key == "--background"
                || key == "--watermark"
                || key == "--aspect-ratio"
                || key == "--scale"
                || key == "--filename-template"
                || key == "--layout"
                || key == "--inputs";
        }

        private static bool AssignCliFlag(ParsedArgs cli, string key, string val, out string error)
        {
            error = null;
            switch (key)
            {
                case "--edition":
                    if (cli.Edition != null) { error = "Duplicate option '--edition'."; return false; }
                    cli.Edition = val;
                    return true;
                case "--request":
                    if (cli.RequestFile != null) { error = "Duplicate option '--request'."; return false; }
                    cli.RequestFile = val;
                    return true;
                case "--request-id":
                    if (cli.HasRequestId) { error = "Duplicate option '--request-id'."; return false; }
                    cli.RequestId = val;
                    cli.HasRequestId = true;
                    return true;
                case "--workspace":
                    if (cli.HasWorkspace) { error = "Duplicate option '--workspace'."; return false; }
                    cli.Workspace = val;
                    cli.HasWorkspace = true;
                    return true;
                case "--cache-root":
                    if (cli.HasCacheRoot) { error = "Duplicate option '--cache-root'."; return false; }
                    cli.CacheRoot = val;
                    cli.HasCacheRoot = true;
                    return true;
                case "--input":
                    if (cli.HasInput) { error = "Duplicate option '--input'."; return false; }
                    cli.Input = val;
                    cli.HasInput = true;
                    return true;
                case "--output":
                    if (cli.HasOutput) { error = "Duplicate option '--output'."; return false; }
                    cli.Output = val;
                    cli.HasOutput = true;
                    return true;
                case "--plan":
                    if (cli.HasPlan) { error = "Duplicate option '--plan'."; return false; }
                    cli.Plan = val;
                    cli.HasPlan = true;
                    return true;
                case "--project":
                    if (cli.HasProject) { error = "Duplicate option '--project'."; return false; }
                    cli.Project = val;
                    cli.HasProject = true;
                    return true;
                case "--ops":
                    if (cli.HasOps) { error = "Duplicate option '--ops'."; return false; }
                    cli.Ops = val;
                    cli.HasOps = true;
                    return true;
                case "--format":
                    if (cli.HasFormat) { error = "Duplicate option '--format'."; return false; }
                    cli.Format = val;
                    cli.HasFormat = true;
                    return true;
                case "--quality":
                    if (cli.HasQuality) { error = "Duplicate option '--quality'."; return false; }
                    int q;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out q))
                    {
                        error = "Option '--quality' must be an integer.";
                        return false;
                    }
                    cli.Quality = q;
                    cli.HasQuality = true;
                    return true;
                case "--x":
                    if (cli.HasX) { error = "Duplicate option '--x'."; return false; }
                    int xv;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out xv))
                    {
                        error = "Option '--x' must be an integer.";
                        return false;
                    }
                    cli.X = xv;
                    cli.HasX = true;
                    return true;
                case "--y":
                    if (cli.HasY) { error = "Duplicate option '--y'."; return false; }
                    int yv;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out yv))
                    {
                        error = "Option '--y' must be an integer.";
                        return false;
                    }
                    cli.Y = yv;
                    cli.HasY = true;
                    return true;
                case "--expected-revision":
                    if (cli.HasExpectedRevision) { error = "Duplicate option '--expected-revision'."; return false; }
                    int rev;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out rev))
                    {
                        error = "Option '--expected-revision' must be an integer.";
                        return false;
                    }
                    cli.ExpectedRevision = rev;
                    cli.HasExpectedRevision = true;
                    return true;
                case "--id":
                    if (cli.HasArtifactId) { error = "Duplicate option '--id'."; return false; }
                    cli.ArtifactId = val;
                    cli.HasArtifactId = true;
                    return true;
                case "--app":
                    if (cli.HasAppPath) { error = "Duplicate option '--app'."; return false; }
                    cli.AppPath = val;
                    cli.HasAppPath = true;
                    return true;
                case "--label":
                    if (cli.HasLabel) { error = "Duplicate option '--label'."; return false; }
                    cli.Label = val;
                    cli.HasLabel = true;
                    return true;
                case "--timeout":
                    if (cli.HasTimeoutSeconds) { error = "Duplicate option '--timeout'."; return false; }
                    int t;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out t))
                    {
                        error = "Option '--timeout' must be an integer.";
                        return false;
                    }
                    cli.TimeoutSeconds = t;
                    cli.HasTimeoutSeconds = true;
                    return true;
                default:
                    error = "Unknown CLI option '" + key + "'.";
                    return false;
            }
        }

        private static bool TryLoadAndValidateRequestEnvelope(
            string requestPath,
            out string requestId,
            out string command,
            out string sessionId,
            out JsonValue parameters,
            out string code,
            out string subcode,
            out string error)
        {
            requestId = null;
            command = null;
            sessionId = null;
            parameters = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            string resolvedPath;
            if (!PathSafety.TryResolveLocalPath(requestPath, out resolvedPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                subcode = ErrorCodes.PATH_OUT_OF_SCOPE;
                return false;
            }
            if (!File.Exists(resolvedPath))
            {
                code = ErrorCodes.IO_ERROR;
                error = "Request envelope file does not exist: " + resolvedPath;
                return false;
            }

            string text;
            try
            {
                FileInfo fi = new FileInfo(resolvedPath);
                if (fi.Length > ResourceBudgets.MaxRequestBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Request envelope exceeds maximum allowed size of " + ResourceBudgets.MaxRequestBytes.ToString(CultureInfo.InvariantCulture) + " bytes.";
                    return false;
                }
                text = File.ReadAllText(resolvedPath, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read request envelope '" + resolvedPath + "': " + ex.Message;
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(text, ResourceBudgets.MaxRequestBytes, ResourceBudgets.MaxJsonDepth);
            }
            catch (JsonValidationException ex)
            {
                code = ex.ErrorCode ?? ErrorCodes.INVALID_ARGUMENT;
                subcode = ex.Subcode;
                error = ex.Message;
                return false;
            }

            if (root.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Request envelope root must be a JSON object.";
                return false;
            }

            string[] allowedRoot = new string[] { "schemaVersion", "requestId", "command", "sessionId", "parameters" };
            for (int i = 0; i < root.Keys.Count; i++)
            {
                string k = root.Keys[i];
                if (Array.IndexOf(allowedRoot, k) < 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Unknown property '" + k + "' in request envelope.";
                    return false;
                }
            }

            JsonValue sv = root.Get("schemaVersion");
            if (sv == null || sv.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Request envelope requires string 'schemaVersion'.";
                return false;
            }
            if (!string.Equals(sv.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported request envelope schemaVersion '" + sv.StringValue + "'. Expected '1.0'.";
                return false;
            }

            JsonValue reqIdVal = root.Get("requestId");
            if (reqIdVal == null || reqIdVal.Kind != JsonKind.String || !IsValidIdentifier(reqIdVal.StringValue, 1, 128))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Request envelope requires valid 'requestId' (1..128 chars matching [A-Za-z0-9._:-]).";
                return false;
            }
            requestId = reqIdVal.StringValue;

            JsonValue cmdVal = root.Get("command");
            if (cmdVal == null || cmdVal.Kind != JsonKind.String || !IsValidDottedCommand(cmdVal.StringValue))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Request envelope requires valid dotted 'command'.";
                return false;
            }
            command = cmdVal.StringValue;

            JsonValue sessVal = root.Get("sessionId");
            if (sessVal != null && sessVal.Kind != JsonKind.Null)
            {
                if (sessVal.Kind != JsonKind.String || !IsValidIdentifier(sessVal.StringValue, 1, 128))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Request envelope 'sessionId' must be a valid identifier string.";
                    return false;
                }
                sessionId = sessVal.StringValue;
            }

            JsonValue paramsVal = root.Get("parameters");
            if (paramsVal == null)
            {
                parameters = JsonValue.Object();
            }
            else if (paramsVal.Kind == JsonKind.Object)
            {
                parameters = paramsVal;
            }
            else
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Request envelope 'parameters' must be a JSON object.";
                return false;
            }

            return true;
        }

        private static bool TryResolvePositionalCommand(
            List<string> pos,
            out string canonicalCommand,
            out string code,
            out string subcode,
            out string error)
        {
            canonicalCommand = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            if (pos.Count == 1)
            {
                string p0 = pos[0].ToLowerInvariant();
                if (p0 == "version") { canonicalCommand = "system.version"; return true; }
                if (p0 == "capabilities") { canonicalCommand = "system.capabilities"; return true; }
                if (p0 == "doctor") { canonicalCommand = "system.doctor"; return true; }
                if (p0.IndexOf('.') > 0 && IsValidDottedCommand(p0))
                {
                    canonicalCommand = p0;
                    return true;
                }
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.UNKNOWN_COMMAND;
                error = "Unknown or incomplete command '" + pos[0] + "'.";
                return false;
            }

            if (pos.Count == 2)
            {
                string noun = pos[0].ToLowerInvariant();
                string verb = pos[1].ToLowerInvariant().Replace('-', '_');
                string candidate = noun + "." + verb;
                if (IsKnownBasicCommand(candidate) || IsEccentricOnlyCommand(candidate))
                {
                    canonicalCommand = candidate;
                    return true;
                }
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.UNKNOWN_COMMAND;
                error = "Unknown command '" + pos[0] + " " + pos[1] + "'.";
                return false;
            }

            code = ErrorCodes.INVALID_ARGUMENT;
            subcode = ErrorCodes.UNKNOWN_COMMAND;
            error = "Too many positional command arguments.";
            return false;
        }

        private static bool IsKnownBasicCommand(string cmd)
        {
            return cmd == "system.version"
                || cmd == "system.capabilities"
                || cmd == "system.doctor"
                || cmd == "image.inspect"
                || cmd == "image.render"
                || cmd == "image.export"
                || cmd == "color.sample"
                || cmd == "project.create"
                || cmd == "project.info"
                || cmd == "project.apply"
                || cmd == "project.undo"
                || cmd == "project.redo"
                || cmd == "project.render"
                || cmd == "project.close"
                || cmd == "artifact.info"
                || cmd == "artifact.retain"
                || cmd == "artifact.release"
                || cmd == "capture.interactive"
                || cmd == "clipboard.write_image";
        }

        private static bool IsEccentricOnlyCommand(string cmd)
        {
            if (string.IsNullOrEmpty(cmd))
            {
                return false;
            }
            for (int i = 0; i < EccentricOnlyCommands.Length; i++)
            {
                if (string.Equals(cmd, EccentricOnlyCommands[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static CommandEnvelope ExecuteCommand(string requestId, string cmd, ParsedArgs cli, JsonValue reqParams)
        {
            if (cli.EccentricFlags.Count > 0 && cmd != "image.export")
            {
                return CommandEnvelope.Error(
                    requestId,
                    EditionProfile.Basic,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Option '" + cli.EccentricFlags[0] + "' is not valid for command '" + cmd + "'.");
            }

            switch (cmd)
            {
                case "system.version":
                    return HandleSystemVersion(requestId, cli, reqParams);
                case "system.capabilities":
                    return HandleSystemCapabilities(requestId, cli, reqParams);
                case "system.doctor":
                    return HandleSystemDoctor(requestId, cli, reqParams);
                case "image.inspect":
                    return HandleImageInspect(requestId, cli, reqParams);
                case "image.render":
                    return HandleImageRender(requestId, cli, reqParams);
                case "image.export":
                    return HandleImageExport(requestId, cli, reqParams);
                case "color.sample":
                    return HandleColorSample(requestId, cli, reqParams);
                case "project.create":
                    return HandleProjectCreate(requestId, cli, reqParams);
                case "project.info":
                    return HandleProjectInfo(requestId, cli, reqParams);
                case "project.apply":
                    return HandleProjectApply(requestId, cli, reqParams);
                case "project.undo":
                    return HandleProjectUndoRedo(requestId, cli, reqParams, true);
                case "project.redo":
                    return HandleProjectUndoRedo(requestId, cli, reqParams, false);
                case "project.render":
                    return HandleProjectRender(requestId, cli, reqParams);
                case "project.close":
                    return HandleProjectClose(requestId, cli, reqParams);
                case "artifact.info":
                    return HandleArtifactInfo(requestId, cli, reqParams);
                case "artifact.retain":
                    return HandleArtifactRetain(requestId, cli, reqParams);
                case "artifact.release":
                    return HandleArtifactRelease(requestId, cli, reqParams);
                case "capture.interactive":
                    return HandleCaptureInteractive(requestId, cli, reqParams);
                case "clipboard.write_image":
                    return HandleClipboardWriteImage(requestId, cli, reqParams);
                default:
                    return CommandEnvelope.Error(
                        requestId,
                        EditionProfile.Basic,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.UNKNOWN_COMMAND,
                        "Unknown command '" + cmd + "'.");
            }
        }

        // ------------------------------------------------------------------------------------------
        // System commands

        private static CommandEnvelope HandleSystemVersion(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[0], out err) || !EnsureNoExtraCliFlags(cli, "system.version", out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            JsonValue data = JsonValue.Object();
            data.Set("edition", JsonValue.FromString(EditionProfile.Basic.Id));
            data.Set("displayName", JsonValue.FromString(EditionProfile.Basic.DisplayName));
            data.Set("appVersion", JsonValue.FromString(EditionProfile.Basic.AppVersion));
            data.Set("protocolVersion", JsonValue.FromString(EditionProfile.Basic.ProtocolVersion));
            data.Set("protocolMajor", JsonValue.FromInt(EditionProfile.Basic.ProtocolMajor));
            data.Set("protocolMinor", JsonValue.FromInt(EditionProfile.Basic.ProtocolMinor));
            data.Set("buildIdentity", BuildIdentityJson(null));

            JsonValue runtime = JsonValue.Object();
            runtime.Set("osPlatform", JsonValue.FromString(Environment.OSVersion.Platform.ToString()));
            runtime.Set("osVersion", JsonValue.FromString(Environment.OSVersion.VersionString));
            runtime.Set("clrVersion", JsonValue.FromString(Environment.Version.ToString()));
            runtime.Set("isWindows", JsonValue.FromBool(CooperativeCaptureLease.IsWindowsPlatform()));
            runtime.Set("is64BitProcess", JsonValue.FromBool(Environment.Is64BitProcess));
            data.Set("runtime", runtime);

            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "DisplayShot Basic version metadata.", data);
        }

        private static CommandEnvelope HandleSystemCapabilities(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[0], out err) || !EnsureNoExtraCliFlags(cli, "system.capabilities", out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            string guiPath;
            bool? guiMatch;
            ProbeAdjacentGui(null, out guiPath, out guiMatch);
            bool guiReady = isWin && guiMatch.HasValue && guiMatch.Value;

            JsonValue cap = JsonValue.Object();
            cap.Set("schemaVersion", JsonValue.FromString("1.0"));

            JsonValue proto = JsonValue.Object();
            proto.Set("major", JsonValue.FromInt(EditionProfile.Basic.ProtocolMajor));
            proto.Set("minor", JsonValue.FromInt(EditionProfile.Basic.ProtocolMinor));
            cap.Set("protocol", proto);

            cap.Set("edition", JsonValue.FromString(EditionProfile.Basic.Id));
            cap.Set("buildIdentity", BuildIdentityJson(null, guiPath, guiMatch));

            string[] mStateless = { "stateless_file" };
            string[] mSavedProj = { "saved_project" };
            string[] mStatelessOneShot = { "stateless_file", "one_shot_interactive" };
            string[] mOneShot = { "one_shot_interactive" };
            string[] mOneShotLive = { "one_shot_interactive", "live_session" };
            string[] mLive = { "live_session" };
            string[] mStatelessLive = { "stateless_file", "live_session" };

            string[] hMeta = { "metadata_only" };
            string[] hExport = { "user_export" };
            string[] hProj = { "project_manifest" };
            string[] hNone = { "none" };
            string[] hLease = { "file_lease" };
            string[] hExportLease = { "user_export", "file_lease" };
            string[] hLeaseExport = { "file_lease", "user_export" };
            string[] hClipImg = { "clipboard_image" };
            string[] hClipFile = { "clipboard_file" };
            string[] hClipPath = { "clipboard_path" };
            string[] hContentExport = { "explicit_content", "user_export" };
            string[] hMetaExport = { "metadata_only", "user_export" };

            JsonValue commands = JsonValue.Array();
            // Basic available file/stateless commands
            string[] basicMeta = { "system.version", "system.capabilities", "system.doctor", "image.inspect", "color.sample" };
            for (int i = 0; i < basicMeta.Length; i++)
                AddCapCommand(commands, basicMeta[i], true, CapabilityStates.Available, null, false, false, mStateless, hMeta);
            AddCapCommand(commands, "image.render", true, CapabilityStates.Available, null, false, false, mStateless, hExport);
            AddCapCommand(commands, "image.export", true, CapabilityStates.Available, null, false, false, mStateless, hExport);

            // Saved project commands
            AddCapCommand(commands, "project.create", true, CapabilityStates.Available, null, false, false, mSavedProj, hProj);
            AddCapCommand(commands, "project.info", true, CapabilityStates.Available, null, false, false, mSavedProj, hMeta);
            AddCapCommand(commands, "project.apply", true, CapabilityStates.Available, null, false, false, mSavedProj, hProj);
            AddCapCommand(commands, "project.undo", true, CapabilityStates.Available, null, false, false, mSavedProj, hProj);
            AddCapCommand(commands, "project.redo", true, CapabilityStates.Available, null, false, false, mSavedProj, hProj);
            AddCapCommand(commands, "project.render", true, CapabilityStates.Available, null, false, false, mSavedProj, hExport);
            AddCapCommand(commands, "project.close", true, CapabilityStates.Available, null, false, false, mSavedProj, hNone);

            // Artifact lease commands
            AddCapCommand(commands, "artifact.info", true, CapabilityStates.Available, null, false, false, mStatelessOneShot, hMeta);
            AddCapCommand(commands, "artifact.retain", true, CapabilityStates.Available, null, false, false, mStatelessOneShot, hExport);
            AddCapCommand(commands, "artifact.release", true, CapabilityStates.Available, null, false, false, mStatelessOneShot, hNone);

            // GUI-requiring Basic commands
            string capReason = null;
            if (!isWin)
            {
                capReason = "Interactive desktop capture requires Windows.";
            }
            else if (!guiReady)
            {
                capReason = "Adjacent DisplayShot.exe GUI binary was not found or failed edition match.";
            }
            AddCapCommand(
                commands,
                "capture.interactive",
                guiReady,
                guiReady ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                capReason,
                true,
                true,
                mOneShot,
                hExportLease);

            AddCapCommand(
                commands,
                "clipboard.write_image",
                isWin,
                isWin ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                isWin ? null : "OS clipboard image write requires Windows.",
                false,
                false,
                mStateless,
                hClipImg);

            // Eccentric-only commands (strictly not_in_edition — exact 50-command parity with Eccentric)
            const string eccReason = "Available in DisplayShot Eccentric only; not included in Basic edition.";
            AddCapCommand(commands, "image.compose", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hExport);
            AddCapCommand(commands, "capture.delay", false, CapabilityStates.NotInEdition, eccReason, true, true, mOneShotLive, hLease);
            AddCapCommand(commands, "capture.repeat", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hLease);
            AddCapCommand(commands, "capture.monitor", false, CapabilityStates.NotInEdition, eccReason, true, true, mOneShotLive, hLease);
            AddCapCommand(commands, "capture.scroll", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hLease);
            AddCapCommand(commands, "session.request", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hMeta);
            AddCapCommand(commands, "session.status", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "session.end", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hNone);

            string[] liveMetaCmds = { "document.import", "document.info", "document.apply", "document.undo", "document.redo" };
            for (int i = 0; i < liveMetaCmds.Length; i++)
                AddCapCommand(commands, liveMetaCmds[i], false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "document.render", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hLeaseExport);
            AddCapCommand(commands, "document.close", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hNone);

            AddCapCommand(commands, "pin.create", false, CapabilityStates.NotInEdition, eccReason, true, false, mLive, hMeta);
            AddCapCommand(commands, "pin.list", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "pin.update", false, CapabilityStates.NotInEdition, eccReason, true, false, mLive, hMeta);
            string[] pinNoneUi = { "pin.show", "pin.hide", "pin.close" };
            for (int i = 0; i < pinNoneUi.Length; i++)
                AddCapCommand(commands, pinNoneUi[i], false, CapabilityStates.NotInEdition, eccReason, true, false, mLive, hNone);

            AddCapCommand(commands, "history.select", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hLease);
            AddCapCommand(commands, "history.open", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hMeta);
            AddCapCommand(commands, "history.keep", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hExport);
            AddCapCommand(commands, "history.delete", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hNone);

            string[] ocrMetaCmds = { "ocr.extract", "ocr.table", "ocr.formula", "barcode.decode", "redact.propose" };
            for (int i = 0; i < ocrMetaCmds.Length; i++)
                AddCapCommand(commands, ocrMetaCmds[i], false, CapabilityStates.NotInEdition, eccReason, false, false, mStatelessLive, hMeta);
            AddCapCommand(commands, "ocr.translate", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hContentExport);
            AddCapCommand(commands, "redact.apply", false, CapabilityStates.NotInEdition, eccReason, false, false, mStatelessLive, hExport);

            AddCapCommand(commands, "recording.request", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hLease);
            AddCapCommand(commands, "recording.status", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "recording.stop", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hLease);
            string[] recExportCmds = { "recording.trim", "recording.crop", "recording.convert" };
            for (int i = 0; i < recExportCmds.Length; i++)
                AddCapCommand(commands, recExportCmds[i], false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hExport);

            AddCapCommand(commands, "clipboard.write_file", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hClipFile);
            AddCapCommand(commands, "clipboard.write_path", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hClipPath);
            AddCapCommand(commands, "job.status", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "job.wait", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "job.cancel", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hNone);
            AddCapCommand(commands, "settings.inspect_safe", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hMeta);
            AddCapCommand(commands, "settings.diagnostics", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hMetaExport);
            AddCapCommand(commands, "settings.export", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hExport);
            AddCapCommand(commands, "settings.import_preview", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hMeta);
            AddCapCommand(commands, "settings.appearance", false, CapabilityStates.NotInEdition, eccReason, false, false, mStateless, hMeta);
            AddCapCommand(commands, "pointing.status", false, CapabilityStates.NotInEdition, eccReason, false, false, mLive, hMeta);
            AddCapCommand(commands, "pointing.start", false, CapabilityStates.NotInEdition, eccReason, true, true, mLive, hMeta);
            cap.Set("commands", commands);

            JsonValue markKinds = JsonValue.Array();
            string[] basicKinds = AnnotationKindHelper.BasicAllowedNames();
            for (int i = 0; i < basicKinds.Length; i++)
            {
                markKinds.Add(JsonValue.FromString(basicKinds[i]));
            }
            cap.Set("supportedMarkKinds", markKinds);

            JsonValue formats = JsonValue.Object();
            JsonValue decodeArr = JsonValue.Array();
            JsonValue encodeArr = JsonValue.Array();
            string[] fmtList = new string[] { "png", "jpeg", "bmp", "gif", "tiff" };
            for (int i = 0; i < fmtList.Length; i++)
            {
                decodeArr.Add(JsonValue.FromString(fmtList[i]));
                encodeArr.Add(JsonValue.FromString(fmtList[i]));
            }
            formats.Set("decode", decodeArr);
            formats.Set("encode", encodeArr);
            cap.Set("supportedFormats", formats);

            JsonValue providers = JsonValue.Array();
            AddProvider(providers, "gdi_capture", "capture", isWin ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                isWin ? "1.0" : null, isWin ? null : "Windows GDI desktop capture requires Windows.");
            AddProvider(providers, "scroll_stitch", "scroll", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "ocr_tesseract", "ocr", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "ocr_formula", "formula_ocr", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "barcode_zxing", "barcode", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "offline_translate", "translate", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "gif89a_codec", "video_encode", CapabilityStates.NotInEdition, null, eccReason);
            AddProvider(providers, "media_foundation", "video_encode", CapabilityStates.NotInEdition, null, eccReason);
            cap.Set("providers", providers);

            JsonValue limits = JsonValue.Object();
            limits.Set("maxRequestBytes", JsonValue.FromInt(ResourceBudgets.MaxRequestBytes));
            limits.Set("maxJsonDepth", JsonValue.FromInt(ResourceBudgets.MaxJsonDepth));
            limits.Set("maxMarkOperationsPerBatch", JsonValue.FromInt(ResourceBudgets.MaxBatchOperations));
            limits.Set("maxTextLength", JsonValue.FromInt(ResourceBudgets.MaxTextLength));
            limits.Set("maxCompressedInputBytes", JsonValue.FromInt(ResourceBudgets.MaxCompressedInputBytes));
            limits.Set("maxDecodedPixels", JsonValue.FromInt(ResourceBudgets.MaxDecodedPixels));
            limits.Set("maxDecodedBytes", JsonValue.FromInt(ResourceBudgets.MaxDecodedBytes));
            limits.Set("previewMaxSidePx", JsonValue.FromInt(ResourceBudgets.DefaultPreviewMaxSide));
            limits.Set("maxConcurrentJobs", JsonValue.FromInt(1));
            limits.Set("maxSessionMinutes", JsonValue.FromInt(15));
            limits.Set("maxSessionRefreshes", JsonValue.FromInt(0));
            limits.Set("maxAgentPins", JsonValue.FromInt(0));
            limits.Set("defaultArtifactLeaseMinutes", JsonValue.FromInt(ResourceBudgets.DefaultLeaseMinutes));
            cap.Set("resourceLimits", limits);

            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "DisplayShot Basic capabilities manifest.", cap);
        }

        private static CommandEnvelope HandleSystemDoctor(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "cacheRoot" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace;
            string cacheRoot;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeOptionalString(cli.HasCacheRoot, cli.CacheRoot, reqParams, "cacheRoot", out cacheRoot, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            string guiPath;
            bool? guiMatch;
            ProbeAdjacentGui(null, out guiPath, out guiMatch);
            bool guiExists = guiPath != null && File.Exists(guiPath);

            JsonValue data = JsonValue.Object();
            data.Set("edition", JsonValue.FromString(EditionProfile.Basic.Id));
            data.Set("appVersion", JsonValue.FromString(EditionProfile.Basic.AppVersion));
            data.Set("protocolVersion", JsonValue.FromString(EditionProfile.Basic.ProtocolVersion));
            data.Set("networkEnabled", JsonValue.FromBool(false));
            data.Set("osPlatform", JsonValue.FromString(Environment.OSVersion.Platform.ToString()));
            data.Set("osVersion", JsonValue.FromString(Environment.OSVersion.VersionString));
            data.Set("clrVersion", JsonValue.FromString(Environment.Version.ToString()));
            data.Set("isWindows", JsonValue.FromBool(isWin));
            data.Set("adjacentGuiPath", guiPath != null ? JsonValue.FromString(guiPath) : JsonValue.Null());
            data.Set("adjacentGuiExists", JsonValue.FromBool(guiExists));
            data.Set("adjacentGuiMatchesEdition", guiMatch.HasValue ? JsonValue.FromBool(guiMatch.Value) : JsonValue.Null());

            bool healthy = true;
            if (!string.IsNullOrEmpty(workspace))
            {
                string wsErr;
                bool wsWritable = PathSafety.TryEnsureWritableRoot(workspace, false, out wsErr);
                JsonValue wsObj = JsonValue.Object();
                wsObj.Set("path", JsonValue.FromString(workspace));
                wsObj.Set("writable", JsonValue.FromBool(wsWritable));
                wsObj.Set("error", wsErr != null ? JsonValue.FromString(wsErr) : JsonValue.Null());
                data.Set("workspaceCheck", wsObj);
                if (!wsWritable) healthy = false;
            }
            else
            {
                data.Set("workspaceCheck", JsonValue.Null());
            }

            if (!string.IsNullOrEmpty(cacheRoot))
            {
                string crErr;
                bool crWritable = PathSafety.TryEnsureWritableRoot(cacheRoot, false, out crErr);
                JsonValue crObj = JsonValue.Object();
                crObj.Set("path", JsonValue.FromString(cacheRoot));
                crObj.Set("writable", JsonValue.FromBool(crWritable));
                crObj.Set("error", crErr != null ? JsonValue.FromString(crErr) : JsonValue.Null());
                data.Set("cacheRootCheck", crObj);
                if (!crWritable) healthy = false;
            }
            else
            {
                data.Set("cacheRootCheck", JsonValue.Null());
            }

            data.Set("healthy", JsonValue.FromBool(healthy));
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "DisplayShot Basic diagnostic report.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Image & Color commands

        private static CommandEnvelope HandleImageInspect(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "input" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, input;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedInput, code, subcode;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ImageHeaderInfo info;
            if (!ImageFileCodec.TryInspectHeader(resolvedInput, out info, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            string sha256;
            try
            {
                sha256 = CryptoHash.Sha256FileHex(resolvedInput);
            }
            catch (Exception ex)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Unable to hash image file: " + ex.Message);
            }

            JsonValue data = JsonValue.Object();
            data.Set("path", JsonValue.FromString(resolvedInput));
            data.Set("format", JsonValue.FromString(info.Format));
            data.Set("mimeType", JsonValue.FromString(info.MimeType));
            data.Set("widthPx", JsonValue.FromInt(info.WidthPx));
            data.Set("heightPx", JsonValue.FromInt(info.HeightPx));
            data.Set("bytes", JsonValue.FromInt(info.FileBytes));
            data.Set("hasAlpha", JsonValue.FromBool(info.HasAlpha));
            data.Set("sha256", JsonValue.FromString(sha256));

            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Inspected image header.", data);
        }

        private static CommandEnvelope HandleImageRender(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "input", "plan", "output", "overwrite", "format", "quality" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, input, output, format;
            bool overwrite;
            int quality;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err)
                || !MergeRequiredString(cli.HasOutput, cli.Output, reqParams, "output", out output, out err)
                || !MergeOptionalString(cli.HasFormat, cli.Format, reqParams, "format", out format, out err)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out overwrite, out err)
                || !MergeOptionalInt(cli.HasQuality, cli.Quality, reqParams, "quality", 90, out quality, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (quality < 1 || quality > 100)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Quality must be between 1 and 100.");
            }

            JsonValue planJson;
            string planCode, planSubcode;
            if (!ResolvePlanJson(workspace, cli, reqParams, out planJson, out planCode, out planSubcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, planCode, planSubcode, err);
            }

            string resolvedInput, resolvedOutput, code, subcode;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err)
                || !ResolveScopedPath(workspace, output, out resolvedOutput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            if (File.Exists(resolvedOutput) && !overwrite)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Output file already exists and --overwrite was not specified: " + resolvedOutput);
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out sourceBmp, out header, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            using (sourceBmp)
            {
                AnnotationPlan plan;
                if (!AnnotationPlanParser.TryParsePlan(planJson, EditionKind.Basic, sourceBmp.Width, sourceBmp.Height, out plan, out code, out err))
                {
                    string sub = code == ErrorCodes.UNSUPPORTED_FEATURE ? ErrorCodes.NOT_IN_EDITION : ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, sub, err);
                }

                SourceToOutputTransform transform;
                using (Bitmap rendered = CommonRenderer.RenderBasicPlan(sourceBmp, plan, out transform))
                {
                    ArtifactReceipt receipt;
                    if (!ImageFileCodec.TrySaveBitmapAtomic(
                        rendered,
                        resolvedOutput,
                        format,
                        quality,
                        overwrite,
                        true,
                        "user_export",
                        null,
                        false,
                        null,
                        transform,
                        out receipt,
                        out code,
                        out err))
                    {
                        return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, null, err);
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("artifactId", JsonValue.FromString(receipt.ArtifactId));
                    data.Set("outputPath", JsonValue.FromString(receipt.Path));
                    data.Set("mimeType", JsonValue.FromString(receipt.MimeType));
                    data.Set("widthPx", JsonValue.FromInt(receipt.WidthPx.Value));
                    data.Set("heightPx", JsonValue.FromInt(receipt.HeightPx.Value));
                    data.Set("bytes", JsonValue.FromInt(receipt.Bytes));
                    data.Set("sha256", JsonValue.FromString(receipt.Sha256));
                    data.Set("objectCount", JsonValue.FromInt(plan.Objects.Count));
                    data.Set("transform", receipt.ToJson().Get("transform"));

                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
                    arts.Add(receipt);
                    return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Rendered annotation plan.", data, arts);
                }
            }
        }

        private static CommandEnvelope HandleImageExport(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            if (cli.EccentricFlags.Count > 0)
            {
                return CommandEnvelope.Error(
                    requestId,
                    EditionProfile.Basic,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.NOT_IN_EDITION,
                    "Option '" + cli.EccentricFlags[0] + "' is an Eccentric-only beautification/compose feature and is not supported in DisplayShot Basic.");
            }

            for (int i = 0; i < EccentricExportParameterKeys.Length; i++)
            {
                string eccKey = EccentricExportParameterKeys[i];
                if (reqParams.Get(eccKey) != null)
                {
                    return CommandEnvelope.Error(
                        requestId,
                        EditionProfile.Basic,
                        ErrorCodes.UNSUPPORTED_FEATURE,
                        ErrorCodes.NOT_IN_EDITION,
                        "Parameter '" + eccKey + "' is an Eccentric-only beautification/compose feature and is not supported in DisplayShot Basic.");
                }
            }

            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "input", "output", "format", "quality", "overwrite" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, input, output, format;
            bool overwrite;
            int quality;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err)
                || !MergeRequiredString(cli.HasOutput, cli.Output, reqParams, "output", out output, out err)
                || !MergeOptionalString(cli.HasFormat, cli.Format, reqParams, "format", out format, out err)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out overwrite, out err)
                || !MergeOptionalInt(cli.HasQuality, cli.Quality, reqParams, "quality", 90, out quality, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (quality < 1 || quality > 100)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Quality must be between 1 and 100.");
            }

            string resolvedInput, resolvedOutput, code, subcode;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err)
                || !ResolveScopedPath(workspace, output, out resolvedOutput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            if (File.Exists(resolvedOutput) && !overwrite)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Output file already exists and --overwrite was not specified: " + resolvedOutput);
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out sourceBmp, out header, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            using (sourceBmp)
            {
                SourceToOutputTransform transform = SourceToOutputTransform.Identity(sourceBmp.Width, sourceBmp.Height);
                ArtifactReceipt receipt;
                if (!ImageFileCodec.TrySaveBitmapAtomic(
                    sourceBmp,
                    resolvedOutput,
                    format,
                    quality,
                    overwrite,
                    true,
                    "user_export",
                    null,
                    false,
                    null,
                    transform,
                    out receipt,
                    out code,
                    out err))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, null, err);
                }

                JsonValue data = JsonValue.Object();
                data.Set("artifactId", JsonValue.FromString(receipt.ArtifactId));
                data.Set("outputPath", JsonValue.FromString(receipt.Path));
                data.Set("mimeType", JsonValue.FromString(receipt.MimeType));
                data.Set("widthPx", JsonValue.FromInt(receipt.WidthPx.Value));
                data.Set("heightPx", JsonValue.FromInt(receipt.HeightPx.Value));
                data.Set("bytes", JsonValue.FromInt(receipt.Bytes));
                data.Set("sha256", JsonValue.FromString(receipt.Sha256));

                List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
                arts.Add(receipt);
                return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Exported image.", data, arts);
            }
        }

        private static CommandEnvelope HandleColorSample(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "input", "x", "y" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, input;
            int x, y;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err)
                || !MergeRequiredInt(cli.HasX, cli.X, reqParams, "x", out x, out err)
                || !MergeRequiredInt(cli.HasY, cli.Y, reqParams, "y", out y, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedInput, code, subcode;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            Bitmap bmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out bmp, out header, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            using (bmp)
            {
                Color c;
                string hex, rgb;
                if (!ImageFileCodec.TrySamplePixel(bmp, x, y, out c, out hex, out rgb, out err))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, null, err);
                }

                JsonValue data = JsonValue.Object();
                data.Set("x", JsonValue.FromInt(x));
                data.Set("y", JsonValue.FromInt(y));
                data.Set("r", JsonValue.FromInt(c.R));
                data.Set("g", JsonValue.FromInt(c.G));
                data.Set("b", JsonValue.FromInt(c.B));
                data.Set("a", JsonValue.FromInt(c.A));
                data.Set("hex", JsonValue.FromString(hex));
                data.Set("rgb", JsonValue.FromString(rgb));
                data.Set("imageWidthPx", JsonValue.FromInt(bmp.Width));
                data.Set("imageHeightPx", JsonValue.FromInt(bmp.Height));
                return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Sampled pixel color.", data);
            }
        }

        // ------------------------------------------------------------------------------------------
        // Project commands

        private static CommandEnvelope HandleProjectCreate(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project", "input", "sensitive", "overwrite" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project, input;
            bool sensitive, overwrite;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err)
                || !MergeOptionalBool(cli.HasSensitive, cli.Sensitive, reqParams, "sensitive", false, out sensitive, out err)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out overwrite, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedProj, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }
            string resolvedInput;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ProjectManifest manifest;
            if (!ProjectStore.Create(workspace, resolvedProj, resolvedInput, EditionKind.Basic, sensitive, overwrite, out manifest, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }

            ArtifactReceipt receipt = BuildProjectReceipt(resolvedProj, manifest);
            JsonValue data = BuildProjectSummary(manifest, resolvedProj, resolvedInput);
            List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
            arts.Add(receipt);
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Created Basic project manifest.", data, arts);
        }

        private static CommandEnvelope HandleProjectInfo(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedProj, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ProjectManifest manifest;
            string resolvedSource;
            if (!ProjectStore.LoadAndVerify(workspace, resolvedProj, EditionKind.Basic, true, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }

            string edCode, edErr;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, manifest.Edition, out edCode, out edErr))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, edErr);
            }

            JsonValue data = BuildProjectSummary(manifest, resolvedProj, resolvedSource);
            JsonValue objs = JsonValue.Array();
            for (int i = 0; i < manifest.Objects.Count; i++)
            {
                objs.Add(manifest.Objects[i].ToJson());
            }
            data.Set("objects", objs);
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Loaded project manifest.", data);
        }

        private static CommandEnvelope HandleProjectApply(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project", "expectedRevision", "ops", "operations", "requestId" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project;
            int expectedRevision;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err)
                || !MergeRequiredInt(cli.HasExpectedRevision, cli.ExpectedRevision, reqParams, "expectedRevision", out expectedRevision, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (expectedRevision < 0)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "expectedRevision must be >= 0.");
            }

            string applyRequestId = requestId;
            string paramReqId;
            if (!MergeOptionalString(false, null, reqParams, "requestId", out paramReqId, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }
            if (!string.IsNullOrEmpty(paramReqId))
            {
                if (!string.IsNullOrEmpty(applyRequestId) && !string.Equals(applyRequestId, paramReqId, StringComparison.Ordinal))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Conflicting requestId in parameters.");
                }
                applyRequestId = paramReqId;
            }

            string resolvedProj, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            JsonValue opsArray;
            if (!ResolveOperationsJson(workspace, cli, reqParams, out opsArray, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ProjectManifest preCheck;
            string preSource;
            if (!ProjectStore.LoadAndVerify(workspace, resolvedProj, EditionKind.Basic, false, out preCheck, out preSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }
            string edCode, edErr;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, preCheck.Edition, out edCode, out edErr))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, edErr);
            }

            ProjectManifest updated;
            List<string> affectedIds;
            bool replayed;
            if (!ProjectStore.ApplyOperations(workspace, resolvedProj, EditionKind.Basic, expectedRevision, applyRequestId, opsArray, out updated, out affectedIds, out replayed, out code, out err))
            {
                string sub = InferProjectSubcode(code, err);
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, sub, err);
            }

            JsonValue data = BuildProjectSummary(updated, resolvedProj, preSource);
            JsonValue aff = JsonValue.Array();
            for (int i = 0; i < affectedIds.Count; i++)
            {
                aff.Add(JsonValue.FromString(affectedIds[i]));
            }
            data.Set("affectedIds", aff);
            data.Set("replayedIdempotent", JsonValue.FromBool(replayed));
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Applied project operations.", data);
        }

        private static CommandEnvelope HandleProjectUndoRedo(string requestId, ParsedArgs cli, JsonValue reqParams, bool isUndo)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project", "expectedRevision" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project;
            int expectedRevision;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err)
                || !MergeRequiredInt(cli.HasExpectedRevision, cli.ExpectedRevision, reqParams, "expectedRevision", out expectedRevision, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (expectedRevision < 0)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "expectedRevision must be >= 0.");
            }

            string resolvedProj, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ProjectManifest preCheck;
            string preSource;
            if (!ProjectStore.LoadAndVerify(workspace, resolvedProj, EditionKind.Basic, false, out preCheck, out preSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }
            string edCode, edErr;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, preCheck.Edition, out edCode, out edErr))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, edErr);
            }

            ProjectManifest updated;
            bool ok = isUndo
                ? ProjectStore.Undo(workspace, resolvedProj, EditionKind.Basic, expectedRevision, out updated, out code, out err)
                : ProjectStore.Redo(workspace, resolvedProj, EditionKind.Basic, expectedRevision, out updated, out code, out err);

            if (!ok)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }

            JsonValue data = BuildProjectSummary(updated, resolvedProj, preSource);
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, isUndo ? "Undid project transaction." : "Redid project transaction.", data);
        }

        private static CommandEnvelope HandleProjectRender(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project", "output", "overwrite", "format", "quality" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project, output, format;
            bool overwrite;
            int quality;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err)
                || !MergeRequiredString(cli.HasOutput, cli.Output, reqParams, "output", out output, out err)
                || !MergeOptionalString(cli.HasFormat, cli.Format, reqParams, "format", out format, out err)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out overwrite, out err)
                || !MergeOptionalInt(cli.HasQuality, cli.Quality, reqParams, "quality", 90, out quality, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (quality < 1 || quality > 100)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Quality must be between 1 and 100.");
            }

            string resolvedProj, resolvedOutput, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err)
                || !ResolveScopedPath(workspace, output, out resolvedOutput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            if (File.Exists(resolvedOutput) && !overwrite)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Output file already exists and --overwrite was not specified: " + resolvedOutput);
            }

            ProjectManifest manifest;
            string resolvedSource;
            if (!ProjectStore.LoadAndVerify(workspace, resolvedProj, EditionKind.Basic, true, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }

            string edCode, edErr;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, manifest.Edition, out edCode, out edErr))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, edErr);
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedSource, out sourceBmp, out header, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            using (sourceBmp)
            {
                AnnotationPlan plan = new AnnotationPlan();
                plan.SchemaVersion = "1.0";
                plan.CoordinateSpace = manifest.CoordinateSpace;
                plan.Objects = manifest.Objects;

                SourceToOutputTransform transform;
                using (Bitmap rendered = CommonRenderer.RenderBasicPlan(sourceBmp, plan, out transform))
                {
                    ArtifactReceipt receipt;
                    if (!ImageFileCodec.TrySaveBitmapAtomic(
                        rendered,
                        resolvedOutput,
                        format,
                        quality,
                        overwrite,
                        true,
                        "user_export",
                        null,
                        false,
                        manifest.Revision,
                        transform,
                        out receipt,
                        out code,
                        out err))
                    {
                        return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, null, err);
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("projectId", JsonValue.FromString(manifest.ProjectId));
                    data.Set("revision", JsonValue.FromInt(manifest.Revision));
                    data.Set("artifactId", JsonValue.FromString(receipt.ArtifactId));
                    data.Set("outputPath", JsonValue.FromString(receipt.Path));
                    data.Set("mimeType", JsonValue.FromString(receipt.MimeType));
                    data.Set("widthPx", JsonValue.FromInt(receipt.WidthPx.Value));
                    data.Set("heightPx", JsonValue.FromInt(receipt.HeightPx.Value));
                    data.Set("bytes", JsonValue.FromInt(receipt.Bytes));
                    data.Set("sha256", JsonValue.FromString(receipt.Sha256));
                    data.Set("objectCount", JsonValue.FromInt(manifest.Objects.Count));
                    data.Set("transform", receipt.ToJson().Get("transform"));

                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
                    arts.Add(receipt);
                    return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Rendered project manifest.", data, arts);
                }
            }
        }

        private static CommandEnvelope HandleProjectClose(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "project" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, project;
            if (!MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasProject, cli.Project, reqParams, "project", out project, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedProj, code, subcode;
            if (!ResolveScopedPath(workspace, project, out resolvedProj, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ProjectManifest manifest;
            string resolvedSource;
            if (!ProjectStore.LoadAndVerify(workspace, resolvedProj, EditionKind.Basic, false, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferProjectSubcode(code, err), err);
            }

            string edCode, edErr;
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Basic, manifest.Edition, out edCode, out edErr))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, edErr);
            }

            JsonValue data = JsonValue.Object();
            data.Set("projectId", JsonValue.FromString(manifest.ProjectId));
            data.Set("edition", JsonValue.FromString(manifest.Edition));
            data.Set("revision", JsonValue.FromInt(manifest.Revision));
            data.Set("projectPath", JsonValue.FromString(resolvedProj));
            data.Set("closed", JsonValue.FromBool(true));
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Closed project reference (files preserved).", data);
        }

        // ------------------------------------------------------------------------------------------
        // Artifact lease commands

        private static CommandEnvelope HandleArtifactInfo(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "cacheRoot", "id", "artifactId" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string cacheRoot, artifactId;
            if (!MergeRequiredString(cli.HasCacheRoot, cli.CacheRoot, reqParams, "cacheRoot", out cacheRoot, out err)
                || !MergeArtifactId(cli, reqParams, out artifactId, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            LeaseEntry entry;
            string code;
            if (!store.TryGetActive(artifactId, EditionProfile.Basic.Id, out entry, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, code == ErrorCodes.EDITION_MISMATCH ? ErrorCodes.EDITION_MISMATCH : null, err);
            }

            ArtifactReceipt receipt = entry.ToReceipt();
            JsonValue data = entry.ToJson();
            List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
            arts.Add(receipt);
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Active artifact lease metadata.", data, arts);
        }

        private static CommandEnvelope HandleArtifactRetain(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "cacheRoot", "id", "artifactId", "workspace", "output", "overwrite" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string cacheRoot, artifactId, workspace, output;
            bool overwrite;
            if (!MergeRequiredString(cli.HasCacheRoot, cli.CacheRoot, reqParams, "cacheRoot", out cacheRoot, out err)
                || !MergeArtifactId(cli, reqParams, out artifactId, out err)
                || !MergeRequiredString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasOutput, cli.Output, reqParams, "output", out output, out err)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out overwrite, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedOutput, code, subcode;
            if (!ResolveScopedPath(workspace, output, out resolvedOutput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            ArtifactReceipt receipt;
            if (!store.RetainToUserExport(artifactId, EditionProfile.Basic.Id, workspace, resolvedOutput, overwrite, out receipt, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, code == ErrorCodes.EDITION_MISMATCH ? ErrorCodes.EDITION_MISMATCH : null, err);
            }

            JsonValue data = JsonValue.Object();
            data.Set("artifactId", JsonValue.FromString(receipt.ArtifactId));
            data.Set("sourceLeaseId", JsonValue.FromString(artifactId));
            data.Set("outputPath", JsonValue.FromString(receipt.Path));
            data.Set("bytes", JsonValue.FromInt(receipt.Bytes));
            data.Set("sha256", JsonValue.FromString(receipt.Sha256));
            data.Set("ownership", JsonValue.FromString(receipt.Ownership));

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
            arts.Add(receipt);
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Retained leased artifact to user export.", data, arts);
        }

        private static CommandEnvelope HandleArtifactRelease(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "cacheRoot", "id", "artifactId" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string cacheRoot, artifactId;
            if (!MergeRequiredString(cli.HasCacheRoot, cli.CacheRoot, reqParams, "cacheRoot", out cacheRoot, out err)
                || !MergeArtifactId(cli, reqParams, out artifactId, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            string code;
            if (!store.Release(artifactId, EditionProfile.Basic.Id, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, code == ErrorCodes.EDITION_MISMATCH ? ErrorCodes.EDITION_MISMATCH : null, err);
            }

            JsonValue data = JsonValue.Object();
            data.Set("artifactId", JsonValue.FromString(artifactId));
            data.Set("released", JsonValue.FromBool(true));
            return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Released artifact lease.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Interactive capture & Clipboard

        private static CommandEnvelope HandleCaptureInteractive(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "output", "cacheRoot", "workspace", "app", "label", "callerLabel", "timeout", "timeoutSeconds", "overwrite", "allowOverwrite" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, output, cacheRoot, appArg, label;
            bool overwrite;
            int timeoutSec;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeOptionalString(cli.HasOutput, cli.Output, reqParams, "output", out output, out err)
                || !MergeOptionalString(cli.HasCacheRoot, cli.CacheRoot, reqParams, "cacheRoot", out cacheRoot, out err)
                || !MergeOptionalString(cli.HasAppPath, cli.AppPath, reqParams, "app", out appArg, out err)
                || !MergeCaptureLabel(cli, reqParams, out label, out err)
                || !MergeCaptureOverwrite(cli, reqParams, out overwrite, out err)
                || !MergeCaptureTimeout(cli, reqParams, out timeoutSec, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            if (timeoutSec < 5 || timeoutSec > 600)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Timeout must be between 5 and 600 seconds.");
            }

            if (string.IsNullOrEmpty(output) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "capture.interactive requires either --output <file> or --cache-root <dir>.");
            }

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(output))
            {
                string code, subcode;
                if (!ResolveScopedPath(workspace, output, out resolvedOutput, out code, out subcode, out err))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
                }
                if (File.Exists(resolvedOutput) && !overwrite)
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Output file already exists and --overwrite was not specified: " + resolvedOutput);
                }
            }

            string resolvedCacheRoot = null;
            if (!string.IsNullOrEmpty(cacheRoot))
            {
                if (!PathSafety.TryEnsureWritableRoot(cacheRoot, true, out err)
                    || !PathSafety.TryResolveLocalPath(cacheRoot, out resolvedCacheRoot, out err))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, err);
                }
                int swept;
                new ArtifactLeaseStore(resolvedCacheRoot).SweepExpired(out swept);
            }

            // Locate and validate GUI executable (NO PATH search, NO Eccentric fallback)
            string guiPath;
            string guiCode, guiSubcode;
            if (!TryResolveAndValidateBasicGui(appArg, out guiPath, out guiCode, out guiSubcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, guiCode, guiSubcode, err);
            }

            if (!CooperativeCaptureLease.IsWindowsPlatform())
            {
                return CommandEnvelope.Error(
                    requestId,
                    EditionProfile.Basic,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    "Interactive desktop capture requires a Windows desktop session.");
            }

            string handoffDir = Path.Combine(Path.GetTempPath(), "DisplayShot.Handoff." + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(handoffDir);
                string reqPath = Path.Combine(handoffDir, "request.json");
                string resPath = Path.Combine(handoffDir, "result.json");

                CaptureHandoffRequest req = new CaptureHandoffRequest();
                req.Edition = EditionProfile.Basic.Id;
                req.RequestId = string.IsNullOrEmpty(requestId) ? ("req_" + Guid.NewGuid().ToString("N").Substring(0, 12)) : requestId;
                req.CorrelationId = Guid.NewGuid().ToString("N");
                req.Mode = "interactive";
                req.OutputPath = resolvedOutput;
                req.CacheRoot = resolvedCacheRoot;
                req.AllowOverwrite = overwrite;
                req.DeadlineUtc = DateTime.UtcNow.AddSeconds(timeoutSec);
                req.CallerLabel = label;
                req.ResultFilePath = resPath;

                if (!InteractiveHandoff.WriteRequestAtomic(reqPath, req, true, out err))
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, err);
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = guiPath;
                psi.Arguments = "--capture-request \"" + reqPath + "\"";
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(guiPath);

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INTERNAL_ERROR, null, "Failed to start DisplayShot.exe process.");
                    }

                    DateTime deadline = req.DeadlineUtc.ToUniversalTime();
                    while (true)
                    {
                        if (File.Exists(resPath))
                        {
                            CaptureHandoffResult hRes;
                            string hCode;
                            if (InteractiveHandoff.WaitForResult(resPath, deadline, out hRes, out hCode, out err))
                            {
                                return MapHandoffResult(requestId, hRes);
                            }
                            return CommandEnvelope.Error(requestId, EditionProfile.Basic, hCode, null, err);
                        }

                        if (proc.HasExited)
                        {
                            Thread.Sleep(50);
                            if (File.Exists(resPath))
                            {
                                CaptureHandoffResult hRes;
                                string hCode;
                                if (InteractiveHandoff.WaitForResult(resPath, deadline, out hRes, out hCode, out err))
                                {
                                    return MapHandoffResult(requestId, hRes);
                                }
                                return CommandEnvelope.Error(requestId, EditionProfile.Basic, hCode, null, err);
                            }
                            return CommandEnvelope.Error(
                                requestId,
                                EditionProfile.Basic,
                                ErrorCodes.OUTCOME_UNKNOWN,
                                ErrorCodes.OUTCOME_UNKNOWN,
                                "DisplayShot.exe exited without publishing a capture handoff result.");
                        }

                        if (DateTime.UtcNow >= deadline)
                        {
                            try { proc.Kill(); }
                            catch (Exception) { }
                            return CommandEnvelope.Error(
                                requestId,
                                EditionProfile.Basic,
                                ErrorCodes.INTERNAL_ERROR,
                                ErrorCodes.TIMEOUT,
                                "Timed out waiting for interactive capture completion.");
                        }

                        Thread.Sleep(25);
                    }
                }
            }
            catch (Exception ex)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.IO_ERROR, null, "Interactive capture handoff failed: " + ex.Message);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(handoffDir))
                    {
                        Directory.Delete(handoffDir, true);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static CommandEnvelope MapHandoffResult(string requestId, CaptureHandoffResult hRes)
        {
            if (hRes == null)
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.OUTCOME_UNKNOWN, ErrorCodes.OUTCOME_UNKNOWN, "Missing capture handoff result.");
            }

            if (string.Equals(hRes.Status, "completed", StringComparison.Ordinal) && hRes.Artifact != null)
            {
                JsonValue data = JsonValue.Object();
                data.Set("artifactId", JsonValue.FromString(hRes.Artifact.ArtifactId));
                data.Set("path", hRes.Artifact.Path != null ? JsonValue.FromString(hRes.Artifact.Path) : JsonValue.Null());
                data.Set("mimeType", JsonValue.FromString(hRes.Artifact.MimeType));
                data.Set("widthPx", hRes.Artifact.WidthPx.HasValue ? JsonValue.FromInt(hRes.Artifact.WidthPx.Value) : JsonValue.Null());
                data.Set("heightPx", hRes.Artifact.HeightPx.HasValue ? JsonValue.FromInt(hRes.Artifact.HeightPx.Value) : JsonValue.Null());
                data.Set("bytes", JsonValue.FromInt(hRes.Artifact.Bytes));
                data.Set("sha256", JsonValue.FromString(hRes.Artifact.Sha256));
                data.Set("ownership", JsonValue.FromString(hRes.Artifact.Ownership));
                data.Set("expiresAtUtc", hRes.Artifact.ExpiresAtUtc != null ? JsonValue.FromString(hRes.Artifact.ExpiresAtUtc) : JsonValue.Null());

                List<ArtifactReceipt> arts = new List<ArtifactReceipt>(1);
                arts.Add(hRes.Artifact);
                return CommandEnvelope.Success(requestId, EditionProfile.Basic, hRes.Message ?? "Interactive capture completed.", data, arts);
            }

            return CommandEnvelope.Error(
                requestId,
                EditionProfile.Basic,
                string.IsNullOrEmpty(hRes.Code) ? ErrorCodes.INTERNAL_ERROR : hRes.Code,
                hRes.Subcode,
                hRes.Message ?? "Interactive capture did not complete.");
        }

        private static CommandEnvelope HandleClipboardWriteImage(string requestId, ParsedArgs cli, JsonValue reqParams)
        {
            string err;
            if (!EnsureAllowedParamKeys(reqParams, new string[] { "workspace", "input" }, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string workspace, input;
            if (!MergeOptionalString(cli.HasWorkspace, cli.Workspace, reqParams, "workspace", out workspace, out err)
                || !MergeRequiredString(cli.HasInput, cli.Input, reqParams, "input", out input, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, err);
            }

            string resolvedInput, code, subcode;
            if (!ResolveScopedPath(workspace, input, out resolvedInput, out code, out subcode, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, subcode, err);
            }

            if (!CooperativeCaptureLease.IsWindowsPlatform())
            {
                return CommandEnvelope.Error(
                    requestId,
                    EditionProfile.Basic,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    "Clipboard image write requires Windows.");
            }

            Bitmap bmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out bmp, out header, out code, out err))
            {
                return CommandEnvelope.Error(requestId, EditionProfile.Basic, code, InferImageSubcode(code, err), err);
            }

            using (bmp)
            {
                bool copied = false;
                Exception staEx = null;
                Thread t = new Thread(delegate()
                {
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        try
                        {
                            Clipboard.SetImage(bmp);
                            copied = true;
                            return;
                        }
                        catch (ExternalException)
                        {
                            Thread.Sleep(100);
                        }
                        catch (Exception ex)
                        {
                            staEx = ex;
                            return;
                        }
                    }
                });
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                t.Join();

                if (staEx != null)
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.INTERNAL_ERROR, null, "Clipboard write failed: " + staEx.Message);
                }
                if (!copied)
                {
                    return CommandEnvelope.Error(requestId, EditionProfile.Basic, ErrorCodes.BUSY, ErrorCodes.CLIPBOARD_BUSY, "OS clipboard is busy after bounded retries.");
                }

                JsonValue data = JsonValue.Object();
                data.Set("path", JsonValue.FromString(resolvedInput));
                data.Set("widthPx", JsonValue.FromInt(bmp.Width));
                data.Set("heightPx", JsonValue.FromInt(bmp.Height));
                data.Set("clipboardFormat", JsonValue.FromString("image"));
                return CommandEnvelope.Success(requestId, EditionProfile.Basic, "Copied image to clipboard.", data);
            }
        }

        // ------------------------------------------------------------------------------------------
        // Helpers

        private static bool ResolveScopedPath(
            string workspace,
            string candidate,
            out string resolved,
            out string code,
            out string subcode,
            out string error)
        {
            resolved = null;
            code = ErrorCodes.OK;
            subcode = null;

            if (!string.IsNullOrEmpty(workspace))
            {
                if (!PathSafety.TryValidateWithinRoot(workspace, candidate, out resolved, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    subcode = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }
                return true;
            }

            if (!PathSafety.TryResolveLocalPath(candidate, out resolved, out error))
            {
                code = ErrorCodes.IO_ERROR;
                subcode = ErrorCodes.PATH_OUT_OF_SCOPE;
                return false;
            }

            try
            {
                if (File.Exists(resolved))
                {
                    FileAttributes attrs = File.GetAttributes(resolved);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        code = ErrorCodes.IO_ERROR;
                        subcode = ErrorCodes.PATH_OUT_OF_SCOPE;
                        error = "Symlink or reparse point is not allowed: " + resolved;
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to inspect path attributes: " + ex.Message;
                return false;
            }

            return true;
        }

        private static bool ResolvePlanJson(
            string workspace,
            ParsedArgs cli,
            JsonValue reqParams,
            out JsonValue planJson,
            out string code,
            out string subcode,
            out string error)
        {
            planJson = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            JsonValue paramPlan = reqParams.Get("plan");
            if (cli.HasPlan && paramPlan != null)
            {
                if (paramPlan.Kind != JsonKind.String || !string.Equals(cli.Plan, paramPlan.StringValue, StringComparison.Ordinal))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Conflicting 'plan' between CLI --plan and request parameters.";
                    return false;
                }
            }

            if (paramPlan != null && paramPlan.Kind == JsonKind.Object)
            {
                planJson = paramPlan;
                return true;
            }

            string planPath = cli.HasPlan ? cli.Plan : (paramPlan != null && paramPlan.Kind == JsonKind.String ? paramPlan.StringValue : null);
            if (string.IsNullOrEmpty(planPath))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Missing required 'plan' parameter (--plan <file>).";
                return false;
            }

            string resolvedPlan;
            if (!ResolveScopedPath(workspace, planPath, out resolvedPlan, out code, out subcode, out error))
            {
                return false;
            }

            return ReadStrictJsonFile(resolvedPlan, out planJson, out code, out subcode, out error);
        }

        private static bool ResolveOperationsJson(
            string workspace,
            ParsedArgs cli,
            JsonValue reqParams,
            out JsonValue opsArray,
            out string code,
            out string subcode,
            out string error)
        {
            opsArray = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            JsonValue paramOpsArr = reqParams.Get("operations");
            JsonValue paramOpsPath = reqParams.Get("ops");

            if (cli.HasOps && paramOpsArr != null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Conflicting operations: both CLI --ops and request 'operations' array were supplied.";
                return false;
            }
            if (cli.HasOps && paramOpsPath != null)
            {
                if (paramOpsPath.Kind != JsonKind.String || !string.Equals(cli.Ops, paramOpsPath.StringValue, StringComparison.Ordinal))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Conflicting 'ops' between CLI --ops and request parameters.";
                    return false;
                }
            }
            if (paramOpsArr != null && paramOpsPath != null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Specify only one of 'ops' or 'operations'.";
                return false;
            }

            if (paramOpsArr != null)
            {
                if (paramOpsArr.Kind != JsonKind.Array)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Parameter 'operations' must be a JSON array.";
                    return false;
                }
                opsArray = paramOpsArr;
                return true;
            }

            string opsPath = cli.HasOps ? cli.Ops : (paramOpsPath != null && paramOpsPath.Kind == JsonKind.String ? paramOpsPath.StringValue : null);
            if (string.IsNullOrEmpty(opsPath))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                error = "Missing required operations (--ops <file> or parameters.operations).";
                return false;
            }

            string resolvedOps;
            if (!ResolveScopedPath(workspace, opsPath, out resolvedOps, out code, out subcode, out error))
            {
                return false;
            }

            JsonValue root;
            if (!ReadStrictJsonFile(resolvedOps, out root, out code, out subcode, out error))
            {
                return false;
            }

            if (root.Kind == JsonKind.Array)
            {
                opsArray = root;
                return true;
            }

            if (root.Kind == JsonKind.Object)
            {
                string allowErr;
                if (!EnsureAllowedParamKeys(root, new string[] { "operations" }, out allowErr))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = allowErr;
                    return false;
                }
                JsonValue arr = root.Get("operations");
                if (arr == null || arr.Kind != JsonKind.Array)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
                    error = "Operations object requires array property 'operations'.";
                    return false;
                }
                opsArray = arr;
                return true;
            }

            code = ErrorCodes.INVALID_ARGUMENT;
            subcode = ErrorCodes.SCHEMA_VALIDATION_FAILED;
            error = "Operations file must be a JSON array or an object with 'operations' array.";
            return false;
        }

        private static bool ReadStrictJsonFile(
            string resolvedPath,
            out JsonValue root,
            out string code,
            out string subcode,
            out string error)
        {
            root = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            if (!File.Exists(resolvedPath))
            {
                code = ErrorCodes.IO_ERROR;
                error = "JSON file does not exist: " + resolvedPath;
                return false;
            }

            string text;
            try
            {
                FileInfo fi = new FileInfo(resolvedPath);
                if (fi.Length > ResourceBudgets.MaxRequestBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "JSON file exceeds maximum allowed size of " + ResourceBudgets.MaxRequestBytes.ToString(CultureInfo.InvariantCulture) + " bytes.";
                    return false;
                }
                text = File.ReadAllText(resolvedPath, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read JSON file '" + resolvedPath + "': " + ex.Message;
                return false;
            }

            try
            {
                root = StrictJson.Parse(text, ResourceBudgets.MaxRequestBytes, ResourceBudgets.MaxJsonDepth);
                return true;
            }
            catch (JsonValidationException ex)
            {
                code = ex.ErrorCode ?? ErrorCodes.INVALID_ARGUMENT;
                subcode = ex.Subcode;
                error = ex.Message;
                return false;
            }
        }

        private static bool TryResolveAndValidateBasicGui(
            string explicitAppPath,
            out string guiPath,
            out string code,
            out string subcode,
            out string error)
        {
            guiPath = null;
            code = ErrorCodes.OK;
            subcode = null;
            error = null;

            if (!string.IsNullOrEmpty(explicitAppPath))
            {
                string resolved;
                if (!PathSafety.TryResolveLocalPath(explicitAppPath, out resolved, out error))
                {
                    code = ErrorCodes.IO_ERROR;
                    subcode = ErrorCodes.PATH_OUT_OF_SCOPE;
                    return false;
                }

                string fileName = Path.GetFileName(resolved);
                if (!string.IsNullOrEmpty(fileName) && fileName.IndexOf("Eccentric", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    code = ErrorCodes.EDITION_MISMATCH;
                    subcode = ErrorCodes.EDITION_MISMATCH;
                    error = "Target GUI executable '" + fileName + "' is DisplayShot Eccentric; Basic CLI requires Basic DisplayShot.exe.";
                    return false;
                }

                if (!File.Exists(resolved))
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    subcode = ErrorCodes.GUI_NOT_FOUND;
                    error = "Target GUI executable was not found: " + resolved;
                    return false;
                }

                bool? match = CheckGuiEditionMetadata(resolved);
                if (match.HasValue && !match.Value)
                {
                    code = ErrorCodes.EDITION_MISMATCH;
                    subcode = ErrorCodes.EDITION_MISMATCH;
                    error = "Target GUI executable metadata does not match DisplayShot Basic: " + resolved;
                    return false;
                }

                guiPath = resolved;
                return true;
            }

            string cliLoc = Assembly.GetExecutingAssembly().Location;
            string cliDir = string.IsNullOrEmpty(cliLoc) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(cliLoc);
            if (string.IsNullOrEmpty(cliDir))
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.GUI_NOT_FOUND;
                error = "Unable to determine CLI directory for adjacent DisplayShot.exe lookup.";
                return false;
            }

            string candidate = Path.Combine(cliDir, EditionProfile.Basic.ExeName);
            if (!File.Exists(candidate))
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.GUI_NOT_FOUND;
                error = "Adjacent DisplayShot.exe was not found at: " + candidate;
                return false;
            }

            bool? adjMatch = CheckGuiEditionMetadata(candidate);
            if (adjMatch.HasValue && !adjMatch.Value)
            {
                code = ErrorCodes.EDITION_MISMATCH;
                subcode = ErrorCodes.EDITION_MISMATCH;
                error = "Adjacent executable '" + candidate + "' does not match DisplayShot Basic edition.";
                return false;
            }

            guiPath = candidate;
            return true;
        }

        private static void ProbeAdjacentGui(string explicitAppPath, out string guiPath, out bool? guiMatch)
        {
            guiPath = null;
            guiMatch = null;
            try
            {
                string cliLoc = Assembly.GetExecutingAssembly().Location;
                string cliDir = string.IsNullOrEmpty(cliLoc) ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(cliLoc);
                if (!string.IsNullOrEmpty(cliDir))
                {
                    string candidate = Path.Combine(cliDir, EditionProfile.Basic.ExeName);
                    guiPath = candidate;
                    if (File.Exists(candidate))
                    {
                        guiMatch = CheckGuiEditionMetadata(candidate);
                    }
                    else
                    {
                        guiMatch = false;
                    }
                }
            }
            catch (Exception)
            {
                guiMatch = null;
            }
        }

        private static bool? CheckGuiEditionMetadata(string exePath)
        {
            try
            {
                string name = Path.GetFileName(exePath);
                if (!string.IsNullOrEmpty(name) && name.IndexOf("Eccentric", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
                AssemblyName asmName = AssemblyName.GetAssemblyName(exePath);
                if (asmName != null && !string.IsNullOrEmpty(asmName.Name))
                {
                    if (asmName.Name.IndexOf("Eccentric", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }
                    return string.Equals(asmName.Name, "DisplayShot", StringComparison.OrdinalIgnoreCase);
                }
                return true;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static JsonValue BuildIdentityJson(string explicitAppPath)
        {
            string guiPath;
            bool? guiMatch;
            ProbeAdjacentGui(explicitAppPath, out guiPath, out guiMatch);
            return BuildIdentityJson(explicitAppPath, guiPath, guiMatch);
        }

        private static JsonValue BuildIdentityJson(string explicitAppPath, string guiPath, bool? guiMatch)
        {
            string cliSha = null;
            try
            {
                string loc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
                {
                    cliSha = CryptoHash.Sha256FileHex(loc);
                }
            }
            catch (Exception)
            {
            }

            JsonValue obj = JsonValue.Object();
            obj.Set("edition", JsonValue.FromString(EditionProfile.Basic.Id));
            obj.Set("appVersion", JsonValue.FromString(EditionProfile.Basic.AppVersion));
            obj.Set("targetArch", JsonValue.FromString("anycpu"));
            obj.Set("commit", JsonValue.Null());
            obj.Set("binarySha256", cliSha != null ? JsonValue.FromString(cliSha) : JsonValue.Null());
            obj.Set("guiMatch", guiMatch.HasValue ? JsonValue.FromBool(guiMatch.Value) : JsonValue.Null());
            obj.Set("guiPath", guiPath != null ? JsonValue.FromString(guiPath) : JsonValue.Null());
            return obj;
        }

        private static void AddCapCommand(
            JsonValue arr,
            string id,
            bool available,
            string state,
            string reason,
            bool needsUi,
            bool approvalRequired,
            string[] modes,
            string[] handoffTypes)
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("id", JsonValue.FromString(id));
            obj.Set("available", JsonValue.FromBool(available));
            obj.Set("state", JsonValue.FromString(state));
            obj.Set("reason", reason != null ? JsonValue.FromString(reason) : JsonValue.Null());
            obj.Set("needsUi", JsonValue.FromBool(needsUi));
            obj.Set("approvalRequired", JsonValue.FromBool(approvalRequired));

            JsonValue modesArr = JsonValue.Array();
            for (int i = 0; i < modes.Length; i++)
            {
                modesArr.Add(JsonValue.FromString(modes[i]));
            }
            obj.Set("modes", modesArr);

            if (handoffTypes != null && handoffTypes.Length > 0)
            {
                JsonValue hArr = JsonValue.Array();
                for (int i = 0; i < handoffTypes.Length; i++)
                {
                    hArr.Add(JsonValue.FromString(handoffTypes[i]));
                }
                obj.Set("handoffTypes", hArr);
            }

            arr.Add(obj);
        }

        private static void AddProvider(
            JsonValue arr,
            string id,
            string capability,
            string state,
            string version,
            string reason)
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("id", JsonValue.FromString(id));
            obj.Set("capability", JsonValue.FromString(capability));
            obj.Set("state", JsonValue.FromString(state));
            obj.Set("version", version != null ? JsonValue.FromString(version) : JsonValue.Null());
            obj.Set("manifestPath", JsonValue.Null());
            obj.Set("reason", reason != null ? JsonValue.FromString(reason) : JsonValue.Null());
            arr.Add(obj);
        }

        private static ArtifactReceipt BuildProjectReceipt(string resolvedProjPath, ProjectManifest manifest)
        {
            long bytes = 0;
            string sha = CryptoHash.Sha256FileHex(resolvedProjPath);
            FileInfo fi = new FileInfo(resolvedProjPath);
            bytes = fi.Length;

            ArtifactReceipt r = new ArtifactReceipt();
            r.ArtifactId = manifest.ProjectId;
            r.Kind = "project_manifest";
            r.MimeType = "application/json";
            r.Path = resolvedProjPath;
            r.WidthPx = null;
            r.HeightPx = null;
            r.Bytes = bytes;
            r.Sha256 = sha;
            r.DocumentRevision = manifest.Revision;
            r.Transform = null;
            r.Ownership = "project";
            r.ExpiresAtUtc = null;
            r.DisclosureMode = "metadata_ref";
            r.Redacted = false;
            return r;
        }

        private static JsonValue BuildProjectSummary(ProjectManifest m, string resolvedProjectPath, string resolvedSourcePath)
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("projectId", JsonValue.FromString(m.ProjectId));
            obj.Set("edition", JsonValue.FromString(m.Edition));
            obj.Set("revision", JsonValue.FromInt(m.Revision));
            obj.Set("coordinateSpace", JsonValue.FromString(m.CoordinateSpace));
            obj.Set("projectPath", JsonValue.FromString(resolvedProjectPath));
            obj.Set("createdAtUtc", m.CreatedAtUtc != null ? JsonValue.FromString(m.CreatedAtUtc) : JsonValue.Null());
            obj.Set("updatedAtUtc", m.UpdatedAtUtc != null ? JsonValue.FromString(m.UpdatedAtUtc) : JsonValue.Null());

            JsonValue src = JsonValue.Object();
            src.Set("path", JsonValue.FromString(m.SourceRelativePath));
            src.Set("resolvedPath", resolvedSourcePath != null ? JsonValue.FromString(resolvedSourcePath) : JsonValue.Null());
            src.Set("sha256", JsonValue.FromString(m.SourceSha256));
            src.Set("widthPx", JsonValue.FromInt(m.SourceWidthPx));
            src.Set("heightPx", JsonValue.FromInt(m.SourceHeightPx));
            src.Set("sensitive", JsonValue.FromBool(m.SourceSensitive));
            src.Set("mimeType", m.SourceMimeType != null ? JsonValue.FromString(m.SourceMimeType) : JsonValue.Null());
            src.Set("bytes", JsonValue.FromInt(m.SourceBytes));
            obj.Set("source", src);

            obj.Set("objectCount", JsonValue.FromInt(m.Objects != null ? m.Objects.Count : 0));
            obj.Set("undoDepth", JsonValue.FromInt(m.UndoStack != null ? m.UndoStack.Count : 0));
            obj.Set("redoDepth", JsonValue.FromInt(m.RedoStack != null ? m.RedoStack.Count : 0));
            return obj;
        }

        private static string InferImageSubcode(string code, string error)
        {
            if (code == ErrorCodes.INVALID_ARGUMENT && error != null &&
                (error.IndexOf("Corrupt", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("Truncated", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("header", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return ErrorCodes.CORRUPT_OR_TRUNCATED_INPUT;
            }
            return null;
        }

        private static string InferProjectSubcode(string code, string error)
        {
            if (code == ErrorCodes.UNSUPPORTED_FEATURE)
            {
                return ErrorCodes.NOT_IN_EDITION;
            }
            if (code == ErrorCodes.SOURCE_CHANGED || code == ErrorCodes.REVISION_CONFLICT || code == ErrorCodes.EDITION_MISMATCH)
            {
                return code;
            }
            if (code == ErrorCodes.INVALID_ARGUMENT && error != null && error.StartsWith("Duplicate requestId", StringComparison.Ordinal))
            {
                return ErrorCodes.DUPLICATE_REQUEST_MISMATCH;
            }
            return null;
        }

        // ------------------------------------------------------------------------------------------
        // Strict Parameter Merging & Validation

        private static bool EnsureAllowedParamKeys(JsonValue obj, string[] allowedKeys, out string error)
        {
            if (obj == null || obj.Kind != JsonKind.Object)
            {
                error = null;
                return true;
            }
            for (int i = 0; i < obj.Keys.Count; i++)
            {
                string key = obj.Keys[i];
                if (Array.IndexOf(allowedKeys, key) < 0)
                {
                    error = "Unknown parameter '" + key + "'.";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool EnsureNoExtraCliFlags(ParsedArgs cli, string cmd, out string error)
        {
            if (cli.HasWorkspace || cli.HasCacheRoot || cli.HasInput || cli.HasOutput || cli.HasPlan
                || cli.HasProject || cli.HasOps || cli.HasFormat || cli.HasQuality || cli.HasX
                || cli.HasY || cli.HasExpectedRevision || cli.HasArtifactId || cli.HasAppPath
                || cli.HasLabel || cli.HasTimeoutSeconds || cli.HasSensitive || cli.HasOverwrite)
            {
                error = "Command '" + cmd + "' does not accept file/operation flags.";
                return false;
            }
            error = null;
            return true;
        }

        private static bool MergeRequiredString(bool hasCli, string cliVal, JsonValue reqParams, string key, out string result, out string error)
        {
            if (!MergeOptionalString(hasCli, cliVal, reqParams, key, out result, out error))
            {
                return false;
            }
            if (string.IsNullOrEmpty(result) || result.Trim().Length == 0)
            {
                error = "Missing required parameter '" + key + "'.";
                return false;
            }
            return true;
        }

        private static bool MergeOptionalString(bool hasCli, string cliVal, JsonValue reqParams, string key, out string result, out string error)
        {
            result = null;
            error = null;

            JsonValue pVal = reqParams != null ? reqParams.Get(key) : null;
            string paramStr = null;
            bool hasParam = false;
            if (pVal != null && pVal.Kind != JsonKind.Null)
            {
                if (pVal.Kind != JsonKind.String)
                {
                    error = "Parameter '" + key + "' must be a string.";
                    return false;
                }
                paramStr = pVal.StringValue;
                hasParam = true;
            }

            if (hasCli && hasParam && !string.Equals(cliVal, paramStr, StringComparison.Ordinal))
            {
                error = "Conflicting parameter '" + key + "' between CLI argument and request envelope.";
                return false;
            }

            result = hasCli ? cliVal : (hasParam ? paramStr : null);
            return true;
        }

        private static bool MergeRequiredInt(bool hasCli, int? cliVal, JsonValue reqParams, string key, out int result, out string error)
        {
            result = 0;
            error = null;

            JsonValue pVal = reqParams != null ? reqParams.Get(key) : null;
            int paramInt = 0;
            bool hasParam = false;
            if (pVal != null && pVal.Kind != JsonKind.Null)
            {
                long l;
                if (!pVal.AsInt(out l) || l < int.MinValue || l > int.MaxValue)
                {
                    error = "Parameter '" + key + "' must be an integer.";
                    return false;
                }
                paramInt = (int)l;
                hasParam = true;
            }

            if (hasCli && hasParam && cliVal.Value != paramInt)
            {
                error = "Conflicting parameter '" + key + "' between CLI argument and request envelope.";
                return false;
            }

            if (!hasCli && !hasParam)
            {
                error = "Missing required integer parameter '" + key + "'.";
                return false;
            }

            result = hasCli ? cliVal.Value : paramInt;
            return true;
        }

        private static bool MergeOptionalInt(bool hasCli, int? cliVal, JsonValue reqParams, string key, int defaultValue, out int result, out string error)
        {
            result = defaultValue;
            error = null;

            JsonValue pVal = reqParams != null ? reqParams.Get(key) : null;
            int paramInt = defaultValue;
            bool hasParam = false;
            if (pVal != null && pVal.Kind != JsonKind.Null)
            {
                long l;
                if (!pVal.AsInt(out l) || l < int.MinValue || l > int.MaxValue)
                {
                    error = "Parameter '" + key + "' must be an integer.";
                    return false;
                }
                paramInt = (int)l;
                hasParam = true;
            }

            if (hasCli && hasParam && cliVal.Value != paramInt)
            {
                error = "Conflicting parameter '" + key + "' between CLI argument and request envelope.";
                return false;
            }

            result = hasCli ? cliVal.Value : (hasParam ? paramInt : defaultValue);
            return true;
        }

        private static bool MergeOptionalBool(bool hasCli, bool cliVal, JsonValue reqParams, string key, bool defaultValue, out bool result, out string error)
        {
            result = defaultValue;
            error = null;

            JsonValue pVal = reqParams != null ? reqParams.Get(key) : null;
            bool paramBool = defaultValue;
            bool hasParam = false;
            if (pVal != null && pVal.Kind != JsonKind.Null)
            {
                if (pVal.Kind != JsonKind.Bool)
                {
                    error = "Parameter '" + key + "' must be a boolean.";
                    return false;
                }
                paramBool = pVal.BoolValue;
                hasParam = true;
            }

            if (hasCli && hasParam && cliVal != paramBool)
            {
                error = "Conflicting parameter '" + key + "' between CLI flag and request envelope.";
                return false;
            }

            result = hasCli ? cliVal : (hasParam ? paramBool : defaultValue);
            return true;
        }

        private static bool MergeArtifactId(ParsedArgs cli, JsonValue reqParams, out string artifactId, out string error)
        {
            string a1, a2;
            if (!MergeOptionalString(cli.HasArtifactId, cli.ArtifactId, reqParams, "id", out a1, out error)
                || !MergeOptionalString(cli.HasArtifactId, cli.ArtifactId, reqParams, "artifactId", out a2, out error))
            {
                artifactId = null;
                return false;
            }
            if (!string.IsNullOrEmpty(a1) && !string.IsNullOrEmpty(a2) && !string.Equals(a1, a2, StringComparison.Ordinal))
            {
                artifactId = null;
                error = "Conflicting 'id' and 'artifactId' parameters.";
                return false;
            }
            artifactId = !string.IsNullOrEmpty(a1) ? a1 : a2;
            if (string.IsNullOrEmpty(artifactId) || artifactId.Trim().Length == 0)
            {
                error = "Missing required parameter 'id' (--id <artifactId>).";
                return false;
            }
            return true;
        }

        private static bool MergeCaptureLabel(ParsedArgs cli, JsonValue reqParams, out string label, out string error)
        {
            string l1, l2;
            if (!MergeOptionalString(cli.HasLabel, cli.Label, reqParams, "label", out l1, out error)
                || !MergeOptionalString(cli.HasLabel, cli.Label, reqParams, "callerLabel", out l2, out error))
            {
                label = null;
                return false;
            }
            if (l1 != null && l2 != null && !string.Equals(l1, l2, StringComparison.Ordinal))
            {
                label = null;
                error = "Conflicting 'label' and 'callerLabel' parameters.";
                return false;
            }
            label = l1 ?? l2;
            return true;
        }

        private static bool MergeCaptureOverwrite(ParsedArgs cli, JsonValue reqParams, out bool overwrite, out string error)
        {
            bool o1, o2;
            if (!MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "overwrite", false, out o1, out error)
                || !MergeOptionalBool(cli.HasOverwrite, cli.Overwrite, reqParams, "allowOverwrite", false, out o2, out error))
            {
                overwrite = false;
                return false;
            }
            if (reqParams.Get("overwrite") != null && reqParams.Get("allowOverwrite") != null && o1 != o2)
            {
                overwrite = false;
                error = "Conflicting 'overwrite' and 'allowOverwrite' parameters.";
                return false;
            }
            overwrite = o1 || o2;
            return true;
        }

        private static bool MergeCaptureTimeout(ParsedArgs cli, JsonValue reqParams, out int timeoutSec, out string error)
        {
            int t1, t2;
            if (!MergeOptionalInt(cli.HasTimeoutSeconds, cli.TimeoutSeconds, reqParams, "timeout", 120, out t1, out error)
                || !MergeOptionalInt(cli.HasTimeoutSeconds, cli.TimeoutSeconds, reqParams, "timeoutSeconds", 120, out t2, out error))
            {
                timeoutSec = 120;
                return false;
            }
            if (reqParams.Get("timeout") != null && reqParams.Get("timeoutSeconds") != null && t1 != t2)
            {
                timeoutSec = 120;
                error = "Conflicting 'timeout' and 'timeoutSeconds' parameters.";
                return false;
            }
            timeoutSec = reqParams.Get("timeoutSeconds") != null && !cli.HasTimeoutSeconds ? t2 : t1;
            return true;
        }

        private static bool IsValidIdentifier(string s, int minLen, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length < minLen || s.Length > maxLen)
            {
                return false;
            }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z')
                    || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9')
                    || c == '.' || c == '_' || c == ':' || c == '-';
                if (!ok)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsValidDottedCommand(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 3 || s.Length > 64)
            {
                return false;
            }
            string[] parts = s.Split('.');
            if (parts.Length < 2)
            {
                return false;
            }
            for (int i = 0; i < parts.Length; i++)
            {
                string seg = parts[i];
                if (seg.Length == 0 || seg[0] < 'a' || seg[0] > 'z')
                {
                    return false;
                }
                for (int j = 1; j < seg.Length; j++)
                {
                    char c = seg[j];
                    if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'))
                    {
                        return false;
                    }
                }
            }
            return true;
        }
    }
}
