using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    internal static class EccentricProgram
    {
        public static string OverlayTitle { get { return EditionProfile.Eccentric.OverlayTitle; } }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string profileOverride = ParseArgValue(args, "--profile");
            if (!string.IsNullOrEmpty(profileOverride))
            {
                EccentricSettings.SetCurrentProfileRoot(profileOverride);
            }
            else
            {
                // Touch settings early so configuration loads with Eccentric defaults.
                EccentricSettings unused = EccentricSettings.Current;
                GC.KeepAlive(unused);
            }

            string captureReqFile = ParseArgValue(args, "--capture-request");
            if (!string.IsNullOrEmpty(captureReqFile))
            {
                EccentricCaptureHandoff.RunHandoffRequest(captureReqFile);
                return;
            }

            if (Array.IndexOf(args, "--background") >= 0)
            {
                bool first;
                using (Mutex resident = new Mutex(true, EditionProfile.Eccentric.BackgroundMutex, out first))
                {
                    if (!first) return;
                    EccentricBackground.IsResidentProcess = true;
                    Application.Run(new EccentricResidentContext(Array.IndexOf(args, "--announce") >= 0));
                    GC.KeepAlive(resident);
                }
                return;
            }

            if (EccentricBackground.RequestCapture()) return;

            bool createdNew;
            using (Mutex mutex = new Mutex(true, EditionProfile.Eccentric.SingleInstanceMutex, out createdNew))
            {
                if (!createdNew)
                {
                    IntPtr existing = FindWindow(null, OverlayTitle);
                    if (existing != IntPtr.Zero) ForceForeground(existing);
                    return;
                }

                CooperativeCaptureLease lease;
                bool reclaimed;
                if (!CooperativeCaptureLease.TryAcquire(EditionProfile.Eccentric.Id, out lease, out reclaimed))
                {
                    using (TrayToast toast = new TrayToast(
                        "DisplayShot Eccentric capture busy",
                        "Another DisplayShot capture is already active.",
                        4000))
                    {
                        Application.Run(toast);
                    }
                    GC.KeepAlive(mutex);
                    return;
                }

                using (lease)
                {
                    EccentricOverlayForm overlay = CreateOverlay();
                    Application.Run(overlay);
                    overlay.Dispose();
                }
                GC.KeepAlive(mutex);
            }
        }

        public static EccentricOverlayForm CreateOverlay()
        {
            Rectangle desktop = Native.VirtualScreen;
            WindowList windows = new WindowList(desktop);
            GdiSurface surface = GdiSurface.CaptureScreen(desktop);
            try
            {
                return new EccentricOverlayForm(surface, desktop, windows);
            }
            catch
            {
                surface.Dispose();
                throw;
            }
        }

        public static void ForceForeground(IntPtr hWnd)
        {
            if (Native.IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
            IntPtr fg = GetForegroundWindow();
            if (fg == hWnd) return;
            uint pid;
            uint fgThread = Native.GetWindowThreadProcessId(fg, out pid);
            uint ourThread = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != ourThread && AttachThreadInput(ourThread, fgThread, true);
            try
            {
                BringWindowToTop(hWnd);
                Native.SetForegroundWindow(hWnd);
            }
            finally
            {
                if (attached) AttachThreadInput(ourThread, fgThread, false);
            }
        }

        static string ParseArgValue(string[] args, string flag)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    return args[i + 1];
                string prefix = flag + "=";
                if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(prefix.Length);
            }
            return null;
        }

        const int SW_RESTORE = 9;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    }
}
