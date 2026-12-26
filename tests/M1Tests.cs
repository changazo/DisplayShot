using System;
using System.Drawing;
using System.IO;
using System.Threading;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Tests
{
    internal static class M1Tests
    {
        static int passed;
        static int failed;

        static void Check(string name, bool condition, string detail)
        {
            if (condition)
            {
                passed++;
                Console.WriteLine("PASS: " + name);
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL: " + name + (string.IsNullOrEmpty(detail) ? "" : " -- " + detail));
            }
        }

        static int Main()
        {
            TestEditionIdentities();
            TestProtocolCompatibility();
            TestCooperativeCaptureLease();
            TestInstancePathGuard();
            TestGeometryAndTopology();
            TestIniAndPathSafety();
            TestEccentricSettingsAndMigration();

            Console.WriteLine("M1 Summary: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void TestEditionIdentities()
        {
            EditionProfile b = EditionProfile.Basic;
            EditionProfile e = EditionProfile.Eccentric;
            Check("M1-ID-01 distinct IDs", b.Id == "basic" && e.Id == "eccentric", "");
            Check("M1-ID-02 distinct EXEs", b.ExeName == "DisplayShot.exe" && e.ExeName == "DisplayShot.Eccentric.exe", "");
            Check("M1-ID-03 distinct CLIs", b.CliExeName == "DisplayShot.Basic.Cli.exe" && e.CliExeName == "DisplayShot.Eccentric.Cli.exe", "");
            Check("M1-ID-04 distinct INIs", b.IniFileName == "DisplayShot.ini" && e.IniFileName == "DisplayShot.Eccentric.ini", "");
            Check("M1-ID-05 distinct Run keys", b.RunValueName == "DisplayShot" && e.RunValueName == "DisplayShot.Eccentric", "");
            Check("M1-ID-06 distinct mutexes", b.SingleInstanceMutex != e.SingleInstanceMutex && b.BackgroundMutex != e.BackgroundMutex, "");
            Check("M1-ID-07 distinct window titles", b.OverlayTitle != e.OverlayTitle && b.BackgroundWindowTitle != e.BackgroundWindowTitle, "");
            Check("M1-ID-08 Eccentric does not steal Ctrl+Alt+X", b.DefaultHotkeyEnabled && b.DefaultHotkeyLabel == "Ctrl+Alt+X" && !e.DefaultHotkeyEnabled && e.DefaultHotkeyLabel == "", "");
            Check("M1-ID-09 both editions report canonical v0.1.0", b.AppVersion == "0.1.0" && e.AppVersion == "0.1.0" && EditionProfile.CurrentAppVersion == "0.1.0" && EditionProfile.CurrentAssemblyVersion == "0.1.0.0", b.AppVersion + " / " + e.AppVersion);
        }

        static void TestProtocolCompatibility()
        {
            string code, reason;
            Check("M1-PROTO-01 same major/minor compatible", ProtocolCompatibility.IsCompatible(1, 0, 1, 0, out code, out reason), reason);
            Check("M1-PROTO-02 additive minor compatible", ProtocolCompatibility.IsCompatible(1, 0, 1, 2, out code, out reason), reason);
            Check("M1-PROTO-03 major mismatch rejected", !ProtocolCompatibility.IsCompatible(1, 0, 2, 0, out code, out reason) && code == "VERSION_MISMATCH", code);
            Check("M1-PROTO-04 edition mismatch rejected", !ProtocolCompatibility.EditionMatches(EditionKind.Basic, "eccentric", out code, out reason) && code == "EDITION_MISMATCH", code);
        }

        static void TestCooperativeCaptureLease()
        {
            string leaseName = "DisplayShot.TestLease." + Guid.NewGuid().ToString("N");
            CooperativeCaptureLease first;
            bool reclaimed;
            bool ok1 = CooperativeCaptureLease.TryAcquire("basic", leaseName, out first, out reclaimed);
            Check("M1-LEASE-01 initial acquire succeeds", ok1 && first != null && !reclaimed, "");

            // Contention from another thread (same process mutexes are re-entrant on the owning thread!)
            bool secondOk = true;
            Thread t = new Thread(delegate()
            {
                CooperativeCaptureLease second;
                bool r2;
                secondOk = CooperativeCaptureLease.TryAcquire("eccentric", leaseName, out second, out r2);
                if (second != null) second.Dispose();
            });
            t.Start();
            t.Join();
            Check("M1-LEASE-02 concurrent edition gets BUSY", !secondOk, "");

            first.Dispose();

            // Re-acquire after release
            CooperativeCaptureLease third = null;
            bool thirdOk = false;
            Thread t2 = new Thread(delegate()
            {
                bool r3;
                thirdOk = CooperativeCaptureLease.TryAcquire("eccentric", leaseName, out third, out r3);
                if (third != null) third.Dispose();
            });
            t2.Start();
            t2.Join();
            Check("M1-LEASE-03 acquire succeeds after release", thirdOk, "");
        }

        static void TestInstancePathGuard()
        {
            Check("M1-INST-01 identical paths match", InstanceIdentityGuard.PathsMatch("/tmp/a/DisplayShot.exe", "/tmp/a/DisplayShot.exe"), "");
            Check("M1-INST-02 different portable folders mismatch", !InstanceIdentityGuard.PathsMatch("/tmp/a/DisplayShot.exe", "/tmp/b/DisplayShot.exe"), "");
        }

        static void TestGeometryAndTopology()
        {
            // Negative origin multi-monitor rectangle
            IntRect leftMon = new IntRect(-1920, 0, 1920, 1080);
            IntRect mainMon = new IntRect(0, 0, 2560, 1440);
            IntRect span = new IntRect(-100, 100, 300, 200);
            Check("M1-GEO-01 half-open containment", span.Contains(-100, 100) && !span.Contains(200, 100) && !span.Contains(-100, 300), "");

            string err;
            Check("M1-GEO-02 unchanged topology passes",
                GeometryMath.TryValidateDesktopTopology(new[] { leftMon, mainMon }, new[] { leftMon, mainMon }, span, out err), err);
            IntRect changedMon = new IntRect(0, 0, 1920, 1080);
            Check("M1-GEO-03 changed topology rejected",
                !GeometryMath.TryValidateDesktopTopology(new[] { leftMon, mainMon }, new[] { changedMon }, span, out err), "");

            long px, bytes;
            Check("M1-GEO-04 pixel budget overflow rejected",
                !GeometryMath.TryComputePixelBytes(20000, 20000, 4, 64000000L, 256L * 1024 * 1024, out px, out bytes, out err), err);
            Check("M1-GEO-05 valid 4K budget accepted",
                GeometryMath.TryComputePixelBytes(3840, 2160, 4, 64000000L, 256L * 1024 * 1024, out px, out bytes, out err) && bytes == 3840L * 2160L * 4L, err);
            Check("M1-GEO-06 OOB rect rejected without silent clamp",
                !GeometryMath.TryValidateRectInImage(new IntRect(300, 0, 50, 50), 320, 240, out err), "");
        }

        static void TestIniAndPathSafety()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ds-m1-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string iniPath = Path.Combine(tmp, "sample.ini");
                File.WriteAllText(iniPath, "[Save]\nFolder=/tmp/shots\n# comment\nMALFORMED_LINE_WITHOUT_EQUALS\n[Unknown]\nCustom=KeepMe\n");
                IniFile ini = IniFile.Load(iniPath);
                Check("M1-INI-01 reads valid key", ini.GetString("Save", "Folder", "") == "/tmp/shots", "");
                Check("M1-INI-02 preserves unknown key", ini.GetString("Unknown", "Custom", "") == "KeepMe", "");
                ini.SetBool("Save", "AlsoCopy", true);
                string err;
                Check("M1-INI-03 atomic save succeeds", ini.TrySave(iniPath, out err), err);
                IniFile reloaded = IniFile.Load(iniPath);
                Check("M1-INI-04 unknown key survives save", reloaded.GetString("Unknown", "Custom", "") == "KeepMe" && reloaded.GetBool("Save", "AlsoCopy", false), "");

                string reason;
                Check("M1-PATH-01 rejects UNC", PathSafety.IsUnsafeOrRemotePath("\\\\server\\share\\a.png", out reason), "");
                Check("M1-PATH-02 rejects URI", PathSafety.IsUnsafeOrRemotePath("https://example.com/a.png", out reason), "");
                Check("M1-PATH-03 rejects device path", PathSafety.IsUnsafeOrRemotePath("\\\\.\\PhysicalDrive0", out reason), "");
                Check("M1-PATH-04 rejects reserved name", PathSafety.IsUnsafeOrRemotePath(Path.Combine(tmp, "CON.png"), out reason), "");

                string resolved;
                string root = Path.Combine(tmp, "workspace");
                Directory.CreateDirectory(root);
                Check("M1-PATH-05 rejects traversal escape",
                    !PathSafety.TryValidateWithinRoot(root, Path.Combine(root, "..", "escape.png"), out resolved, out err), "");
                Check("M1-PATH-06 rejects lexical prefix spoof",
                    !PathSafety.TryValidateWithinRoot(root, root + "_evil/a.png", out resolved, out err), "");
                Check("M1-PATH-07 accepts valid inside root",
                    PathSafety.TryValidateWithinRoot(root, Path.Combine(root, "sub", "ok.png"), out resolved, out err), err);

                string outFile = Path.Combine(root, "once.txt");
                Check("M1-PATH-08 atomic write creates", PathSafety.AtomicWriteText(outFile, "hello", false, out err), err);
                Check("M1-PATH-09 refuses overwrite when allowOverwrite=false", !PathSafety.AtomicWriteText(outFile, "v2", false, out err), "");
                Check("M1-PATH-10 expands safe filename template",
                    PathSafety.ExpandFilenameTemplate("Shot_{yyyy}-{MM}-{dd}_{w}x{h}_{seq}_{edition}", new DateTime(2026, 12, 23, 9, 5, 3), 800, 600, 2, "eccentric")
                    == "Shot_2026-12-23_800x600_2_eccentric", "");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static void TestEccentricSettingsAndMigration()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ds-m1-mig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string basicIni = Path.Combine(tmp, "DisplayShot.ini");
                string origContent = "[Save]\nFolder=/tmp/basic-shots\nAlsoCopy=1\n[Toolbar]\nHidden=oval,line\n[Startup]\nRun=1\n[Hotkey]\nKey=Ctrl+Alt+X\n";
                File.WriteAllText(basicIni, origContent);

                BasicMigrationPreview preview = EccentricSettings.PreviewMigrationFromBasic(basicIni);
                Check("M1-MIG-01 preview extracts safe keys", preview.SaveFolder == "/tmp/basic-shots" && preview.CopyOnSave == true && preview.HiddenButtons == "oval,line", "");
                Check("M1-MIG-02 preview lists excluded categories", preview.ExcludedKeys != null && preview.ExcludedKeys.Length > 0, "");

                EccentricSettings ecc = new EccentricSettings(tmp);
                string err;
                Check("M1-MIG-03 apply migration succeeds", ecc.ApplyMigrationFromBasic(basicIni, out err), err);
                Check("M1-MIG-04 hotkey stays disabled after migration", !ecc.GlobalHotkeyEnabled && ecc.GlobalHotkeyLabel == "", "");
                Check("M1-MIG-05 Basic INI completely unmodified", File.ReadAllText(basicIni) == origContent, "");
                Check("M1-MIG-06 Eccentric INI written separately", File.Exists(Path.Combine(tmp, "DisplayShot.Eccentric.ini")), "");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }
    }
}
