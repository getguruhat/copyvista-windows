using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CopyVista
{
    /// <summary>The GuruHat palette shared with ServerHat, ClipHat and AI Meter (values match the macOS app's Theme.swift).</summary>
    public class Theme
    {
        public Color Page, Card, Accent, Green, Red, Orange, Text, Secondary, Stroke, StrokeStrong, Control, Track;
        public bool Dark;

        static Color C(int hex) { return Color.FromArgb(255, (hex >> 16) & 255, (hex >> 8) & 255, hex & 255); }

        public static readonly Theme Light = new Theme
        {
            Dark = false, Page = C(0xf3f4f7), Card = Color.White, Accent = C(0x4363ff), Green = C(0x16ad5e), Red = C(0xe13a3a), Orange = C(0xf58019),
            Text = C(0x1a1c23), Secondary = C(0x6b717e), Stroke = Color.FromArgb(20, 0, 0, 0), StrokeStrong = Color.FromArgb(26, 0, 0, 0), Control = C(0xeff0f3), Track = Color.FromArgb(18, 0, 0, 0),
        };
        public static readonly Theme DarkTheme = new Theme
        {
            Dark = true, Page = C(0x141416), Card = C(0x1e1f22), Accent = C(0x526fff), Green = C(0x43cf7e), Red = C(0xef5555), Orange = C(0xff9d43),
            Text = C(0xf5f6f8), Secondary = C(0x9da2ad), Stroke = Color.FromArgb(23, 255, 255, 255), StrokeStrong = Color.FromArgb(31, 255, 255, 255), Control = C(0x2e2f33), Track = Color.FromArgb(26, 255, 255, 255),
        };

        public static bool SystemIsDark()
        {
            try
            {
                var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch { return false; }
        }

        public static Theme Current
        {
            get
            {
                var a = Prefs.Str("appearance");
                return a == "dark" || (a != "light" && SystemIsDark()) ? DarkTheme : Light;
            }
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static Color Alpha(Color c, int a) { return Color.FromArgb(a, c); }
    }

    public static class Fonts
    {
        static string family;
        static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();

        static string Family()
        {
            if (family != null) return family;
            using (var c = new InstalledFontCollection())
            {
                var names = new HashSet<string>(c.Families.Select(f => f.Name));
                return family = names.Contains("Segoe UI Variable Text") ? "Segoe UI Variable Text" : names.Contains("Segoe UI") ? "Segoe UI" : "Arial";
            }
        }

        /// <summary>Size in logical pixels (the canvas scales the drawing, so these are not points).</summary>
        public static Font Get(float size, bool bold = false)
        {
            var k = size + (bold ? "b" : "");
            Font f;
            if (!Cache.TryGetValue(k, out f)) Cache[k] = f = new Font(Family(), size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }

        public static Font Semi(float size) { return Get(size, true); }
        public static string FamilyName { get { return Family(); } }
    }

    /// <summary>Small stroke icons standing in for the macOS SF Symbols, drawn on a 24-unit grid.</summary>
    public static class Icons
    {
        static PointF[] Pts(params float[] xy) { var p = new PointF[xy.Length / 2]; for (int i = 0; i < p.Length; i++) p[i] = new PointF(xy[i * 2], xy[i * 2 + 1]); return p; }

        public static void Draw(Graphics g, string name, float x, float y, float size, Color col, float sw = 1.8f)
        {
            var st = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(size / 24f, size / 24f);
            var oldSmooth = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(col, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(col))
            {
                switch (name)
                {
                    case "viewfinder": Corners(g, p); break;
                    case "camera":
                        Corners(g, p);
                        using (var rp = Gfx.Round(new RectangleF(8, 9.5f, 8, 6), 1.2f)) g.DrawPath(p, rp);
                        g.DrawEllipse(p, 10.6f, 10.6f, 2.8f, 2.8f); break;
                    case "gear":
                        g.DrawEllipse(p, 9f, 9f, 6f, 6f);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(p, (float)(12 + Math.Cos(a) * 6.6), (float)(12 + Math.Sin(a) * 6.6), (float)(12 + Math.Cos(a) * 9.2), (float)(12 + Math.Sin(a) * 9.2));
                        }
                        g.DrawEllipse(p, 5.4f, 5.4f, 13.2f, 13.2f); break;
                    case "power": g.DrawLine(p, 12, 3, 12, 11); g.DrawArc(p, 5, 5, 14, 14, -52, 284); break;
                    case "photo":
                        using (var rp = Gfx.Round(new RectangleF(3, 5, 18, 14), 2.5f)) g.DrawPath(p, rp);
                        g.DrawEllipse(p, 7.4f, 8.4f, 3.2f, 3.2f); g.DrawLines(p, Pts(4, 17, 9, 12.5f, 13, 16, 16, 13.5f, 20, 17)); break;
                    case "arrowUpRight": g.DrawLine(p, 7, 17, 17, 7); g.DrawLines(p, Pts(8, 7, 17, 7, 17, 16)); break;
                    case "chevronRight": g.DrawLines(p, Pts(9, 6, 15, 12, 9, 18)); break;
                    case "download": g.DrawEllipse(p, 3, 3, 18, 18); g.DrawLine(p, 12, 7.5f, 12, 15.5f); g.DrawLines(p, Pts(8.5f, 12.5f, 12, 16, 15.5f, 12.5f)); break;
                    case "pointer": g.FillPolygon(b, Pts(6, 3.5f, 6, 18.7f, 10, 15.1f, 12.7f, 20.7f, 15.1f, 19.5f, 12.4f, 14, 17.8f, 13.6f)); break;
                    case "rect": g.DrawRectangle(p, 4, 6, 16, 12); break;
                    case "ellipse": g.DrawEllipse(p, 3.5f, 5.5f, 17, 13); break;
                    case "arrow": g.DrawLine(p, 6, 18, 17, 7); g.DrawLines(p, Pts(9, 7, 17, 7, 17, 15)); break;
                    case "line": g.DrawLine(p, 6, 18, 18, 6); break;
                    case "pen": g.DrawPolygon(p, Pts(15, 5, 19, 9, 9, 19, 5, 19, 5, 15)); g.DrawLine(p, 13, 7, 17, 11); break;
                    case "marker":
                        g.DrawPolygon(p, Pts(14, 4, 20, 10, 13, 17, 7, 11)); g.DrawLines(p, Pts(7, 11, 4, 19, 12, 16)); g.DrawLine(p, 4, 20.5f, 10, 20.5f); break;
                    case "magnifier":
                        g.DrawEllipse(p, 4.5f, 4.5f, 12, 12); g.DrawLine(p, 15, 15, 20, 20); g.DrawLine(p, 8, 10.5f, 13, 10.5f); g.DrawLine(p, 10.5f, 8, 10.5f, 13); break;
                    case "pixelate":
                        using (var rp = Gfx.Round(new RectangleF(4, 4, 16, 16), 2)) g.DrawPath(p, rp);
                        g.FillRectangle(b, 4, 4, 5.3f, 5.3f); g.FillRectangle(b, 14.7f, 4, 5.3f, 5.3f); g.FillRectangle(b, 9.3f, 9.3f, 5.4f, 5.4f);
                        g.FillRectangle(b, 4, 14.7f, 5.3f, 5.3f); g.FillRectangle(b, 14.7f, 14.7f, 5.3f, 5.3f); break;
                    case "text": g.DrawLines(p, Pts(5, 7, 5, 5, 19, 5, 19, 7)); g.DrawLine(p, 12, 5, 12, 19); g.DrawLine(p, 9, 19, 15, 19); break;
                    case "palette":
                        g.DrawEllipse(p, 3, 3, 18, 18);
                        g.FillEllipse(b, 6.5f, 10, 2, 2); g.FillEllipse(b, 9, 6.2f, 2, 2); g.FillEllipse(b, 13.5f, 6.2f, 2, 2); break;
                    case "aspect":
                        using (var rp = Gfx.Round(new RectangleF(3, 6, 18, 12), 2)) g.DrawPath(p, rp);
                        g.DrawLines(p, Pts(7, 14, 7, 10, 10, 10)); g.DrawLines(p, Pts(17, 10, 17, 14, 14, 14)); break;
                    case "undo": g.DrawLines(p, Pts(9, 8, 5, 12, 9, 16)); g.DrawLine(p, 5, 12, 13, 12); g.DrawArc(p, 9, 12, 10, 8, -90, 180); g.DrawLine(p, 14, 20, 11, 20); break;
                    case "copy":
                        using (var rp = Gfx.Round(new RectangleF(8, 8, 12, 12), 2)) g.DrawPath(p, rp);
                        g.DrawLines(p, Pts(4, 16, 4, 4, 16, 4, 16, 8)); break;
                    case "save": g.DrawLine(p, 12, 4, 12, 15); g.DrawLines(p, Pts(7.5f, 10.5f, 12, 15, 16.5f, 10.5f)); g.DrawLine(p, 5, 19, 19, 19); break;
                    case "scantext": Corners(g, p); g.DrawLine(p, 8, 9.5f, 16, 9.5f); g.DrawLine(p, 8, 12.5f, 16, 12.5f); g.DrawLine(p, 8, 15.5f, 13, 15.5f); break;
                    case "wand": g.DrawLine(p, 5, 19, 14, 10); g.DrawLine(p, 12.5f, 7.5f, 16.5f, 11.5f); g.DrawLine(p, 17, 3, 17, 6); g.DrawLine(p, 15.5f, 4.5f, 18.5f, 4.5f); g.DrawLine(p, 20, 9, 20, 11); g.DrawLine(p, 19, 10, 21, 10); g.DrawLine(p, 6, 5, 6, 7); g.DrawLine(p, 5, 6, 7, 6); break;
                    case "close": g.DrawLine(p, 6, 6, 18, 18); g.DrawLine(p, 18, 6, 6, 18); break;
                    case "plus": g.DrawLine(p, 12, 6, 12, 18); g.DrawLine(p, 6, 12, 18, 12); break;
                    case "minus": g.DrawLine(p, 6, 12, 18, 12); break;
                    case "check": g.DrawLines(p, Pts(5, 12.5f, 9.5f, 17, 19, 7.5f)); break;
                    case "warning": g.DrawPolygon(p, Pts(12, 4, 21.2f, 19.5f, 2.8f, 19.5f)); g.DrawLine(p, 12, 10, 12, 14.5f); g.FillEllipse(b, 11.1f, 16.2f, 1.8f, 1.8f); break;
                    case "heart":
                        using (var hp = new GraphicsPath())
                        {
                            hp.AddBezier(12, 20.5f, 5, 15.6f, 3, 12.6f, 3, 9.5f); hp.AddBezier(3, 9.5f, 3, 7, 5, 5, 7.5f, 5); hp.AddBezier(7.5f, 5, 9.3f, 5, 10.8f, 6, 12, 7.7f);
                            hp.AddBezier(12, 7.7f, 13.2f, 6, 14.7f, 5, 16.5f, 5); hp.AddBezier(16.5f, 5, 19, 5, 21, 7, 21, 9.5f); hp.AddBezier(21, 9.5f, 21, 12.6f, 19, 15.6f, 12, 20.5f);
                            g.FillPath(b, hp);
                        }
                        break;
                    case "sparkles": g.FillPolygon(b, Pts(12, 3, 13.8f, 8.2f, 19, 10, 13.8f, 11.8f, 12, 17, 10.2f, 11.8f, 5, 10, 10.2f, 8.2f)); break;
                    case "checkCircle": g.DrawEllipse(p, 3, 3, 18, 18); g.DrawLines(p, Pts(8, 12.5f, 11, 15.5f, 16, 9.5f)); break;
                }
            }
            g.SmoothingMode = oldSmooth;
            g.Restore(st);
        }

        static void Corners(Graphics g, Pen p)
        {
            g.DrawLines(p, Pts(4, 9, 4, 5.5f, 5.5f, 4, 9, 4)); g.DrawLines(p, Pts(15, 4, 18.5f, 4, 20, 5.5f, 20, 9));
            g.DrawLines(p, Pts(20, 15, 20, 18.5f, 18.5f, 20, 15, 20)); g.DrawLines(p, Pts(9, 20, 5.5f, 20, 4, 18.5f, 4, 15));
        }

        public static string ForTool(string id)
        {
            switch (id) { case "rectangle": return "rect"; case "color": return "palette"; case "cutOut": return "wand"; case "copyText": return "scantext"; default: return id; }
        }
    }

    /// <summary>
    /// Immediate-mode drawing surface for the panel and Settings. All coordinates are logical pixels; the canvas scales the drawing to the
    /// monitor's DPI. Every paint re-runs the render callback, which draws and registers click targets.
    /// </summary>
    public class Canvas : Control
    {
        public Func<Ui, float> Render; // returns the content height in logical pixels
        public new float Scale { get { return Native.Scale(IsHandleCreated ? Handle : IntPtr.Zero); } }
        public float LogicalWidth = 360;
        public float ContentHeight;
        readonly List<Ui.Hit> hits = new List<Ui.Hit>();
        PointF mouse = new PointF(-1, -1);

        public Canvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = Theme.Current;
            Gfx.Smooth(g);
            g.Clear(t.Page);
            g.ScaleTransform(Scale, Scale);
            hits.Clear();
            var ui = new Ui(g, t, hits, mouse, LogicalWidth);
            if (Render != null) ContentHeight = Render(ui);
        }

        /// <summary>Measures the content without painting it, so the window can be sized to fit.</summary>
        public float Measure()
        {
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                Gfx.Smooth(g);
                var ui = new Ui(g, Theme.Current, new List<Ui.Hit>(), new PointF(-1, -1), LogicalWidth);
                return Render != null ? Render(ui) : 0;
            }
        }

        public void ClickAt(float lx, float ly) { Fire(new PointF(lx, ly)); }

        void Fire(PointF p)
        {
            for (int i = hits.Count - 1; i >= 0; i--)
                if (hits[i].R.Contains(p)) { var a = hits[i].Action; a(); Invalidate(); return; }
        }

        PointF ToLogical(Point p) { return new PointF(p.X / Scale, p.Y / Scale); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = ToLogical(e.Location);
            bool over = hits.Any(h => h.R.Contains(mouse));
            Cursor = over ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { mouse = new PointF(-1, -1); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Fire(ToLogical(e.Location)); base.OnMouseUp(e); }
    }

    public class Ui
    {
        public class Hit { public RectangleF R; public Action Action; }

        public readonly Graphics G; public readonly Theme T; public readonly float Width;
        readonly List<Hit> hits; readonly PointF mouse;

        public Ui(Graphics g, Theme t, List<Hit> hits, PointF mouse, float width) { G = g; T = t; this.hits = hits; this.mouse = mouse; Width = width; }

        public bool Hover(RectangleF r) { return r.Contains(mouse); }
        public void Target(RectangleF r, Action a) { if (a != null) hits.Add(new Hit { R = r, Action = a }); }

        public SizeF Measure(string s, Font f, float width = 0)
        {
            return width > 0 ? G.MeasureString(s, f, (int)Math.Ceiling(width), StringFormat.GenericDefault) : G.MeasureString(s, f);
        }

        /// <summary>Draws text and returns its height. With a width, it wraps.</summary>
        public float Text(string s, Font f, Color c, float x, float y, float width = 0, StringAlignment align = StringAlignment.Near, bool ellipsis = false)
        {
            using (var br = new SolidBrush(c))
            using (var sf = new StringFormat(StringFormat.GenericDefault) { Alignment = align, Trimming = ellipsis ? StringTrimming.EllipsisPath : StringTrimming.Word })
            {
                if (ellipsis) sf.FormatFlags |= StringFormatFlags.NoWrap;
                float h = width > 0 ? G.MeasureString(s, f, (int)Math.Ceiling(width), sf).Height : G.MeasureString(s, f).Height;
                if (ellipsis) h = f.GetHeight(G);
                if (width > 0) G.DrawString(s, f, br, new RectangleF(x, y, width, ellipsis ? h : h + 2), sf);
                else G.DrawString(s, f, br, x, y);
                return (float)Math.Ceiling(h) - 2;
            }
        }

        public void Card(float x, float y, float w, float h, float radius = 16)
        {
            var r = new RectangleF(x, y, w, h);
            using (var p = Gfx.Round(r, radius))
            using (var b = new SolidBrush(T.Card)) using (var pen = new Pen(T.Stroke, 1)) { G.FillPath(b, p); G.DrawPath(pen, p); }
        }

        public void Capsule(RectangleF r, Color fill, Color? stroke = null)
        {
            using (var p = Gfx.Round(r, r.Height / 2)) using (var b = new SolidBrush(fill))
            {
                G.FillPath(b, p);
                if (stroke.HasValue) using (var pen = new Pen(stroke.Value, 1)) G.DrawPath(pen, p);
            }
        }

        /// <summary>The big accent button.</summary>
        public void Pill(RectangleF r, string text, string icon, Action click)
        {
            var c = Hover(r) ? Theme.Mix(T.Accent, Color.White, 0.08f) : T.Accent;
            Capsule(r, c);
            var f = Fonts.Semi(14); var sz = Measure(text, f);
            float total = (icon != null ? 16 + 8 : 0) + sz.Width, x = r.X + (r.Width - total) / 2;
            if (icon != null) { Icons.Draw(G, icon, x, r.Y + (r.Height - 16) / 2, 16, Color.White, 2f); x += 24; }
            Text(text, f, Color.White, x, r.Y + (r.Height - sz.Height) / 2 + 1);
            Target(r, click);
        }

        /// <summary>Small tinted capsule for secondary actions. Returns its width.</summary>
        public float Tint(float x, float y, string text, Color color, Action click, string icon = null)
        {
            var f = Fonts.Semi(12); var sz = Measure(text, f);
            float w = sz.Width + 20 + (icon != null ? 18 : 0), h = 24;
            var r = new RectangleF(x, y, w, h);
            Capsule(r, Theme.Alpha(color, Hover(r) ? 46 : 31));
            float tx = x + 10;
            if (icon != null) { Icons.Draw(G, icon, tx, y + 5, 14, color, 2f); tx += 18; }
            Text(text, f, color, tx, y + (h - sz.Height) / 2 + 1);
            Target(r, click);
            return w;
        }

        public void Circle(float x, float y, float d, string icon, Action click)
        {
            var r = new RectangleF(x, y, d, d);
            using (var b = new SolidBrush(Hover(r) ? T.Control : T.Card)) using (var pen = new Pen(T.Stroke, 1)) { G.FillEllipse(b, r); G.DrawEllipse(pen, r); }
            Icons.Draw(G, icon, x + (d - 14) / 2, y + (d - 14) / 2, 14, T.Text, 1.9f);
            Target(r, click);
        }

        /// <summary>macOS-style switch, 38 x 22.</summary>
        public void Switch(float x, float y, bool on, Action click)
        {
            var r = new RectangleF(x, y, 38, 22);
            Capsule(r, on ? T.Accent : T.Track);
            using (var b = new SolidBrush(Color.White))
            {
                float kx = on ? x + 18 : x + 2;
                using (var sh = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) G.FillEllipse(sh, kx, y + 3, 18, 18);
                G.FillEllipse(b, kx, y + 2, 18, 18);
            }
            Target(r, click);
        }

        public void Checkbox(float x, float y, bool on, bool disabled, Action click)
        {
            var r = new RectangleF(x, y, 16, 16);
            using (var p = Gfx.Round(r, 4))
            using (var b = new SolidBrush(on ? (disabled ? Theme.Alpha(T.Accent, 110) : T.Accent) : T.Card)) using (var pen = new Pen(on ? Color.Transparent : T.StrokeStrong, 1))
            { G.FillPath(b, p); G.DrawPath(pen, p); }
            if (on) Icons.Draw(G, "check", x + 2.5f, y + 2.5f, 11, Color.White, 2.8f);
            if (!disabled) Target(new RectangleF(x, y, 16, 16), click);
        }

        /// <summary>Title + note on the left and a switch on the right, in a card of its own. Returns the card height.</summary>
        public float ToggleCard(float x, float y, float w, string title, string note, bool on, Action click, string problem = null)
        {
            float tw = w - 24 - 38 - 14;
            float nh = Measure(note, Fonts.Get(11), tw).Height - 2;
            float inner = 17 + 2 + nh; float ph = 0;
            if (problem != null) ph = Measure(problem, Fonts.Get(11), w - 24).Height - 2 + 6;
            float h = 24 + Math.Max(inner, 22) + ph;
            Card(x, y, w, h);
            Text(title, Fonts.Semi(13), T.Text, x + 12, y + 12);
            Text(note, Fonts.Get(11), T.Secondary, x + 12, y + 31, tw);
            Switch(x + w - 12 - 38, y + 12 + (Math.Max(inner, 22) - 22) / 2, on, click);
            if (problem != null) Text(problem, Fonts.Get(11), T.Orange, x + 12, y + 12 + Math.Max(inner, 22) + 6, w - 24);
            return h;
        }
    }
}
