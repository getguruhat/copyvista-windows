using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CopyVista
{
    /// <summary>Bitmap helpers: PNG in and out, backgrounds, padding, rounded corners, shadows, scaling.</summary>
    public static class Gfx
    {
        public static byte[] Png(Image img)
        {
            using (var ms = new MemoryStream()) { img.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        }

        public static Bitmap Load(byte[] png)
        {
            using (var ms = new MemoryStream(png))
            using (var src = new Bitmap(ms)) return Copy32(src);
        }

        public static Bitmap Copy32(Image src)
        {
            var b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) { g.CompositingMode = CompositingMode.SourceCopy; g.DrawImage(src, 0, 0, src.Width, src.Height); }
            return b;
        }

        public static Size PngSize(byte[] png)
        {
            if (png.Length < 24) return Size.Empty;
            Func<int, int> be = o => (png[o] << 24) | (png[o + 1] << 16) | (png[o + 2] << 8) | png[o + 3];
            return new Size(be(16), be(20));
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.01f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        /// <summary>Fills solid boxes (pixels) over a bitmap and returns the result.</summary>
        public static Bitmap PaintBoxes(Bitmap src, IEnumerable<Redactor.Box> boxes)
        {
            var b = Copy32(src);
            using (var g = Graphics.FromImage(b))
            using (var brush = new SolidBrush(Color.FromArgb(28, 28, 31)))
            {
                float dx = Math.Max(4, b.Height * 0.003f), dy = Math.Max(3, b.Height * 0.002f);
                foreach (var bx in boxes) g.FillRectangle(brush, (float)bx.X - dx, (float)bx.Y - dy, (float)bx.W + dx * 2, (float)bx.H + dy * 2);
            }
            return b;
        }

        /// <summary>Puts a bitmap on white (OCR and AI tools would read transparency as black).</summary>
        public static Bitmap FlattenOnWhite(Image src)
        {
            var b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.DrawImage(src, 0, 0, src.Width, src.Height); }
            return b;
        }

        /// <summary>Background, padding, rounded corners, shadow and size multiplier for a window capture.</summary>
        public static Bitmap ComposeWindow(Bitmap src, Color? background, int padding, bool shadow, int scale, float rounded)
        {
            scale = Math.Max(1, scale);
            int w = src.Width * scale, h = src.Height * scale, pad = padding * scale;
            int room = shadow ? Math.Max(pad, 56 * scale) : pad;
            var o = new Bitmap(w + room * 2, h + room * 2, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(o))
            {
                Smooth(g);
                if (background.HasValue) g.Clear(background.Value);
                var rect = new RectangleF(room, room, w, h);
                float r = rounded * scale;
                if (shadow)
                {
                    // GDI+ has no blur: stack translucent, growing rounded rectangles to fake a soft drop shadow.
                    const int layers = 24;
                    for (int i = layers; i >= 1; i--)
                    {
                        float grow = i * 1.4f * scale;
                        var sr = new RectangleF(rect.X - grow, rect.Y - grow + 12 * scale, rect.Width + grow * 2, rect.Height + grow * 2);
                        using (var p = Round(sr, r + grow))
                        using (var br = new SolidBrush(Color.FromArgb(Math.Max(1, 70 / layers), 0, 0, 0))) g.FillPath(br, p);
                    }
                }
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (r > 0) using (var p = Round(rect, r)) g.SetClip(p);
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(src, rect.X, rect.Y, rect.Width, rect.Height);
                g.ResetClip();
            }
            return o;
        }

        public static Bitmap Scaled(Image src, int maxSide)
        {
            double k = Math.Min(1.0, (double)maxSide / Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)Math.Round(src.Width * k)), h = Math.Max(1, (int)Math.Round(src.Height * k));
            var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b)) { Smooth(g); g.Clear(Color.White); g.DrawImage(src, 0, 0, w, h); }
            return b;
        }

        public static byte[] Jpeg(Image img, long quality)
        {
            var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
            using (var ms = new MemoryStream())
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                img.Save(ms, enc, ep); return ms.ToArray();
            }
        }

        /// <summary>"transparent", "white", "black", "gray" or a hex colour -> a colour, or null for transparent.</summary>
        public static Color? ParseBackground(string text)
        {
            var t = (text ?? "").Trim().ToLowerInvariant();
            if (t.Length == 0 || t == "transparent" || t == "none") return null;
            if (t == "white") return Color.White;
            if (t == "black") return Color.Black;
            if (t == "gray" || t == "grey") return Color.Gray;
            var hex = t.TrimStart('#');
            int v;
            return hex.Length == 6 && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out v) ? Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255) : (Color?)null;
        }

        public static bool IsValidBackground(string text)
        {
            var t = (text ?? "").Trim().ToLowerInvariant();
            return new[] { "transparent", "none", "white", "black", "gray", "grey" }.Contains(t) || Regex.IsMatch(t, "^#?[0-9a-f]{6}$");
        }
    }

    /// <summary>Blacks out sensitive text before a screenshot is saved or indexed: reads the image with Windows OCR, paints solid boxes (not a blur,
    /// which can be undone), then reads the result again to confirm the matches are gone.</summary>
    public static class Redactor
    {
        public class Box { public double X, Y, W, H; public string Kind; }
        public class Outcome { public byte[] Png; public Dictionary<string, int> Counts = new Dictionary<string, int>(); public int Remaining; public int Total; }
        public class Match { public int Start, End; public string Kind; }

        public static readonly string[] Kinds = { "email", "secrets", "cards", "phone" };
        public static readonly string[] DefaultKinds = { "email", "secrets", "cards" };

        public static List<string> KindsFrom(object value)
        {
            if (value is string) return KindsFrom(new List<object> { value });
            if (value is bool) return (bool)value ? DefaultKinds.ToList() : new List<string>();
            var list = value as List<object>;
            if (list == null) return new List<string>();
            var o = new List<string>();
            foreach (var item in list.OfType<string>())
            {
                var t = item.ToLowerInvariant().Trim();
                if (t == "all") return Kinds.ToList();
                if (t == "true" || t == "default") o.AddRange(DefaultKinds);
                else if (new[] { "secret", "key", "keys", "token", "tokens" }.Contains(t)) o.Add("secrets");
                else if (t == "card") o.Add("cards");
                else if (Kinds.Contains(t)) o.Add(t);
            }
            return o.Distinct().ToList();
        }

        static readonly Regex EmailRe = new Regex(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase);
        static readonly Regex CardRe = new Regex(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)");
        static readonly Regex PhoneRe = new Regex(@"(?<!\d)\+?\d[\d ().\-]{8,}\d(?!\d)");
        static readonly Regex TokenRe = new Regex(@"[A-Za-z0-9_\-]{32,}");
        static readonly Regex[] SecretRes =
        {
            new Regex(@"sk-[A-Za-z0-9_\-]{16,}"), new Regex(@"gh[pousr]_[A-Za-z0-9]{20,}"), new Regex(@"github_pat_[A-Za-z0-9_]{20,}"),
            new Regex(@"AKIA[0-9A-Z]{16}"), new Regex(@"xox[abprs]-[A-Za-z0-9\-]{10,}"), new Regex(@"AIza[0-9A-Za-z_\-]{30,}"),
            new Regex(@"eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{4,}"), new Regex(@"bearer\s+[A-Za-z0-9._~+/=\-]{16,}", RegexOptions.IgnoreCase),
            new Regex(@"(?:api[_-]?key|secret|token|password|passwd)\s*[:=]\s*\S{6,}", RegexOptions.IgnoreCase), new Regex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----"),
        };

        public static bool Luhn(string digits)
        {
            int sum = 0, i = 0;
            foreach (var ch in digits.Reverse())
            {
                if (ch < '0' || ch > '9') return false;
                int d = ch - '0';
                if (i++ % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
                sum += d;
            }
            return sum % 10 == 0;
        }

        /// <summary>Every sensitive range in one line of text, longest first, never overlapping.</summary>
        public static List<Match> Matches(string text, IEnumerable<string> kinds, IEnumerable<string> literals)
        {
            var ks = new HashSet<string>(kinds); var found = new List<Match>();
            Action<Regex, string, Func<string, bool>> collect = (re, kind, accept) =>
            {
                foreach (System.Text.RegularExpressions.Match m in re.Matches(text))
                    if (accept == null || accept(m.Value)) found.Add(new Match { Start = m.Index, End = m.Index + m.Length, Kind = kind });
            };
            if (ks.Contains("email")) collect(EmailRe, "email", null);
            if (ks.Contains("secrets"))
            {
                foreach (var re in SecretRes) collect(re, "secrets", null);
                collect(TokenRe, "secrets", t => t.Any(char.IsLetter) && t.Any(char.IsDigit));
            }
            if (ks.Contains("cards")) collect(CardRe, "cards", s => { var d = new string(s.Where(char.IsDigit).ToArray()); return d.Length >= 13 && d.Length <= 19 && Luhn(d); });
            if (ks.Contains("phone")) collect(PhoneRe, "phone", s => { int n = s.Count(char.IsDigit); return n >= 10 && n <= 15; });
            foreach (var lit in literals) collect(new Regex(Regex.Escape(lit), RegexOptions.IgnoreCase), "text", null);
            found = found.OrderBy(f => f.Start).ThenByDescending(f => f.End - f.Start).ToList();
            var kept = new List<Match>();
            foreach (var f in found) { if (kept.Count > 0 && f.Start < kept[kept.Count - 1].End) continue; kept.Add(f); }
            return kept;
        }

        /// <summary>Boxes (pixels) for each match, from the OCR words the match overlaps.</summary>
        public static List<Box> BoxesFor(Ocr.Result reading, IEnumerable<string> kinds, IEnumerable<string> literals)
        {
            var boxes = new List<Box>();
            foreach (var line in reading.Lines)
            {
                var sb = new StringBuilder(); var spans = new List<Tuple<int, int, Ocr.Word>>();
                foreach (var w in line.Words)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    spans.Add(Tuple.Create(sb.Length, sb.Length + w.T.Length, w)); sb.Append(w.T);
                }
                foreach (var m in Matches(sb.ToString(), kinds, literals))
                {
                    var hit = spans.Where(s => s.Item1 < m.End && s.Item2 > m.Start).Select(s => s.Item3).ToList();
                    if (hit.Count == 0) continue;
                    double x1 = hit.Min(w => w.X), y1 = hit.Min(w => w.Y), x2 = hit.Max(w => w.X + w.W), y2 = hit.Max(w => w.Y + w.H);
                    boxes.Add(new Box { X = x1, Y = y1, W = x2 - x1, H = y2 - y1, Kind = m.Kind });
                }
            }
            return boxes;
        }

        static async Task<Ocr.Result> Read(byte[] png) { using (var b = Gfx.Load(png)) using (var flat = Gfx.FlattenOnWhite(b)) return await Ocr.Recognize(Gfx.Png(flat)); }

        public static async Task<Outcome> Redact(byte[] png, List<string> kinds, List<string> literals)
        {
            var extra = literals.Select(s => s.Trim()).Where(s => s.Length >= 3).ToList();
            var res = new Outcome { Png = png };
            if (kinds.Count == 0 && extra.Count == 0) return res;
            var boxes = BoxesFor(await Read(png), kinds, extra);
            if (boxes.Count == 0) return res;
            using (var src = Gfx.Load(png)) using (var painted = Gfx.PaintBoxes(src, boxes)) res.Png = Gfx.Png(painted);
            foreach (var b in boxes) { int n; res.Counts.TryGetValue(b.Kind, out n); res.Counts[b.Kind] = n + 1; }
            res.Total = boxes.Count;
            res.Remaining = BoxesFor(await Read(res.Png), kinds, extra).Count;
            return res;
        }
    }

    static class Native
    {
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public int W { get { return R - L; } } public int H { get { return B - T; } } }
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        /// <summary>The real DPI of a window's monitor. Control.DeviceDpi reports 96 here even when the display is scaled, so ask Windows directly.</summary>
        public static float Scale(IntPtr hwnd)
        {
            try
            {
                uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 0;
                if (dpi == 0) dpi = GetDpiForSystem();
                return dpi > 0 ? dpi / 96f : 1f;
            }
            catch { return 1f; }
        }

        public static string Text(IntPtr h) { var sb = new StringBuilder(GetWindowTextLength(h) + 2); GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }
        public static string Class(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
        public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }

        /// <summary>The visible frame: GetWindowRect includes the invisible resize borders on Windows 10/11.</summary>
        public static RECT Frame(IntPtr h)
        {
            RECT r;
            if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(RECT))) != 0) GetWindowRect(h, out r);
            return r;
        }

        public static bool Cloaked(IntPtr h) { int v; return DwmGetWindowAttribute(h, 14, out v, 4) == 0 && v != 0; }

        /// <summary>Asks Windows 11 for rounded corners and a shadow on a borderless window (ignored on Windows 10).</summary>
        public static void Round(IntPtr h) { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); }
    }

    /// <summary>Clean screenshots of one app's window (no desktop, taskbar or cursor), for AI tools that ask through MCP.</summary>
    public static class WindowCapture
    {
        public class Win
        {
            public long Id; public string App, Process, Title; public int Width, Height; public bool Visible, Frontmost, Maximized;
        }

        static readonly Dictionary<uint, string[]> Meta = new Dictionary<uint, string[]>();

        static string[] ProcessMeta(uint pid)
        {
            string[] m;
            if (Meta.TryGetValue(pid, out m)) return m;
            string name = "", desc = "";
            try
            {
                name = Process.GetProcessById((int)pid).ProcessName;
                var h = Native.OpenProcess(0x1000, false, pid);
                if (h != IntPtr.Zero)
                {
                    var sb = new StringBuilder(1024); int n = sb.Capacity;
                    if (Native.QueryFullProcessImageName(h, 0, sb, ref n)) desc = FileVersionInfo.GetVersionInfo(sb.ToString()).FileDescription;
                    Native.CloseHandle(h);
                }
            }
            catch { }
            if (string.IsNullOrEmpty(desc)) desc = name;
            m = new[] { name, desc };
            Meta[pid] = m;
            return m;
        }

        static bool Normal(IntPtr h)
        {
            if (!Native.IsWindowVisible(h) && !Native.IsIconic(h)) return false;
            if (Native.Cloaked(h)) return false;
            if (Native.GetAncestor(h, 2) != h) return false;
            int ex = Native.GetWindowLong(h, -20);
            if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return false; // tool window
            var f = Native.Frame(h);
            return f.W >= 80 && f.H >= 60;
        }

        public static List<Win> List()
        {
            var fg = Native.GetForegroundWindow(); var me = (uint)Process.GetCurrentProcess().Id;
            var res = new List<Win>();
            Native.EnumWindows((h, l) =>
            {
                if (!Normal(h)) return true;
                var title = Native.Text(h); if (title.Length == 0) return true;
                var pid = Native.Pid(h); if (pid == me) return true;
                var meta = ProcessMeta(pid);
                var f = Native.Frame(h);
                res.Add(new Win { Id = h.ToInt64(), App = meta[1], Process = meta[0], Title = title, Width = f.W, Height = f.H,
                    Visible = !Native.IsIconic(h), Frontmost = h == fg, Maximized = Native.IsZoomed(h) });
                return true;
            }, IntPtr.Zero);
            return res;
        }

        public static Win Foreground()
        {
            var h = Native.GetForegroundWindow(); var meta = ProcessMeta(Native.Pid(h));
            return new Win { Id = h.ToInt64(), App = meta[1], Process = meta[0], Title = Native.Text(h) };
        }

        /// <summary>Titles can be private (tab names, document names), so they're only shown for allowed apps.</summary>
        public static List<object> Describe(List<Win> wins, List<string> allowed)
        {
            var ok = new HashSet<string>(allowed.Select(a => a.ToLowerInvariant()));
            return wins.Select(w =>
            {
                var d = new Dictionary<string, object> { { "id", w.Id }, { "app", w.App }, { "process", w.Process }, { "size", w.Width + "x" + w.Height },
                    { "visible", w.Visible }, { "frontmost", w.Frontmost } };
                if (ok.Contains((w.Process ?? "").ToLowerInvariant())) d["title"] = w.Title; else d["titleHidden"] = true;
                return (object)d;
            }).ToList();
        }

        /// <summary>The window the request means: an exact id, else the app (name or process contains it), preferring one whose title contains `title`, then a visible one, then the biggest.</summary>
        public static Win Pick(List<Win> wins, string app, string title, long? id)
        {
            if (id.HasValue) return wins.FirstOrDefault(w => w.Id == id.Value);
            var a = (app ?? "").Trim().ToLowerInvariant(); if (a.Length == 0) return null;
            var ofApp = wins.Where(w => (w.App ?? "").ToLowerInvariant().Contains(a) || (w.Process ?? "").ToLowerInvariant().Contains(a)).ToList();
            var t = (title ?? "").ToLowerInvariant();
            var titled = t.Length > 0 ? ofApp.Where(w => w.Title.ToLowerInvariant().Contains(t)).ToList() : ofApp;
            var pool = titled.Count > 0 ? titled : ofApp;
            Win best = null;
            foreach (var w in pool)
            {
                if (best == null) { best = w; continue; }
                if (best.Visible != w.Visible) { if (w.Visible) best = w; continue; }
                if (best.Frontmost != w.Frontmost) { if (w.Frontmost) best = w; continue; }
                if ((long)w.Width * w.Height > (long)best.Width * best.Height) best = w;
            }
            return best;
        }

        public class Shot { public byte[] Png; public int Included; }

        public class Options { public bool Shadow, IncludeMenus; public int Scale = 1, Padding; public string Background; }

        public static Shot Capture(Win win, Options o)
        {
            var h = new IntPtr(win.Id);
            if (!Native.IsWindowVisible(h)) throw new Exception("That window is not visible (minimized or closed).");
            var frame = Native.Frame(h); int included = 1; bool maximized = Native.IsZoomed(h);
            Bitmap raw;
            if (o.IncludeMenus)
            {
                var area = frame; var pid = Native.Pid(h);
                Native.EnumWindows((w, l) =>
                {
                    if (w == h || !Native.IsWindowVisible(w) || Native.Pid(w) != pid) return true;
                    var r = Native.Frame(w);
                    if (r.W < 4 || r.H < 4) return true;
                    if (r.R <= frame.L || r.L >= frame.R || r.B <= frame.T || r.T >= frame.B) return true;
                    var cls = Native.Class(w); bool small = r.W < 0.6 * frame.W;
                    if (!(cls == "#32768" || cls.StartsWith("tooltips_class32") || cls.Contains("Popup") || (cls.StartsWith("Chrome_WidgetWin") && small))) return true;
                    included++;
                    area.L = Math.Min(area.L, r.L); area.T = Math.Min(area.T, r.T); area.R = Math.Max(area.R, r.R); area.B = Math.Max(area.B, r.B);
                    return true;
                }, IntPtr.Zero);
                raw = new Bitmap(area.W, area.H, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(raw)) g.CopyFromScreen(area.L, area.T, 0, 0, new Size(area.W, area.H));
            }
            else
            {
                Native.RECT win32; Native.GetWindowRect(h, out win32);
                using (var full = new Bitmap(win32.W, win32.H, PixelFormat.Format32bppArgb))
                {
                    bool ok;
                    using (var g = Graphics.FromImage(full)) { var dc = g.GetHdc(); ok = Native.PrintWindow(h, dc, 2); g.ReleaseHdc(dc); } // PW_RENDERFULLCONTENT
                    if (!ok) throw new Exception("Windows could not draw that window (PrintWindow failed).");
                    var crop = new Rectangle(frame.L - win32.L, frame.T - win32.T, frame.W, frame.H);
                    raw = full.Clone(crop, PixelFormat.Format32bppArgb);
                }
            }
            using (raw)
            {
                var bg = Gfx.ParseBackground(o.Background);
                int padding = Math.Min(200, Math.Max(0, o.Padding)), scale = Math.Min(3, Math.Max(1, o.Scale));
                // Windows 11 windows have rounded corners; PrintWindow returns a rectangle, so the corners are cut here.
                float rounded = maximized || o.IncludeMenus ? 0 : 8;
                bool compose = bg.HasValue || padding > 0 || o.Shadow || scale != 1 || rounded > 0;
                if (!compose) return new Shot { Png = Gfx.Png(raw), Included = included };
                using (var composed = Gfx.ComposeWindow(raw, bg, padding, o.Shadow, scale, rounded)) return new Shot { Png = Gfx.Png(composed), Included = included };
            }
        }

        public static void BringToFront(long id)
        {
            var h = new IntPtr(id);
            Native.ShowWindow(h, 9); Native.SetForegroundWindow(h);
        }
    }

    /// <summary>How the MCP process and the running app hand a "please take a screenshot" request to each other: a small JSON file per request in %APPDATA%\CopyVista\requests.</summary>
    public static class Requests
    {
        public static readonly string Folder = Path.Combine(Prefs.DataDir, "requests");
        public static readonly string PidFile = Path.Combine(Prefs.DataDir, "app.pid");
        static string Req(string id) { return Path.Combine(Folder, id + ".request.json"); }
        static string Res(string id) { return Path.Combine(Folder, id + ".response.json"); }

        static void WriteJson(string file, object o)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(file + ".tmp", Json.Stringify(o));
            if (File.Exists(file)) File.Delete(file);
            File.Move(file + ".tmp", file);
        }

        static Dictionary<string, object> ReadJson(string file) { try { return Json.Obj(Json.Parse(File.ReadAllText(file))); } catch { return null; } }

        public static void WriteRequest(string id, Dictionary<string, object> o) { WriteJson(Req(id), o); }
        public static Dictionary<string, object> ReadRequest(string id) { return ReadJson(Req(id)); }
        public static void WriteResponse(string id, Dictionary<string, object> o) { WriteJson(Res(id), o); }
        public static Dictionary<string, object> ReadResponse(string id) { return ReadJson(Res(id)); }
        public static bool RequestExists(string id) { return File.Exists(Req(id)); }

        public static void Cleanup(string id) { try { File.Delete(Req(id)); } catch { } try { File.Delete(Res(id)); } catch { } }

        /// <summary>Pending request ids (no response yet), oldest first; ones older than 5 minutes are ignored.</summary>
        public static List<string> Pending()
        {
            try
            {
                return Directory.GetFiles(Folder, "*.request.json")
                    .Select(f => Path.GetFileName(f).Replace(".request.json", ""))
                    .Where(id => !File.Exists(Res(id)) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(Req(id))).TotalMinutes < 5)
                    .OrderBy(id => id, StringComparer.Ordinal).ToList();
            }
            catch { return new List<string>(); }
        }
    }
}
