using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;
using DisplayShot.Eccentric.Ui;

namespace DisplayShot.EccentricCli
{
    internal static partial class EccentricCliProgram
    {
        sealed class CommandSpec
        {
            public string Id;
            public string State;
            public string Reason;
            public bool NeedsUi;
            public bool ApprovalRequired;
            public string[] Modes;
            public string[] HandoffTypes;
            public CommandHandler Handler;
        }

        sealed class CliContext
        {
            public string AppOverride;
            public string PipeOverride;
            public string ProfileArg;
            public string RequestSessionId;
            public int? TimeoutSeconds;
            public bool GuiProbed;
            public string GuiPath;
            public bool GuiMatch;
            public string GuiReason;
            public Dictionary<string, CommandSpec> Registry;
        }

        delegate CommandEnvelope CommandHandler(string requestId, JsonValue parameters, CliContext ctx);

        static readonly EditionProfile Profile = EditionProfile.Eccentric;

        static void ConfigureUtf8Console()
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
        static int Main(string[] args)
        {
            ConfigureUtf8Console();
            string requestId = null;

            if (IsHelpInvocation(args))
            {
                PrintHelp(args);
                return ExitCodes.Ok;
            }

            try
            {
                CommandEnvelope env = ExecuteArgs(args, out requestId);
                WriteEnvelope(env);
                return env.ExitCode;
            }
            catch (Exception ex)
            {
                CommandEnvelope err = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INTERNAL_ERROR,
                    null,
                    "Unexpected CLI error: " + ex.Message,
                    ExitCodes.InternalError);
                WriteEnvelope(err);
                return err.ExitCode;
            }
        }

