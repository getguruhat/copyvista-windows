using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Storage;

namespace CopyVista
{
    /// <summary>The things that work differently when CopyVista runs from its Microsoft Store (MSIX) package:
    /// opening at sign-in, the command MCP clients run, and updates (the Store does those).</summary>
    public static class StorePackage
    {
        const string TaskId = "CopyVistaStartup"; // the StartupTask TaskId in msix/AppxManifest.xml
        const int NoPackage = 15700; // APPMODEL_ERROR_NO_PACKAGE

        [DllImport("kernel32.dll")]
        static extern int GetCurrentPackageFullName(ref uint length, IntPtr name);

        public static readonly bool Packaged = IsPackaged();

        static bool IsPackaged()
        {
            uint length = 0;
            try { return GetCurrentPackageFullName(ref length, IntPtr.Zero) != NoPackage; }
            catch (EntryPointNotFoundException) { return false; }
        }

        /// <summary>The Store installs into a folder named after the version, so MCP clients run the
        /// app execution alias instead, which stays put across updates.</summary>
        public static string ExecutablePath
        {
            get
            {
                return Packaged
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "CopyVista.exe")
                    : Application.ExecutablePath;
            }
        }

        // Read while the Settings window draws, so keep the last answer and ask Windows only when it changes.
        static bool? startup;

        public static bool StartupEnabled
        {
            get
            {
                if (startup == null)
                {
                    try { var s = GetTask().State; startup = s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy; }
                    catch (Exception e) { Updater.Log("Startup task: " + e.Message); return false; }
                }
                return startup.Value;
            }
            set
            {
                startup = null;
                try
                {
                    var task = GetTask();
                    if (!value) { task.Disable(); return; }
                    // Once the user turns it off in Windows' own startup settings, only they can turn it back on.
                    if (Wait(task.RequestEnableAsync()) == StartupTaskState.DisabledByUser)
                        MessageBox.Show("Windows has CopyVista turned off at sign-in. Turn it on in Settings > Apps > Startup.",
                            "CopyVista", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception e) { Updater.Log("Startup task: " + e.Message); }
            }
        }

        /// <summary>A real folder for files that another program (Windows PowerShell, for OCR and cut out) has to read
        /// or write. Inside the package, new files under AppData and Temp are redirected to a private copy that such a
        /// program can't see; the package's own cache folder is an ordinary path for everyone.</summary>
        public static string SharedDir(string name, string unpackaged)
        {
            var dir = Packaged ? Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, name) : unpackaged;
            Directory.CreateDirectory(dir);
            return dir;
        }

        static StartupTask GetTask() { return Wait(StartupTask.GetAsync(TaskId)); }

        static T Wait<T>(IAsyncOperation<T> operation)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (operation.Status == AsyncStatus.Started && DateTime.UtcNow < end) Thread.Sleep(10);
            return operation.GetResults();
        }
    }
}
