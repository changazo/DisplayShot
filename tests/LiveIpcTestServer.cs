using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;
using DisplayShot.Eccentric.Ui;

namespace DisplayShot.Tests
{
    /// <summary>
    /// Minimal standalone named-pipe EccentricIpcHost test harness used by run_adversarial_suite.py
    /// to verify real live MCP EOF session revocation (R-29) end-to-end across process boundaries.
    /// </summary>
    internal static class LiveIpcTestServer
    {
        public static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: LiveIpcTestServer.exe <pipeName> <profileDir>");
                return 2;
            }
            string pipeName = args[0];
            string profileDir = args[1];
            Directory.CreateDirectory(profileDir);

            SessionManager sessions = new SessionManager();
            PinStateStore pinStore = new PinStateStore();
            HistoryStore history = new HistoryStore(
                Path.Combine(profileDir, "spool"),
                Path.Combine(profileDir, "kept"),
                HistoryRetentionMode.SessionOnly);
            ArtifactLeaseStore leases = new ArtifactLeaseStore(Path.Combine(profileDir, "cache"));

            using (EccentricIpcHost host = new EccentricIpcHost(
                pipeName,
                Path.Combine(profileDir, "DisplayShot.Eccentric.exe"),
                profileDir,
                sessions,
                pinStore,
                history,
                leases,
                null,
                null,
                delegate(SessionGrant g) { return true; }))
            {
                host.Start();
                Console.Out.WriteLine("READY " + pipeName);
                Console.Out.Flush();
                // Wait until parent closes stdin (or sends QUIT)
                string line = Console.In.ReadLine();
                GC.KeepAlive(line);
                host.Stop();
            }
            return 0;
        }
    }
}