        static bool IsHelpInvocation(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return false;
            }
            bool hasJson = false;
            bool hasHelp = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase))
                {
                    hasJson = true;
                }
                else if (string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)
                    || (i == 0 && string.Equals(a, "help", StringComparison.OrdinalIgnoreCase)))
                {
                    hasHelp = true;
                }
            }
            return hasHelp && !hasJson;
        }

        static void PrintHelp(string[] args)
        {
            List<string> tokens = new List<string>();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.IsNullOrEmpty(a) || a.StartsWith("-", StringComparison.Ordinal) || (i == 0 && string.Equals(a, "help", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    tokens.Add(a.ToLowerInvariant());
                }
            }
            string topic = string.Join(" ", tokens.ToArray());

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("DisplayShot.Eccentric.Cli.exe (DisplayShot Eccentric v" + Profile.AppVersion + ", protocol v" + Profile.ProtocolVersion + ")");
            if (topic.StartsWith("image render") || topic.StartsWith("image.render"))
            {
                sb.AppendLine("Usage: DisplayShot.Eccentric.Cli.exe image render --workspace <dir> --input <file> --plan <plan.json> --output <file> [--overwrite] [--json]");
                sb.AppendLine("Kinds: rectangle, oval, line, arrow, brush, text, pixelate, highlight, step, spotlight, redact, blur");
                sb.AppendLine("Minimal plan JSON:");
                sb.AppendLine("  {\"schemaVersion\":\"1.0\",\"coordinateSpace\":\"image-local-physical-pixels\",\"objects\":[{\"id\":\"s1\",\"kind\":\"step\",\"stepNumber\":1,\"geometry\":{\"x\":60,\"y\":40},\"style\":{\"color\":\"#8957E5\"}}]}");
                sb.AppendLine("Notes: text (x,y) is top-left; step (x,y) is center and requires stepNumber; highlight caps extend widthPx/2.");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("image compose") || topic.StartsWith("image.compose"))
            {
                sb.AppendLine("Usage: DisplayShot.Eccentric.Cli.exe image compose --workspace <dir> --inputs <a.png,b.png> --output <out.png> [--layout single|horizontal|vertical|grid] [--columns 2] [--gap 16] [--padding 24] [--rounded 12] [--background displayshot_grape|#1E293B|transparent] [--shadow|--no-shadow] [--spec <spec.json>] [--overwrite] [--json]");
                sb.AppendLine("Minimal spec JSON:");
                sb.AppendLine("  {\"schemaVersion\":\"1.0\",\"layout\":\"horizontal\",\"gapPx\":20,\"padding\":24,\"roundedCornersPx\":12,\"shadow\":true,\"background\":\"displayshot_grape\"}");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("project") || topic.StartsWith("document"))
            {
                sb.AppendLine("Project/Document commands:");
                sb.AppendLine("  project create --workspace <dir> --project <file.dsproj.json> --input <img.png> [--sensitive] [--overwrite]");
                sb.AppendLine("  project info   --workspace <dir> --project <file.dsproj.json>");
                sb.AppendLine("  project apply  --workspace <dir> --project <file.dsproj.json> --expected-revision <int> --ops <ops.json> [--request-id <id>]");
                sb.AppendLine("  project undo|redo --workspace <dir> --project <file.dsproj.json> --expected-revision <int>");
                sb.AppendLine("  project render --workspace <dir> --project <file.dsproj.json> --output <out.png> [--overwrite]");
                sb.AppendLine("  document import|info|apply|undo|redo|render|close --session <id> --document <id> [--pipe <name>] [--profile <dir>]");
                sb.AppendLine("Minimal ops JSON: [{\"op\":\"add\",\"object\":{\"id\":\"r1\",\"kind\":\"rectangle\",\"geometry\":{\"x\":10,\"y\":10,\"width\":80,\"height\":40},\"style\":{\"color\":\"#FF3B30\",\"widthPx\":3}}}]");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("redact"))
            {
                sb.AppendLine("Usage:");
                sb.AppendLine("  redact propose --workspace <dir> --input <img.png> [--pack-dir <ocr_pack>] [--json]");
                sb.AppendLine("  redact apply   --workspace <dir> --input <img.png> --boxes <boxes.json> --output <redacted.png> [--color #000000] [--overwrite] [--json]");
                sb.AppendLine("Minimal boxes JSON: [{\"x\":20,\"y\":40,\"width\":180,\"height\":24}]");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("ocr") || topic.StartsWith("barcode"))
            {
                sb.AppendLine("Offline Recognition commands (auto-discovers packs from DISPLAYSHOT_PACKS_DIR or explicit --pack-dir):");
                sb.AppendLine("  ocr extract   --workspace <dir> --input <img.png> [--pack-dir <dir>] [--lang eng] [--unwrap-pdf] [--output <txt>]");
                sb.AppendLine("  ocr table     --workspace <dir> --input <img.png> [--pack-dir <dir>] [--raw-tsv] [--output <md|tsv>]");
                sb.AppendLine("  ocr formula   --workspace <dir> --input <img.png> [--pack-dir <dir>]");
                sb.AppendLine("  ocr translate --workspace <dir> (--input <img.png> | --text <str>) --from <src> --to <dst> [--pack-dir <ocr>] [--translate-pack-dir <tr_pack>]");
                sb.AppendLine("  barcode decode --workspace <dir> --input <img.png> [--pack-dir <dir>]");
                Console.Out.Write(sb.ToString());
                return;
            }
            if (topic.StartsWith("recording") || topic.StartsWith("capture scroll"))
            {
                sb.AppendLine("Scroll & Motion Media commands:");
                sb.AppendLine("  capture scroll    --workspace <dir> --frames-dir <dir> --output <stitched.png> [--bidirectional] [--overwrite]");
                sb.AppendLine("  recording request --workspace <dir> --frames-dir <dir> --output <out.gif|out.mp4> [--format gif|mp4] [--fps 10] [--pack-dir <media_pack>] [--overwrite]");
                sb.AppendLine("  recording trim    --workspace <dir> --input <in.gif|mp4> --start-ms <int> --end-ms <int> --output <out> [--overwrite]");
                sb.AppendLine("  recording crop    --workspace <dir> --input <in.gif|mp4> --x <int> --y <int> --width <int> --height <int> --output <out> [--overwrite]");
                sb.AppendLine("  recording convert --workspace <dir> --input <in.mp4> --output <out.gif> [--fps 10] [--pack-dir <media_pack>] [--overwrite]");
                Console.Out.Write(sb.ToString());
                return;
            }

            sb.AppendLine("Usage:");
            sb.AppendLine("  DisplayShot.Eccentric.Cli.exe <group> <action> [flags] [--json]");
            sb.AppendLine("  DisplayShot.Eccentric.Cli.exe <group> <action> --help");
            sb.AppendLine("  DisplayShot.Eccentric.Cli.exe --request <envelope.json> [--json]");
            sb.AppendLine();
            sb.AppendLine("Command Groups:");
            sb.AppendLine("  system    version | capabilities | doctor");
            sb.AppendLine("  image     inspect | render | export | compose");
            sb.AppendLine("  color     sample");
            sb.AppendLine("  project   create | info | apply | undo | redo | render | close");
            sb.AppendLine("  artifact  info | retain | release  (--profile auto-derives <profile>/cache)");
            sb.AppendLine("  ocr       extract | table | formula | translate  (uses --pack-dir or DISPLAYSHOT_PACKS_DIR)");
            sb.AppendLine("  barcode   decode");
            sb.AppendLine("  redact    propose | apply");
            sb.AppendLine("  capture   interactive | delay | repeat | monitor | scroll");
            sb.AppendLine("  recording request | status | stop | trim | crop | convert");
            sb.AppendLine("  session   request | status | end  (live named-pipe companion)");
            sb.AppendLine("  document  import | info | apply | undo | redo | render | close");
            sb.AppendLine("  pin       create | list | update | show | hide | close");
            sb.AppendLine("  history   select | open | keep | delete");
            sb.AppendLine("  pointing  status | start");
            sb.AppendLine("  settings  inspect-safe | diagnostics | export | import-preview | appearance");
            sb.AppendLine("  clipboard write-image | write-file | write-path");
            sb.AppendLine("  job       status | wait | cancel");
            sb.AppendLine();
            sb.AppendLine("Run '<group> <action> --help' for flags and minimal JSON payloads, or 'system capabilities --json' for full machine manifest.");
            Console.Out.Write(sb.ToString());
        }

        static void WriteEnvelope(CommandEnvelope env)
        {
            string json = StrictJson.Serialize(env.ToJson(), false);
            Console.Out.Write(json);
            Console.Out.Write('\n');
            Console.Out.Flush();
        }

        static CommandEnvelope ExecuteArgs(string[] args, out string requestId)
        {
            requestId = null;
            if (args == null || args.Length == 0)
            {
                return CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Missing command. Use '--help', 'system capabilities', 'system version', or '--request <file.json>'.",
                    ExitCodes.InvalidArgument);
            }

            List<string> positionals = new List<string>();
            Dictionary<string, string> flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string parseErr;
            if (!ParseCliArguments(args, positionals, flags, out parseErr))
            {
                return CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    parseErr,
                    ExitCodes.InvalidArgument);
            }

            string explicitRequestId;
            if (flags.TryGetValue("request-id", out explicitRequestId) && !string.IsNullOrEmpty(explicitRequestId))
            {
                requestId = explicitRequestId;
            }

            string editionArg;
            if (flags.TryGetValue("edition", out editionArg))
            {
                string edCode;
                string edErr;
                if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, editionArg, out edCode, out edErr))
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.EDITION_MISMATCH,
                        ErrorCodes.EDITION_MISMATCH,
                        edErr,
                        ExitCodes.VersionOrEditionMismatch);
                }
            }

            CliContext ctx = new CliContext();

            string profileArg;
            if (flags.TryGetValue("profile", out profileArg))
            {
                if (string.IsNullOrEmpty(profileArg) || profileArg.Trim().Length == 0)
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        null,
                        "Flag '--profile' requires a non-empty directory path.",
                        ExitCodes.InvalidArgument);
                }
                string resolvedProfile;
                string profErr;
                if (!PathSafety.TryResolveLocalPath(profileArg, out resolvedProfile, out profErr))
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.IO_ERROR,
                        ErrorCodes.PATH_OUT_OF_SCOPE,
                        profErr,
                        ExitCodes.IoError);
                }
                EccentricSettings.SetCurrentProfileRoot(resolvedProfile);
                ctx.ProfileArg = resolvedProfile;
            }

            string flagApp;
            if (flags.TryGetValue("app", out flagApp))
            {
                ctx.AppOverride = flagApp;
            }

            string flagPipe;
            if (flags.TryGetValue("pipe", out flagPipe))
            {
                string pipeErr;
                if (!LocalPipeIpc.IsSafeLocalPipeName(flagPipe, out pipeErr))
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        null,
                        pipeErr,
                        ExitCodes.InvalidArgument);
                }
                ctx.PipeOverride = flagPipe.Trim();
            }

            string flagSession;
            if (flags.TryGetValue("session", out flagSession))
            {
                if (string.IsNullOrEmpty(flagSession) || !IsValidIdentifier(flagSession, 1, 128))
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        null,
                        "Flag '--session' requires a valid identifier matching ^[A-Za-z0-9._:-]+$.",
                        ExitCodes.InvalidArgument);
                }
                ctx.RequestSessionId = flagSession;
            }

            string flagTimeout;
            if (flags.TryGetValue("timeout", out flagTimeout))
            {
                long tVal;
                if (!long.TryParse(flagTimeout, NumberStyles.Integer, CultureInfo.InvariantCulture, out tVal)
                    || tVal < int.MinValue || tVal > int.MaxValue)
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        null,
                        "Flag '--timeout' must be an integer.",
                        ExitCodes.InvalidArgument);
                }
                ctx.TimeoutSeconds = (int)tVal;
            }

            string commandId;
            JsonValue parameters;
            string requestFile;
            if (flags.TryGetValue("request", out requestFile))
            {
                CommandEnvelope reqErr;
                string envSessionId;
                string appFromEnv;
                if (!TryLoadRequestEnvelope(requestFile, flags, out requestId, out commandId, out envSessionId, out parameters, out appFromEnv, out reqErr))
                {
                    return reqErr;
                }
                if (positionals.Count > 0)
                {
                    string posCmd;
                    JsonValue dummyParams;
                    CommandEnvelope posErr;
                    if (!TryBuildPositionalInvocation(positionals, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), out posCmd, out dummyParams, out posErr))
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INVALID_ARGUMENT,
                            ErrorCodes.SCHEMA_VALIDATION_FAILED,
                            "Positional tokens with '--request' did not match a valid command (omit positional tokens or match envelope command '" + commandId + "').",
                            ExitCodes.InvalidArgument);
                    }
                    if (!string.Equals(posCmd, commandId, StringComparison.Ordinal))
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INVALID_ARGUMENT,
                            ErrorCodes.SCHEMA_VALIDATION_FAILED,
                            "Conflicting command: positional verb '" + posCmd + "' differs from request envelope command '" + commandId + "'.",
                            ExitCodes.InvalidArgument);
                    }
                }
                if (string.IsNullOrEmpty(ctx.AppOverride) && !string.IsNullOrEmpty(appFromEnv))
                {
                    ctx.AppOverride = appFromEnv;
                }
                if (!string.IsNullOrEmpty(envSessionId))
                {
                    if (!string.IsNullOrEmpty(ctx.RequestSessionId) && !string.Equals(ctx.RequestSessionId, envSessionId, StringComparison.Ordinal))
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INVALID_ARGUMENT,
                            ErrorCodes.SCHEMA_VALIDATION_FAILED,
                            "Conflicting sessionId: CLI '--session' differs from request envelope 'sessionId'.",
                            ExitCodes.InvalidArgument);
                    }
                    ctx.RequestSessionId = envSessionId;
                }
                if (!string.IsNullOrEmpty(explicitRequestId) && !string.Equals(explicitRequestId, requestId, StringComparison.Ordinal))
                {
                    return CommandEnvelope.Error(
                        explicitRequestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.SCHEMA_VALIDATION_FAILED,
                        "Conflicting requestId: CLI '--request-id' differs from request envelope 'requestId'.",
                        ExitCodes.InvalidArgument);
                }
                if (ctx.TimeoutSeconds.HasValue && parameters.Get("timeoutSeconds") == null)
                {
                    parameters.Set("timeoutSeconds", JsonValue.FromInt(ctx.TimeoutSeconds.Value));
                }
            }
            else
            {
                CommandEnvelope posErr;
                if (!TryBuildPositionalInvocation(positionals, flags, out commandId, out parameters, out posErr))
                {
                    return posErr;
                }
                if (string.IsNullOrEmpty(requestId))
                {
                    requestId = "cli_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                }
            }

            // P1-06: When explicit --profile is provided without --cache-root, auto-derive <profile>/cache
            if (!string.IsNullOrEmpty(ctx.ProfileArg) && parameters.Get("cacheRoot") == null)
            {
                bool needsDefaultCache = commandId == "artifact.info"
                    || commandId == "artifact.retain"
                    || commandId == "artifact.release"
                    || ((commandId == "image.export" || commandId == "image.render" || commandId == "redact.apply")
                        && parameters.Get("output") == null
                        && parameters.Get("outputDir") == null
                        && string.IsNullOrEmpty(ctx.RequestSessionId)
                        && parameters.Get("documentId") == null);
                if (needsDefaultCache)
                {
                    parameters.Set("cacheRoot", JsonValue.FromString(Path.Combine(ctx.ProfileArg, "cache")));
                }
            }

            bool needsGuiProbe = commandId == "system.capabilities" || commandId.StartsWith("capture.", StringComparison.Ordinal);
            Dictionary<string, CommandSpec> registry = BuildCommandRegistry(ctx, needsGuiProbe);
            ctx.Registry = registry;
            CommandSpec spec;
            if (!registry.TryGetValue(commandId, out spec))
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.UNKNOWN_COMMAND,
                    "Unknown command '" + commandId + "'. Run '--help' or 'system capabilities' for supported commands.",
                    ExitCodes.InvalidArgument);
            }

            if (spec.State == CapabilityStates.BlockedUnimplemented)
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    "blocked_unimplemented",
                    spec.Reason,
                    ExitCodes.UnsupportedFeature);
            }

            return spec.Handler(requestId, parameters, ctx);
        }

        static bool ParseCliArguments(
            string[] args,
            List<string> positionals,
            Dictionary<string, string> flags,
            out string error)
        {
            HashSet<string> booleanFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "json", "help", "overwrite", "allow-overwrite", "sensitive", "strip-metadata", "verify-source", "no-verify-source",
                "allow-refresh", "follow", "click-through", "allow-delete-kept",
                "include-local-paths", "allow-local-paths", "unwrap-pdf", "raw-tsv", "auto-scroll", "click-indicators",
                "bidirectional", "shadow", "no-shadow"
            };
            HashSet<string> valueFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "edition", "request", "request-id", "profile", "app", "pipe", "workspace", "cache-root",
                "input", "inputs", "plan", "spec", "output", "output-dir", "template", "sequence", "format", "quality",
                "ttl-minutes", "x", "y", "width", "height", "project", "source", "expected-revision",
                "operations", "ops", "boxes", "color", "artifact-id", "id", "delay", "monitor", "timeout",
                "caller", "label", "quote", "session", "document", "revision", "minutes", "max-refreshes",
                "max-pins", "max-side", "pin", "text", "opacity", "zoom", "ids", "job",
                "layout", "columns", "gap", "rounded", "padding", "background", "aspect", "watermark", "scale",
                "axis", "frames", "frames-dir", "pack-dir", "translate-pack-dir", "from", "to", "lang", "mode", "fps", "start-ms", "end-ms",
                "max-width", "duration", "max-colors"
            };

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrEmpty(arg))
                {
                    continue;
                }

                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    string body = arg.Substring(2);
                    if (body.Length == 0)
                    {
                        error = "Empty flag '--' is not supported.";
                        return false;
                    }

                    int eq = body.IndexOf('=');
                    string name = eq >= 0 ? body.Substring(0, eq) : body;
                    string inlineVal = eq >= 0 ? body.Substring(eq + 1) : null;

                    if (booleanFlags.Contains(name))
                    {
                        if (flags.ContainsKey(name))
                        {
                            error = "Duplicate CLI flag '--" + name + "'.";
                            return false;
                        }
                        if (inlineVal != null)
                        {
                            if (!string.Equals(inlineVal, "true", StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(inlineVal, "false", StringComparison.OrdinalIgnoreCase))
                            {
                                error = "Boolean flag '--" + name + "' must be 'true' or 'false'.";
                                return false;
                            }
                            flags[name] = inlineVal.ToLowerInvariant();
                        }
                        else if (string.Equals(name, "click-through", StringComparison.OrdinalIgnoreCase)
                            && i + 1 < args.Length
                            && (string.Equals(args[i + 1], "true", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(args[i + 1], "false", StringComparison.OrdinalIgnoreCase)))
                        {
                            flags[name] = args[++i].ToLowerInvariant();
                        }
                        else
                        {
                            flags[name] = "true";
                        }
                        continue;
                    }

                    if (!valueFlags.Contains(name))
                    {
                        error = "Unknown CLI flag '--" + name + "'.";
                        return false;
                    }

                    string val = inlineVal;
                    if (val == null)
                    {
                        if (i + 1 >= args.Length)
                        {
                            error = "Flag '--" + name + "' requires a value.";
                            return false;
                        }
                        val = args[++i];
                    }

                    if (flags.ContainsKey(name))
                    {
                        error = "Duplicate CLI flag '--" + name + "'.";
                        return false;
                    }
                    flags[name] = val;
                }
                else
                {
                    positionals.Add(arg);
                }
            }

            error = null;
            return true;
        }

        static bool TryLoadRequestEnvelope(
            string requestFile,
            Dictionary<string, string> cliFlags,
            out string requestId,
            out string commandId,
            out string sessionId,
            out JsonValue parameters,
            out string appOverride,
            out CommandEnvelope errorEnvelope)
        {
            requestId = null;
            commandId = null;
            sessionId = null;
            parameters = null;
            appOverride = cliFlags.ContainsKey("app") ? cliFlags["app"] : null;
            errorEnvelope = null;

            string fullPath;
            string pathErr;
            if (!PathSafety.TryResolveLocalPath(requestFile, out fullPath, out pathErr))
            {
                errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, pathErr, ExitCodes.IoError);
                return false;
            }

            if (!File.Exists(fullPath))
            {
                errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.IO_ERROR, null, "Request file does not exist: " + fullPath, ExitCodes.IoError);
                return false;
            }

            string text;
            try
            {
                FileInfo fi = new FileInfo(fullPath);
                if (fi.Length > ResourceBudgets.MaxRequestBytes)
                {
                    errorEnvelope = CommandEnvelope.Error(
                        null,
                        Profile,
                        ErrorCodes.LIMIT_EXCEEDED,
                        null,
                        "Request JSON exceeds maximum allowed " + ResourceBudgets.MaxRequestBytes.ToString(CultureInfo.InvariantCulture) + " bytes.",
                        ExitCodes.LimitExceeded);
                    return false;
                }
                text = File.ReadAllText(fullPath, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.IO_ERROR, null, "Unable to read request file '" + fullPath + "': " + ex.Message, ExitCodes.IoError);
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(text, ResourceBudgets.MaxRequestBytes, ResourceBudgets.MaxJsonDepth);
            }
            catch (JsonValidationException ex)
            {
                string c = string.IsNullOrEmpty(ex.ErrorCode) ? ErrorCodes.INVALID_ARGUMENT : ex.ErrorCode;
                errorEnvelope = CommandEnvelope.Error(null, Profile, c, ex.Subcode, ex.Message, ExitCodes.FromErrorCode(c));
                return false;
            }

            if (root.Kind != JsonKind.Object)
            {
                errorEnvelope = CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Request envelope root must be a JSON object.",
                    ExitCodes.InvalidArgument);
                return false;
            }

            for (int i = 0; i < root.Keys.Count; i++)
            {
                string k = root.Keys[i];
                if (k != "schemaVersion" && k != "requestId" && k != "command" && k != "sessionId" && k != "parameters")
                {
                    errorEnvelope = CommandEnvelope.Error(
                        null,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.SCHEMA_VALIDATION_FAILED,
                        "Unknown property '" + k + "' in request envelope.",
                        ExitCodes.InvalidArgument);
                    return false;
                }
            }

            JsonValue reqIdVal = root.Get("requestId");
            if (reqIdVal == null || reqIdVal.Kind != JsonKind.String || !IsValidIdentifier(reqIdVal.StringValue, 1, 128))
            {
                errorEnvelope = CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Request envelope requires valid 'requestId' matching ^[A-Za-z0-9._:-]+$.",
                    ExitCodes.InvalidArgument);
                return false;
            }
            requestId = reqIdVal.StringValue;

            JsonValue svVal = root.Get("schemaVersion");
            if (svVal == null || svVal.Kind != JsonKind.String)
            {
                errorEnvelope = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Request envelope requires string 'schemaVersion'.",
                    ExitCodes.InvalidArgument);
                return false;
            }
            if (!string.Equals(svVal.StringValue, "1.0", StringComparison.Ordinal))
            {
                errorEnvelope = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.VERSION_MISMATCH,
                    ErrorCodes.VERSION_MISMATCH,
                    "Unsupported request envelope schemaVersion '" + svVal.StringValue + "'. Expected '1.0'.",
                    ExitCodes.VersionOrEditionMismatch);
                return false;
            }

            JsonValue cmdVal = root.Get("command");
            if (cmdVal == null || cmdVal.Kind != JsonKind.String || !IsValidDottedCommand(cmdVal.StringValue))
            {
                errorEnvelope = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Request envelope requires valid dotted 'command'.",
                    ExitCodes.InvalidArgument);
                return false;
            }
            commandId = cmdVal.StringValue;

            JsonValue sessVal = root.Get("sessionId");
            if (sessVal != null && sessVal.Kind != JsonKind.Null)
            {
                if (sessVal.Kind != JsonKind.String || !IsValidIdentifier(sessVal.StringValue, 1, 128))
                {
                    errorEnvelope = CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.SCHEMA_VALIDATION_FAILED,
                        "Request envelope 'sessionId' must match ^[A-Za-z0-9._:-]+$.",
                        ExitCodes.InvalidArgument);
                    return false;
                }
                sessionId = sessVal.StringValue;
            }

            JsonValue paramVal = root.Get("parameters");
            if (paramVal == null)
            {
                parameters = JsonValue.Object();
            }
            else if (paramVal.Kind != JsonKind.Object)
            {
                errorEnvelope = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "Request envelope 'parameters' must be a JSON object.",
                    ExitCodes.InvalidArgument);
                return false;
            }
            else
            {
                parameters = paramVal;
            }

            string paramApp;
            string paramAppErr;
            if (TryGetOptionalString(parameters, "app", out paramApp, out paramAppErr))
            {
                if (string.IsNullOrEmpty(appOverride) && !string.IsNullOrEmpty(paramApp))
                {
                    appOverride = paramApp;
                }
            }
            else
            {
                errorEnvelope = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, paramAppErr, ExitCodes.InvalidArgument);
                return false;
            }

            if (cliFlags.ContainsKey("workspace") && parameters.Get("workspace") == null)
            {
                parameters.Set("workspace", JsonValue.FromString(cliFlags["workspace"]));
            }
            if (cliFlags.ContainsKey("cache-root") && parameters.Get("cacheRoot") == null)
            {
                parameters.Set("cacheRoot", JsonValue.FromString(cliFlags["cache-root"]));
            }

            return true;
        }

        static bool TryBuildPositionalInvocation(
            List<string> positionals,
            Dictionary<string, string> flags,
            out string commandId,
            out JsonValue parameters,
            out CommandEnvelope errorEnvelope)
        {
            commandId = null;
            parameters = JsonValue.Object();
            errorEnvelope = null;

            if (positionals.Count == 0)
            {
                errorEnvelope = CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.SCHEMA_VALIDATION_FAILED,
                    "No command specified.",
                    ExitCodes.InvalidArgument);
                return false;
            }

            string first = positionals[0].ToLowerInvariant();
            if (positionals.Count == 1)
            {
                if (first == "version" || first == "capabilities" || first == "doctor")
                {
                    commandId = "system." + first;
                }
                else if (first.IndexOf('.') > 0)
                {
                    commandId = first;
                }
                else
                {
                    errorEnvelope = CommandEnvelope.Error(
                        null,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        ErrorCodes.UNKNOWN_COMMAND,
                        "Incomplete or unknown command '" + positionals[0] + "'.",
                        ExitCodes.InvalidArgument);
                    return false;
                }
            }
            else if (positionals.Count == 2)
            {
                string verb = NormalizeVerbToken(positionals[0]);
                string action = NormalizeActionToken(positionals[1]);
                commandId = verb + "." + action;
            }
            else
            {
                errorEnvelope = CommandEnvelope.Error(
                    null,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    ErrorCodes.UNKNOWN_COMMAND,
                    "Unexpected extra positional arguments.",
                    ExitCodes.InvalidArgument);
                return false;
            }

            // Convert CLI flags to canonical parameter properties
            foreach (KeyValuePair<string, string> kv in flags)
            {
                string k = kv.Key.ToLowerInvariant();
                string v = kv.Value;

                if (k == "json" || k == "edition" || k == "request" || k == "request-id" || k == "profile" || k == "pipe" || k == "app" || k == "session")
                {
                    continue;
                }

                if (k == "overwrite" || k == "allow-overwrite")
                {
                    parameters.Set("allowOverwrite", JsonValue.FromBool(v == "true"));
                }
                else if (k == "sensitive")
                {
                    parameters.Set("sensitive", JsonValue.FromBool(v == "true"));
                }
                else if (k == "strip-metadata")
                {
                    parameters.Set("stripMetadata", JsonValue.FromBool(v == "true"));
                }
                else if (k == "verify-source")
                {
                    parameters.Set("verifySource", JsonValue.FromBool(v == "true"));
                }
                else if (k == "no-verify-source")
                {
                    parameters.Set("verifySource", JsonValue.FromBool(false));
                }
                else if (k == "allow-refresh")
                {
                    parameters.Set("allowScopedRefresh", JsonValue.FromBool(v == "true"));
                }
                else if (k == "follow")
                {
                    parameters.Set("follow", JsonValue.FromBool(v == "true"));
                }
                else if (k == "click-through")
                {
                    parameters.Set("clickThrough", JsonValue.FromBool(v == "true"));
                }
                else if (k == "allow-delete-kept")
                {
                    parameters.Set("allowDeleteKept", JsonValue.FromBool(v == "true"));
                }
                else if (k == "include-local-paths")
                {
                    parameters.Set("includeLocalPaths", JsonValue.FromBool(v == "true"));
                }
                else if (k == "allow-local-paths")
                {
                    parameters.Set("allowLocalPaths", JsonValue.FromBool(v == "true"));
                }
                else if (k == "unwrap-pdf")
                {
                    parameters.Set("unwrapPdf", JsonValue.FromBool(v == "true"));
                }
                else if (k == "raw-tsv")
                {
                    parameters.Set("rawTsv", JsonValue.FromBool(v == "true"));
                }
                else if (k == "auto-scroll")
                {
                    parameters.Set("autoScroll", JsonValue.FromBool(v == "true"));
                }
                else if (k == "click-indicators")
                {
                    parameters.Set("clickIndicators", JsonValue.FromBool(v == "true"));
                }
                else if (k == "bidirectional")
                {
                    parameters.Set("bidirectional", JsonValue.FromBool(v == "true"));
                }
                else if (k == "shadow")
                {
                    parameters.Set("shadow", JsonValue.FromBool(v == "true"));
                }
                else if (k == "no-shadow")
                {
                    parameters.Set("shadow", JsonValue.FromBool(false));
                }
                else if (k == "cache-root")
                {
                    parameters.Set("cacheRoot", JsonValue.FromString(v));
                }
                else if (k == "output-dir")
                {
                    parameters.Set("outputDir", JsonValue.FromString(v));
                }
                else if (k == "frames-dir")
                {
                    parameters.Set("framesDir", JsonValue.FromString(v));
                }
                else if (k == "pack-dir")
                {
                    parameters.Set("packDir", JsonValue.FromString(v));
                }
                else if (k == "translate-pack-dir")
                {
                    parameters.Set("translatePackDir", JsonValue.FromString(v));
                }
                else if (k == "template")
                {
                    parameters.Set("filenameTemplate", JsonValue.FromString(v));
                }
                else if (k == "expected-revision")
                {
                    long rev;
                    if (!long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out rev))
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--expected-revision' must be an integer.", ExitCodes.InvalidArgument);
                        return false;
                    }
                    parameters.Set("expectedRevision", JsonValue.FromInt(rev));
                }
                else if (k == "sequence" || k == "quality" || k == "ttl-minutes" || k == "x" || k == "y"
                    || k == "width" || k == "height" || k == "delay" || k == "monitor" || k == "timeout"
                    || k == "revision" || k == "minutes" || k == "max-refreshes" || k == "max-pins" || k == "max-side"
                    || k == "columns" || k == "gap" || k == "rounded" || k == "padding"
                    || k == "fps" || k == "start-ms" || k == "end-ms" || k == "max-width" || k == "duration" || k == "max-colors")
                {
                    long num;
                    if (!long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out num))
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--" + k + "' must be an integer.", ExitCodes.InvalidArgument);
                        return false;
                    }
                    string targetKey = k;
                    if (k == "ttl-minutes") targetKey = "ttlMinutes";
                    else if (k == "delay") targetKey = "delaySeconds";
                    else if (k == "monitor") targetKey = "monitorIndex";
                    else if (k == "timeout") targetKey = "timeoutSeconds";
                    else if (k == "minutes") targetKey = "requestedMinutes";
                    else if (k == "max-refreshes") targetKey = "requestedMaxRefreshes";
                    else if (k == "max-pins") targetKey = "requestedMaxPins";
                    else if (k == "max-side") targetKey = "maxSide";
                    else if (k == "start-ms") targetKey = "startMs";
                    else if (k == "end-ms") targetKey = "endMs";
                    else if (k == "max-width") targetKey = "maxWidth";
                    else if (k == "max-colors") targetKey = "maxColors";
                    parameters.Set(targetKey, JsonValue.FromInt(num));
                }
                else if (k == "opacity" || k == "zoom" || k == "scale")
                {
                    double dbl;
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out dbl)
                        || double.IsNaN(dbl)
                        || double.IsInfinity(dbl))
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--" + k + "' must be a finite number.", ExitCodes.InvalidArgument);
                        return false;
                    }
                    parameters.Set(k, JsonValue.FromDouble(dbl));
                }
                else if (k == "artifact-id")
                {
                    parameters.Set("artifactId", JsonValue.FromString(v));
                }
                else if (k == "id")
                {
                    parameters.Set("id", JsonValue.FromString(v));
                }
                else if (k == "document")
                {
                    parameters.Set("documentId", JsonValue.FromString(v));
                }
                else if (k == "pin")
                {
                    parameters.Set("pinId", JsonValue.FromString(v));
                }
                else if (k == "job")
                {
                    parameters.Set("jobId", JsonValue.FromString(v));
                }
                else if (k == "operations" || k == "ops")
                {
                    if (parameters.Get("operationsPath") != null)
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Duplicate CLI operations flag ('--ops' / '--operations').", ExitCodes.InvalidArgument);
                        return false;
                    }
                    parameters.Set("operationsPath", JsonValue.FromString(v));
                }
                else if (k == "boxes")
                {
                    parameters.Set("boxesPath", JsonValue.FromString(v));
                }
                else if (k == "caller" || k == "label")
                {
                    if (parameters.Get("callerLabel") != null)
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Duplicate CLI caller/label flag ('--label' / '--caller').", ExitCodes.InvalidArgument);
                        return false;
                    }
                    parameters.Set("callerLabel", JsonValue.FromString(v));
                }
                else if (k == "ids")
                {
                    JsonValue idsArr = JsonValue.Array();
                    string[] parts = v.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int idx = 0; idx < parts.Length; idx++)
                    {
                        string item = parts[idx].Trim();
                        if (item.Length > 0)
                        {
                            idsArr.Add(JsonValue.FromString(item));
                        }
                    }
                    if (idsArr.ArrayValue.Count == 0)
                    {
                        errorEnvelope = CommandEnvelope.Error(null, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--ids' requires at least one non-empty entry ID.", ExitCodes.InvalidArgument);
                        return false;
                    }
                    parameters.Set("ids", idsArr);
                }
                else if (k == "quote")
                {
                    parameters.Set("quote", JsonValue.FromString(v));
                }
                else
                {
                    parameters.Set(k, JsonValue.FromString(v));
                }
            }

            return true;
        }

        static string NormalizeVerbToken(string token)
        {
            return token.Trim().ToLowerInvariant().Replace('-', '_');
        }

        static string NormalizeActionToken(string token)
        {
            return token.Trim().ToLowerInvariant().Replace('-', '_');
        }

        // ------------------------------------------------------------------------------------------
        // Unified Command Registry (Single source of truth for discovery + runtime)

        static readonly string[] ModesStateless = { "stateless_file" };
        static readonly string[] ModesSavedProject = { "saved_project" };
        static readonly string[] ModesLive = { "live_session" };
        static readonly string[] ModesOneShot = { "one_shot_interactive" };
        static readonly string[] ModesStatelessOrLive = { "stateless_file", "live_session" };
        static readonly string[] ModesStatelessOrOneShot = { "stateless_file", "one_shot_interactive" };

        static readonly string[] HandoffMeta = { "metadata_only" };
        static readonly string[] HandoffNone = { "none" };
        static readonly string[] HandoffExport = { "user_export" };
        static readonly string[] HandoffLeaseOrExport = { "file_lease", "user_export" };
        static readonly string[] HandoffExportOrLease = { "user_export", "file_lease" };
        static readonly string[] HandoffProject = { "project_manifest" };
        static readonly string[] HandoffMetaOrExport = { "metadata_only", "user_export" };
        static readonly string[] HandoffContent = { "explicit_content" };
        static readonly string[] HandoffContentOrExport = { "explicit_content", "user_export" };

        static Dictionary<string, CommandSpec> BuildCommandRegistry(CliContext ctx, bool probeGui)
        {
            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            string guiPath = null;
            bool guiMatch = false;
            string guiReason = null;
            if (probeGui)
            {
                if (ctx != null && ctx.GuiProbed)
                {
                    guiPath = ctx.GuiPath;
                    guiMatch = ctx.GuiMatch;
                    guiReason = ctx.GuiReason;
                }
                else
                {
                    ProbeGuiBinary(ctx != null ? ctx.AppOverride : null, out guiPath, out guiMatch, out guiReason);
                    if (ctx != null)
                    {
                        ctx.GuiProbed = true;
                        ctx.GuiPath = guiPath;
                        ctx.GuiMatch = guiMatch;
                        ctx.GuiReason = guiReason;
                    }
                }
            }

            string captureState = !isWin
                ? CapabilityStates.UnavailableOnThisHost
                : (guiMatch ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost);
            string captureReason = !isWin
                ? "Interactive Windows desktop capture requires a Windows host."
                : (guiMatch ? null : guiReason);

            string clipState = isWin ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost;
            string clipReason = isWin ? null : "Windows STA clipboard is unavailable on non-Windows hosts.";

            Dictionary<string, CommandSpec> reg = new Dictionary<string, CommandSpec>(72, StringComparer.Ordinal);

            // System
            Register(reg, "system.version", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSystemVersion);
            Register(reg, "system.capabilities", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSystemCapabilities);
            Register(reg, "system.doctor", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSystemDoctor);

            // Image & Color
            Register(reg, "image.inspect", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleImageInspect);
            Register(reg, "image.render", CapabilityStates.Available, null, false, false, ModesStateless, HandoffLeaseOrExport, HandleImageRender);
            Register(reg, "image.export", CapabilityStates.Available, null, false, false, ModesStatelessOrLive, HandoffLeaseOrExport, HandleImageExport);
            Register(reg, "color.sample", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleColorSample);

            // Projects
            Register(reg, "project.create", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffProject, HandleProjectCreate);
            Register(reg, "project.info", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffMeta, HandleProjectInfo);
            Register(reg, "project.apply", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffProject, HandleProjectApply);
            Register(reg, "project.undo", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffProject, HandleProjectUndo);
            Register(reg, "project.redo", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffProject, HandleProjectRedo);
            Register(reg, "project.render", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffLeaseOrExport, HandleProjectRender);
            Register(reg, "project.close", CapabilityStates.Available, null, false, false, ModesSavedProject, HandoffNone, HandleProjectClose);

            // Artifacts
            Register(reg, "artifact.info", CapabilityStates.Available, null, false, false, ModesStatelessOrOneShot, HandoffMeta, HandleArtifactInfo);
            Register(reg, "artifact.retain", CapabilityStates.Available, null, false, false, ModesStatelessOrOneShot, HandoffExport, HandleArtifactRetain);
            Register(reg, "artifact.release", CapabilityStates.Available, null, false, false, ModesStatelessOrOneShot, HandoffNone, HandleArtifactRelease);

            // Capture (M2)
            Register(reg, "capture.interactive", captureState, captureReason, true, true, ModesOneShot, HandoffLeaseOrExport,
                delegate(string reqId, JsonValue p, CliContext c) { return HandleCapture(reqId, "interactive", p, c); });
            Register(reg, "capture.delay", captureState, captureReason, true, true, ModesOneShot, HandoffLeaseOrExport,
                delegate(string reqId, JsonValue p, CliContext c) { return HandleCapture(reqId, "delay", p, c); });
            Register(reg, "capture.repeat", captureState, captureReason, true, true, ModesOneShot, HandoffLeaseOrExport,
                delegate(string reqId, JsonValue p, CliContext c) { return HandleCapture(reqId, "repeat", p, c); });
            Register(reg, "capture.monitor", captureState, captureReason, true, true, ModesOneShot, HandoffLeaseOrExport,
                delegate(string reqId, JsonValue p, CliContext c) { return HandleCapture(reqId, "monitor", p, c); });

            // Clipboard (M2)
            Register(reg, "clipboard.write_image", clipState, clipReason, false, false, ModesStateless, new string[] { "clipboard_image" }, HandleClipboardWriteImage);
            Register(reg, "clipboard.write_file", clipState, clipReason, false, false, ModesStateless, new string[] { "clipboard_file", "file_lease" }, HandleClipboardWriteFile);
            Register(reg, "clipboard.write_path", clipState, clipReason, false, false, ModesStateless, new string[] { "clipboard_path", "file_lease" }, HandleClipboardWritePath);

            // Safe settings read-only (M2)
            Register(reg, "settings.inspect_safe", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSettingsInspectSafe);

            // Stateless Redaction (M3)
            Register(reg, "redact.apply", CapabilityStates.Available, null, false, false, ModesStateless, HandoffLeaseOrExport, HandleRedactApply);

            // Live Sessions, Documents, Pins, History, Jobs (M3 IPC)
            Register(reg, "session.request", CapabilityStates.Available, null, true, true, ModesLive, HandoffMeta, HandleSessionRequest);
            Register(reg, "session.status", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleSessionStatus);
            Register(reg, "session.end", CapabilityStates.Available, null, false, false, ModesLive, HandoffNone, HandleSessionEnd);

            Register(reg, "document.import", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleDocumentImport);
            Register(reg, "document.info", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleDocumentInfo);
            Register(reg, "document.apply", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleDocumentApply);
            Register(reg, "document.undo", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleDocumentUndo);
            Register(reg, "document.redo", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleDocumentRedo);
            Register(reg, "document.render", CapabilityStates.Available, null, false, false, ModesLive, HandoffLeaseOrExport, HandleDocumentRender);
            Register(reg, "document.close", CapabilityStates.Available, null, false, false, ModesLive, HandoffNone, HandleDocumentClose);

            Register(reg, "pin.create", CapabilityStates.Available, null, true, false, ModesLive, HandoffMeta, HandlePinCreate);
            Register(reg, "pin.list", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandlePinList);
            Register(reg, "pin.update", CapabilityStates.Available, null, true, false, ModesLive, HandoffMeta, HandlePinUpdate);
            Register(reg, "pin.show", CapabilityStates.Available, null, true, false, ModesLive, HandoffMeta, HandlePinShow);
            Register(reg, "pin.hide", CapabilityStates.Available, null, true, false, ModesLive, HandoffMeta, HandlePinHide);
            Register(reg, "pin.close", CapabilityStates.Available, null, true, false, ModesLive, HandoffNone, HandlePinClose);

            Register(reg, "history.select", CapabilityStates.Available, null, true, true, ModesLive, HandoffMeta, HandleHistorySelect);
            Register(reg, "history.open", CapabilityStates.Available, null, true, true, ModesLive, HandoffMeta, HandleHistoryOpen);
            Register(reg, "history.keep", CapabilityStates.Available, null, true, true, ModesLive, HandoffMeta, HandleHistoryKeep);
            Register(reg, "history.delete", CapabilityStates.Available, null, true, true, ModesLive, HandoffNone, HandleHistoryDelete);

            Register(reg, "job.status", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleJobStatus);
            Register(reg, "job.wait", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleJobWait);
            Register(reg, "job.cancel", CapabilityStates.Available, null, false, false, ModesLive, HandoffNone, HandleJobCancel);

            RegisterM4Commands(reg);
            RegisterM5Commands(reg);
            RegisterM6Commands(reg);
            RegisterM7Commands(reg);
            RegisterP3Commands(reg);

            return reg;
        }

        static void Register(
            Dictionary<string, CommandSpec> reg,
            string id,
            string state,
            string reason,
            bool needsUi,
            bool approvalRequired,
            string[] modes,
            string[] handoffTypes,
            CommandHandler handler)
        {
            CommandSpec s = new CommandSpec();
            s.Id = id;
            s.State = state;
            s.Reason = reason;
            s.NeedsUi = needsUi;
            s.ApprovalRequired = approvalRequired;
            s.Modes = modes;
            s.HandoffTypes = handoffTypes;
            s.Handler = handler;
            reg[id] = s;
        }

        // ------------------------------------------------------------------------------------------
        // System Handlers

        static CommandEnvelope HandleSystemVersion(string requestId, JsonValue parameters, CliContext ctx)
        {
            JsonValue data = JsonValue.Object();
            data.Set("edition", JsonValue.FromString(Profile.Id));
            data.Set("displayName", JsonValue.FromString(Profile.DisplayName));
            data.Set("appVersion", JsonValue.FromString(Profile.AppVersion));
            data.Set("protocolVersion", JsonValue.FromString(Profile.ProtocolVersion));

            JsonValue proto = JsonValue.Object();
            proto.Set("major", JsonValue.FromInt(Profile.ProtocolMajor));
            proto.Set("minor", JsonValue.FromInt(Profile.ProtocolMinor));
            data.Set("protocol", proto);

            data.Set("cliExe", JsonValue.FromString(Profile.CliExeName));
            data.Set("guiExe", JsonValue.FromString(Profile.ExeName));
            data.Set("targetArch", JsonValue.FromString("anycpu"));
            data.Set("platform", JsonValue.FromString(Environment.OSVersion.Platform.ToString()));
            data.Set("isWindows", JsonValue.FromBool(CooperativeCaptureLease.IsWindowsPlatform()));
            return CommandEnvelope.Success(requestId, Profile, "Version information retrieved.", data);
        }

        static CommandEnvelope HandleSystemCapabilities(string requestId, JsonValue parameters, CliContext ctx)
        {
            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            string guiPath;
            bool guiMatch;
            string guiReason;
            if (ctx != null && ctx.GuiProbed)
            {
                guiPath = ctx.GuiPath;
                guiMatch = ctx.GuiMatch;
                guiReason = ctx.GuiReason;
            }
            else
            {
                ProbeGuiBinary(ctx != null ? ctx.AppOverride : null, out guiPath, out guiMatch, out guiReason);
                if (ctx != null)
                {
                    ctx.GuiProbed = true;
                    ctx.GuiPath = guiPath;
                    ctx.GuiMatch = guiMatch;
                    ctx.GuiReason = guiReason;
                }
            }

            string selfSha = TryGetSelfSha256();

            JsonValue data = JsonValue.Object();
            data.Set("schemaVersion", JsonValue.FromString("1.0"));

            JsonValue proto = JsonValue.Object();
            proto.Set("major", JsonValue.FromInt(Profile.ProtocolMajor));
            proto.Set("minor", JsonValue.FromInt(Profile.ProtocolMinor));
            data.Set("protocol", proto);

            data.Set("edition", JsonValue.FromString(Profile.Id));

            JsonValue buildId = JsonValue.Object();
            buildId.Set("edition", JsonValue.FromString(Profile.Id));
            buildId.Set("appVersion", JsonValue.FromString(Profile.AppVersion));
            buildId.Set("targetArch", JsonValue.FromString("anycpu"));
            buildId.Set("commit", JsonValue.Null());
            buildId.Set("binarySha256", selfSha != null ? JsonValue.FromString(selfSha) : JsonValue.Null());
            buildId.Set("guiMatch", JsonValue.FromBool(guiMatch));
            buildId.Set("guiPath", guiMatch && !string.IsNullOrEmpty(guiPath) ? JsonValue.FromString(guiPath) : JsonValue.Null());
            data.Set("buildIdentity", buildId);

            string explicitPackDir = null;
            if (parameters != null && parameters.Kind == JsonKind.Object)
            {
                JsonValue pdVal = parameters.Get("packDir");
                if (pdVal != null && pdVal.Kind == JsonKind.String && pdVal.StringValue.Trim().Length > 0)
                {
                    explicitPackDir = pdVal.StringValue.Trim();
                }
            }

            OfflinePackManifest ocrManifest;
            bool hasOcr = OfflineProviderPack.IsCapabilityProvisioned(explicitPackDir, "ocr_text", out ocrManifest);
            OfflinePackManifest formulaManifest;
            bool hasDedicatedFormula = OfflineProviderPack.IsCapabilityProvisioned(explicitPackDir, "ocr_formula", out formulaManifest);
            bool hasFormula = hasDedicatedFormula || hasOcr;
            OfflinePackManifest barcodeManifest;
            bool hasBarcode = OfflineProviderPack.IsCapabilityProvisioned(explicitPackDir, "barcode", out barcodeManifest);
            OfflinePackManifest translateManifest;
            bool hasTranslate = OfflineProviderPack.IsCapabilityProvisioned(explicitPackDir, "translate", out translateManifest);
            string resolvedMediaPack = OfflineProviderPack.ResolvePackDir(explicitPackDir, "media_mp4");
            MediaCapabilityProbe mediaCap = RecordingEngine.ProbeCapabilities(resolvedMediaPack);
            bool hasMp4 = mediaCap.MediaFoundationPresent || mediaCap.VettedMediaPackAvailable;

            Dictionary<string, CommandSpec> reg = (ctx != null && ctx.Registry != null)
                ? ctx.Registry
                : BuildCommandRegistry(ctx, true);
            List<string> cmdIds = new List<string>(reg.Keys);
            cmdIds.Sort(StringComparer.Ordinal);

            JsonValue cmdsArr = JsonValue.Array();
            for (int i = 0; i < cmdIds.Count; i++)
            {
                CommandSpec s = reg[cmdIds[i]];
                string effectiveState = s.State;
                string effectiveReason = s.Reason;

                if (s.Id == "ocr.extract" || s.Id == "ocr.table" || s.Id == "redact.propose")
                {
                    effectiveState = hasOcr ? CapabilityStates.Available : CapabilityStates.NotProvisioned;
                    effectiveReason = hasOcr ? null : "Requires a vetted offline ocr_text pack (--pack-dir or DISPLAYSHOT_PACKS_DIR).";
                }
                else if (s.Id == "ocr.formula")
                {
                    effectiveState = hasFormula ? CapabilityStates.Available : CapabilityStates.NotProvisioned;
                    effectiveReason = hasFormula ? null : "Requires a vetted offline ocr_text or ocr_formula pack (--pack-dir or DISPLAYSHOT_PACKS_DIR).";
                }
                else if (s.Id == "barcode.decode")
                {
                    effectiveState = hasBarcode ? CapabilityStates.Available : CapabilityStates.NotProvisioned;
                    effectiveReason = hasBarcode ? null : "Requires a vetted offline barcode pack (--pack-dir or DISPLAYSHOT_PACKS_DIR).";
                }
                else if (s.Id == "ocr.translate")
                {
                    effectiveState = hasTranslate ? CapabilityStates.Available : CapabilityStates.NotProvisioned;
                    effectiveReason = hasTranslate ? null : "Requires a vetted offline translate pack (--translate-pack-dir or DISPLAYSHOT_PACKS_DIR).";
                }

                JsonValue cObj = JsonValue.Object();
                cObj.Set("id", JsonValue.FromString(s.Id));
                cObj.Set("available", JsonValue.FromBool(effectiveState == CapabilityStates.Available));
                cObj.Set("state", JsonValue.FromString(effectiveState));
                cObj.Set("reason", effectiveReason != null ? JsonValue.FromString(effectiveReason) : JsonValue.Null());
                cObj.Set("needsUi", JsonValue.FromBool(s.NeedsUi));
                cObj.Set("approvalRequired", JsonValue.FromBool(s.ApprovalRequired));

                JsonValue modesArr = JsonValue.Array();
                for (int m = 0; m < s.Modes.Length; m++)
                {
                    modesArr.Add(JsonValue.FromString(s.Modes[m]));
                }
                cObj.Set("modes", modesArr);

                if (s.HandoffTypes != null && s.HandoffTypes.Length > 0)
                {
                    JsonValue htArr = JsonValue.Array();
                    for (int h = 0; h < s.HandoffTypes.Length; h++)
                    {
                        htArr.Add(JsonValue.FromString(s.HandoffTypes[h]));
                    }
                    cObj.Set("handoffTypes", htArr);
                }

                cmdsArr.Add(cObj);
            }
            data.Set("commands", cmdsArr);

            // Milestone M3 EccentricRenderer supports all 12 Eccentric annotation kinds.
            JsonValue marksArr = JsonValue.Array();
            string[] eccKinds = AnnotationKindHelper.EccentricAllowedNames();
            for (int i = 0; i < eccKinds.Length; i++)
            {
                marksArr.Add(JsonValue.FromString(eccKinds[i]));
            }
            data.Set("supportedMarkKinds", marksArr);

            JsonValue formats = JsonValue.Object();
            string[] fmts = new string[] { "png", "jpeg", "bmp", "gif", "tiff" };
            JsonValue decArr = JsonValue.Array();
            JsonValue encArr = JsonValue.Array();
            for (int i = 0; i < fmts.Length; i++)
            {
                decArr.Add(JsonValue.FromString(fmts[i]));
                encArr.Add(JsonValue.FromString(fmts[i]));
            }
            formats.Set("decode", decArr);
            formats.Set("encode", encArr);
            data.Set("supportedFormats", formats);

            JsonValue providers = JsonValue.Array();
            providers.Add(BuildProvider("gdi_capture", "capture", isWin ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                isWin ? null : "GDI desktop capture requires Windows."));
            WindowIsolationCapability wgcCap = IsolatedWindowCapture.ProbeCapability();
            providers.Add(BuildProvider("wgc_capture", "capture",
                wgcCap.WgcAvailable ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                wgcCap.WgcAvailable ? null : wgcCap.WgcReason));
            providers.Add(BuildProvider("scroll_stitch", "scroll", CapabilityStates.Available, null));
            providers.Add(BuildProvider("ocr_tesseract", "ocr",
                hasOcr ? CapabilityStates.Available : CapabilityStates.NotProvisioned,
                hasOcr ? null : "Requires an explicitly supplied vetted offline ocr_text pack (pack.manifest.json via --pack-dir or DISPLAYSHOT_PACKS_DIR)."));
            providers.Add(BuildProvider("ocr_formula", "formula_ocr",
                hasFormula ? CapabilityStates.Available : CapabilityStates.NotProvisioned,
                hasFormula ? null : "Requires an offline ocr_text pack (single-line algebraic subset) or dedicated ocr_formula pack."));
            providers.Add(BuildProvider("barcode_zxing", "barcode",
                hasBarcode ? CapabilityStates.Available : CapabilityStates.NotProvisioned,
                hasBarcode ? null : "Requires an explicitly supplied vetted offline barcode pack (ZXing/ZBar via --pack-dir or DISPLAYSHOT_PACKS_DIR)."));
            providers.Add(BuildProvider("offline_translate", "translate",
                hasTranslate ? CapabilityStates.Available : CapabilityStates.NotProvisioned,
                hasTranslate ? null : "Requires an explicitly supplied vetted offline translate pack (P3-05, zero network, via --translate-pack-dir or DISPLAYSHOT_PACKS_DIR)."));
            providers.Add(BuildProvider("gif89a_codec", "video_encode", CapabilityStates.Available, null));
            providers.Add(BuildProvider("media_foundation", "video_encode",
                hasMp4 ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                hasMp4 ? null : mediaCap.Mp4StatusReason));
            data.Set("providers", providers);

            JsonValue limits = JsonValue.Object();
            limits.Set("maxRequestBytes", JsonValue.FromInt(ResourceBudgets.MaxRequestBytes));
            limits.Set("maxJsonDepth", JsonValue.FromInt(ResourceBudgets.MaxJsonDepth));
            limits.Set("maxMarkOperationsPerBatch", JsonValue.FromInt(ResourceBudgets.MaxBatchOperations));
            limits.Set("maxTextLength", JsonValue.FromInt(ResourceBudgets.MaxTextLength));
            limits.Set("maxCompressedInputBytes", JsonValue.FromInt(ResourceBudgets.MaxCompressedInputBytes));
            limits.Set("maxDecodedPixels", JsonValue.FromInt(ResourceBudgets.MaxDecodedPixels));
            limits.Set("previewMaxSidePx", JsonValue.FromInt(ResourceBudgets.DefaultPreviewMaxSide));
            limits.Set("maxConcurrentJobs", JsonValue.FromInt(SessionManager.DefaultMaxConcurrentJobs));
            limits.Set("maxSessionMinutes", JsonValue.FromInt(SessionManager.DefaultSessionMinutes));
            limits.Set("maxSessionRefreshes", JsonValue.FromInt(SessionManager.DefaultMaxRefreshes));
            limits.Set("maxAgentPins", JsonValue.FromInt(SessionManager.DefaultMaxPins));
            limits.Set("defaultArtifactLeaseMinutes", JsonValue.FromInt(ResourceBudgets.DefaultLeaseMinutes));
            data.Set("resourceLimits", limits);

            return CommandEnvelope.Success(requestId, Profile, "Capabilities manifest generated.", data);
        }

        static JsonValue BuildProvider(string id, string capability, string state, string reason)
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("id", JsonValue.FromString(id));
            obj.Set("capability", JsonValue.FromString(capability));
            obj.Set("state", JsonValue.FromString(state));
            obj.Set("reason", reason != null ? JsonValue.FromString(reason) : JsonValue.Null());
            return obj;
        }

        static CommandEnvelope HandleSystemDoctor(string requestId, JsonValue parameters, CliContext ctx)
        {
            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            string guiPath;
            bool guiMatch;
            string guiReason;
            ProbeGuiBinary(ctx != null ? ctx.AppOverride : null, out guiPath, out guiMatch, out guiReason);

            string profileErr;
            bool profileWritable = PathSafety.TryEnsureWritableRoot(EccentricSettings.Current.ProfileRoot, false, out profileErr);

            ShortcutRegistry shortcuts = new ShortcutRegistry();
            shortcuts.LoadFromSettings(EccentricSettings.Current);
            ShortcutBinding[] allBindings = shortcuts.GetAllBindings();
            JsonValue conflicts = JsonValue.Array();
            for (int i = 0; i < allBindings.Length; i++)
            {
                if (allBindings[i].RegistrationConflict)
                {
                    JsonValue c = JsonValue.Object();
                    c.Set("actionId", JsonValue.FromString(allBindings[i].ActionId));
                    c.Set("displayCombo", JsonValue.FromString(allBindings[i].DisplayCombo ?? ""));
                    c.Set("message", JsonValue.FromString(allBindings[i].ConflictMessage ?? ""));
                    conflicts.Add(c);
                }
            }

            JsonValue data = JsonValue.Object();
            data.Set("edition", JsonValue.FromString(Profile.Id));
            data.Set("appVersion", JsonValue.FromString(Profile.AppVersion));
            data.Set("protocolVersion", JsonValue.FromString(Profile.ProtocolVersion));
            data.Set("osVersion", JsonValue.FromString(Environment.OSVersion.VersionString));
            data.Set("isWindows", JsonValue.FromBool(isWin));
            data.Set("is64BitProcess", JsonValue.FromBool(Environment.Is64BitProcess));
            data.Set("clrVersion", JsonValue.FromString(Environment.Version.ToString()));
            data.Set("guiFound", JsonValue.FromBool(!string.IsNullOrEmpty(guiPath) && File.Exists(guiPath)));
            data.Set("guiMatch", JsonValue.FromBool(guiMatch));
            data.Set("guiReason", guiReason != null ? JsonValue.FromString(guiReason) : JsonValue.Null());
            data.Set("profileWritable", JsonValue.FromBool(profileWritable));
            data.Set("clipboardAvailable", JsonValue.FromBool(isWin));
            data.Set("captureAvailable", JsonValue.FromBool(isWin && guiMatch));
            data.Set("shortcutConflicts", conflicts);

            return CommandEnvelope.Success(requestId, Profile, "Sanitized diagnostic summary generated.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Image & Color Handlers

        static CommandEnvelope HandleImageInspect(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            ImageHeaderInfo info;
            string code, err;
            if (!ImageFileCodec.TryInspectHeader(resolvedInput, out info, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            string sha256;
            try
            {
                sha256 = CryptoHash.Sha256FileHex(resolvedInput);
            }
            catch (Exception ex)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Unable to hash image file: " + ex.Message, ExitCodes.IoError);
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

            return CommandEnvelope.Success(requestId, Profile, "Image inspected.", data);
        }

        static CommandEnvelope HandleImageRender(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace, outputPath, cacheRoot, planPath, format;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "plan", requestId, out planPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "format", requestId, out format, out argErr)) return argErr;

            JsonValue inlinePlan = parameters.Get("annotationPlan");
            if (string.IsNullOrEmpty(planPath) && inlinePlan == null)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.render requires '--plan <file>' or 'parameters.annotationPlan'.", ExitCodes.InvalidArgument);
            }
            if (!string.IsNullOrEmpty(planPath) && inlinePlan != null)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Provide either '--plan' or 'parameters.annotationPlan', not both.", ExitCodes.InvalidArgument);
            }
            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.render requires '--output <file>' or '--cache-root <dir>'.", ExitCodes.InvalidArgument);
            }

            int quality = GetOptionalInt(parameters, "quality", EccentricSettings.Current.JpegQuality);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
            bool stripMetadata = GetOptionalBool(parameters, "stripMetadata", true);
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            JsonValue planJson;
            if (inlinePlan != null)
            {
                planJson = inlinePlan;
            }
            else
            {
                string resolvedPlan;
                if (!TryResolveScopedInputPath(requestId, workspace, planPath, out resolvedPlan, out argErr)) return argErr;
                if (!TryLoadJsonFile(requestId, resolvedPlan, out planJson, out argErr)) return argErr;
            }

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(outputPath))
            {
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out sourceBmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (sourceBmp)
            {
                AnnotationPlan plan;
                if (!AnnotationPlanParser.TryParsePlan(planJson, EditionKind.Eccentric, sourceBmp.Width, sourceBmp.Height, out plan, out code, out err))
                {
                    return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
                }

                using (EccentricRenderResult renderResult = EccentricRenderer.Render(sourceBmp, plan.Objects))
                {
                    bool hasRedacts = renderResult.ContainsRedactions || ContainsRedactObject(plan.Objects);
                    if (hasRedacts && !renderResult.RedactionVerified)
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INTERNAL_ERROR,
                            null,
                            "Opaque redaction verification failed prior to output.",
                            ExitCodes.InternalError);
                    }

                    bool effectiveStripMetadata = stripMetadata || hasRedacts;
                    ArtifactReceipt receipt;
                    if (!TrySaveOrLeaseBitmap(requestId, renderResult.Image, resolvedOutput, cacheRoot, format, quality, allowOverwrite, effectiveStripMetadata, ttlMinutes, hasRedacts, null, renderResult.Transform, out receipt, out argErr))
                    {
                        return argErr;
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("widthPx", JsonValue.FromInt(renderResult.Image.Width));
                    data.Set("heightPx", JsonValue.FromInt(renderResult.Image.Height));
                    data.Set("objectCount", JsonValue.FromInt(plan.Objects.Count));
                    data.Set("redacted", JsonValue.FromBool(hasRedacts));
                    data.Set("path", JsonValue.FromString(receipt.Path));

                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                    arts.Add(receipt);
                    return CommandEnvelope.Success(requestId, Profile, "Rendered annotation plan.", data, arts, renderResult.Warnings);
                }
            }
        }

        static CommandEnvelope HandleImageExport(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId = ResolveSessionId(parameters, ctx);
            string documentId;
            CommandEnvelope argErr;
            if (!TryGetOptionalStringArg(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            if (!string.IsNullOrEmpty(sessionId) || !string.IsNullOrEmpty(documentId))
            {
                return HandleImageExportLiveSession(requestId, parameters, ctx, sessionId, documentId);
            }

            string inputPath, workspace, outputPath, outputDir, cacheRoot, format, template;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "outputDir", requestId, out outputDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "format", requestId, out format, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "filenameTemplate", requestId, out template, out argErr)) return argErr;

            if (string.IsNullOrEmpty(template))
            {
                if (!TryGetOptionalPathArg(parameters, "template", requestId, out template, out argErr)) return argErr;
            }

            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(outputDir) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.export requires '--output', '--output-dir', or '--cache-root'.", ExitCodes.InvalidArgument);
            }

            int sequence = GetOptionalInt(parameters, "sequence", 1);
            if (sequence < 0)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Sequence number cannot be negative.", ExitCodes.InvalidArgument);
            }
            int quality = GetOptionalInt(parameters, "quality", EccentricSettings.Current.JpegQuality);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
            bool stripMetadata = GetOptionalBool(parameters, "stripMetadata", true);
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out sourceBmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (sourceBmp)
            {
                string resolvedOutput = null;
                string effectiveFormat = format;

                if (!string.IsNullOrEmpty(outputPath))
                {
                    if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
                }
                else if (!string.IsNullOrEmpty(outputDir))
                {
                    string resolvedDir;
                    if (!TryResolveScopedOutputPath(requestId, workspace, outputDir, out resolvedDir, out argErr)) return argErr;

                    string dirErr;
                    if (!PathSafety.TryEnsureWritableRoot(resolvedDir, true, out dirErr))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, dirErr, ExitCodes.IoError);
                    }

                    if (string.IsNullOrEmpty(effectiveFormat))
                    {
                        effectiveFormat = EccentricSettings.Current.DefaultFormat;
                    }
                    string ext = ExtensionForFormat(effectiveFormat);
                    if (ext == null)
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Unsupported output format '" + effectiveFormat + "'.", ExitCodes.InvalidArgument);
                    }

                    string effectiveTemplate = string.IsNullOrEmpty(template) ? EccentricSettings.Current.FilenameTemplate : template;
                    string baseName = PathSafety.ExpandFilenameTemplate(
                        effectiveTemplate,
                        DateTime.Now,
                        sourceBmp.Width,
                        sourceBmp.Height,
                        sequence,
                        Profile.Id);
                    string candidatePath = PathSafety.UniquePath(resolvedDir, baseName, ext);

                    string validatedCandidate;
                    if (!PathSafety.TryValidateWithinRoot(resolvedDir, candidatePath, out validatedCandidate, out err))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, err, ExitCodes.IoError);
                    }
                    resolvedOutput = validatedCandidate;
                }

                ArtifactReceipt receipt;
                if (!TrySaveOrLeaseBitmap(requestId, sourceBmp, resolvedOutput, cacheRoot, effectiveFormat, quality, allowOverwrite, stripMetadata, ttlMinutes, false, null, SourceToOutputTransform.Identity(sourceBmp.Width, sourceBmp.Height), out receipt, out argErr))
                {
                    return argErr;
                }

                JsonValue data = JsonValue.Object();
                data.Set("path", JsonValue.FromString(receipt.Path));
                data.Set("mimeType", JsonValue.FromString(receipt.MimeType));
                data.Set("widthPx", JsonValue.FromInt(sourceBmp.Width));
                data.Set("heightPx", JsonValue.FromInt(sourceBmp.Height));
                data.Set("bytes", JsonValue.FromInt(receipt.Bytes));
                data.Set("sha256", JsonValue.FromString(receipt.Sha256));

                List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                arts.Add(receipt);
                return CommandEnvelope.Success(requestId, Profile, "Image exported.", data, arts);
            }
        }

        static CommandEnvelope HandleImageExportLiveSession(
            string requestId,
            JsonValue parameters,
            CliContext ctx,
            string sessionId,
            string documentId)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.APPROVAL_REQUIRED, null, "image.export in live-session mode requires '--session <id>' alongside '--document <id>'.", ExitCodes.ApprovalDenied);
            }
            if (string.IsNullOrEmpty(documentId))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.export in live-session mode requires '--document <id>' alongside '--session <id>'.", ExitCodes.InvalidArgument);
            }

            string inputPath, workspace, outputPath, outputDir, cacheRoot;
            CommandEnvelope argErr;
            if (!TryGetOptionalPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "outputDir", requestId, out outputDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;

            if (!string.IsNullOrEmpty(inputPath))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Cannot combine stateless '--input' with live-session '--session'/'--document' on image.export.", ExitCodes.InvalidArgument);
            }

            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(outputDir) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.export requires '--output', '--output-dir', or '--cache-root'.", ExitCodes.InvalidArgument);
            }

            int? revision;
            if (!TryGetOptionalNonNegativeInt(parameters, "revision", requestId, out revision, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOutput;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
                ipcParams.Set("output", JsonValue.FromString(resolvedOutput));
            }
            if (!string.IsNullOrEmpty(outputDir))
            {
                string resolvedDir;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputDir, out resolvedDir, out argErr)) return argErr;
                ipcParams.Set("outputDir", JsonValue.FromString(resolvedDir));
            }
            if (!string.IsNullOrEmpty(workspace))
            {
                string resolvedWs;
                string wsErr;
                if (!PathSafety.TryResolveLocalPath(workspace, out resolvedWs, out wsErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, wsErr, ExitCodes.IoError);
                }
                ipcParams.Set("workspace", JsonValue.FromString(resolvedWs));
            }
            if (revision.HasValue)
            {
                ipcParams.Set("revision", JsonValue.FromInt(revision.Value));
            }

            return SendIpcCommand(requestId, "image.export", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleColorSample(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;

            int x, y;
            if (!TryGetRequiredInt(parameters, "x", requestId, out x, out argErr)) return argErr;
            if (!TryGetRequiredInt(parameters, "y", requestId, out y, out argErr)) return argErr;

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            Bitmap bmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out bmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (bmp)
            {
                Color c;
                string hex, rgb;
                if (!ImageFileCodec.TrySamplePixel(bmp, x, y, out c, out hex, out rgb, out err))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, err, ExitCodes.InvalidArgument);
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
                return CommandEnvelope.Success(requestId, Profile, "Pixel sampled.", data);
            }
        }

        // ------------------------------------------------------------------------------------------
        // Project Handlers

        static CommandEnvelope HandleProjectCreate(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath, sourcePath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;
            if (parameters.Get("source") == null && parameters.Get("input") != null)
            {
                if (!TryGetRequiredPathArg(parameters, "input", requestId, out sourcePath, out argErr)) return argErr;
            }
            else
            {
                if (!TryGetRequiredPathArg(parameters, "source", requestId, out sourcePath, out argErr)) return argErr;
            }

            bool sensitive = GetOptionalBool(parameters, "sensitive", false);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);

            ProjectManifest manifest;
            string code, err;
            if (!ProjectStore.Create(workspace, projectPath, sourcePath, EditionKind.Eccentric, sensitive, allowOverwrite, out manifest, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            string resolvedProj;
            string pErr;
            PathSafety.TryValidateWithinRoot(workspace, projectPath, out resolvedProj, out pErr);

            JsonValue data = BuildProjectSummary(manifest, resolvedProj ?? projectPath);
            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            if (!string.IsNullOrEmpty(resolvedProj) && File.Exists(resolvedProj))
            {
                arts.Add(BuildProjectManifestReceipt(resolvedProj, manifest));
            }
            return CommandEnvelope.Success(requestId, Profile, "Project created.", data, arts);
        }

        static CommandEnvelope HandleProjectInfo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;
            bool verifySource = GetOptionalBool(parameters, "verifySource", true);

            ProjectManifest manifest;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, verifySource, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, manifest.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            string resolvedProj;
            string pErr;
            PathSafety.TryValidateWithinRoot(workspace, projectPath, out resolvedProj, out pErr);

            JsonValue data = BuildProjectSummary(manifest, resolvedProj ?? projectPath);
            JsonValue objsArr = JsonValue.Array();
            for (int i = 0; i < manifest.Objects.Count; i++)
            {
                objsArr.Add(manifest.Objects[i].ToJson());
            }
            data.Set("objects", objsArr);
            return CommandEnvelope.Success(requestId, Profile, "Project info loaded.", data);
        }

        static CommandEnvelope HandleProjectApply(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath, opsPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "operationsPath", requestId, out opsPath, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            JsonValue opsVal = parameters.Get("operations");
            if (opsVal == null && !string.IsNullOrEmpty(opsPath))
            {
                string resolvedOps;
                if (!TryResolveScopedInputPath(requestId, workspace, opsPath, out resolvedOps, out argErr)) return argErr;
                if (!TryLoadJsonFile(requestId, resolvedOps, out opsVal, out argErr)) return argErr;
            }
            if (opsVal != null && opsVal.Kind == JsonKind.Object && opsVal.Get("operations") != null)
            {
                opsVal = opsVal.Get("operations");
            }
            if (opsVal == null || opsVal.Kind != JsonKind.Array)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "project.apply requires operations array via '--ops <file>' or 'parameters.operations'.", ExitCodes.InvalidArgument);
            }

            ProjectManifest existing;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, false, out existing, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, existing.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            ProjectManifest updated;
            List<string> affectedIds;
            bool replayed;
            if (!ProjectStore.ApplyOperations(workspace, projectPath, EditionKind.Eccentric, expectedRevision, requestId, opsVal, out updated, out affectedIds, out replayed, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            string resolvedProj;
            string pErr;
            PathSafety.TryValidateWithinRoot(workspace, projectPath, out resolvedProj, out pErr);

            JsonValue data = BuildProjectSummary(updated, resolvedProj ?? projectPath);
            JsonValue affArr = JsonValue.Array();
            for (int i = 0; i < affectedIds.Count; i++) affArr.Add(JsonValue.FromString(affectedIds[i]));
            data.Set("affectedIds", affArr);
            data.Set("replayedIdempotent", JsonValue.FromBool(replayed));
            return CommandEnvelope.Success(requestId, Profile, replayed ? "Replayed idempotent project batch." : "Applied project batch.", data);
        }

        static CommandEnvelope HandleProjectUndo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            ProjectManifest existing;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, false, out existing, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, existing.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            ProjectManifest updated;
            if (!ProjectStore.Undo(workspace, projectPath, EditionKind.Eccentric, expectedRevision, out updated, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            string resolvedProj;
            string pErr;
            PathSafety.TryValidateWithinRoot(workspace, projectPath, out resolvedProj, out pErr);
            return CommandEnvelope.Success(requestId, Profile, "Undid last project transaction.", BuildProjectSummary(updated, resolvedProj ?? projectPath));
        }

        static CommandEnvelope HandleProjectRedo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            ProjectManifest existing;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, false, out existing, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, existing.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            ProjectManifest updated;
            if (!ProjectStore.Redo(workspace, projectPath, EditionKind.Eccentric, expectedRevision, out updated, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            string resolvedProj;
            string pErr;
            PathSafety.TryValidateWithinRoot(workspace, projectPath, out resolvedProj, out pErr);
            return CommandEnvelope.Success(requestId, Profile, "Redid project transaction.", BuildProjectSummary(updated, resolvedProj ?? projectPath));
        }

        static CommandEnvelope HandleProjectRender(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath, outputPath, cacheRoot, format;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "format", requestId, out format, out argErr)) return argErr;

            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "project.render requires '--output <file>' or '--cache-root <dir>'.", ExitCodes.InvalidArgument);
            }

            int quality = GetOptionalInt(parameters, "quality", EccentricSettings.Current.JpegQuality);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
            bool stripMetadata = GetOptionalBool(parameters, "stripMetadata", true);
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            ProjectManifest manifest;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, true, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, manifest.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(outputPath))
            {
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedSource, out sourceBmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (sourceBmp)
            {
                using (EccentricRenderResult renderResult = EccentricRenderer.Render(sourceBmp, manifest.Objects))
                {
                    bool hasRedacts = renderResult.ContainsRedactions || ContainsRedactObject(manifest.Objects);
                    if (hasRedacts && !renderResult.RedactionVerified)
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INTERNAL_ERROR,
                            null,
                            "Opaque redaction verification failed prior to output.",
                            ExitCodes.InternalError);
                    }

                    bool effectiveStripMetadata = stripMetadata || hasRedacts;
                    ArtifactReceipt receipt;
                    if (!TrySaveOrLeaseBitmap(requestId, renderResult.Image, resolvedOutput, cacheRoot, format, quality, allowOverwrite, effectiveStripMetadata, ttlMinutes, hasRedacts, manifest.Revision, renderResult.Transform, out receipt, out argErr))
                    {
                        return argErr;
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("projectId", JsonValue.FromString(manifest.ProjectId));
                    data.Set("revision", JsonValue.FromInt(manifest.Revision));
                    data.Set("widthPx", JsonValue.FromInt(renderResult.Image.Width));
                    data.Set("heightPx", JsonValue.FromInt(renderResult.Image.Height));
                    data.Set("redacted", JsonValue.FromBool(hasRedacts));
                    data.Set("path", JsonValue.FromString(receipt.Path));

                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                    arts.Add(receipt);
                    return CommandEnvelope.Success(requestId, Profile, "Project rendered.", data, arts, renderResult.Warnings);
                }
            }
        }

        static CommandEnvelope HandleProjectClose(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace, projectPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "project", requestId, out projectPath, out argErr)) return argErr;

            ProjectManifest manifest;
            string resolvedSource, code, err;
            if (!ProjectStore.LoadAndVerify(workspace, projectPath, EditionKind.Eccentric, false, out manifest, out resolvedSource, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }
            if (!ProtocolCompatibility.EditionMatches(EditionKind.Eccentric, manifest.Edition, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, ErrorCodes.EDITION_MISMATCH, err, ExitCodes.VersionOrEditionMismatch);
            }

            JsonValue data = JsonValue.Object();
            data.Set("projectId", JsonValue.FromString(manifest.ProjectId));
            data.Set("revision", JsonValue.FromInt(manifest.Revision));
            data.Set("closed", JsonValue.FromBool(true));
            return CommandEnvelope.Success(requestId, Profile, "Project closed.", data);
        }

        static JsonValue BuildProjectSummary(ProjectManifest m, string projectPath)
        {
            JsonValue data = JsonValue.Object();
            data.Set("projectId", JsonValue.FromString(m.ProjectId));
            data.Set("edition", JsonValue.FromString(m.Edition));
            data.Set("revision", JsonValue.FromInt(m.Revision));
            data.Set("coordinateSpace", JsonValue.FromString(m.CoordinateSpace));
            data.Set("projectPath", JsonValue.FromString(projectPath));
            data.Set("sourcePath", JsonValue.FromString(m.SourceRelativePath));
            data.Set("sourceSha256", JsonValue.FromString(m.SourceSha256));
            data.Set("sourceWidthPx", JsonValue.FromInt(m.SourceWidthPx));
            data.Set("sourceHeightPx", JsonValue.FromInt(m.SourceHeightPx));
            data.Set("sensitive", JsonValue.FromBool(m.SourceSensitive));
            data.Set("objectCount", JsonValue.FromInt(m.Objects != null ? m.Objects.Count : 0));
            data.Set("undoDepth", JsonValue.FromInt(m.UndoStack != null ? m.UndoStack.Count : 0));
            data.Set("redoDepth", JsonValue.FromInt(m.RedoStack != null ? m.RedoStack.Count : 0));
            return data;
        }

        static ArtifactReceipt BuildProjectManifestReceipt(string resolvedProj, ProjectManifest m)
        {
            FileInfo fi = new FileInfo(resolvedProj);
            ArtifactReceipt r = new ArtifactReceipt();
            r.ArtifactId = m.ProjectId;
            r.Kind = "project_manifest";
            r.MimeType = "application/json";
            r.Path = resolvedProj;
            r.WidthPx = null;
            r.HeightPx = null;
            r.Bytes = fi.Length;
            r.Sha256 = CryptoHash.Sha256FileHex(resolvedProj);
            r.DocumentRevision = m.Revision;
            r.Transform = null;
            r.Ownership = "project";
            r.ExpiresAtUtc = null;
            r.DisclosureMode = "metadata_ref";
            r.Redacted = false;
            return r;
        }

        // ------------------------------------------------------------------------------------------
        // Artifact Lease Handlers

        static CommandEnvelope HandleArtifactInfo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string cacheRoot, artifactId;
            CommandEnvelope argErr;
            if (!TryGetRequiredCacheRoot(parameters, requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetRequiredArtifactId(parameters, requestId, out artifactId, out argErr)) return argErr;

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            LeaseEntry entry;
            string code, err;
            if (!store.TryGetActive(artifactId, Profile.Id, out entry, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            arts.Add(entry.ToReceipt());
            return CommandEnvelope.Success(requestId, Profile, "Artifact lease active.", entry.ToJson(), arts);
        }

        static CommandEnvelope HandleArtifactRetain(string requestId, JsonValue parameters, CliContext ctx)
        {
            string cacheRoot, artifactId, workspace, outputPath;
            CommandEnvelope argErr;
            if (!TryGetRequiredCacheRoot(parameters, requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetRequiredArtifactId(parameters, requestId, out artifactId, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            ArtifactReceipt receipt;
            string code, err;
            if (!store.RetainToUserExport(artifactId, Profile.Id, workspace, outputPath, allowOverwrite, out receipt, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            JsonValue data = JsonValue.Object();
            data.Set("retained", JsonValue.FromBool(true));
            data.Set("sourceArtifactId", JsonValue.FromString(artifactId));
            data.Set("path", JsonValue.FromString(receipt.Path));

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            arts.Add(receipt);
            return CommandEnvelope.Success(requestId, Profile, "Artifact retained to user export.", data, arts);
        }

        static CommandEnvelope HandleArtifactRelease(string requestId, JsonValue parameters, CliContext ctx)
        {
            string cacheRoot, artifactId;
            CommandEnvelope argErr;
            if (!TryGetRequiredCacheRoot(parameters, requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetRequiredArtifactId(parameters, requestId, out artifactId, out argErr)) return argErr;

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            string code, err;
            if (!store.Release(artifactId, Profile.Id, out code, out err))
            {
                return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
            }

            JsonValue data = JsonValue.Object();
            data.Set("artifactId", JsonValue.FromString(artifactId));
            data.Set("released", JsonValue.FromBool(true));
            return CommandEnvelope.Success(requestId, Profile, "Artifact lease released.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Stateless Redaction Handler (M3)

        static CommandEnvelope HandleRedactApply(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace, outputPath, cacheRoot, boxesPath, planPath, format, colorArg;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "boxesPath", requestId, out boxesPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "plan", requestId, out planPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "format", requestId, out format, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "color", requestId, out colorArg, out argErr)) return argErr;

            JsonValue boxesParam = parameters.Get("boxes");
            JsonValue inlinePlan = parameters.Get("annotationPlan");

            bool hasBoxes = !string.IsNullOrEmpty(boxesPath) || (boxesParam != null && boxesParam.Kind != JsonKind.Null);
            bool hasPlan = !string.IsNullOrEmpty(planPath) || (inlinePlan != null && inlinePlan.Kind != JsonKind.Null);

            if (!hasBoxes && !hasPlan)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply requires '--boxes <boxes.json>', '--plan <plan.json>', 'parameters.boxes', or 'parameters.annotationPlan'.", ExitCodes.InvalidArgument);
            }
            if (hasBoxes && hasPlan)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Provide either boxes or a plan to redact.apply, not both.", ExitCodes.InvalidArgument);
            }
            if (!string.IsNullOrEmpty(boxesPath) && boxesParam != null && boxesParam.Kind != JsonKind.Null)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Provide either '--boxes' or 'parameters.boxes', not both.", ExitCodes.InvalidArgument);
            }
            if (!string.IsNullOrEmpty(planPath) && inlinePlan != null && inlinePlan.Kind != JsonKind.Null)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Provide either '--plan' or 'parameters.annotationPlan', not both.", ExitCodes.InvalidArgument);
            }
            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(cacheRoot))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply requires '--output <file>' or '--cache-root <dir>'.", ExitCodes.InvalidArgument);
            }

            string defaultColorHex = string.IsNullOrEmpty(colorArg) ? "#000000" : colorArg.Trim();
            int defaultColorArgb;
            bool defaultHasAlpha;
            string colorErr;
            if (!AnnotationPlanParser.ParseColorHex(defaultColorHex, out defaultColorArgb, out defaultHasAlpha, out colorErr))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, colorErr, ExitCodes.InvalidArgument);
            }
            if (((defaultColorArgb >> 24) & 0xFF) != 255)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Redaction mask color must be fully opaque (alpha == 255).", ExitCodes.InvalidArgument);
            }

            int quality = GetOptionalInt(parameters, "quality", EccentricSettings.Current.JpegQuality);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(outputPath))
            {
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
            }

            JsonValue boxesJson = null;
            JsonValue planJson = null;
            if (hasBoxes)
            {
                if (!string.IsNullOrEmpty(boxesPath))
                {
                    string resolvedBoxes;
                    if (!TryResolveScopedInputPath(requestId, workspace, boxesPath, out resolvedBoxes, out argErr)) return argErr;
                    if (!TryLoadJsonFile(requestId, resolvedBoxes, out boxesJson, out argErr)) return argErr;
                }
                else if (boxesParam.Kind == JsonKind.String)
                {
                    string resolvedBoxes;
                    if (!TryResolveScopedInputPath(requestId, workspace, boxesParam.StringValue, out resolvedBoxes, out argErr)) return argErr;
                    if (!TryLoadJsonFile(requestId, resolvedBoxes, out boxesJson, out argErr)) return argErr;
                }
                else
                {
                    boxesJson = boxesParam;
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(planPath))
                {
                    string resolvedPlan;
                    if (!TryResolveScopedInputPath(requestId, workspace, planPath, out resolvedPlan, out argErr)) return argErr;
                    if (!TryLoadJsonFile(requestId, resolvedPlan, out planJson, out argErr)) return argErr;
                }
                else
                {
                    planJson = inlinePlan;
                }
            }

            Bitmap sourceBmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out sourceBmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (sourceBmp)
            {
                List<AnnotationObject> redactObjects;
                if (hasBoxes)
                {
                    if (!TryBuildRedactBoxObjects(boxesJson, defaultColorArgb, defaultColorHex, sourceBmp.Width, sourceBmp.Height, out redactObjects, out code, out err))
                    {
                        return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
                    }
                }
                else
                {
                    AnnotationPlan plan;
                    if (!AnnotationPlanParser.TryParsePlan(planJson, EditionKind.Eccentric, sourceBmp.Width, sourceBmp.Height, out plan, out code, out err))
                    {
                        return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
                    }
                    if (plan.Objects.Count == 0)
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply plan must contain at least one redact object.", ExitCodes.InvalidArgument);
                    }
                    for (int i = 0; i < plan.Objects.Count; i++)
                    {
                        if (plan.Objects[i].Kind != AnnotationKind.Redact)
                        {
                            return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply accepts only 'redact' objects (found '" + AnnotationKindHelper.ToWireString(plan.Objects[i].Kind) + "').", ExitCodes.InvalidArgument);
                        }
                    }
                    redactObjects = plan.Objects;
                }

                using (EccentricRenderResult renderResult = EccentricRenderer.Render(sourceBmp, redactObjects))
                {
                    if (!renderResult.ContainsRedactions || !renderResult.RedactionVerified)
                    {
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INTERNAL_ERROR,
                            null,
                            "Opaque redaction mask verification failed (pixel coverage < 100%).",
                            ExitCodes.InternalError);
                    }

                    // Always strip metadata for redacted derivatives (stripMetadata = true).
                    ArtifactReceipt receipt;
                    if (!TrySaveOrLeaseBitmap(requestId, renderResult.Image, resolvedOutput, cacheRoot, format, quality, allowOverwrite, true, ttlMinutes, true, null, renderResult.Transform, out receipt, out argErr))
                    {
                        return argErr;
                    }

                    receipt.Redacted = true;
                    receipt.DisclosureMode = "redacted_derivative";

                    List<string> warnings = new List<string>(renderResult.Warnings);
                    warnings.Add("Opaque redaction created a new flattened derivative with metadata stripped. Prior exported copies, user clipboard contents, or external file syncs cannot be recalled or erased.");

                    JsonValue data = JsonValue.Object();
                    data.Set("widthPx", JsonValue.FromInt(renderResult.Image.Width));
                    data.Set("heightPx", JsonValue.FromInt(renderResult.Image.Height));
                    data.Set("boxCount", JsonValue.FromInt(redactObjects.Count));
                    data.Set("color", JsonValue.FromString(defaultColorHex));
                    data.Set("redacted", JsonValue.FromBool(true));
                    data.Set("redactionVerified", JsonValue.FromBool(renderResult.RedactionVerified));
                    data.Set("metadataStripped", JsonValue.FromBool(true));
                    data.Set("path", JsonValue.FromString(receipt.Path));

                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                    arts.Add(receipt);
                    return CommandEnvelope.Success(requestId, Profile, "Applied verified opaque redaction.", data, arts, warnings);
                }
            }
        }

        static bool TryBuildRedactBoxObjects(
            JsonValue boxesJson,
            int defaultColorArgb,
            string defaultColorHex,
            int imgW,
            int imgH,
            out List<AnnotationObject> redactObjects,
            out string code,
            out string error)
        {
            redactObjects = null;

            JsonValue arr = boxesJson;
            if (arr != null && arr.Kind == JsonKind.Object)
            {
                if (!AnnotationPlanParser.EnsureAllowedKeys(arr, new string[] { "boxes" }, "redactBoxes", out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                arr = arr.Get("boxes");
            }

            if (arr == null || arr.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Redaction boxes payload must be a JSON array of {x, y, width, height} objects.";
                return false;
            }

            if (arr.ArrayValue.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Redaction boxes array cannot be empty.";
                return false;
            }

            if (arr.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Redaction boxes count exceeds maximum allowed " + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            List<AnnotationObject> list = new List<AnnotationObject>(arr.ArrayValue.Count);
            for (int i = 0; i < arr.ArrayValue.Count; i++)
            {
                JsonValue box = arr.ArrayValue[i];
                string ctx = "boxes[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                if (box == null || box.Kind != JsonKind.Object)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + " must be a JSON object.";
                    return false;
                }

                if (!AnnotationPlanParser.EnsureAllowedKeys(box, new string[] { "x", "y", "width", "height", "color" }, ctx, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }

                int x, y, w, h;
                if (!AnnotationPlanParser.TryGetRequiredBoundedInt(box, "x", 0, imgW, out x, out error)
                    || !AnnotationPlanParser.TryGetRequiredBoundedInt(box, "y", 0, imgH, out y, out error)
                    || !AnnotationPlanParser.TryGetRequiredBoundedInt(box, "width", 1, imgW, out w, out error)
                    || !AnnotationPlanParser.TryGetRequiredBoundedInt(box, "height", 1, imgH, out h, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": " + error;
                    return false;
                }

                if (!GeometryMath.TryValidateRectInImage(new IntRect(x, y, w, h), imgW, imgH, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": " + error;
                    return false;
                }

                int boxArgb = defaultColorArgb;
                string boxHex = defaultColorHex;
                JsonValue boxColorVal = box.Get("color");
                if (boxColorVal != null && boxColorVal.Kind != JsonKind.Null)
                {
                    if (boxColorVal.Kind != JsonKind.String)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = ctx + ": 'color' must be a hex color string.";
                        return false;
                    }
                    bool hasAlpha;
                    if (!AnnotationPlanParser.ParseColorHex(boxColorVal.StringValue, out boxArgb, out hasAlpha, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = ctx + ": " + error;
                        return false;
                    }
                    if (((boxArgb >> 24) & 0xFF) != 255)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = ctx + ": Redaction mask color must be fully opaque (alpha == 255).";
                        return false;
                    }
                    boxHex = boxColorVal.StringValue;
                }

                AnnotationObject obj = new AnnotationObject();
                obj.Kind = AnnotationKind.Redact;
                obj.X = x;
                obj.Y = y;
                obj.Width = w;
                obj.Height = h;
                obj.ColorArgb = boxArgb;
                obj.ColorHex = boxHex;
                obj.Opacity = 1.0;
                list.Add(obj);
            }

            redactObjects = list;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        // ------------------------------------------------------------------------------------------
        // M3 Live-Session Named-Pipe IPC Handlers

        static CommandEnvelope HandleSessionRequest(string requestId, JsonValue parameters, CliContext ctx)
        {
            string workspace;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr))
            {
                if (parameters.Get("workspaceRoot") != null)
                {
                    if (!TryGetRequiredPathArg(parameters, "workspaceRoot", requestId, out workspace, out argErr)) return argErr;
                }
                else
                {
                    return argErr;
                }
            }

            string resolvedWorkspace;
            string wsErr;
            if (!PathSafety.TryResolveLocalPath(workspace, out resolvedWorkspace, out wsErr))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, wsErr, ExitCodes.IoError);
            }

            int? minutes, maxRefreshes, maxPins;
            if (!TryGetOptionalBoundedInt(parameters, "requestedMinutes", 1, SessionManager.MaxSessionMinutes, requestId, out minutes, out argErr)) return argErr;
            if (!TryGetOptionalNonNegativeInt(parameters, "requestedMaxRefreshes", requestId, out maxRefreshes, out argErr)) return argErr;
            if (!TryGetOptionalNonNegativeInt(parameters, "requestedMaxPins", requestId, out maxPins, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("workspace", JsonValue.FromString(resolvedWorkspace));

            return SendIpcCommand(requestId, "session.request", null, ipcParams, ctx);
        }

        static CommandEnvelope HandleSessionStatus(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            return SendIpcCommand(requestId, "session.status", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleSessionEnd(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            return SendIpcCommand(requestId, "session.end", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentImport(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, workspace, inputPath;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;

            string resolvedWorkspace;
            string wsErr;
            if (!PathSafety.TryResolveLocalPath(workspace, out resolvedWorkspace, out wsErr))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, wsErr, ExitCodes.IoError);
            }

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, resolvedWorkspace, inputPath, out resolvedInput, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("workspace", JsonValue.FromString(resolvedWorkspace));
            ipcParams.Set("input", JsonValue.FromString(resolvedInput));
            return SendIpcCommand(requestId, "document.import", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentInfo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            return SendIpcCommand(requestId, "document.info", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentApply(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId, opsPath, workspace;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "operationsPath", requestId, out opsPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredNonNegativeInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            JsonValue opsVal = parameters.Get("operations");
            if (opsVal == null && !string.IsNullOrEmpty(opsPath))
            {
                string resolvedOps;
                if (!TryResolveScopedInputPath(requestId, workspace, opsPath, out resolvedOps, out argErr)) return argErr;
                if (!TryLoadJsonFile(requestId, resolvedOps, out opsVal, out argErr)) return argErr;
            }
            if (opsVal != null && opsVal.Kind == JsonKind.Object && opsVal.Get("operations") != null)
            {
                opsVal = opsVal.Get("operations");
            }
            if (opsVal == null || opsVal.Kind != JsonKind.Array)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "document.apply requires operations array via '--ops <file>' or 'parameters.operations'.", ExitCodes.InvalidArgument);
            }
            if (opsVal.ArrayValue.Count == 0)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Operations array cannot be empty.", ExitCodes.InvalidArgument);
            }
            if (opsVal.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.LIMIT_EXCEEDED, null, "Batch operations count exceeds maximum allowed " + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ".", ExitCodes.LimitExceeded);
            }

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams = CloneJsonObjectWithoutKey(ipcParams, "operationsPath");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            ipcParams.Set("expectedRevision", JsonValue.FromInt(expectedRevision));
            ipcParams.Set("operations", opsVal);

            return SendIpcCommand(requestId, "document.apply", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentUndo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredNonNegativeInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            ipcParams.Set("expectedRevision", JsonValue.FromInt(expectedRevision));
            return SendIpcCommand(requestId, "document.undo", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentRedo(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            int expectedRevision;
            if (!TryGetRequiredNonNegativeInt(parameters, "expectedRevision", requestId, out expectedRevision, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            ipcParams.Set("expectedRevision", JsonValue.FromInt(expectedRevision));
            return SendIpcCommand(requestId, "document.redo", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentRender(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId, workspace, outputPath;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;

            int? revision, maxSide;
            if (!TryGetOptionalNonNegativeInt(parameters, "revision", requestId, out revision, out argErr)) return argErr;
            if (!TryGetOptionalBoundedInt(parameters, "maxSide", 16, 16384, requestId, out maxSide, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            if (!string.IsNullOrEmpty(workspace))
            {
                string resolvedWs, wsErr;
                if (!PathSafety.TryResolveLocalPath(workspace, out resolvedWs, out wsErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, wsErr, ExitCodes.IoError);
                }
                ipcParams.Set("workspace", JsonValue.FromString(resolvedWs));
            }
            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                ipcParams.Set("output", JsonValue.FromString(resolvedOut));
            }
            if (revision.HasValue)
            {
                ipcParams.Set("revision", JsonValue.FromInt(revision.Value));
            }
            if (maxSide.HasValue)
            {
                ipcParams.Set("maxSide", JsonValue.FromInt(maxSide.Value));
            }

            return SendIpcCommand(requestId, "document.render", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleDocumentClose(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredString(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("documentId", JsonValue.FromString(documentId));
            return SendIpcCommand(requestId, "document.close", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinCreate(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, documentId, inputPath, workspace, textStr, colorStr;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "text", requestId, out textStr, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "color", requestId, out colorStr, out argErr)) return argErr;

            if (string.IsNullOrEmpty(textStr) && parameters.Get("textContent") != null && parameters.Get("textContent").Kind == JsonKind.String)
            {
                textStr = parameters.Get("textContent").StringValue;
            }
            if (string.IsNullOrEmpty(colorStr) && parameters.Get("swatchColorHex") != null && parameters.Get("swatchColorHex").Kind == JsonKind.String)
            {
                colorStr = parameters.Get("swatchColorHex").StringValue;
            }

            bool hasDoc = !string.IsNullOrEmpty(documentId);
            bool hasInput = !string.IsNullOrEmpty(inputPath);
            bool hasText = parameters.Get("text") != null && parameters.Get("text").Kind != JsonKind.Null
                || parameters.Get("textContent") != null && parameters.Get("textContent").Kind != JsonKind.Null;
            bool hasColor = !string.IsNullOrEmpty(colorStr);

            int modeCount = (hasDoc ? 1 : 0) + (hasInput ? 1 : 0) + (hasText ? 1 : 0) + (hasColor ? 1 : 0);
            if (modeCount == 0)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "pin.create requires one of '--document', '--input', '--text', or '--color'.", ExitCodes.InvalidArgument);
            }
            if (modeCount > 1)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "pin.create accepts only one source mode ('--document', '--input', '--text', or '--color').", ExitCodes.InvalidArgument);
            }

            int? revision, width, height;
            if (!TryGetOptionalNonNegativeInt(parameters, "revision", requestId, out revision, out argErr)) return argErr;
            if (!TryGetOptionalBoundedInt(parameters, "width", 1, 16384, requestId, out width, out argErr)) return argErr;
            if (!TryGetOptionalBoundedInt(parameters, "height", 1, 16384, requestId, out height, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            if (hasDoc)
            {
                if (ipcParams.Get("kind") == null) ipcParams.Set("kind", JsonValue.FromString("image"));
                if (revision.HasValue) ipcParams.Set("revision", JsonValue.FromInt(revision.Value));
            }
            else if (hasInput)
            {
                string resolvedInput;
                if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;
                ipcParams.Set("input", JsonValue.FromString(resolvedInput));
                if (ipcParams.Get("kind") == null) ipcParams.Set("kind", JsonValue.FromString("image"));
            }
            else if (hasText)
            {
                if (textStr != null && textStr.Length > ResourceBudgets.MaxTextLength)
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.LIMIT_EXCEEDED, null, "Pin text exceeds maximum length of " + ResourceBudgets.MaxTextLength.ToString(CultureInfo.InvariantCulture) + " characters.", ExitCodes.LimitExceeded);
                }
                if (ipcParams.Get("kind") == null) ipcParams.Set("kind", JsonValue.FromString("text_card"));
            }
            else if (hasColor)
            {
                int argb;
                bool hasAlpha;
                string cErr;
                if (!AnnotationPlanParser.ParseColorHex(colorStr.Trim(), out argb, out hasAlpha, out cErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, cErr, ExitCodes.InvalidArgument);
                }
                if (ipcParams.Get("kind") == null) ipcParams.Set("kind", JsonValue.FromString("color_swatch"));
            }

            if (GetOptionalBool(ipcParams, "follow", false) && ipcParams.Get("followMode") == null)
            {
                ipcParams.Set("followMode", JsonValue.FromString("follow_session"));
            }

            return SendIpcCommand(requestId, "pin.create", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinList(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            return SendIpcCommand(requestId, "pin.list", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinUpdate(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, pinId, documentId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredStringWithFallback(parameters, "pinId", "id", requestId, out pinId, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "documentId", requestId, out documentId, out argErr)) return argErr;

            int? revision, width, height;
            if (!TryGetOptionalNonNegativeInt(parameters, "revision", requestId, out revision, out argErr)) return argErr;
            if (!TryGetOptionalBoundedInt(parameters, "width", 1, 16384, requestId, out width, out argErr)) return argErr;
            if (!TryGetOptionalBoundedInt(parameters, "height", 1, 16384, requestId, out height, out argErr)) return argErr;

            double? opacity, zoom;
            if (!TryGetOptionalBoundedDouble(parameters, "opacity", PinStateStore.MinOpacity, PinStateStore.MaxOpacity, requestId, out opacity, out argErr)) return argErr;
            if (!TryGetOptionalBoundedDouble(parameters, "zoom", PinStateStore.MinZoom, PinStateStore.MaxZoom, requestId, out zoom, out argErr)) return argErr;

            JsonValue ctVal = parameters.Get("clickThrough");
            if (ctVal != null && ctVal.Kind != JsonKind.Null && ctVal.Kind != JsonKind.Bool)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Parameter 'clickThrough' must be a boolean.", ExitCodes.InvalidArgument);
            }

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("pinId", JsonValue.FromString(pinId));
            return SendIpcCommand(requestId, "pin.update", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinShow(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, pinId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetOptionalStringWithFallback(parameters, "pinId", "id", requestId, out pinId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            if (!string.IsNullOrEmpty(pinId))
            {
                ipcParams.Set("pinId", JsonValue.FromString(pinId));
            }
            return SendIpcCommand(requestId, "pin.show", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinHide(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, pinId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetOptionalStringWithFallback(parameters, "pinId", "id", requestId, out pinId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            if (!string.IsNullOrEmpty(pinId))
            {
                ipcParams.Set("pinId", JsonValue.FromString(pinId));
            }
            return SendIpcCommand(requestId, "pin.hide", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandlePinClose(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, pinId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredStringWithFallback(parameters, "pinId", "id", requestId, out pinId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("pinId", JsonValue.FromString(pinId));
            return SendIpcCommand(requestId, "pin.close", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleHistorySelect(string requestId, JsonValue parameters, CliContext ctx)
        {
            return HandleHistoryScopedCommand(requestId, "history.select", false, parameters, ctx);
        }

        static CommandEnvelope HandleHistoryOpen(string requestId, JsonValue parameters, CliContext ctx)
        {
            return HandleHistoryScopedCommand(requestId, "history.open", true, parameters, ctx);
        }

        static CommandEnvelope HandleHistoryKeep(string requestId, JsonValue parameters, CliContext ctx)
        {
            return HandleHistoryScopedCommand(requestId, "history.keep", true, parameters, ctx);
        }

        static CommandEnvelope HandleHistoryDelete(string requestId, JsonValue parameters, CliContext ctx)
        {
            return HandleHistoryScopedCommand(requestId, "history.delete", true, parameters, ctx);
        }

        static CommandEnvelope HandleHistoryScopedCommand(
            string requestId,
            string commandId,
            bool requireIds,
            JsonValue parameters,
            CliContext ctx)
        {
            string sessionId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;

            JsonValue idsArr;
            if (!TryExtractHistoryIds(parameters, requireIds, requestId, out idsArr, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            if (idsArr != null)
            {
                ipcParams.Set("ids", idsArr);
            }
            ipcParams.Set("humanSelectedOnly", JsonValue.FromBool(true));

            return SendIpcCommand(requestId, commandId, sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleJobStatus(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, jobId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredStringWithFallback(parameters, "jobId", "id", requestId, out jobId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("jobId", JsonValue.FromString(jobId));
            return SendIpcCommand(requestId, "job.status", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleJobWait(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, jobId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredStringWithFallback(parameters, "jobId", "id", requestId, out jobId, out argErr)) return argErr;

            int? timeoutSec;
            if (!TryGetOptionalBoundedInt(parameters, "timeoutSeconds", 1, 600, requestId, out timeoutSec, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("jobId", JsonValue.FromString(jobId));
            if (timeoutSec.HasValue)
            {
                ipcParams.Set("timeoutSeconds", JsonValue.FromInt(timeoutSec.Value));
            }
            return SendIpcCommand(requestId, "job.wait", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope HandleJobCancel(string requestId, JsonValue parameters, CliContext ctx)
        {
            string sessionId, jobId;
            CommandEnvelope argErr;
            if (!TryRequireSessionId(parameters, ctx, requestId, out sessionId, out argErr)) return argErr;
            if (!TryGetRequiredStringWithFallback(parameters, "jobId", "id", requestId, out jobId, out argErr)) return argErr;

            JsonValue ipcParams = CloneJsonObjectWithoutKey(parameters, "sessionId");
            ipcParams.Set("jobId", JsonValue.FromString(jobId));
            return SendIpcCommand(requestId, "job.cancel", sessionId, ipcParams, ctx);
        }

        static CommandEnvelope SendIpcCommand(
            string requestId,
            string commandId,
            string sessionId,
            JsonValue parameters,
            CliContext ctx)
        {
            string appOverride = ctx != null ? ctx.AppOverride : null;
            string pipeOverride = ctx != null ? ctx.PipeOverride : null;
            string profileArg = ctx != null ? ctx.ProfileArg : null;

            string handshakeExe = "";
            if (!string.IsNullOrEmpty(appOverride))
            {
                string explicitGuiPath;
                bool explicitGuiMatch;
                string explicitGuiReason;
                string explicitGuiCode = ProbeGuiBinary(appOverride, out explicitGuiPath, out explicitGuiMatch, out explicitGuiReason);
                if (!explicitGuiMatch)
                {
                    int exit = string.Equals(explicitGuiCode, ErrorCodes.EDITION_MISMATCH, StringComparison.Ordinal)
                        ? ExitCodes.VersionOrEditionMismatch
                        : (string.Equals(explicitGuiCode, ErrorCodes.IO_ERROR, StringComparison.Ordinal) ? ExitCodes.IoError : ExitCodes.UnsupportedFeature);
                    return CommandEnvelope.Error(requestId, Profile, explicitGuiCode, explicitGuiCode, explicitGuiReason, exit);
                }
                handshakeExe = explicitGuiPath;
            }

            string pipeName;
            if (!string.IsNullOrEmpty(pipeOverride))
            {
                string pipeErr;
                if (!LocalPipeIpc.IsSafeLocalPipeName(pipeOverride, out pipeErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, pipeErr, ExitCodes.InvalidArgument);
                }
                pipeName = pipeOverride.Trim();
            }
            else
            {
                pipeName = LocalPipeIpc.BuildPipeName(EccentricSettings.Current.ProfileRoot);
            }

            string handshakeProfile = (!string.IsNullOrEmpty(profileArg) && string.IsNullOrEmpty(pipeOverride))
                ? EccentricSettings.Current.ProfileRoot
                : "";

            int timeoutMs = LocalPipeIpc.DefaultTimeoutMs;
            int? paramTimeout = null;
            JsonValue tVal = parameters != null ? parameters.Get("timeoutSeconds") : null;
            long tLong;
            if (tVal != null && tVal.AsInt(out tLong))
            {
                if (tLong < 1 || tLong > 600)
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Parameter 'timeoutSeconds' must be between 1 and 600.", ExitCodes.InvalidArgument);
                }
                paramTimeout = (int)tLong;
            }
            else if (ctx != null && ctx.TimeoutSeconds.HasValue)
            {
                if (ctx.TimeoutSeconds.Value < 1 || ctx.TimeoutSeconds.Value > 600)
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--timeout' must be between 1 and 600 seconds.", ExitCodes.InvalidArgument);
                }
                paramTimeout = ctx.TimeoutSeconds.Value;
            }

            if (paramTimeout.HasValue)
            {
                timeoutMs = string.Equals(commandId, "job.wait", StringComparison.Ordinal)
                    ? (paramTimeout.Value + 5) * 1000
                    : paramTimeout.Value * 1000;
            }
            else if (string.Equals(commandId, "session.request", StringComparison.Ordinal))
            {
                timeoutMs = Math.Max(LocalPipeIpc.DefaultTimeoutMs, 65000);
            }
            else if (string.Equals(commandId, "job.wait", StringComparison.Ordinal))
            {
                timeoutMs = 35000;
            }

            JsonValue ipcReq = JsonValue.Object();
            ipcReq.Set("schemaVersion", JsonValue.FromString("1.0"));
            ipcReq.Set("requestId", JsonValue.FromString(requestId));
            ipcReq.Set("command", JsonValue.FromString(commandId));
            if (!string.IsNullOrEmpty(sessionId))
            {
                ipcReq.Set("sessionId", JsonValue.FromString(sessionId));
            }
            ipcReq.Set("parameters", parameters ?? JsonValue.Object());
            LocalPipeIpc.EnsureHandshakeFields(ipcReq, handshakeExe, handshakeProfile);

            JsonValue respJson;
            string ipcCode;
            string ipcErr;
            if (!LocalPipeClient.TrySendRequest(pipeName, ipcReq, timeoutMs, out respJson, out ipcCode, out ipcErr))
            {
                string effectiveCode = string.IsNullOrEmpty(ipcCode) ? ErrorCodes.INTERNAL_ERROR : ipcCode;
                string subcode = effectiveCode == ErrorCodes.IO_ERROR ? null : effectiveCode;
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    effectiveCode,
                    subcode,
                    ipcErr,
                    ExitCodes.FromErrorCode(effectiveCode));
            }

            return CommandEnvelopeFromIpcResponse(requestId, respJson);
        }

        static CommandEnvelope CommandEnvelopeFromIpcResponse(string requestId, JsonValue respJson)
        {
            if (respJson == null || respJson.Kind != JsonKind.Object)
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.OUTCOME_UNKNOWN,
                    null,
                    "IPC server returned a non-object response envelope.",
                    ExitCodes.InternalError);
            }

            JsonValue okVal = respJson.Get("ok");
            JsonValue codeVal = respJson.Get("code");
            if (okVal == null || okVal.Kind != JsonKind.Bool || codeVal == null || codeVal.Kind != JsonKind.String || codeVal.StringValue.Length == 0)
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.OUTCOME_UNKNOWN,
                    null,
                    "IPC response envelope missing required 'ok' or 'code' fields.",
                    ExitCodes.InternalError);
            }

            bool ok = okVal.BoolValue;
            string code = codeVal.StringValue;
            string respReqId = requestId;
            JsonValue reqIdVal = respJson.Get("requestId");
            if (reqIdVal != null && reqIdVal.Kind == JsonKind.String && reqIdVal.StringValue.Length > 0)
            {
                respReqId = reqIdVal.StringValue;
            }

            JsonValue subVal = respJson.Get("subcode");
            string subcode = (subVal != null && subVal.Kind == JsonKind.String && subVal.StringValue.Length > 0)
                ? subVal.StringValue
                : null;

            JsonValue statusVal = respJson.Get("status");
            string status = (statusVal != null && statusVal.Kind == JsonKind.String && statusVal.StringValue.Length > 0)
                ? statusVal.StringValue
                : (ok ? "completed" : "error");

            JsonValue msgVal = respJson.Get("message");
            string message = (msgVal != null && msgVal.Kind == JsonKind.String) ? msgVal.StringValue : "";

            List<string> warnings = new List<string>();
            JsonValue warnVal = respJson.Get("warnings");
            if (warnVal != null && warnVal.Kind == JsonKind.Array)
            {
                for (int i = 0; i < warnVal.ArrayValue.Count; i++)
                {
                    JsonValue w = warnVal.ArrayValue[i];
                    if (w != null && w.Kind == JsonKind.String)
                    {
                        warnings.Add(w.StringValue);
                    }
                    else if (w != null && w.Kind == JsonKind.Object)
                    {
                        JsonValue wm = w.Get("message");
                        if (wm != null && wm.Kind == JsonKind.String)
                        {
                            warnings.Add(wm.StringValue);
                        }
                    }
                }
            }

            if (!ok)
            {
                return CommandEnvelope.Error(
                    respReqId,
                    Profile,
                    code,
                    subcode,
                    message,
                    ExitCodes.FromErrorCode(code),
                    warnings);
            }

            JsonValue dataVal = respJson.Get("data");
            JsonValue data = (dataVal != null && dataVal.Kind == JsonKind.Object) ? dataVal : null;

            List<ArtifactReceipt> artifacts = new List<ArtifactReceipt>();
            JsonValue artsVal = respJson.Get("artifacts");
            if (artsVal != null && artsVal.Kind == JsonKind.Array)
            {
                for (int i = 0; i < artsVal.ArrayValue.Count; i++)
                {
                    ArtifactReceipt rec;
                    string recErr;
                    if (ArtifactReceipt.TryFromJson(artsVal.ArrayValue[i], out rec, out recErr))
                    {
                        artifacts.Add(rec);
                    }
                }
            }

            return CommandEnvelope.Success(
                respReqId,
                Profile,
                message,
                data,
                artifacts,
                warnings,
                status,
                code);
        }

        // ------------------------------------------------------------------------------------------
        // Capture Handoff Handlers (M2)

        static CommandEnvelope HandleCapture(string requestId, string mode, JsonValue parameters, CliContext ctx)
        {
            string appOverride = ctx != null ? ctx.AppOverride : null;
            string outputPath, cacheRoot, workspace, callerLabel;
            CommandEnvelope argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "callerLabel", requestId, out callerLabel, out argErr)) return argErr;

            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
            int timeoutSeconds = GetOptionalInt(parameters, "timeoutSeconds", 120);
            if (timeoutSeconds < 5 || timeoutSeconds > 600)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "timeoutSeconds must be between 5 and 600.", ExitCodes.InvalidArgument);
            }

            int delaySeconds = 0;
            if (mode == "delay")
            {
                if (!TryGetRequiredInt(parameters, "delaySeconds", requestId, out delaySeconds, out argErr)) return argErr;
                string delayErr;
                if (!DelayCaptureConfig.TryValidateDelay(delaySeconds, out delayErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, delayErr, ExitCodes.InvalidArgument);
                }
            }

            int? monitorIndex = null;
            if (mode == "monitor" && parameters.Get("monitorIndex") != null && parameters.Get("monitorIndex").Kind != JsonKind.Null)
            {
                int mIdx;
                if (!TryGetRequiredInt(parameters, "monitorIndex", requestId, out mIdx, out argErr)) return argErr;
                if (mIdx < 0)
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Monitor index cannot be negative.", ExitCodes.InvalidArgument);
                }
                monitorIndex = mIdx;

                if (CooperativeCaptureLease.IsWindowsPlatform())
                {
                    MonitorDescriptor[] monitors = EnumerateMonitors();
                    MonitorDescriptor selected;
                    string monErr;
                    if (!MonitorSelector.TrySelectByIndex(monitors, mIdx, out selected, out monErr))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, monErr, ExitCodes.InvalidArgument);
                    }
                }
            }

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(outputPath))
            {
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOutput, out argErr)) return argErr;
            }
            else if (!string.IsNullOrEmpty(cacheRoot))
            {
                string crErr;
                if (!PathSafety.TryEnsureWritableRoot(cacheRoot, true, out crErr))
                {
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, crErr, ExitCodes.IoError);
                }
            }

            if (!string.IsNullOrEmpty(appOverride))
            {
                string explicitGuiPath;
                bool explicitGuiMatch;
                string explicitGuiReason;
                string explicitGuiCode = ProbeGuiBinary(appOverride, out explicitGuiPath, out explicitGuiMatch, out explicitGuiReason);
                if (!explicitGuiMatch)
                {
                    int exit = string.Equals(explicitGuiCode, ErrorCodes.EDITION_MISMATCH, StringComparison.Ordinal)
                        ? ExitCodes.VersionOrEditionMismatch
                        : (string.Equals(explicitGuiCode, ErrorCodes.IO_ERROR, StringComparison.Ordinal) ? ExitCodes.IoError : ExitCodes.UnsupportedFeature);
                    return CommandEnvelope.Error(requestId, Profile, explicitGuiCode, explicitGuiCode, explicitGuiReason, exit);
                }
            }

            if (!CooperativeCaptureLease.IsWindowsPlatform())
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    "Interactive desktop capture is unavailable on this host OS.",
                    ExitCodes.UnsupportedFeature);
            }

            string guiPath;
            bool guiMatch;
            string guiReason;
            string guiCode = ProbeGuiBinary(appOverride, out guiPath, out guiMatch, out guiReason);
            if (!guiMatch)
            {
                int exit = string.Equals(guiCode, ErrorCodes.EDITION_MISMATCH, StringComparison.Ordinal)
                    ? ExitCodes.VersionOrEditionMismatch
                    : ExitCodes.UnsupportedFeature;
                return CommandEnvelope.Error(requestId, Profile, guiCode, guiCode, guiReason, exit);
            }

            string effectiveCacheRoot = cacheRoot;
            if (string.IsNullOrEmpty(resolvedOutput) && string.IsNullOrEmpty(effectiveCacheRoot))
            {
                effectiveCacheRoot = Path.Combine(EccentricSettings.Current.ProfileRoot, "handoff-cache");
                string crErr;
                if (!PathSafety.TryEnsureWritableRoot(effectiveCacheRoot, true, out crErr))
                {
                    effectiveCacheRoot = Path.Combine(Path.GetTempPath(), "DisplayShot.Eccentric", "handoff-cache");
                    if (!PathSafety.TryEnsureWritableRoot(effectiveCacheRoot, true, out crErr))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, crErr, ExitCodes.IoError);
                    }
                }
            }

            string handoffDir = Path.Combine(Path.GetTempPath(), "DisplayShot.Eccentric.Handoff");
            string hErr;
            if (!PathSafety.TryEnsureWritableRoot(handoffDir, true, out hErr))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Unable to prepare handoff directory: " + hErr, ExitCodes.IoError);
            }

            string token = Guid.NewGuid().ToString("N");
            string reqFile = Path.Combine(handoffDir, "req_" + token + ".json");
            string resFile = Path.Combine(handoffDir, "res_" + token + ".json");

            CaptureHandoffRequest handoffReq = new CaptureHandoffRequest();
            handoffReq.Edition = Profile.Id;
            handoffReq.RequestId = requestId;
            handoffReq.CorrelationId = token;
            handoffReq.Mode = mode;
            handoffReq.DelaySeconds = delaySeconds;
            handoffReq.MonitorIndex = monitorIndex;
            handoffReq.OutputPath = resolvedOutput;
            handoffReq.CacheRoot = effectiveCacheRoot;
            handoffReq.AllowOverwrite = allowOverwrite;
            handoffReq.DeadlineUtc = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            handoffReq.CallerLabel = string.IsNullOrEmpty(callerLabel) ? "DisplayShot Eccentric CLI" : callerLabel;
            handoffReq.ResultFilePath = resFile;

            if (!InteractiveHandoff.WriteRequestAtomic(reqFile, handoffReq, false, out hErr))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Unable to write capture handoff request: " + hErr, ExitCodes.IoError);
            }

            try
            {
                string procArgs = "--capture-request \"" + reqFile + "\" --profile \"" + EccentricSettings.Current.ProfileRoot + "\"";
                ProcessStartInfo psi = new ProcessStartInfo(guiPath, procArgs);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(guiPath) ?? Environment.CurrentDirectory;

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INTERNAL_ERROR, null, "Failed to start DisplayShot.Eccentric.exe.", ExitCodes.InternalError);
                    }

                    CaptureHandoffResult handoffRes;
                    string waitCode, waitErr;
                    if (!WaitForResultOrExit(proc, resFile, handoffReq.DeadlineUtc, out handoffRes, out waitCode, out waitErr))
                    {
                        return CommandEnvelope.Error(requestId, Profile, waitCode, waitCode, waitErr, ExitCodes.FromErrorCode(waitCode));
                    }

                    if (!string.Equals(handoffRes.Edition, Profile.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.EDITION_MISMATCH, ErrorCodes.EDITION_MISMATCH, "Handoff result edition mismatch.", ExitCodes.VersionOrEditionMismatch);
                    }

                    if (handoffRes.Status != "completed")
                    {
                        string resCode = string.IsNullOrEmpty(handoffRes.Code) ? ErrorCodes.INTERNAL_ERROR : handoffRes.Code;
                        return CommandEnvelope.Error(
                            requestId,
                            Profile,
                            resCode,
                            handoffRes.Subcode,
                            handoffRes.Message,
                            ExitCodes.FromErrorCode(resCode));
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("mode", JsonValue.FromString(mode));
                    List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                    if (handoffRes.Artifact != null)
                    {
                        arts.Add(handoffRes.Artifact);
                        data.Set("artifactId", JsonValue.FromString(handoffRes.Artifact.ArtifactId));
                        data.Set("path", handoffRes.Artifact.Path != null ? JsonValue.FromString(handoffRes.Artifact.Path) : JsonValue.Null());
                        if (handoffRes.Artifact.WidthPx.HasValue) data.Set("widthPx", JsonValue.FromInt(handoffRes.Artifact.WidthPx.Value));
                        if (handoffRes.Artifact.HeightPx.HasValue) data.Set("heightPx", JsonValue.FromInt(handoffRes.Artifact.HeightPx.Value));
                    }
                    return CommandEnvelope.Success(requestId, Profile, handoffRes.Message, data, arts);
                }
            }
            finally
            {
                TryDeleteQuiet(reqFile);
                TryDeleteQuiet(resFile);
            }
        }

        static bool WaitForResultOrExit(
            Process proc,
            string resultPath,
            DateTime deadlineUtc,
            out CaptureHandoffResult result,
            out string code,
            out string error)
        {
            result = null;
            DateTime deadline = deadlineUtc.ToUniversalTime();

            while (true)
            {
                if (File.Exists(resultPath))
                {
                    if (InteractiveHandoff.WaitForResult(resultPath, DateTime.UtcNow.AddSeconds(2), out result, out code, out error))
                    {
                        return true;
                    }
                    return false;
                }

                if (proc.HasExited)
                {
                    if (File.Exists(resultPath))
                    {
                        return InteractiveHandoff.WaitForResult(resultPath, DateTime.UtcNow.AddSeconds(2), out result, out code, out error);
                    }
                    code = ErrorCodes.OUTCOME_UNKNOWN;
                    error = "DisplayShot.Eccentric.exe exited (code " + proc.ExitCode.ToString(CultureInfo.InvariantCulture) + ") before publishing capture handoff result.";
                    return false;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    code = ErrorCodes.TIMEOUT;
                    error = "Timed out waiting for capture handoff result.";
                    return false;
                }

                Thread.Sleep(50);
            }
        }

        static MonitorDescriptor[] EnumerateMonitors()
        {
            Screen[] screens = Screen.AllScreens;
            MonitorDescriptor[] list = new MonitorDescriptor[screens.Length];
            for (int i = 0; i < screens.Length; i++)
            {
                MonitorDescriptor d = new MonitorDescriptor();
                d.Index = i;
                d.DeviceName = screens[i].DeviceName ?? "";
                d.Bounds = IntRect.FromDrawingRectangle(screens[i].Bounds);
                d.WorkingArea = IntRect.FromDrawingRectangle(screens[i].WorkingArea);
                d.IsPrimary = screens[i].Primary;
                d.ScaleFactor = 1.0f;
                list[i] = d;
            }
            return list;
        }

        // ------------------------------------------------------------------------------------------
        // Clipboard Handlers (M2)

        static CommandEnvelope HandleClipboardWriteImage(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            Bitmap bmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out bmp, out header, out code, out err))
            {
                return ErrorFromCodec(requestId, code, err);
            }

            using (bmp)
            {
                if (!CooperativeCaptureLease.IsWindowsPlatform())
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.UNSUPPORTED_FEATURE,
                        ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                        "Windows STA clipboard is unavailable on this host OS.",
                        ExitCodes.UnsupportedFeature);
                }

                ClipboardWriteResult res = ClipboardService.WriteImage(bmp);
                if (!res.Ok)
                {
                    string c = string.IsNullOrEmpty(res.Code) ? ErrorCodes.CLIPBOARD_BUSY : res.Code;
                    return CommandEnvelope.Error(requestId, Profile, c, c, res.Message, ExitCodes.FromErrorCode(c));
                }

                JsonValue data = JsonValue.Object();
                data.Set("mode", JsonValue.FromString(res.Mode));
                data.Set("widthPx", JsonValue.FromInt(bmp.Width));
                data.Set("heightPx", JsonValue.FromInt(bmp.Height));
                data.Set("attempts", JsonValue.FromInt(res.Attempts));
                return CommandEnvelope.Success(requestId, Profile, "Image copied to clipboard.", data);
            }
        }

        static CommandEnvelope HandleClipboardWriteFile(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace, cacheRoot;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            if (!File.Exists(resolvedInput))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Input file does not exist: " + resolvedInput, ExitCodes.IoError);
            }

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            string targetPath = resolvedInput;
            if (!string.IsNullOrEmpty(cacheRoot))
            {
                LeaseEntry leaseEntry;
                if (!TryMaterializeLeasedPng(requestId, resolvedInput, cacheRoot, ttlMinutes, out leaseEntry, out argErr))
                {
                    return argErr;
                }
                targetPath = leaseEntry.Path;
                arts.Add(leaseEntry.ToReceipt());
            }

            if (!CooperativeCaptureLease.IsWindowsPlatform())
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    "Windows STA clipboard is unavailable on this host OS.",
                    ExitCodes.UnsupportedFeature);
            }

            ClipboardWriteResult res = ClipboardService.WriteFileDrop(targetPath);
            if (!res.Ok)
            {
                string c = string.IsNullOrEmpty(res.Code) ? ErrorCodes.CLIPBOARD_BUSY : res.Code;
                return CommandEnvelope.Error(requestId, Profile, c, c, res.Message, ExitCodes.FromErrorCode(c));
            }

            JsonValue data = JsonValue.Object();
            data.Set("mode", JsonValue.FromString(res.Mode));
            data.Set("path", JsonValue.FromString(targetPath));
            data.Set("attempts", JsonValue.FromInt(res.Attempts));
            return CommandEnvelope.Success(requestId, Profile, "File drop copied to clipboard.", data, arts);
        }

        static CommandEnvelope HandleClipboardWritePath(string requestId, JsonValue parameters, CliContext ctx)
        {
            string inputPath, workspace, cacheRoot, quoteRaw;
            CommandEnvelope argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "quote", requestId, out quoteRaw, out argErr)) return argErr;
            int ttlMinutes = GetOptionalInt(parameters, "ttlMinutes", ResourceBudgets.DefaultLeaseMinutes);

            PathQuoteStyle quoteStyle = PathQuoteStyle.None;
            if (!string.IsNullOrEmpty(quoteRaw))
            {
                if (!ClipboardFormatting.TryParseQuoteStyle(quoteRaw, out quoteStyle))
                {
                    return CommandEnvelope.Error(
                        requestId,
                        Profile,
                        ErrorCodes.INVALID_ARGUMENT,
                        null,
                        "Invalid quote style '" + quoteRaw + "'. Expected: none, powershell, cmd, or posix.",
                        ExitCodes.InvalidArgument);
                }
            }

            string resolvedInput;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedInput, out argErr)) return argErr;

            if (!File.Exists(resolvedInput))
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Input file does not exist: " + resolvedInput, ExitCodes.IoError);
            }

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            string targetPath = resolvedInput;
            if (!string.IsNullOrEmpty(cacheRoot))
            {
                LeaseEntry leaseEntry;
                if (!TryMaterializeLeasedPng(requestId, resolvedInput, cacheRoot, ttlMinutes, out leaseEntry, out argErr))
                {
                    return argErr;
                }
                targetPath = leaseEntry.Path;
                arts.Add(leaseEntry.ToReceipt());
            }

            string formattedPath;
            try
            {
                formattedPath = ClipboardFormatting.FormatPathForShell(targetPath, quoteStyle);
            }
            catch (Exception ex)
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, ex.Message, ExitCodes.InvalidArgument);
            }

            if (!CooperativeCaptureLease.IsWindowsPlatform())
            {
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    "Windows STA clipboard is unavailable on this host OS.",
                    ExitCodes.UnsupportedFeature);
            }

            ClipboardWriteResult res = ClipboardService.WritePathText(targetPath, quoteStyle);
            if (!res.Ok)
            {
                string c = string.IsNullOrEmpty(res.Code) ? ErrorCodes.CLIPBOARD_BUSY : res.Code;
                return CommandEnvelope.Error(requestId, Profile, c, c, res.Message, ExitCodes.FromErrorCode(c));
            }

            JsonValue data = JsonValue.Object();
            data.Set("mode", JsonValue.FromString(res.Mode));
            data.Set("path", JsonValue.FromString(targetPath));
            data.Set("formattedPath", JsonValue.FromString(formattedPath));
            data.Set("quoteStyle", JsonValue.FromString(QuoteStyleName(quoteStyle)));
            data.Set("attempts", JsonValue.FromInt(res.Attempts));
            return CommandEnvelope.Success(requestId, Profile, "Formatted path copied to clipboard.", data, arts);
        }

        static string QuoteStyleName(PathQuoteStyle style)
        {
            switch (style)
            {
                case PathQuoteStyle.PowerShell: return "powershell";
                case PathQuoteStyle.Cmd: return "cmd";
                case PathQuoteStyle.Posix: return "posix";
                default: return "none";
            }
        }

        static bool TryMaterializeLeasedPng(
            string requestId,
            string resolvedInput,
            string cacheRoot,
            int ttlMinutes,
            out LeaseEntry entry,
            out CommandEnvelope errorEnvelope)
        {
            entry = null;
            errorEnvelope = null;

            string crErr;
            if (!PathSafety.TryEnsureWritableRoot(cacheRoot, true, out crErr))
            {
                errorEnvelope = CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, crErr, ExitCodes.IoError);
                return false;
            }

            Bitmap bmp;
            ImageHeaderInfo header;
            string code, err;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInput, out bmp, out header, out code, out err))
            {
                errorEnvelope = ErrorFromCodec(requestId, code, err);
                return false;
            }

            byte[] pngBytes;
            int w, h;
            using (bmp)
            {
                w = bmp.Width;
                h = bmp.Height;
                pngBytes = EncodeCleanPngBytes(bmp);
            }

            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            int swept;
            store.SweepExpired(out swept);
            if (!store.CreateLeasedArtifact(pngBytes, ".png", "image", "image/png", w, h, Profile.Id, ttlMinutes, false, out entry, out code, out err))
            {
                errorEnvelope = CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
                return false;
            }

            return true;
        }

        // ------------------------------------------------------------------------------------------
        // Settings Safe Inspect Handler (M2)

        static CommandEnvelope HandleSettingsInspectSafe(string requestId, JsonValue parameters, CliContext ctx)
        {
            EccentricSettings cfg = EccentricSettings.Current;
            JsonValue data = JsonValue.Object();
            data.Set("historyMode", JsonValue.FromString(cfg.HistoryMode));
            data.Set("defaultFormat", JsonValue.FromString(cfg.DefaultFormat));
            data.Set("jpegQuality", JsonValue.FromInt(cfg.JpegQuality));
            data.Set("preferredClipboardMode", JsonValue.FromString(cfg.PreferredClipboardMode));
            data.Set("rememberStylePerTool", JsonValue.FromBool(cfg.RememberStylePerTool));
            data.Set("globalHotkeyEnabled", JsonValue.FromBool(cfg.GlobalHotkeyEnabled));
            return CommandEnvelope.Success(requestId, Profile, "Safe preference flags retrieved.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Shared Helpers

        static bool ContainsRedactObject(IList<AnnotationObject> objects)
        {
            if (objects == null)
            {
                return false;
            }
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i] != null && objects[i].Kind == AnnotationKind.Redact)
                {
                    return true;
                }
            }
            return false;
        }

        static string ResolveSessionId(JsonValue parameters, CliContext ctx)
        {
            if (ctx != null && !string.IsNullOrEmpty(ctx.RequestSessionId))
            {
                return ctx.RequestSessionId;
            }
            if (parameters != null)
            {
                JsonValue v = parameters.Get("sessionId");
                if (v != null && v.Kind == JsonKind.String && v.StringValue.Trim().Length > 0)
                {
                    return v.StringValue.Trim();
                }
            }
            return null;
        }

        static bool TryRequireSessionId(JsonValue parameters, CliContext ctx, string requestId, out string sessionId, out CommandEnvelope errEnv)
        {
            sessionId = ResolveSessionId(parameters, ctx);
            if (string.IsNullOrEmpty(sessionId))
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.APPROVAL_REQUIRED, null, "An active '--session <id>' (or request envelope 'sessionId') is required for this command.", ExitCodes.ApprovalDenied);
                return false;
            }
            if (!IsValidIdentifier(sessionId, 1, 128))
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Invalid 'sessionId' format.", ExitCodes.InvalidArgument);
                return false;
            }
            errEnv = null;
            return true;
        }

        static JsonValue CloneJsonObjectWithoutKey(JsonValue src, string excludeKey)
        {
            JsonValue copy = JsonValue.Object();
            if (src != null && src.Kind == JsonKind.Object)
            {
                for (int i = 0; i < src.Keys.Count; i++)
                {
                    string k = src.Keys[i];
                    if (!string.Equals(k, excludeKey, StringComparison.Ordinal))
                    {
                        copy.Set(k, src.Get(k));
                    }
                }
            }
            return copy;
        }

        static bool TryGetRequiredArtifactId(JsonValue parameters, string requestId, out string artifactId, out CommandEnvelope errEnv)
        {
            return TryGetRequiredStringWithFallback(parameters, "artifactId", "id", requestId, out artifactId, out errEnv);
        }

        static bool TryGetRequiredStringWithFallback(
            JsonValue parameters,
            string primaryKey,
            string fallbackKey,
            string requestId,
            out string val,
            out CommandEnvelope errEnv)
        {
            if (parameters != null && parameters.Get(primaryKey) != null)
            {
                return TryGetRequiredString(parameters, primaryKey, requestId, out val, out errEnv);
            }
            if (parameters != null && !string.IsNullOrEmpty(fallbackKey) && parameters.Get(fallbackKey) != null)
            {
                return TryGetRequiredString(parameters, fallbackKey, requestId, out val, out errEnv);
            }
            return TryGetRequiredString(parameters, primaryKey, requestId, out val, out errEnv);
        }

        static bool TryGetOptionalStringWithFallback(
            JsonValue parameters,
            string primaryKey,
            string fallbackKey,
            string requestId,
            out string val,
            out CommandEnvelope errEnv)
        {
            if (parameters != null && parameters.Get(primaryKey) != null)
            {
                return TryGetOptionalStringArg(parameters, primaryKey, requestId, out val, out errEnv);
            }
            if (parameters != null && !string.IsNullOrEmpty(fallbackKey) && parameters.Get(fallbackKey) != null)
            {
                return TryGetOptionalStringArg(parameters, fallbackKey, requestId, out val, out errEnv);
            }
            val = null;
            errEnv = null;
            return true;
        }

        static bool TryGetRequiredNonNegativeInt(JsonValue parameters, string key, string requestId, out int val, out CommandEnvelope errEnv)
        {
            if (!TryGetRequiredInt(parameters, key, requestId, out val, out errEnv))
            {
                return false;
            }
            if (val < 0)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Parameter '" + key + "' cannot be negative.", ExitCodes.InvalidArgument);
                return false;
            }
            return true;
        }

        static bool TryGetOptionalNonNegativeInt(JsonValue parameters, string key, string requestId, out int? val, out CommandEnvelope errEnv)
        {
            return TryGetOptionalBoundedInt(parameters, key, 0, int.MaxValue, requestId, out val, out errEnv);
        }

        static bool TryGetOptionalBoundedInt(
            JsonValue parameters,
            string key,
            int min,
            int max,
            string requestId,
            out int? val,
            out CommandEnvelope errEnv)
        {
            val = null;
            errEnv = null;
            if (parameters == null)
            {
                return true;
            }
            JsonValue v = parameters.Get(key);
            if (v == null || v.Kind == JsonKind.Null)
            {
                return true;
            }
            long l;
            if (!v.AsInt(out l) || l < min || l > max)
            {
                errEnv = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    null,
                    string.Format(CultureInfo.InvariantCulture, "Parameter '{0}' must be an integer between {1} and {2}.", key, min, max),
                    ExitCodes.InvalidArgument);
                return false;
            }
            val = (int)l;
            return true;
        }

        static bool TryGetOptionalBoundedDouble(
            JsonValue parameters,
            string key,
            double min,
            double max,
            string requestId,
            out double? val,
            out CommandEnvelope errEnv)
        {
            val = null;
            errEnv = null;
            if (parameters == null)
            {
                return true;
            }
            JsonValue v = parameters.Get(key);
            if (v == null || v.Kind == JsonKind.Null)
            {
                return true;
            }
            double d;
            if (!v.AsDouble(out d) || double.IsNaN(d) || double.IsInfinity(d) || d < min || d > max)
            {
                errEnv = CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.INVALID_ARGUMENT,
                    null,
                    string.Format(CultureInfo.InvariantCulture, "Parameter '{0}' must be a finite number between {1} and {2}.", key, min, max),
                    ExitCodes.InvalidArgument);
                return false;
            }
            val = d;
            return true;
        }

        static bool TryExtractHistoryIds(
            JsonValue parameters,
            bool requireAtLeastOne,
            string requestId,
            out JsonValue idsArray,
            out CommandEnvelope errEnv)
        {
            idsArray = null;
            errEnv = null;

            JsonValue rawIds = parameters.Get("ids");
            if (rawIds == null) rawIds = parameters.Get("entryIds");

            if (rawIds != null && rawIds.Kind != JsonKind.Null)
            {
                JsonValue parsed = JsonValue.Array();
                if (rawIds.Kind == JsonKind.Array)
                {
                    for (int i = 0; i < rawIds.ArrayValue.Count; i++)
                    {
                        JsonValue item = rawIds.ArrayValue[i];
                        if (item == null || item.Kind != JsonKind.String || item.StringValue.Trim().Length == 0)
                        {
                            errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "History IDs array must contain non-empty strings.", ExitCodes.InvalidArgument);
                            return false;
                        }
                        parsed.Add(JsonValue.FromString(item.StringValue.Trim()));
                    }
                }
                else if (rawIds.Kind == JsonKind.String)
                {
                    string[] parts = rawIds.StringValue.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string trimmed = parts[i].Trim();
                        if (trimmed.Length > 0)
                        {
                            parsed.Add(JsonValue.FromString(trimmed));
                        }
                    }
                }
                else
                {
                    errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Parameter 'ids' must be an array of IDs or comma-separated string.", ExitCodes.InvalidArgument);
                    return false;
                }

                if (parsed.ArrayValue.Count == 0)
                {
                    errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "History IDs list cannot be empty.", ExitCodes.InvalidArgument);
                    return false;
                }
                idsArray = parsed;
                return true;
            }

            JsonValue singleId = parameters.Get("entryId");
            if (singleId == null) singleId = parameters.Get("id");
            if (singleId != null && singleId.Kind != JsonKind.Null)
            {
                if (singleId.Kind != JsonKind.String || singleId.StringValue.Trim().Length == 0)
                {
                    errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "History entry ID must be a non-empty string.", ExitCodes.InvalidArgument);
                    return false;
                }
                JsonValue parsed = JsonValue.Array();
                parsed.Add(JsonValue.FromString(singleId.StringValue.Trim()));
                idsArray = parsed;
                return true;
            }

            if (requireAtLeastOne)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "History operation requires '--ids <id1,id2>' (or '--id <id>').", ExitCodes.InvalidArgument);
                return false;
            }

            return true;
        }

        static string ProbeGuiBinary(string appOverride, out string guiPath, out bool guiMatch, out string reason)
        {
            guiMatch = false;
            if (!string.IsNullOrEmpty(appOverride))
            {
                string resolveErr;
                if (!PathSafety.TryResolveLocalPath(appOverride, out guiPath, out resolveErr))
                {
                    reason = resolveErr;
                    return ErrorCodes.IO_ERROR;
                }
                if (!File.Exists(guiPath))
                {
                    reason = "Explicit '--app' GUI executable does not exist: " + guiPath;
                    return ErrorCodes.GUI_NOT_FOUND;
                }
            }
            else
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                guiPath = Path.Combine(baseDir, Profile.ExeName);
                if (!File.Exists(guiPath))
                {
                    reason = "Adjacent GUI executable '" + Profile.ExeName + "' not found next to CLI.";
                    return ErrorCodes.GUI_NOT_FOUND;
                }
            }

            string fileName = Path.GetFileName(guiPath);
            if (string.Equals(fileName, EditionProfile.Basic.ExeName, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Target GUI binary '" + guiPath + "' is DisplayShot Basic, not DisplayShot Eccentric.";
                return ErrorCodes.EDITION_MISMATCH;
            }

            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(guiPath);
                if (!string.IsNullOrEmpty(fvi.ProductName))
                {
                    if (string.Equals(fvi.ProductName.Trim(), EditionProfile.Basic.DisplayName, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "Target GUI binary product is '" + fvi.ProductName + "' (Basic), expected '" + Profile.DisplayName + "'.";
                        return ErrorCodes.EDITION_MISMATCH;
                    }
                    if (!string.Equals(fvi.ProductName.Trim(), Profile.DisplayName, StringComparison.OrdinalIgnoreCase))
                    {
                        reason = "Target GUI binary product '" + fvi.ProductName + "' does not match '" + Profile.DisplayName + "'.";
                        return ErrorCodes.EDITION_MISMATCH;
                    }
                }
                else if (!string.Equals(fileName, Profile.ExeName, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Target GUI binary '" + fileName + "' cannot be verified as DisplayShot Eccentric.";
                    return ErrorCodes.EDITION_MISMATCH;
                }
            }
            catch (Exception ex)
            {
                reason = "Unable to inspect target GUI binary '" + guiPath + "': " + ex.Message;
                return ErrorCodes.EDITION_MISMATCH;
            }

            guiMatch = true;
            reason = null;
            return ErrorCodes.OK;
        }

        static bool TrySaveOrLeaseBitmap(
            string requestId,
            Bitmap bmp,
            string resolvedOutput,
            string cacheRoot,
            string format,
            int quality,
            bool allowOverwrite,
            bool stripMetadata,
            int ttlMinutes,
            bool redacted,
            int? documentRevision,
            SourceToOutputTransform transform,
            out ArtifactReceipt receipt,
            out CommandEnvelope errorEnvelope)
        {
            receipt = null;
            errorEnvelope = null;

            string code, err;
            if (!string.IsNullOrEmpty(resolvedOutput))
            {
                if (!ImageFileCodec.TrySaveBitmapAtomic(
                    bmp,
                    resolvedOutput,
                    format,
                    quality,
                    allowOverwrite,
                    stripMetadata,
                    "user_export",
                    null,
                    redacted,
                    documentRevision,
                    transform,
                    out receipt,
                    out code,
                    out err))
                {
                    errorEnvelope = ErrorFromCodec(requestId, code, err);
                    return false;
                }
                return true;
            }

            string crErr;
            if (!PathSafety.TryEnsureWritableRoot(cacheRoot, true, out crErr))
            {
                errorEnvelope = CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, crErr, ExitCodes.IoError);
                return false;
            }

            byte[] pngBytes = EncodeCleanPngBytes(bmp);
            ArtifactLeaseStore store = new ArtifactLeaseStore(cacheRoot);
            int swept;
            store.SweepExpired(out swept);
            LeaseEntry entry;
            if (!store.CreateLeasedArtifact(pngBytes, ".png", "image", "image/png", bmp.Width, bmp.Height, Profile.Id, ttlMinutes, redacted, out entry, out code, out err))
            {
                errorEnvelope = CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodes.FromErrorCode(code));
                return false;
            }

            receipt = entry.ToReceipt();
            receipt.DocumentRevision = documentRevision;
            if (transform != null)
            {
                receipt.Transform = transform;
            }
            return true;
        }

        static byte[] EncodeCleanPngBytes(Bitmap bmp)
        {
            using (Bitmap clean = ImageFileCodec.CloneClean32bppArgb(bmp))
            using (MemoryStream ms = new MemoryStream())
            {
                clean.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        static bool TryResolveScopedInputPath(string requestId, string workspace, string rawPath, out string resolved, out CommandEnvelope errEnv)
        {
            resolved = null;
            errEnv = null;
            string err;
            if (!string.IsNullOrEmpty(workspace))
            {
                if (!PathSafety.TryValidateWithinRoot(workspace, rawPath, out resolved, out err))
                {
                    errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, err, ExitCodes.IoError);
                    return false;
                }
                return true;
            }
            if (!PathSafety.TryResolveLocalPath(rawPath, out resolved, out err))
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, ErrorCodes.PATH_OUT_OF_SCOPE, err, ExitCodes.IoError);
                return false;
            }
            return true;
        }

        static bool TryResolveScopedOutputPath(string requestId, string workspace, string rawPath, out string resolved, out CommandEnvelope errEnv)
        {
            return TryResolveScopedInputPath(requestId, workspace, rawPath, out resolved, out errEnv);
        }

        static bool TryLoadJsonFile(string requestId, string fullPath, out JsonValue json, out CommandEnvelope errEnv)
        {
            json = null;
            errEnv = null;
            if (!File.Exists(fullPath))
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "JSON file does not exist: " + fullPath, ExitCodes.IoError);
                return false;
            }

            try
            {
                FileInfo fi = new FileInfo(fullPath);
                if (fi.Length > ResourceBudgets.MaxRequestBytes)
                {
                    errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.LIMIT_EXCEEDED, null, "JSON file exceeds maximum size limit.", ExitCodes.LimitExceeded);
                    return false;
                }
                string text = File.ReadAllText(fullPath, new UTF8Encoding(false));
                json = StrictJson.Parse(text, ResourceBudgets.MaxRequestBytes, ResourceBudgets.MaxJsonDepth);
                return true;
            }
            catch (JsonValidationException ex)
            {
                string c = string.IsNullOrEmpty(ex.ErrorCode) ? ErrorCodes.INVALID_ARGUMENT : ex.ErrorCode;
                errEnv = CommandEnvelope.Error(requestId, Profile, c, ex.Subcode, ex.Message, ExitCodes.FromErrorCode(c));
                return false;
            }
            catch (Exception ex)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Unable to read JSON file '" + fullPath + "': " + ex.Message, ExitCodes.IoError);
                return false;
            }
        }

        static CommandEnvelope ErrorFromCodec(string requestId, string code, string err)
        {
            string effective = string.IsNullOrEmpty(code) ? ErrorCodes.IO_ERROR : code;
            string subcode = null;
            if (effective == ErrorCodes.INVALID_ARGUMENT && err != null
                && (err.IndexOf("corrupt", StringComparison.OrdinalIgnoreCase) >= 0
                    || err.IndexOf("Truncated", StringComparison.OrdinalIgnoreCase) >= 0
                    || err.IndexOf("Unrecognized", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                subcode = ErrorCodes.CORRUPT_OR_TRUNCATED_INPUT;
            }
            return CommandEnvelope.Error(requestId, Profile, effective, subcode, err, ExitCodes.FromErrorCode(effective));
        }

        static bool TryGetRequiredPathArg(JsonValue parameters, string key, string requestId, out string val, out CommandEnvelope errEnv)
        {
            return TryGetRequiredString(parameters, key, requestId, out val, out errEnv);
        }

        static bool TryGetOptionalPathArg(JsonValue parameters, string key, string requestId, out string val, out CommandEnvelope errEnv)
        {
            return TryGetOptionalStringArg(parameters, key, requestId, out val, out errEnv);
        }

        static bool TryGetRequiredCacheRoot(JsonValue parameters, string requestId, out string cacheRoot, out CommandEnvelope errEnv)
        {
            errEnv = null;
            cacheRoot = null;
            JsonValue v = parameters.Get("cacheRoot");
            if (v == null || v.Kind == JsonKind.Null)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, "Required '--cache-root <dir>' was not provided.", ExitCodes.IoError);
                return false;
            }
            if (v.Kind != JsonKind.String || v.StringValue.Trim().Length == 0)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.NEEDS_WRITABLE_ROOT, ErrorCodes.NEEDS_WRITABLE_ROOT, "Parameter 'cacheRoot' must be a non-empty local directory path.", ExitCodes.IoError);
                return false;
            }
            cacheRoot = v.StringValue;
            return true;
        }

        static bool TryGetRequiredString(JsonValue parameters, string key, string requestId, out string val, out CommandEnvelope errEnv)
        {
            val = null;
            errEnv = null;
            JsonValue v = parameters.Get(key);
            if (v == null || v.Kind != JsonKind.String || v.StringValue.Trim().Length == 0)
            {
                string msg = string.Equals(key, "workspace", StringComparison.Ordinal)
                    ? "Missing or invalid required parameter 'workspace' (pass --workspace <dir> containing the target file)."
                    : ("Missing or invalid required parameter '" + key + "'.");
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, msg, ExitCodes.InvalidArgument);
                return false;
            }
            val = v.StringValue;
            return true;
        }

        static bool TryGetOptionalStringArg(JsonValue parameters, string key, string requestId, out string val, out CommandEnvelope errEnv)
        {
            string err;
            if (!TryGetOptionalString(parameters, key, out val, out err))
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, err, ExitCodes.InvalidArgument);
                return false;
            }
            errEnv = null;
            return true;
        }

        static bool TryGetOptionalString(JsonValue parameters, string key, out string val, out string err)
        {
            val = null;
            err = null;
            JsonValue v = parameters.Get(key);
            if (v == null || v.Kind == JsonKind.Null)
            {
                return true;
            }
            if (v.Kind != JsonKind.String)
            {
                err = "Parameter '" + key + "' must be a string.";
                return false;
            }
            val = v.StringValue;
            return true;
        }

        static bool TryGetRequiredInt(JsonValue parameters, string key, string requestId, out int val, out CommandEnvelope errEnv)
        {
            val = 0;
            errEnv = null;
            JsonValue v = parameters.Get(key);
            long l;
            if (v == null || !v.AsInt(out l) || l < int.MinValue || l > int.MaxValue)
            {
                errEnv = CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Missing or invalid integer parameter '" + key + "'.", ExitCodes.InvalidArgument);
                return false;
            }
            val = (int)l;
            return true;
        }

        static int GetOptionalInt(JsonValue parameters, string key, int defaultValue)
        {
            JsonValue v = parameters.Get(key);
            long l;
            if (v != null && v.AsInt(out l) && l >= int.MinValue && l <= int.MaxValue)
            {
                return (int)l;
            }
            return defaultValue;
        }

        static bool GetOptionalBool(JsonValue parameters, string key, bool defaultValue)
        {
            JsonValue v = parameters.Get(key);
            if (v != null && v.Kind == JsonKind.Bool)
            {
                return v.BoolValue;
            }
            return defaultValue;
        }

        static string ExtensionForFormat(string fmt)
        {
            if (string.IsNullOrEmpty(fmt)) return ".png";
            string t = fmt.Trim().ToLowerInvariant().TrimStart('.');
            if (t == "png") return ".png";
            if (t == "jpg" || t == "jpeg") return ".jpg";
            if (t == "bmp") return ".bmp";
            if (t == "gif") return ".gif";
            if (t == "tif" || t == "tiff") return ".tif";
            return null;
        }

        static string TryGetSelfSha256()
        {
            try
            {
                Assembly asm = Assembly.GetEntryAssembly();
                string loc = asm != null ? asm.Location : null;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc))
                {
                    return CryptoHash.Sha256FileHex(loc);
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        static bool IsValidIdentifier(string s, int minLen, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length < minLen || s.Length > maxLen) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                    || c == '.' || c == '_' || c == ':' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        static bool IsValidDottedCommand(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 3 || s.Length > 64) return false;
            int dot = s.IndexOf('.');
            if (dot <= 0 || dot == s.Length - 1) return false;
            string[] parts = s.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length == 0 || p[0] < 'a' || p[0] > 'z') return false;
                for (int j = 1; j < p.Length; j++)
                {
                    char c = p[j];
                    if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')) return false;
                }
            }
            return true;
        }

        static void TryDeleteQuiet(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
