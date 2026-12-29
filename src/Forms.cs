using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CopyVista
{
    public static class Startup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool Enabled
        {
            get
            {
                if (StorePackage.Packaged) return StorePackage.StartupEnabled;
                using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && k.GetValue("CopyVista") != null;
            }
        }
        public static void Set(bool on)
        {
            if (StorePackage.Packaged) { StorePackage.StartupEnabled = on; return; }
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) k.SetValue("CopyVista", "\"" + Application.ExecutablePath + "\" --login");
                else k.DeleteValue("CopyVista", false);
            }
        }
    }

    public static class AppInfo
    {
        public const string Hotkey = "Ctrl Shift 2";
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        public static string OcrStatus = "Checking Windows text recognition...";
        public static string UpdateVersion, UpdatePage, UpdateStatus = "";
        public static Updater.Release UpdateRelease;
        public static Icon AppIcon { get { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); } }

        public static Image Logo()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CopyVistaIcon.png")) return new Bitmap(s);
        }

        public static string Relative(DateTime utc)
        {
            var s = (DateTime.UtcNow - utc).TotalSeconds;
            if (s < 10) return "just now";
            if (s < 60) return (int)s + " seconds ago";
            if (s < 3600) return (int)(s / 60) + (s < 120 ? " minute ago" : " minutes ago");
            if (s < 86400) return (int)(s / 3600) + (s < 7200 ? " hour ago" : " hours ago");
            return (int)(s / 86400) + (s < 172800 ? " day ago" : " days ago");
        }
    }

    /// <summary>The tray popup: Capture Area, the two quick switches, recent screenshots. Mirrors the macOS menu panel.</summary>
    public class PanelForm : Form
    {
        readonly Canvas canvas = new Canvas { LogicalWidth = 360, Dock = DockStyle.Fill };
        readonly Dictionary<string, Bitmap> thumbs = new Dictionary<string, Bitmap>();
        public Action OnCapture, OnSettings, OnQuit, OnUpdate;
        List<Prefs.Recent> recents = new List<Prefs.Recent>();

        public PanelForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            Text = "CopyVista"; KeyPreview = true;
            Controls.Add(canvas);
            canvas.Render = Render;
            Prefs.Changed += k => { if (IsHandleCreated && Visible) BeginInvoke((Action)Refresh2); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Round(Handle); }
        protected override bool ShowWithoutActivation { get { return false; } }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible) Hide(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); base.OnKeyDown(e); }

        void Refresh2() { Reload(); Fit(); Invalidate(true); }

        void Reload()
        {
            recents = Prefs.Recents();
            foreach (var r in recents)
                if (!thumbs.ContainsKey(r.Path))
                    try { using (var img = Image.FromFile(r.Path)) thumbs[r.Path] = Cover(img, 80); } catch { }
        }

        static Bitmap Cover(Image img, int size)
        {
            var b = new Bitmap(size, size);
            using (var g = Graphics.FromImage(b))
            {
                Gfx.Smooth(g);
                float k = Math.Max((float)size / img.Width, (float)size / img.Height);
                float w = img.Width * k, h = img.Height * k;
                g.DrawImage(img, (size - w) / 2, (size - h) / 2, w, h);
            }
            return b;
        }

        void Fit()
        {
            float h = canvas.Measure();
            ClientSize = new Size((int)Math.Round(360 * canvas.Scale), (int)Math.Round(h * canvas.Scale));
        }

        /// <summary>Opens the panel above the point where the user clicked the tray icon (or the bottom-right corner).</summary>
        public void ShowNear(Point? anchor)
        {
            Reload(); Fit();
            var pt = anchor ?? Cursor.Position;
            var wa = Screen.FromPoint(pt).WorkingArea;
            int x = Math.Min(Math.Max(pt.X - Width / 2, wa.Left + 6), wa.Right - Width - 6);
            int y = pt.Y > wa.Top + wa.Height / 2 ? Math.Max(wa.Top + 6, wa.Bottom - Height - 6) : wa.Top + 6;
            if (!anchor.HasValue) { x = wa.Right - Width - 8; y = wa.Bottom - Height - 8; }
            Location = new Point(x, y);
            Show(); Activate();
        }

        float Render(Ui ui)
        {
            var t = ui.T; float W = 360, x = 12, w = W - 24, y = 12;

            // header
            var brand = new RectangleF(x, y, w - 72, 30);
            ui.Capsule(brand, t.Card, t.Stroke);
            Icons.Draw(ui.G, "camera", x + 12, y + 8, 14, t.Accent, 1.8f);
            ui.Text("CopyVista", Fonts.Semi(13), t.Text, x + 32, y + 7);
            ui.Text(AppInfo.Hotkey, Fonts.Semi(12), t.Secondary, x + 12, y + 8, brand.Width - 24, StringAlignment.Far);
            ui.Circle(x + w - 66, y, 30, "gear", () => { Hide(); if (OnSettings != null) OnSettings(); });
            ui.Circle(x + w - 30, y, 30, "power", () => { if (OnQuit != null) OnQuit(); });
            y += 40;

            // capture card
            float ch = 12 + 38 + 12 + 34 + 12 + 34 + 12;
            ui.Card(x, y, w, ch);
            ui.Pill(new RectangleF(x + 12, y + 12, w - 24, 38), "Capture Area", "viewfinder", () => { Hide(); if (OnCapture != null) OnCapture(); });
            float ry = y + 12 + 38 + 12;
            Row(ui, x + 12, ry, w - 24, "Name files by what they show", AppInfo.OcrStatus, Prefs.Bool("useAI"), () => Prefs.Set("useAI", !Prefs.Bool("useAI")));
            Row(ui, x + 12, ry + 46, w - 24, "Sort into folders by category", "In " + Prefs.FolderDisplay, Prefs.Bool("sortByCategory"), () => Prefs.Set("sortByCategory", !Prefs.Bool("sortByCategory")));
            y += ch + 10;

            // recent
            if (recents.Count == 0)
            {
                ui.Card(x, y, w, 66);
                using (var b = new SolidBrush(Theme.Alpha(t.Accent, 33))) ui.G.FillEllipse(b, x + 12, y + 12, 42, 42);
                Icons.Draw(ui.G, "photo", x + 12 + 12, y + 12 + 12, 18, t.Accent, 1.8f);
                ui.Text("No screenshots yet", Fonts.Semi(15), t.Text, x + 66, y + 12);
                float nh = ui.Text("Press " + AppInfo.Hotkey + ", drag over anything, draw on it, then Save.", Fonts.Get(12), t.Secondary, x + 66, y + 32, w - 78);
                float h = Math.Max(66, 32 + nh + 14);
                ui.Card(x, y, w, h); // redraw at final height
                using (var b = new SolidBrush(Theme.Alpha(t.Accent, 33))) ui.G.FillEllipse(b, x + 12, y + 12, 42, 42);
                Icons.Draw(ui.G, "photo", x + 24, y + 24, 18, t.Accent, 1.8f);
                ui.Text("No screenshots yet", Fonts.Semi(15), t.Text, x + 66, y + 12);
                ui.Text("Press " + AppInfo.Hotkey + ", drag over anything, draw on it, then Save.", Fonts.Get(12), t.Secondary, x + 66, y + 32, w - 78);
                y += h + 10;
            }
            else
            {
                float h = 12 + 24 + 8 + recents.Count * 57 + 12 - 1;
                ui.Card(x, y, w, h);
                ui.Text("Recent", Fonts.Get(13, false), t.Secondary, x + 12, y + 17);
                string folder = Prefs.SaveFolder;
                ui.Tint(x + w - 12 - 88, y + 12, "Open folder", t.Accent, () => { try { Directory.CreateDirectory(folder); Process.Start("explorer.exe", "\"" + folder + "\""); } catch { } });
                float iy = y + 12 + 24 + 8;
                foreach (var r in recents)
                {
                    using (var pen = new Pen(t.Stroke, 1)) ui.G.DrawLine(pen, x + 12, iy, x + w - 12, iy);
                    var row = new RectangleF(x + 12, iy, w - 24, 56);
                    if (ui.Hover(row)) using (var b = new SolidBrush(Theme.Alpha(t.Control, 120))) ui.G.FillRectangle(b, row);
                    var thumb = new RectangleF(x + 12, iy + 8, 40, 40);
                    using (var p = Gfx.Round(thumb, 8))
                    {
                        using (var b = new SolidBrush(t.Control)) ui.G.FillPath(b, p);
                        Bitmap tb;
                        if (thumbs.TryGetValue(r.Path, out tb)) { var st = ui.G.Save(); ui.G.SetClip(p, CombineMode.Intersect); ui.G.DrawImage(tb, thumb); ui.G.Restore(st); }
                    }
                    ui.Text(Path.GetFileNameWithoutExtension(r.Path), Fonts.Semi(13), t.Text, x + 62, iy + 10, w - 24 - 50 - 24, StringAlignment.Near, true);
                    var parent = Path.GetFileName(Path.GetDirectoryName(r.Path)) ?? "";
                    ui.Text(parent + " · " + AppInfo.Relative(r.Date), Fonts.Get(11), t.Secondary, x + 62, iy + 29, w - 24 - 50 - 24, StringAlignment.Near, true);
                    Icons.Draw(ui.G, "arrowUpRight", x + w - 12 - 14, iy + 21, 12, t.Accent, 2f);
                    var path = r.Path;
                    ui.Target(row, () => { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } });
                    iy += 57;
                }
                y += h + 10;
            }

            if (AppInfo.UpdateVersion != null)
            {
                ui.Card(x, y, w, 44);
                Icons.Draw(ui.G, "download", x + 12, y + 12, 20, t.Accent, 1.8f);
                ui.Text("CopyVista " + AppInfo.UpdateVersion + " is available", Fonts.Get(13), t.Text, x + 42, y + 13);
                Icons.Draw(ui.G, "chevronRight", x + w - 24, y + 17, 11, t.Secondary, 2f);
                ui.Target(new RectangleF(x, y, w, 44), () => { if (OnUpdate != null) OnUpdate(); });
                y += 54;
            }
            return y + 2;
        }

        static void Row(Ui ui, float x, float y, float w, string title, string note, bool on, Action toggle)
        {
            ui.Text(title, Fonts.Semi(13), ui.T.Text, x, y);
            ui.Text(note, Fonts.Get(11), ui.T.Secondary, x, y + 18, w - 54, StringAlignment.Near, true);
            ui.Switch(x + w - 38, y + 6, on, toggle);
        }
    }

    /// <summary>Settings: General, Saving, Toolbar, AI Tools, About. Mirrors the macOS Settings window.</summary>
    public class SettingsForm : Form
    {
        readonly Canvas canvas = new Canvas { LogicalWidth = 450, Dock = DockStyle.Fill };
        static readonly string[] Tabs = { "General", "Saving", "Toolbar", "AI Tools", "About" };
        public string Tab = "General";
        string copied; Image logo;
        public Action OnUpdate, OnCheckUpdate;

        public SettingsForm()
        {
            Text = "CopyVista Settings"; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; Icon = AppInfo.AppIcon;
            Controls.Add(canvas);
            canvas.Render = Render;
            logo = AppInfo.Logo();
            Prefs.Changed += k => { if (IsHandleCreated) BeginInvoke((Action)(() => { Fit(); canvas.Invalidate(); })); };
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Fit(); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Fit(); }

        public void SetTab(string t) { Tab = t; Fit(); canvas.Invalidate(); }
        public float ContentHeight { get { return canvas.Measure(); } }
        public Canvas Surface { get { return canvas; } }

        public void Fit()
        {
            float h = canvas.Measure();
            ClientSize = new Size((int)Math.Round(450 * canvas.Scale), (int)Math.Round(h * canvas.Scale));
        }

        float Info(Ui ui, float x, float y, float w, string title, string note)
        {
            float nh = ui.Measure(note, Fonts.Get(11), w - 24).Height - 2;
            float h = 12 + 17 + 3 + nh + 12;
            ui.Card(x, y, w, h);
            ui.Text(title, Fonts.Semi(13), ui.T.Text, x + 12, y + 12);
            ui.Text(note, Fonts.Get(11), ui.T.Secondary, x + 12, y + 32, w - 24);
            return h;
        }

        float Render(Ui ui)
        {
            var t = ui.T; float x = 20, w = 410, y = 20;
            // tab switch: a soft track with a white pill on the selected tab
            ui.Capsule(new RectangleF(x, y, w, 30), t.Track);
            float tw = (w - 6) / Tabs.Length;
            for (int i = 0; i < Tabs.Length; i++)
            {
                var r = new RectangleF(x + 3 + i * tw, y + 3, tw, 24); var name = Tabs[i]; bool sel = name == Tab;
                if (sel) { using (var sh = new SolidBrush(Color.FromArgb(30, 0, 0, 0))) using (var p = Gfx.Round(new RectangleF(r.X, r.Y + 0.5f, r.Width, r.Height), 12)) ui.G.FillPath(sh, p); ui.Capsule(r, t.Card); }
                ui.Text(name, Fonts.Semi(12), sel ? t.Text : t.Secondary, r.X, r.Y + 4, r.Width, StringAlignment.Center);
                ui.Target(r, () => SetTab(name));
            }
            y += 46;
            switch (Tab)
            {
                case "General": y = General(ui, x, y, w); break;
                case "Saving": y = Saving(ui, x, y, w); break;
                case "Toolbar": y = ToolbarTab(ui, x, y, w); break;
                case "AI Tools": y = AiTools(ui, x, y, w); break;
                default: y = About(ui, x, y, w); break;
            }
            return y + 10;
        }

        float General(Ui ui, float x, float y, float w)
        {
            var t = ui.T; bool tray = Prefs.Bool("showMenuBarIcon");
            y += ui.ToggleCard(x, y, w, "Show in system tray", tray ? "Click the icon to open the panel." : "Off: open CopyVista from the Start menu to show its panel. " + AppInfo.Hotkey + " still captures.", tray, () => Prefs.Set("showMenuBarIcon", !tray)) + 10;
            y += ui.ToggleCard(x, y, w, "Open CopyVista at login", "Capture with " + AppInfo.Hotkey + " any time.", Startup.Enabled, () => { Startup.Set(!Startup.Enabled); Fit(); }) + 10;
            if (!StorePackage.Packaged) y += ui.ToggleCard(x, y, w, "Check for updates automatically", "Looks for a new version when CopyVista starts and every few hours. Updates are verified before they install.", Prefs.Bool("autoUpdate"), () => Prefs.Set("autoUpdate", !Prefs.Bool("autoUpdate"))) + 10;
            float nh = ui.Measure("Windows doesn't ask for permission to capture the screen. Nothing leaves your PC.", Fonts.Get(11), w - 24).Height - 2;
            float h = 12 + 17 + 6 + nh + 12;
            ui.Card(x, y, w, h);
            using (var b = new SolidBrush(t.Green)) ui.G.FillEllipse(b, x + 12, y + 17, 8, 8);
            ui.Text("Screen capture", Fonts.Semi(13), t.Text, x + 26, y + 12);
            ui.Text("Ready", Fonts.Semi(12), t.Green, x + 12, y + 13, w - 24, StringAlignment.Far);
            ui.Text("Windows doesn't ask for permission to capture the screen. Nothing leaves your PC.", Fonts.Get(11), t.Secondary, x + 12, y + 36, w - 24);
            y += h + 10;
            ui.Card(x, y, w, 48);
            ui.Text("Appearance", Fonts.Semi(13), t.Text, x + 12, y + 16);
            float bx = x + w - 12;
            foreach (var a in new[] { "dark", "light", "system" })
            {
                var label = char.ToUpper(a[0]) + a.Substring(1);
                float bw = ui.Measure(label, Fonts.Semi(12)).Width + 20;
                bx -= bw;
                var v = a;
                ui.Tint(bx, y + 12, label, Prefs.Str("appearance") == a ? t.Accent : t.Secondary, () => Prefs.Set("appearance", v));
                bx -= 6;
            }
            return y + 48;
        }

        float Saving(Ui ui, float x, float y, float w)
        {
            var t = ui.T;
            y += ui.ToggleCard(x, y, w, "Name files by what they show", AppInfo.OcrStatus, Prefs.Bool("useAI"), () => Prefs.Set("useAI", !Prefs.Bool("useAI"))) + 10;
            y += ui.ToggleCard(x, y, w, "Sort into folders by category", "Code, Web, Chat, Documents and so on, one folder each.", Prefs.Bool("sortByCategory"), () => Prefs.Set("sortByCategory", !Prefs.Bool("sortByCategory"))) + 10;
            y += ui.ToggleCard(x, y, w, "Also copy when saving", "Puts the image on the clipboard every time you Save.", Prefs.Bool("copyOnSave"), () => Prefs.Set("copyOnSave", !Prefs.Bool("copyOnSave"))) + 10;
            float h = 12 + 17 + 4 + 14 + 8 + 24 + 12;
            ui.Card(x, y, w, h);
            ui.Text("Save folder", Fonts.Semi(13), t.Text, x + 12, y + 12);
            ui.Text(Prefs.FolderDisplay, Fonts.Get(11), t.Secondary, x + 12, y + 33, w - 24, StringAlignment.Near, true);
            float bx = x + 12, by = y + 12 + 17 + 4 + 14 + 8;
            bx += ui.Tint(bx, by, "Choose…", t.Accent, ChooseFolder) + 8;
            ui.Tint(bx, by, "Open", t.Accent, () => { try { Directory.CreateDirectory(Prefs.SaveFolder); Process.Start("explorer.exe", "\"" + Prefs.SaveFolder + "\""); } catch { } });
            return y + h;
        }

        void ChooseFolder()
        {
            using (var d = new FolderBrowserDialog { SelectedPath = Prefs.SaveFolder, Description = "Choose where CopyVista saves screenshots", ShowNewFolderButton = true })
                if (d.ShowDialog(this) == DialogResult.OK) Prefs.Set("saveFolder", d.SelectedPath);
        }

        float ToolbarTab(Ui ui, float x, float y, float w)
        {
            y += ItemCard(ui, x, y, w, "Drawing tools", ToolbarItem.All.Where(i => i.Group == "tools").ToList()) + 10;
            y += ItemCard(ui, x, y, w, "Actions", ToolbarItem.All.Where(i => i.Group == "actions").ToList()) + 10;
            ui.Text("Changes apply the next time you capture.", Fonts.Get(11), ui.T.Secondary, x + 6, y + 6);
            ui.Tint(x + w - ui.Measure("Show all", Fonts.Semi(12)).Width - 20, y, "Show all", ui.T.Accent, () => Prefs.SetList("hiddenToolbarItems", new string[0]));
            return y + 24;
        }

        float ItemCard(Ui ui, float x, float y, float w, string title, List<ToolbarItem> items)
        {
            var t = ui.T; int half = (items.Count + 1) / 2; float rowH = 24;
            float h = 12 + 17 + 8 + half * rowH + 4;
            ui.Card(x, y, w, h);
            ui.Text(title, Fonts.Semi(13), t.Text, x + 12, y + 12);
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i]; int col = i < half ? 0 : 1, row = i < half ? i : i - half;
                float ix = x + 12 + col * ((w - 24) / 2 + 6), iy = y + 12 + 17 + 8 + row * rowH;
                bool on = it.Required || ToolbarItem.Shown(it.Id);
                var id = it.Id;
                ui.Checkbox(ix, iy + 2, on, it.Required, () =>
                {
                    var hidden = Prefs.List("hiddenToolbarItems");
                    if (hidden.Contains(id)) hidden.Remove(id); else hidden.Add(id);
                    Prefs.SetList("hiddenToolbarItems", hidden);
                });
                Icons.Draw(ui.G, Icons.ForTool(id), ix + 24, iy + 2, 16, it.Required ? Theme.Alpha(t.Accent, 130) : t.Accent, 1.8f);
                ui.Text(it.Title, Fonts.Get(12), it.Required ? t.Secondary : t.Text, ix + 46, iy + 3);
            }
            return h;
        }

        string McpCommand() { return "\"" + StorePackage.ExecutablePath + "\" --mcp"; }

        float AiTools(Ui ui, float x, float y, float w)
        {
            var t = ui.T; float tw = w - 24 - 38 - 14;
            // MCP card
            string n1 = "Claude Code, Codex and other MCP apps can search your screenshots by what they show and look at them. They can also ask you for one; you pick the area and can cancel.";
            string n2 = "Copy the command and paste it in a terminal once. The switch is on by default; turn it off any time.";
            float h1n = ui.Measure(n1, Fonts.Get(11), tw).Height - 2, h2n = ui.Measure(n2, Fonts.Get(11), w - 24).Height - 2;
            float h = 12 + 17 + 2 + h1n + 10 + h2n + 10 + 24 + 12;
            ui.Card(x, y, w, h);
            ui.Text("Let AI tools see my screenshots", Fonts.Semi(13), t.Text, x + 12, y + 12);
            ui.Text(n1, Fonts.Get(11), t.Secondary, x + 12, y + 31, tw);
            ui.Switch(x + w - 50, y + 12, Prefs.Bool("mcpEnabled"), () => Prefs.Set("mcpEnabled", !Prefs.Bool("mcpEnabled")));
            float cy = y + 12 + 17 + 2 + h1n + 10;
            ui.Text(n2, Fonts.Get(11), t.Secondary, x + 12, cy, w - 24);
            cy += h2n + 10;
            float bx = x + 12;
            bx += ui.Tint(bx, cy, copied == "claude" ? "Copied ✓" : "Copy for Claude Code", t.Accent, () => Copy("claude", "claude mcp add --scope user copyvista -- " + McpCommand())) + 8;
            ui.Tint(bx, cy, copied == "codex" ? "Copied ✓" : "Copy for Codex", t.Accent, () => Copy("codex", "codex mcp add copyvista -- " + McpCommand()));
            y += h + 10;

            // window capture card
            string n3 = "An AI tool can ask for a clean screenshot of one app's window, with no desktop or cursor, for a website or docs. You are asked before each app unless you choose Always allow.";
            float h3n = ui.Measure(n3, Fonts.Get(11), tw).Height - 2;
            var allowed = Prefs.List("alwaysAllowedApps");
            float h4 = 12 + 17 + 2 + h3n + 12 + (allowed.Count > 0 ? 14 + allowed.Count * 28 : 0);
            ui.Card(x, y, w, h4);
            ui.Text("Let AI tools capture app windows", Fonts.Semi(13), t.Text, x + 12, y + 12);
            ui.Text(n3, Fonts.Get(11), t.Secondary, x + 12, y + 31, tw);
            ui.Switch(x + w - 50, y + 12, Prefs.Bool("windowCaptureEnabled"), () => Prefs.Set("windowCaptureEnabled", !Prefs.Bool("windowCaptureEnabled")));
            if (allowed.Count > 0)
            {
                float ay = y + 12 + 17 + 2 + h3n + 12;
                ui.Text("Always allowed", Fonts.Semi(11), t.Secondary, x + 12, ay);
                ay += 14;
                foreach (var a in allowed.ToList())
                {
                    ui.Text(a, Fonts.Get(12), t.Text, x + 12, ay + 5);
                    var name = a;
                    ui.Tint(x + w - 12 - ui.Measure("Remove", Fonts.Semi(12)).Width - 20, ay + 1, "Remove", t.Red, () => { var l = Prefs.List("alwaysAllowedApps"); l.Remove(name); Prefs.SetList("alwaysAllowedApps", l); });
                    ay += 28;
                }
            }
            y += h4 + 10;
            y += Info(ui, x, y, w, "What AI tools can do", "Search your screenshots by name, app, folder and the text in them, look at one, or ask you for a new one. They only see screenshots CopyVista saved, never other files, and never capture on their own.");
            return y;
        }

        void Copy(string which, string text)
        {
            try { Clipboard.SetText(text); } catch { }
            copied = which; canvas.Invalidate();
            var timer = new Timer { Interval = 2000 };
            timer.Tick += (s, e) => { timer.Stop(); timer.Dispose(); if (copied == which) copied = null; canvas.Invalidate(); };
            timer.Start();
        }

        float About(Ui ui, float x, float y, float w)
        {
            var t = ui.T; bool upd = AppInfo.UpdateVersion != null;
            float h = 18 + 84 + 10 + 26 + 6 + 18 + 6 + 16 + 22 + 34 + 18;
            ui.Card(x, y, w, h);
            float cy = y + 18;
            ui.G.InterpolationMode = InterpolationMode.HighQualityBicubic;
            ui.G.DrawImage(logo, x + (w - 84) / 2, cy, 84, 84); cy += 94;
            ui.Text("CopyVista", Fonts.Semi(20), t.Text, x, cy, w, StringAlignment.Center); cy += 32;
            ui.Text("Capture it. Mark it up. Find it later.", Fonts.Semi(13), t.Text, x, cy, w, StringAlignment.Center); cy += 24;
            ui.Text("Version " + AppInfo.Version + " · Part of GuruHat", Fonts.Get(12), t.Secondary, x, cy, w, StringAlignment.Center); cy += 22;
            if (upd)
            {
                ui.Text("Update to CopyVista " + AppInfo.UpdateVersion + " ›", Fonts.Semi(12), t.Accent, x, cy, w, StringAlignment.Center);
                ui.Target(new RectangleF(x, cy, w, 18), () => { if (OnUpdate != null) OnUpdate(); });
            }
            else if (!string.IsNullOrEmpty(AppInfo.UpdateStatus)) ui.Text(AppInfo.UpdateStatus, Fonts.Get(12), t.Secondary, x, cy, w, StringAlignment.Center);
            cy += 22;
            float bw = ui.Measure("Check for updates", Fonts.Semi(12)).Width + 20;
            if (StorePackage.Packaged) ui.Text("Updates come from the Microsoft Store.", Fonts.Get(12), t.Secondary, x, cy, w, StringAlignment.Center);
            else ui.Tint(x + (w - bw) / 2, cy, "Check for updates", t.Accent, () => { if (OnCheckUpdate != null) OnCheckUpdate(); });
            y += h + 10;
            y += Info(ui, x, y, w, "Free and private", "Free and open source (MIT). Screenshots are read and named on this PC by Windows' built-in text recognition. No accounts, no cloud, no analytics.") + 10;
            ui.Card(x, y, w, 56);
            ui.Text("Support CopyVista", Fonts.Semi(13), t.Text, x + 12, y + 11);
            ui.Text("Donations keep GuruHat apps free. Thank you!", Fonts.Get(11), t.Secondary, x + 12, y + 30);
            float dw = ui.Measure("Donate", Fonts.Semi(12)).Width + 20;
            Icons.Draw(ui.G, "heart", x + w - 12 - dw - 2, y + 20, 14, t.Accent);
            ui.Text("Donate", Fonts.Semi(12), t.Accent, x + w - 12 - dw + 18, y + 19);
            ui.Target(new RectangleF(x + w - 12 - dw - 4, y + 14, dw + 24, 28), () => { try { Process.Start("https://www.paypal.com/donate/?hosted_button_id=FHGYWD46722JS"); } catch { } });
            return y + 56;
        }
    }

    /// <summary>Small floating message in the card style (for example "Saved ...").</summary>
    public class ToastForm : Form
    {
        string text = "", icon = "checkCircle"; bool warn;
        readonly Timer hide = new Timer(), fade = new Timer { Interval = 30 };

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            hide.Tick += (s, e) => { hide.Stop(); fade.Start(); };
            fade.Tick += (s, e) => { Opacity -= 0.12; if (Opacity <= 0.05) { fade.Stop(); Hide(); } };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x20; return cp; } } // no-activate, tool window, click-through
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.Round(Handle); }

        public void ShowToast(string message, string symbol = "checkCircle", int autoHideMs = 2800)
        {
            text = message; icon = symbol; warn = symbol == "warning";
            var t = Theme.Current; float s = Native.Scale(IsHandleCreated ? Handle : IntPtr.Zero);
            using (var bmp = new Bitmap(1, 1)) using (var g = Graphics.FromImage(bmp))
            {
                var sz = g.MeasureString(text, Fonts.Semi(13));
                float w = Math.Min(sz.Width, 460) + 16 + 22 + 10 + 16;
                ClientSize = new Size((int)(w * s), (int)(40 * s));
            }
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (int)(24 * s));
            Opacity = 1; fade.Stop(); hide.Stop();
            if (!Visible) Show(); else Invalidate();
            Invalidate();
            if (autoHideMs > 0) { hide.Interval = autoHideMs; hide.Start(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = Theme.Current; float s = Native.Scale(IsHandleCreated ? Handle : IntPtr.Zero);
            Gfx.Smooth(g); g.Clear(t.Card); g.ScaleTransform(s, s);
            using (var pen = new Pen(t.StrokeStrong, 1)) g.DrawRectangle(pen, 0, 0, Width / s - 1, Height / s - 1);
            Icons.Draw(g, icon, 16, 9, 22, warn ? t.Orange : t.Accent, 1.8f);
            using (var br = new SolidBrush(t.Text))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisPath, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center })
                g.DrawString(text, Fonts.Semi(13), br, new RectangleF(16 + 22 + 10, 0, Width / s - 16 - 22 - 10 - 16, 40), sf);
        }
    }

    /// <summary>"Let an AI tool capture this app?" with Allow once, Always allow, Deny.</summary>
    public class PermissionDialog : Form
    {
        public enum Choice { Once, Always, Deny }
        public Choice Result = Choice.Deny;

        public PermissionDialog(string app, string title)
        {
            Text = "CopyVista"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true; TopMost = true;
            StartPosition = FormStartPosition.CenterScreen; Icon = AppInfo.AppIcon; ClientSize = new Size(480, 190); Font = new Font(Fonts.FamilyName, 9f);
            var what = string.IsNullOrEmpty(title) ? "a window in " + app : "the “" + title + "” window in " + app;
            Controls.Add(new Label { Text = "Let an AI tool capture " + app + "?", Font = new Font(Fonts.FamilyName, 12f, FontStyle.Bold), Left = 20, Top = 18, Width = 440, Height = 26 });
            Controls.Add(new Label { Text = "An AI tool is asking CopyVista for a clean screenshot of " + what + ". The image is saved in your CopyVista folder and sent to that tool.", Left = 20, Top = 52, Width = 440, Height = 70 });
            Add("Allow once", 20, Choice.Once, true); Add("Always allow " + app, 130, Choice.Always, false); Add("Deny", 360, Choice.Deny, false);
        }

        void Add(string label, int x, Choice c, bool def)
        {
            var b = new Button { Text = label, Left = x, Top = 140, Width = c == Choice.Always ? 220 : 100, Height = 32 };
            if (c == Choice.Always) b.Left = 130 + 0;
            b.Click += (s, e) => { Result = c; Close(); };
            Controls.Add(b);
            if (def) AcceptButton = b;
        }
    }
}
