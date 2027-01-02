using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CopyVista
{
    /// <summary>Receives WM_HOTKEY for the global capture shortcut.</summary>
    class HotkeyWindow : NativeWindow, IDisposable
    {
        public Action Pressed; const int Id = 0x4356;
        public HotkeyWindow() { CreateHandle(new CreateParams()); }
        public bool Register() { return Native.RegisterHotKey(Handle, Id, 0x2 | 0x4 | 0x4000, 0x32); } // Ctrl+Shift+2
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed(); else base.WndProc(ref m); }
        public void Dispose() { Native.UnregisterHotKey(Handle, Id); DestroyHandle(); }
    }

    /// <summary>The tray application: tray icon, panel, settings, global hotkey, capture sessions and requests from AI tools.</summary>
    public class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly PanelForm panel = new PanelForm();
        SettingsForm settings;
        readonly ToastForm toast = new ToastForm();
        readonly HotkeyWindow hotkey = new HotkeyWindow();
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 700 };
        readonly HashSet<string> handled = new HashSet<string>();
        public readonly List<OverlayForm> Overlays = new List<OverlayForm>();
        bool capturing; string sessionApp; string pendingId;
        public EventWaitHandle Wake, WakeCapture, WakeUpdate;
        bool updating;

        public TrayApp(bool launchedAtLogin, bool serve)
        {
            panel.OnCapture = () => BeginInvokeLater(() => StartCapture(null), 250);
            panel.OnSettings = () => ShowSettings();
            panel.OnQuit = () => Quit();
            panel.OnUpdate = () => StartUpdate();

            tray.Text = "CopyVista — " + AppInfo.Hotkey;
            tray.Icon = new Icon(AppInfo.AppIcon, SystemInformation.SmallIconSize);
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Capture Area", null, (s, e) => StartCapture(null));
            menu.Items.Add("Settings…", null, (s, e) => ShowSettings());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit CopyVista", null, (s, e) => Quit());
            tray.ContextMenuStrip = menu;
            tray.Visible = Prefs.Bool("showMenuBarIcon");
            Prefs.Changed += k =>
            {
                if (k == "showMenuBarIcon") tray.Visible = Prefs.Bool("showMenuBarIcon");
                if (k == "appearance") { panel.Invalidate(true); if (settings != null && !settings.IsDisposed) settings.Invalidate(true); }
            };

            if (serve)
            {
                hotkey.Pressed = () => StartCapture(null);
                if (!hotkey.Register()) Toast(AppInfo.Hotkey + " is already used by another app. Capture from the tray panel instead.", "warning", 6000);
                try { Directory.CreateDirectory(Prefs.DataDir); File.WriteAllText(Requests.PidFile, Process.GetCurrentProcess().Id.ToString()); } catch { }
                Directory.CreateDirectory(Requests.Folder);
                poll.Tick += (s, e) =>
                {
                    if (Wake != null && Wake.WaitOne(0)) ShowPanel();
                    if (WakeCapture != null && WakeCapture.WaitOne(0)) StartCapture(null);
                    if (WakeUpdate != null && WakeUpdate.WaitOne(0)) StartUpdate();
                    PollRequests();
                };
                poll.Start();
                Ocr.Status().ContinueWith(t => OnUi(() => { AppInfo.OcrStatus = t.Result; panel.Invalidate(true); }));
                BeginInvokeLater(() => CheckUpdate(false), 6000);
                var every = new System.Windows.Forms.Timer { Interval = 6 * 3600 * 1000 }; every.Tick += (s, e) => CheckUpdate(false); every.Start();
                if (!Prefs.Bool("showMenuBarIcon") && !launchedAtLogin) BeginInvokeLater(() => panel.ShowNear(null), 400);
            }
        }

        // ------------------------------------------------------------ helpers

        void OnUi(Action a) { if (panel.IsHandleCreated) panel.BeginInvoke(a); else a(); }

        void BeginInvokeLater(Action a, int ms)
        {
            var t = new System.Windows.Forms.Timer { Interval = ms };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        public void Toast(string text, string symbol = "checkCircle", int ms = 2800) { toast.ShowToast(text, symbol, ms); }

        public void TogglePanel() { if (panel.Visible) panel.Hide(); else panel.ShowNear(Cursor.Position); }
        public void ShowPanel() { panel.ShowNear(prefsTrayVisible() ? Cursor.Position : (Point?)null); }
        bool prefsTrayVisible() { return tray.Visible; }
        public PanelForm Panel { get { return panel; } }

        public SettingsForm ShowSettings(string tab = null)
        {
            if (settings == null || settings.IsDisposed) { settings = new SettingsForm { OnUpdate = StartUpdate, OnCheckUpdate = () => CheckUpdate(true) }; settings.FormClosed += (s, e) => settings = null; }
            if (tab != null) settings.Tab = tab;
            if (!settings.Visible) settings.Show(); else settings.Activate();
            settings.Fit(); settings.Activate();
            return settings;
        }

        void Quit()
        {
            tray.Visible = false; hotkey.Dispose();
            try { if (File.Exists(Requests.PidFile) && File.ReadAllText(Requests.PidFile).Trim() == Process.GetCurrentProcess().Id.ToString()) File.Delete(Requests.PidFile); } catch { }
            ExitThread();
        }

        /// <summary>Looks for a newer release. A background check respects the "Check for updates automatically" switch and stays quiet on failure.</summary>
        public async void CheckUpdate(bool manual)
        {
            if (StorePackage.Packaged || (!manual && !Prefs.Bool("autoUpdate"))) return; // the Store updates its own copy
            if (manual) { AppInfo.UpdateStatus = "Checking…"; Refresh(); }
            try
            {
                var r = await Updater.Check();
                Updater.Log(r != null ? "Check: " + r.Version.ToString(3) + " is available (running " + AppInfo.Version + ")" : "Check: up to date (" + AppInfo.Version + ")");
                AppInfo.UpdateRelease = r; AppInfo.UpdateVersion = r != null ? r.Version.ToString(3) : null; AppInfo.UpdatePage = r != null ? r.Page : null;
                AppInfo.UpdateStatus = r != null ? "" : "You're up to date (version " + AppInfo.Version + ")";
                if (r != null && manual) Toast("CopyVista " + AppInfo.UpdateVersion + " is available");
            }
            catch (Exception e) { Updater.Log("Check failed: " + e.Message); if (manual) AppInfo.UpdateStatus = "Couldn't check for updates: " + e.Message; }
            Refresh();
        }

        void Refresh() { panel.Invalidate(true); if (settings != null && !settings.IsDisposed) { settings.Fit(); settings.Invalidate(true); } }

        /// <summary>Downloads the new installer, verifies it, and hands over to it. The installer closes CopyVista, replaces the exe and starts the new version.</summary>
        public async void StartUpdate()
        {
            if (updating) return;
            if (AppInfo.UpdateRelease == null) { CheckUpdate(true); return; }
            updating = true;
            try
            {
                var r = AppInfo.UpdateRelease;
                Updater.Log("Updating " + AppInfo.Version + " -> " + r.Version.ToString(3));
                Toast("Downloading CopyVista " + r.Version.ToString(3) + "…", "download", 0);
                int shown = -10;
                var file = await Updater.Download(r, pct => { if (pct - shown >= 10) { shown = pct; OnUi(() => Toast("Downloading CopyVista " + r.Version.ToString(3) + "…  " + pct + "%", "download", 0)); } });
                Toast("Installing CopyVista " + r.Version.ToString(3) + "…", "download", 0);
                Updater.Log("Verified; starting " + Path.GetFileName(file));
                Updater.Launch(file);
                await Task.Delay(500);
                Quit();
            }
            catch (Exception e) { Updater.Log("Update failed: " + e.Message); Toast("Update failed: " + e.Message, "warning", 7000); AppInfo.UpdateStatus = "Update failed: " + e.Message; Refresh(); updating = false; }
        }

        // ------------------------------------------------------------ capture session

        public async void StartCapture(string hint)
        {
            if (capturing || Overlays.Count > 0) return;
            capturing = true; panel.Hide();
            try
            {
                await Task.Delay(120);
                var fg = WindowCapture.Foreground();
                sessionApp = fg != null && !string.Equals(fg.Process, "CopyVista", StringComparison.OrdinalIgnoreCase) ? fg.App : null;
                var forms = new List<OverlayForm>();
                foreach (var scr in Screen.AllScreens)
                {
                    var b = scr.Bounds; var bmp = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
                    var f = new OverlayForm(scr, bmp, hint);
                    f.SelectionBegan += () => { foreach (var o in Overlays.ToList()) if (o != f) o.Reset(); };
                    f.Finished += r => OnOverlayDone(r);
                    forms.Add(f);
                }
                Overlays.AddRange(forms);
                foreach (var f in forms) f.Show();
                var primary = forms.FirstOrDefault(f => f.Display.Bounds.Contains(Cursor.Position)) ?? forms[0];
                primary.Activate();
            }
            catch (Exception e)
            {
                CloseOverlays(); FailPending("Couldn't capture the screen: " + e.Message);
                Toast("Couldn't capture the screen: " + e.Message, "warning");
            }
            finally { capturing = false; }
        }

        void CloseOverlays()
        {
            foreach (var o in Overlays.ToList()) { try { o.Hide(); o.Dispose(); } catch { } }
            Overlays.Clear();
        }

        void OnOverlayDone(OverlayResult r)
        {
            CloseOverlays();
            var app = sessionApp; sessionApp = null;
            var request = pendingId; pendingId = null;
            FinishCapture(r, app, request);
        }

        void FailPending(string message)
        {
            var id = pendingId; pendingId = null;
            if (id != null) Requests.WriteResponse(id, new Dictionary<string, object> { { "status", "error" }, { "message", message } });
        }

        static void CopyImage(Bitmap bmp)
        {
            try
            {
                var data = new DataObject();
                data.SetImage(bmp);
                var ms = new MemoryStream(Gfx.Png(bmp));
                data.SetData("PNG", false, ms);
                Clipboard.SetDataObject(data, true);
            }
            catch { }
        }

        public async void FinishCapture(OverlayResult r, string appName, string requestId)
        {
            if (r.Action == OverlayAction.CopyText)
            {
                try { Clipboard.SetText(r.Text); } catch { }
                int words = r.Text.Split(new[] { ' ', '\n', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Toast("Copied " + words + (words == 1 ? " word" : " words") + " of text");
                if (requestId != null) Requests.WriteResponse(requestId, new Dictionary<string, object> { { "status", "cancelled" } });
                return;
            }
            if (r.Action == OverlayAction.Cancel || r.Annotated == null)
            {
                if (requestId != null) Requests.WriteResponse(requestId, new Dictionary<string, object> { { "status", "cancelled" } });
                return;
            }
            using (r.Annotated) using (r.Readable)
            {
                if (r.Action == OverlayAction.Copy)
                {
                    CopyImage(r.Annotated);
                    if (requestId == null) { Toast("Copied to clipboard"); return; }
                }
                if (r.Action == OverlayAction.Save && Prefs.Bool("copyOnSave")) CopyImage(r.Annotated);
                bool useAI = Prefs.Bool("useAI");
                Toast(useAI ? "Reading your screenshot…" : "Saving…", "sparkles", 0);
                try
                {
                    var png = Gfx.Png(r.Annotated);
                    var reading = await Ocr.Recognize(Gfx.Png(r.Readable));
                    var text = Ocr.TextOf(reading);
                    string name, category;
                    if (useAI) Namer.Analyze(text, appName, out name, out category); else { name = Saver.TimestampName(); category = null; }
                    var file = Saver.Write(png, name, useAI ? category : null);
                    var size = Gfx.PngSize(png);
                    var parent = Path.GetDirectoryName(file);
                    var cat = string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(Prefs.SaveFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : Path.GetFileName(parent);
                    var entry = Index.Add(file, Path.GetFileNameWithoutExtension(file), cat, appName, size.Width, size.Height, text);
                    Prefs.AddRecent(file);
                    Toast("Saved  ·  " + Path.GetFileName(file));
                    if (requestId != null) Requests.WriteResponse(requestId, new Dictionary<string, object> { { "status", "saved" }, { "entry", entry.Id } });
                }
                catch (Exception e)
                {
                    Toast("Couldn't save: " + e.Message, "warning");
                    if (requestId != null) Requests.WriteResponse(requestId, new Dictionary<string, object> { { "status", "error" }, { "message", e.Message } });
                }
            }
        }

        // ------------------------------------------------------------ requests from AI tools (MCP)

        public void PollRequests()
        {
            foreach (var id in Requests.Pending())
            {
                if (!handled.Add(id)) continue;
                HandleRequest(id);
            }
        }

        static void Respond(string id, Dictionary<string, object> o) { Requests.WriteResponse(id, o); }
        static Dictionary<string, object> D(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        async void HandleRequest(string id)
        {
            try
            {
                var request = Requests.ReadRequest(id); if (request == null) return;
                if (Prefs.Get("mcpEnabled") is bool && !(bool)Prefs.Get("mcpEnabled"))
                { Respond(id, D("status", "error", "message", "Access is off. Turn on \"Let AI tools see my screenshots\" in CopyVista Settings.")); return; }
                var kind = Json.Str(request, "kind") ?? "screenshot";
                if (kind != "screenshot") { await ServeWindowRequest(id, kind, request); return; }
                if (pendingId != null || Overlays.Count > 0 || capturing) { Respond(id, D("status", "busy")); return; }
                var reason = Json.Str(request, "reason") ?? "";
                pendingId = id;
                StartCapture((reason.Length == 0 ? "An AI tool asks for a screenshot" : "An AI tool asks: " + reason) + "  ·  select an area, then Save or Copy  ·  Esc to cancel");
            }
            catch (Exception e) { Respond(id, D("status", "error", "message", e.Message)); }
        }

        PermissionDialog.Choice AskPermission(string app, string title)
        {
            using (var d = new PermissionDialog(app, title)) { d.ShowDialog(); return d.Result; }
        }

        async Task ServeWindowRequest(string id, string kind, Dictionary<string, object> original)
        {
            var request = new Dictionary<string, object>(original);
            var preset = Presets.Apply(Json.Str(original, "preset"), request);
            if (Prefs.Get("windowCaptureEnabled") is bool && !(bool)Prefs.Get("windowCaptureEnabled"))
            { Respond(id, D("status", "error", "message", "Window capture is off. Turn on \"Let AI tools capture app windows\" in CopyVista Settings → AI Tools.")); return; }
            try
            {
                var windows = WindowCapture.List(); var allowed = Prefs.List("alwaysAllowedApps");
                if (kind == "list_windows") { Respond(id, D("status", "ok", "windows", WindowCapture.Describe(windows, allowed))); return; }

                var wid = Json.Num(request, "window_id");
                var win = WindowCapture.Pick(windows, Json.Str(request, "app"), Json.Str(request, "title"), wid.HasValue ? (long?)wid.Value : null);
                if (win == null) { Respond(id, D("status", "error", "message", "No matching window. Use list_windows to see what is open, and make sure the app's window isn't minimized.")); return; }
                if (!allowed.Any(a => string.Equals(a, win.Process, StringComparison.OrdinalIgnoreCase)))
                {
                    var choice = AskPermission(win.App, win.Title);
                    if (choice == PermissionDialog.Choice.Deny) { Respond(id, D("status", "denied", "message", "The user said no. Don't ask again unless they ask you to.")); return; }
                    if (choice == PermissionDialog.Choice.Always) { allowed.Add(win.Process); Prefs.SetList("alwaysAllowedApps", allowed); }
                    if (!Requests.RequestExists(id)) return; // the tool gave up while the question was open
                }
                bool front = Json.Bool(request, "bring_to_front") == true;
                if (front) { WindowCapture.BringToFront(win.Id); await Task.Delay(600); }
                if (!win.Visible && !front) { Respond(id, D("status", "error", "message", "That window isn't visible (minimized or on another desktop). Ask the user to show it, or call again with bring_to_front.")); return; }
                var delay = Json.Num(request, "delay"); if (delay.HasValue && delay.Value > 0) await Task.Delay((int)(Math.Min(10, delay.Value) * 1000));

                var opts = new WindowCapture.Options
                {
                    Shadow = Json.Bool(request, "shadow") == true, IncludeMenus = Json.Bool(request, "include_menus") == true,
                    Scale = (int)(Json.Num(request, "scale") ?? 1), Padding = (int)(Json.Num(request, "padding") ?? 0), Background = Json.Str(request, "background"),
                };
                var shot = WindowCapture.Capture(win, opts);
                var png = shot.Png; Redactor.Outcome redaction = null;
                var kinds = Redactor.KindsFrom(request.ContainsKey("redact") ? request["redact"] : null);
                var literals = Json.Strings(request.ContainsKey("redact_text") ? request["redact_text"] : null);
                if (kinds.Count > 0 || literals.Count > 0) { redaction = await Redactor.Redact(png, kinds, literals); png = redaction.Png; }

                Ocr.Result reading;
                using (var bmp = Gfx.Load(png)) using (var flat = Gfx.FlattenOnWhite(bmp)) reading = await Ocr.Recognize(Gfx.Png(flat));
                // A window title can hold the very thing being redacted, so it stays out of the file name.
                var title = redaction != null ? "" : win.Title ?? "";
                var name = Json.Str(request, "name"); if (string.IsNullOrEmpty(name)) name = title.Length > 0 ? win.App + " " + title : win.App + " window";
                var file = Saver.Write(png, name, "App windows");
                var parent = Path.GetDirectoryName(file);
                var cat = string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(Prefs.SaveFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : Path.GetFileName(parent);
                var size = Gfx.PngSize(png);
                var entry = Index.Add(file, Path.GetFileNameWithoutExtension(file), cat, win.App, size.Width, size.Height, Ocr.TextOf(reading));
                Prefs.AddRecent(file);
                int hidden = redaction != null ? redaction.Total : 0;
                Toast("Captured " + win.App + (hidden > 0 ? "  ·  " + hidden + " hidden" : "") + "  ·  " + Path.GetFileName(file));
                var details = D("windows_in_picture", shot.Included);
                if (preset != null) details["preset"] = preset;
                if (opts.IncludeMenus && shot.Included == 1) details["menus_note"] = "No open menu or popover was found. Open it first (it closes if the app loses focus) and capture again.";
                if (redaction != null)
                {
                    details["redacted"] = redaction.Counts.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
                    details["redaction_remaining"] = redaction.Remaining;
                }
                Respond(id, D("status", "saved", "entry", entry.Id, "window", D("app", win.App, "title", win.Title ?? ""), "capture", details));
            }
            catch (Exception e) { Respond(id, D("status", "error", "message", e.Message)); }
        }
    }
}
