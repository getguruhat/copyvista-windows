using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CopyVista
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // `CopyVista.exe --mcp` is the MCP server for Claude Code, Codex and other clients, not the app.
            if (args.Contains("--mcp")) { McpServer.Run(); return 0; }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int ti = Array.IndexOf(args, "--selftest"), ei = Array.IndexOf(args, "--e2e");
            if (ti >= 0 || ei >= 0)
            {
                var flag = ti >= 0 ? "--selftest" : "--e2e"; int i = ti >= 0 ? ti : ei;
                var dir = Path.GetFullPath(i + 1 < args.Length ? args[i + 1] : "out");
                return SelfTest.Run(flag, dir);
            }

            // One instance at a time: a second launch just opens the panel (or starts a capture).
            bool createdNew;
            using (var mutex = new Mutex(true, "CopyVista.SingleInstance", out createdNew))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "CopyVista.Wake"))
            using (var wakeCapture = new EventWaitHandle(false, EventResetMode.AutoReset, "CopyVista.WakeCapture"))
            using (var wakeUpdate = new EventWaitHandle(false, EventResetMode.AutoReset, "CopyVista.WakeUpdate"))
            {
                if (!createdNew)
                {
                    (args.Contains("--update") ? wakeUpdate : args.Contains("--capture") ? wakeCapture : wake).Set();
                    return 0;
                }
                var app = new TrayApp(args.Contains("--login"), true) { Wake = wake, WakeCapture = wakeCapture, WakeUpdate = wakeUpdate };
                if (args.Contains("--capture")) app.StartCapture(null);
                if (args.Contains("--show-settings")) app.ShowSettings();
                Application.Run(app);
                return 0;
            }
        }
    }
}
