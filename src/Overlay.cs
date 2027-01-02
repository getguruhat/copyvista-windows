using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CopyVista
{
    public enum OverlayAction { Cancel, Copy, Save, CopyText }

    public class OverlayResult { public OverlayAction Action; public Bitmap Annotated, Readable; public string Text; }

    /// <summary>One drawn item. Coordinates are overlay pixels, which are also snapshot pixels (the overlay is 1:1 with the screen).</summary>
    public class Ann
    {
        public string Kind; public Color Color; public float Units, Ds = 1, Zoom = 2;
        public PointF S, E; public List<PointF> Points = new List<PointF>(); public string Text = "";

        public float Width { get { return Units * Ds; } }
        public RectangleF Rect { get { return new RectangleF(Math.Min(S.X, E.X), Math.Min(S.Y, E.Y), Math.Abs(E.X - S.X), Math.Abs(E.Y - S.Y)); } }
        public float FontPx { get { return (10 + Units * 4) * Ds; } }

        static Rectangle Crop(RectangleF a, Bitmap src)
        {
            var r = Rectangle.Intersect(Rectangle.Round(a), new Rectangle(0, 0, src.Width, src.Height));
            return r;
        }

        // Magnifier only: where the zoomed copy is drawn.
        RectangleF Inset { get { var a = Rect; return new RectangleF(a.X + a.Width / 2 - a.Width * Zoom / 2, a.Y + a.Height / 2 - a.Height * Zoom / 2, a.Width * Zoom, a.Height * Zoom); } }

        /// <summary>Every area whose content the pixelate tool hid, as pixelate annotations.</summary>
        public static List<Ann> Hidden(IList<Ann> all)
        {
            var hidden = new List<Ann>();
            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i]; if (a.Kind != "pixelate") continue;
                hidden.Add(a);
                // Pixelating a magnified copy hides that detail from the picture, so hide it at its source too.
                foreach (var m in all.Take(i).Where(x => x.Kind == "magnifier"))
                {
                    var seen = RectangleF.Intersect(a.Rect, m.Inset); if (seen.Width <= 0 || seen.Height <= 0) continue;
                    RectangleF area = m.Rect, inset = m.Inset;
                    var s = new PointF(area.X + area.Width / 2 + (seen.X - inset.X - inset.Width / 2) / m.Zoom, area.Y + area.Height / 2 + (seen.Y - inset.Y - inset.Height / 2) / m.Zoom);
                    hidden.Add(new Ann { Kind = "pixelate", Color = a.Color, Units = a.Units, Ds = a.Ds, S = s, E = new PointF(s.X + seen.Width / m.Zoom, s.Y + seen.Height / m.Zoom) });
                }
            }
            return hidden;
        }

        /// <summary>`all` is the whole drawing, so a magnifier can leave out what was pixelated.</summary>
        public void Draw(Graphics g, Bitmap src, IList<Ann> all)
        {
            var st = g.Save();
            Gfx.Smooth(g);
            using (var pen = new Pen(Color, Math.Max(1f, Width)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var brush = new SolidBrush(Color))
            {
                switch (Kind)
                {
                    case "rect": pen.LineJoin = LineJoin.Miter; { var r = Rect; g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height); } break;
                    case "ellipse": { var r = Rect; if (r.Width > 0 && r.Height > 0) g.DrawEllipse(pen, r); } break;
                    case "line": g.DrawLine(pen, S, E); break;
                    case "arrow": DrawArrow(g, pen, brush); break;
                    case "pen": if (Points.Count > 1) g.DrawLines(pen, Points.ToArray()); break;
                    case "marker":
                        if (Points.Count > 1)
                            using (var mp = new Pen(Color.FromArgb(102, Color), Width * 4) { LineJoin = LineJoin.Round, StartCap = LineCap.Flat, EndCap = LineCap.Flat }) g.DrawLines(mp, Points.ToArray());
                        break;
                    case "magnifier": DrawMagnifier(g, src, Hidden(all)); break;
                    case "pixelate": DrawPixelate(g, src); break;
                    case "text":
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        using (var f = new Font(Fonts.FamilyName, FontPx, FontStyle.Bold, GraphicsUnit.Pixel))
                        {
                            var lines = Text.Split('\n');
                            for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], f, brush, S.X, S.Y + i * FontPx * 1.25f);
                        }
                        break;
                }
            }
            g.Restore(st);
        }

        void DrawArrow(Graphics g, Pen pen, Brush brush)
        {
            float dx = E.X - S.X, dy = E.Y - S.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len <= 1) return;
            double a = Math.Atan2(dy, dx); float head = Math.Max(12 * Ds, Width * 4.5f), spread = (float)(Math.PI / 6);
            var bs = new PointF((float)(E.X - Math.Cos(a) * head * 0.8), (float)(E.Y - Math.Sin(a) * head * 0.8));
            g.DrawLine(pen, S, bs);
            g.FillPolygon(brush, new[] { E,
                new PointF((float)(E.X - Math.Cos(a - spread) * head), (float)(E.Y - Math.Sin(a - spread) * head)),
                new PointF((float)(E.X - Math.Cos(a + spread) * head), (float)(E.Y - Math.Sin(a + spread) * head)) });
        }

        // The dragged rectangle is the area to magnify; the zoomed copy is drawn over it, centred, in a rounded frame.
        void DrawMagnifier(Graphics g, Bitmap src, List<Ann> hidden)
        {
            var area = Rect; if (area.Width <= 2 || area.Height <= 2) return;
            var inset = Inset;
            var c = Crop(area, src); if (c.Width <= 0 || c.Height <= 0) return;
            float r = Math.Min(14 * Ds, Math.Min(inset.Width, inset.Height) / 5);
            for (int i = 6; i >= 1; i--) // soft shadow
                using (var sp = Gfx.Round(new RectangleF(inset.X - i * 1.5f, inset.Y - i * 1.5f + 4 * Ds, inset.Width + i * 3, inset.Height + i * 3), r + i)) using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0))) g.FillPath(sb, sp);
            using (var p = Gfx.Round(inset, r))
            {
                g.FillPath(Brushes.White, p);
                var st = g.Save(); g.SetClip(p, CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.Half;
                var covers = hidden.Where(h => RectangleF.Inflate(h.Rect, 1, 1).IntersectsWith(c)).ToList();
                if (covers.Count == 0) g.DrawImage(src, Rectangle.Round(inset), c, GraphicsUnit.Pixel);
                else
                    // The magnifier copies from the screen snapshot, so pixelated areas are pixelated in the copy too.
                    using (var copy = new Bitmap(c.Width, c.Height, PixelFormat.Format32bppArgb))
                    using (var wrap = new ImageAttributes())
                    {
                        using (var cg = Graphics.FromImage(copy))
                        {
                            cg.DrawImage(src, new Rectangle(0, 0, c.Width, c.Height), c, GraphicsUnit.Pixel);
                            cg.TranslateTransform(-c.X, -c.Y);
                            foreach (var h in covers)
                            {
                                var r2 = RectangleF.Inflate(h.Rect, 1, 1);
                                new Ann { Kind = "pixelate", Units = h.Units, Ds = h.Ds, S = r2.Location, E = new PointF(r2.Right, r2.Bottom) }.DrawPixelate(cg, src);
                            }
                        }
                        wrap.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(copy, Rectangle.Round(inset), 0, 0, c.Width, c.Height, GraphicsUnit.Pixel, wrap);
                    }
                g.Restore(st);
                using (var bp = new Pen(Color, Math.Max(2 * Ds, Width))) g.DrawPath(bp, p);
            }
        }

        // Redaction: the area is replaced with large blocks of its average colour. The original pixels are not kept in the output.
        void DrawPixelate(Graphics g, Bitmap src)
        {
            var area = Rect; if (area.Width <= 1 || area.Height <= 1) return;
            var c = Crop(area, src); if (c.Width <= 0 || c.Height <= 0) return;
            float block = Math.Max(8, 6 + Units * 2) * Ds;
            int cols = Math.Max(1, (int)Math.Ceiling(c.Width / block)), rows = Math.Max(1, (int)Math.Ceiling(c.Height / block));
            using (var small = new Bitmap(cols, rows))
            {
                using (var sg = Graphics.FromImage(small)) { sg.InterpolationMode = InterpolationMode.HighQualityBilinear; sg.PixelOffsetMode = PixelOffsetMode.Half; sg.DrawImage(src, new Rectangle(0, 0, cols, rows), c, GraphicsUnit.Pixel); }
                g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(small, Rectangle.Round(area), 0, 0, cols, rows, GraphicsUnit.Pixel);
            }
        }
    }

    /// <summary>Full-screen frozen snapshot of one display with a selection rectangle, annotation canvas and toolbars. Ported from OverlayView.swift and ToolbarView.swift.</summary>
    public class OverlayForm : Form
    {
        class Btn { public RectangleF R; public string Id, Tip; public Action Click; public Action<Graphics, RectangleF, bool> Paint; }
        enum Phase { Idle, Selecting, Editing }
        enum DragKind { None, Select, Move, Resize, Draw }

        static readonly string[] ToolIds = { "move", "rect", "ellipse", "arrow", "line", "pen", "marker", "magnifier", "pixelate", "text" };
        static readonly string[] ToolItems = { "pointer", "rectangle", "ellipse", "arrow", "line", "pen", "marker", "magnifier", "pixelate", "text" };
        static readonly string[] ToolIcons = { "pointer", "rect", "ellipse", "arrow", "line", "pen", "marker", "magnifier", "pixelate", "text" };
        static readonly string[] ToolTips = { "Move / resize selection", "Rectangle", "Ellipse", "Arrow", "Line", "Pen", "Marker", "Magnifier: zoom in on a detail", "Pixelate: hide passwords, keys or faces", "Text" };
        static readonly Color[] Palette = { Color.FromArgb(255, 59, 48), Color.FromArgb(255, 149, 0), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89),
            Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.Black, Color.White };
        static readonly string[] AspectIds = { "custom", "square", "portrait45", "portrait34", "story", "landscape" };
        static readonly string[] AspectTitles = { "Custom", "1:1", "4:5", "3:4", "9:16", "16:9" };
        static readonly float?[] AspectRatios = { null, 1f, 4f / 5, 3f / 4, 9f / 16, 16f / 9 };
        static readonly string[] HandleIds = { "tl", "t", "tr", "r", "br", "b", "bl", "l" };

        readonly Bitmap snap; public readonly Screen Display;
        public event Action<OverlayResult> Finished; public event Action SelectionBegan;
        public Action Ready;
        Phase phase = Phase.Idle; RectangleF sel;
        string tool = "move"; Color color = Palette[0]; float units = 4, zoom = 2; string aspect;
        readonly List<Ann> anns = new List<Ann>(); Ann cur;
        DragKind drag = DragKind.None; PointF dragFrom, anchor; RectangleF dragOrig; string dragHandle;
        bool paletteOpen, aspectOpen, quiet; string hint, notice; PointF? widthHud; DateTime hudUntil;
        List<Btn> btns = new List<Btn>(); List<RectangleF> cards = new List<RectangleF>(); Btn hoverBtn; Point mouse;
        Ann textAnn; float wheelAcc;
        Bitmap cutout; Rectangle cutoutRect; bool cutoutBusy, textBusy; public Task CutoutTask = Task.FromResult(0), CopyTextTask = Task.FromResult(0);

        public OverlayForm(Screen display, Bitmap snapshot, string hint)
        {
            Display = display; snap = snapshot; this.hint = hint ?? "Drag to select an area  ·  Esc to cancel";
            aspect = ToolbarItem.Shown("aspect") ? Prefs.Str("aspectRatio") : "custom";
            if (!AspectIds.Contains(aspect)) aspect = "custom";
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; Bounds = display.Bounds; Cursor = Cursors.Cross; KeyPreview = true; BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Text = "CopyVista capture";
        }

        float Ds { get { return Native.Scale(IsHandleCreated ? Handle : IntPtr.Zero); } }
        float? Ratio { get { return AspectRatios[Array.IndexOf(AspectIds, aspect)]; } }
        string AspectTitle { get { return AspectTitles[Array.IndexOf(AspectIds, aspect)]; } }

        // Keep the overlay exactly on its display: a DPI change message would otherwise rescale the window.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0) { Bounds = Display.Bounds; return; }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e); Bounds = Display.Bounds; Activate(); Focus();
            if (Ready != null) Ready();
        }

        public void Reset() { phase = Phase.Idle; quiet = true; anns.Clear(); textAnn = null; Invalidate(); }

        // ------------------------------------------------------------------ painting

        static Color A(Color c, int a) { return Color.FromArgb(a, c); }

        void Pill(Graphics g, string text, float cx, float cy)
        {
            var f = Fonts.Get(12 * Ds, false);
            var sz = g.MeasureString(text, f);
            var r = new RectangleF(cx - sz.Width / 2 - 8 * Ds, cy - sz.Height / 2 - 3 * Ds, sz.Width + 16 * Ds, sz.Height + 6 * Ds);
            using (var p = Gfx.Round(r, r.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(178, 0, 0, 0))) g.FillPath(b, p);
            g.DrawString(text, f, Brushes.White, r.X + 8 * Ds, r.Y + 3 * Ds);
        }

        /// <summary>Light grey and white squares behind a cut-out, so the transparent parts show.</summary>
        void Checker(Graphics g, RectangleF r)
        {
            float size = 10 * Ds; g.FillRectangle(Brushes.White, r);
            using (var b = new SolidBrush(Color.FromArgb(219, 219, 219)))
                for (int row = 0; r.Y + row * size < r.Bottom; row++)
                    for (float x = r.X + (row % 2 == 0 ? 0 : size); x < r.Right; x += size * 2) g.FillRectangle(b, x, r.Y + row * size, size, size);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Gfx.Smooth(g);
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(snap, 0, 0, Width, Height);
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            btns = new List<Btn>(); cards = new List<RectangleF>();
            if (phase == Phase.Idle)
            {
                using (var b = new SolidBrush(Color.FromArgb(64, 0, 0, 0))) g.FillRectangle(b, 0, 0, Width, Height);
                if (!quiet) Pill(g, Ratio.HasValue ? hint + "  ·  " + AspectTitle + " locked" : hint, Width / 2f, 60 * Ds);
                return;
            }
            using (var dim = new GraphicsPath(FillMode.Alternate))
            {
                dim.AddRectangle(new RectangleF(0, 0, Width, Height)); dim.AddRectangle(sel);
                using (var b = new SolidBrush(Color.FromArgb(128, 0, 0, 0))) g.FillPath(b, dim);
            }
            var st = g.Save(); g.SetClip(sel);
            if (cutout != null) { Checker(g, sel); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(cutout, cutoutRect); g.InterpolationMode = InterpolationMode.HighQualityBicubic; }
            foreach (var a in anns) a.Draw(g, snap, anns);
            if (cur != null)
            {
                cur.Draw(g, snap, anns);
                if (cur.Kind == "magnifier" || cur.Kind == "pixelate")
                    using (var dp = new Pen(Color.White, 1.5f) { DashPattern = new[] { 4f, 3f } }) { var o = cur.Rect; g.DrawRectangle(dp, o.X, o.Y, o.Width, o.Height); }
            }
            if (textAnn != null) DrawTextEditor(g);
            g.Restore(st);

            using (var bp = new Pen(Color.FromArgb(64, 153, 255), 1)) g.DrawRectangle(bp, sel.X - 0.5f, sel.Y - 0.5f, sel.Width + 1, sel.Height + 1);
            foreach (var h in HandleIds)
            {
                var p = HandlePoint(h, sel); var hr = new RectangleF(p.X - 3.5f * Ds, p.Y - 3.5f * Ds, 7 * Ds, 7 * Ds);
                g.FillRectangle(Brushes.White, hr);
                using (var bp = new Pen(Color.FromArgb(64, 153, 255), 1)) g.DrawRectangle(bp, hr.X, hr.Y, hr.Width, hr.Height);
            }
            if (notice != null) Pill(g, notice, sel.X + sel.Width / 2, sel.Y + sel.Height / 2);
            if (widthHud.HasValue && DateTime.UtcNow < hudUntil)
            {
                var p = widthHud.Value;
                using (var b = new SolidBrush(Color.FromArgb(166, 0, 0, 0))) g.FillEllipse(b, p.X - 26 * Ds, p.Y - 26 * Ds, 52 * Ds, 52 * Ds);
                float d = Math.Max(units * Ds, 2);
                using (var b = new SolidBrush(color)) g.FillEllipse(b, p.X - d / 2, p.Y - d / 2, d, d);
                Pill(g, ((int)units).ToString(), p.X, p.Y + 42 * Ds);
            }
            string label = (int)Math.Round(sel.Width) + " × " + (int)Math.Round(sel.Height); if (Ratio.HasValue) label += "  ·  " + AspectTitle;
            Pill(g, label, sel.X + 40 * Ds + label.Length * 2 * Ds, sel.Y > 34 * Ds ? sel.Y - 16 * Ds : sel.Y + 16 * Ds);

            if (phase == Phase.Editing) PaintToolbars(g);
        }

        void DrawTextEditor(Graphics g)
        {
            var a = textAnn;
            a.Draw(g, snap, anns);
            using (var f = new Font(Fonts.FamilyName, a.FontPx, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                var lines = a.Text.Split('\n'); var last = lines[lines.Length - 1];
                float w = Math.Max(120 * Ds, g.MeasureString(a.Text.Length == 0 ? " " : a.Text, f).Width + 8 * Ds);
                using (var pen = new Pen(Color.FromArgb(153, 255, 255, 255), 1))
                    g.DrawRectangle(pen, a.S.X - 2, a.S.Y - 1, w, lines.Length * a.FontPx * 1.25f + 2);
                float cx = a.S.X + g.MeasureString(last.Length == 0 ? "" : last + "|", f).Width - g.MeasureString("|", f).Width + 1;
                using (var pen = new Pen(a.Color, Math.Max(1, Ds))) g.DrawLine(pen, cx, a.S.Y, cx, a.S.Y + a.FontPx * 1.2f + (lines.Length - 1) * a.FontPx * 1.25f);
            }
        }

        static PointF HandlePoint(string h, RectangleF r)
        {
            float x = h.Contains("l") ? r.Left : h.Contains("r") ? r.Right : r.Left + r.Width / 2;
            float y = h == "tl" || h == "t" || h == "tr" ? r.Top : h == "bl" || h == "b" || h == "br" ? r.Bottom : r.Top + r.Height / 2;
            return new PointF(x, y);
        }

        // ------------------------------------------------------------------ toolbars

        void Card(Graphics g, RectangleF r)
        {
            var t = Theme.Current; cards.Add(r);
            for (int i = 4; i >= 1; i--)
                using (var sp = Gfx.Round(new RectangleF(r.X - i, r.Y - i + 2 * Ds, r.Width + i * 2, r.Height + i * 2), 14 * Ds + i)) using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0))) g.FillPath(sb, sp);
            using (var p = Gfx.Round(r, 14 * Ds)) using (var b = new SolidBrush(t.Card)) using (var pen = new Pen(t.StrokeStrong, 1)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        }

        Btn AddBtn(string id, string tip, RectangleF r, Action click, Action<Graphics, RectangleF, bool> paint)
        {
            var b = new Btn { Id = id, Tip = tip, R = r, Click = click, Paint = paint }; btns.Add(b); return b;
        }

        Action<Graphics, RectangleF, bool> IconPaint(string icon, Func<bool> on)
        {
            return (g, r, hover) =>
            {
                var t = Theme.Current; bool o = on != null && on();
                if (o || hover) using (var p = Gfx.Round(r, 9 * Ds)) using (var b = new SolidBrush(o ? A(t.Accent, 41) : t.Control)) g.FillPath(b, p);
                Icons.Draw(g, icon, r.X + (r.Width - 16 * Ds) / 2, r.Y + (r.Height - 16 * Ds) / 2, 16 * Ds, o ? t.Accent : t.Text, 1.9f);
            };
        }

        Action<Graphics, RectangleF, bool> LabelPaint(string icon, string label, string style)
        {
            return (g, r, hover) =>
            {
                var t = Theme.Current; var fg = style == "solid" ? Color.White : t.Accent;
                if (style == "toggle")
                {
                    bool on = cutout != null || cutoutBusy;
                    if (on || hover) using (var p = Gfx.Round(r, 9 * Ds)) using (var b = new SolidBrush(on ? A(t.Accent, 41) : t.Control)) g.FillPath(b, p);
                    fg = on ? t.Accent : t.Text;
                }
                if (style == "solid" || style == "tint")
                    using (var p = Gfx.Round(r, r.Height / 2)) using (var b = new SolidBrush(style == "solid" ? (hover ? Theme.Mix(t.Accent, Color.White, 0.1f) : t.Accent) : A(t.Accent, hover ? 56 : 31))) g.FillPath(b, p);
                var f = Fonts.Semi(13 * Ds); var sz = g.MeasureString(label, f);
                float total = (icon != null ? 15 * Ds + 6 * Ds : 0) + sz.Width, x = r.X + (r.Width - total) / 2;
                if (icon != null) { Icons.Draw(g, icon, x, r.Y + (r.Height - 15 * Ds) / 2, 15 * Ds, fg, 1.9f); x += 21 * Ds; }
                using (var br = new SolidBrush(fg)) g.DrawString(label, f, br, x, r.Y + (r.Height - sz.Height) / 2);
            };
        }

        void PaintToolbars(Graphics g)
        {
            float ds = Ds, margin = 8 * ds, edge = 4 * ds, pad = 6 * ds;
            // sizes
            var toolDefs = new List<int>(); for (int i = 0; i < ToolIds.Length; i++) if (ToolbarItem.Shown(ToolItems[i])) toolDefs.Add(i);
            bool hasColor = ToolbarItem.Shown("color"), hasAspect = ToolbarItem.Shown("aspect");
            int n = toolDefs.Count + (hasColor ? 1 : 0) + (hasAspect ? 1 : 0);
            float bw = 29 * ds, bh = 30 * ds, gap = 3 * ds;
            var tools = new RectangleF(0, 0, bw + pad * 2, n * bh + (n - 1) * gap + pad * 2);

            // actions: undo | copy | save | close
            var acts = new List<Tuple<string, float>>();
            if (ToolbarItem.Shown("undo")) acts.Add(Tuple.Create("undo", 29 * ds));
            if (ToolbarItem.Shown("cutOut")) acts.Add(Tuple.Create("cutout", 96 * ds));
            if (ToolbarItem.Shown("copyText")) acts.Add(Tuple.Create("copytext", 29 * ds));
            if (ToolbarItem.Shown("copy")) acts.Add(Tuple.Create("copy", 72 * ds));
            if (ToolbarItem.Shown("save")) acts.Add(Tuple.Create("save", 72 * ds));
            if (ToolbarItem.Shown("close")) acts.Add(Tuple.Create("close", 29 * ds));
            float aw = acts.Sum(a => a.Item2) + Math.Max(0, acts.Count - 1) * (8 * ds * 2 + 1) + pad * 2, ah = 27 * ds + pad * 2;
            var actions = new RectangleF(0, 0, aw, ah);

            // action bar: under the selection, right-aligned; above it, or inside, when there is no room
            float ay = sel.Bottom + margin;
            if (ay + ah > Height - edge) { ay = sel.Top - ah - margin; if (ay < edge) ay = Math.Max(edge, sel.Bottom - ah - margin); }
            float ax = Math.Min(Math.Max(sel.Right - aw, margin), Width - aw - margin);
            if (acts.Count > 0) actions.Location = new PointF(ax, ay);

            // tools column: right of the selection, else left, else inside its right edge
            float tx = sel.Right + margin; int outward = 1;
            if (tx + tools.Width > Width - edge) { tx = sel.Left - tools.Width - margin; outward = -1; if (tx < edge) { tx = sel.Right - tools.Width - margin; outward = 0; } }
            float ty = Math.Min(Math.Max(sel.Bottom - tools.Height, edge), Math.Max(edge, Height - tools.Height - edge));
            tools.Location = new PointF(tx, ty);

            // draw the tools card
            Card(g, tools);
            float by = tools.Y + pad; RectangleF colorBtn = RectangleF.Empty, magBtn = RectangleF.Empty, aspectBtn = RectangleF.Empty;
            foreach (int i in toolDefs)
            {
                var id = ToolIds[i]; var r = new RectangleF(tools.X + pad, by, bw, bh);
                AddBtn(id, ToolTips[i], r, () => SetTool(id), IconPaint(ToolIcons[i], () => tool == id));
                if (id == "magnifier") magBtn = r;
                by += bh + gap;
            }
            if (hasColor)
            {
                colorBtn = new RectangleF(tools.X + pad, by, bw, bh);
                AddBtn("color", "Colour", colorBtn, () => { aspectOpen = false; paletteOpen = !paletteOpen; Invalidate(); }, (gg, r, hover) =>
                {
                    var t = Theme.Current; float d = 14 * ds; var dot = new RectangleF(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
                    using (var b = new SolidBrush(color)) gg.FillEllipse(b, dot);
                    using (var pen = new Pen(t.StrokeStrong, 1)) gg.DrawEllipse(pen, dot);
                    var tri = new[] { new PointF(r.Right - 3 * ds, r.Bottom - 3 * ds), new PointF(r.Right - 10 * ds, r.Bottom - 3 * ds), new PointF(r.Right - 3 * ds, r.Bottom - 10 * ds) };
                    gg.FillPolygon(Brushes.White, tri); using (var pen = new Pen(t.Secondary, 0.75f)) gg.DrawPolygon(pen, tri);
                });
                by += bh + gap;
            }
            if (hasAspect)
            {
                aspectBtn = new RectangleF(tools.X + pad, by, bw, bh);
                AddBtn("aspect", "Aspect ratio for Instagram, X… (scroll to resize)", aspectBtn, () => { paletteOpen = false; aspectOpen = !aspectOpen; Invalidate(); }, IconPaint("aspect", () => aspect != "custom"));
            }

            // actions card
            if (acts.Count > 0)
            {
                Card(g, actions); float x = actions.X + pad, y = actions.Y + pad;
                for (int i = 0; i < acts.Count; i++)
                {
                    var id = acts[i].Item1; float w = acts[i].Item2; var r = new RectangleF(x, y, w, 27 * ds);
                    switch (id)
                    {
                        case "undo": AddBtn(id, "Undo (Ctrl+Z)", r, Undo, IconPaint("undo", null)); break;
                        case "cutout": AddBtn(id, "Remove the background around the main subject (on-device u2netp model)", r, ToggleCutout, LabelPaint("wand", "Cut out", "toggle")); break;
                        case "copytext": AddBtn(id, "Copy the text in the selection (Windows OCR)", r, CopyText, IconPaint("scantext", () => textBusy)); break;
                        case "copy": AddBtn(id, "Copy to clipboard (Ctrl+C)", r, () => Finish(OverlayAction.Copy), LabelPaint("copy", "Copy", "tint")); break;
                        case "save": AddBtn(id, "Save with a name from what is in it (Ctrl+S)", r, () => Finish(OverlayAction.Save), LabelPaint("save", "Save", "solid")); break;
                        default: AddBtn(id, "Close (Esc)", r, () => Finish(OverlayAction.Cancel), IconPaint("close", null)); break;
                    }
                    x += w;
                    if (i < acts.Count - 1)
                    {
                        x += 8 * ds; using (var pen = new Pen(Theme.Current.StrokeStrong, 1)) g.DrawLine(pen, x, y + 3.5f * ds, x, y + 23.5f * ds); x += 8 * ds + 1;
                    }
                }
            }

            // pop-outs: beside the tools, level with the button that opened them
            Func<RectangleF, RectangleF, RectangleF> placeNear = (card, button) =>
            {
                float cx = outward >= 0 ? tools.Right + margin : tools.Left - margin - card.Width;
                if (cx + card.Width > Width - edge) cx = tools.Left - margin - card.Width;
                if (cx < edge) cx = tools.Right + margin;
                float cy = Math.Min(Math.Max(button.Y + button.Height / 2 - card.Height / 2, edge), Height - card.Height - edge);
                var rc = new RectangleF(cx, cy, card.Width, card.Height);
                if (acts.Count > 0 && RectangleF.Inflate(rc, margin, margin).IntersectsWith(actions)) rc.Y = Math.Max(edge, actions.Y - margin - rc.Height);
                return rc;
            };

            if (hasColor && paletteOpen)
            {
                float sw = 24 * ds, sg = 2 * ds;
                var card = placeNear(new RectangleF(0, 0, sw * 2 + sg + pad * 2, sw * 4 + sg * 3 + pad * 2), colorBtn);
                Card(g, card);
                for (int i = 0; i < Palette.Length; i++)
                {
                    var c = Palette[i]; var r = new RectangleF(card.X + pad + (i % 2) * (sw + sg), card.Y + pad + (i / 2) * (sw + sg), sw, sw);
                    AddBtn("c" + i, "Colour", r, () => { color = c; if (textAnn != null) textAnn.Color = c; paletteOpen = false; Invalidate(); }, (gg, rr, hover) =>
                    {
                        var t = Theme.Current; float d = 14 * ds; var dot = new RectangleF(rr.X + (rr.Width - d) / 2, rr.Y + (rr.Height - d) / 2, d, d);
                        using (var b = new SolidBrush(c)) gg.FillEllipse(b, dot);
                        using (var pen = new Pen(t.StrokeStrong, 1)) gg.DrawEllipse(pen, dot);
                        if (c.ToArgb() == color.ToArgb()) using (var pen = new Pen(t.Accent, 2 * ds)) gg.DrawEllipse(pen, rr.X + 1.5f * ds, rr.Y + 1.5f * ds, rr.Width - 3 * ds, rr.Height - 3 * ds);
                    });
                }
            }
            if (hasAspect && aspectOpen)
            {
                float cw = 64 * ds, ch = 27 * ds;
                var card = placeNear(new RectangleF(0, 0, cw + pad * 2, AspectIds.Length * ch + (AspectIds.Length - 1) * gap + pad * 2), aspectBtn);
                Card(g, card);
                for (int i = 0; i < AspectIds.Length; i++)
                {
                    var id = AspectIds[i]; var title = AspectTitles[i]; var r = new RectangleF(card.X + pad, card.Y + pad + i * (ch + gap), cw, ch);
                    AddBtn("a" + id, id == "custom" ? "Free-form selection" : "Lock the selection to " + title + "; scroll to resize", r, () => { aspectOpen = false; SetAspect(id); },
                        (gg, rr, hover) =>
                        {
                            var t = Theme.Current; bool o = aspect == id;
                            if (o || hover) using (var p = Gfx.Round(rr, 9 * ds)) using (var b = new SolidBrush(o ? A(t.Accent, 41) : t.Control)) gg.FillPath(b, p);
                            var f = Fonts.Semi(13 * ds); var sz = gg.MeasureString(title, f);
                            using (var br = new SolidBrush(o ? t.Accent : t.Text)) gg.DrawString(title, f, br, rr.X + (rr.Width - sz.Width) / 2, rr.Y + (rr.Height - sz.Height) / 2);
                        });
                }
            }
            if (!paletteOpen && !aspectOpen && tool == "magnifier" && !magBtn.IsEmpty)
            {
                float zh = 26 * ds, zw = 22 * ds + 26 * ds + 38 * ds + 26 * ds + 4 * ds * 3 + pad * 2;
                var card = placeNear(new RectangleF(0, 0, zw, zh + pad * 2), magBtn);
                Card(g, card);
                float x = card.X + pad, y = card.Y + pad;
                Icons.Draw(g, "magnifier", x + 3 * ds, y + 5 * ds, 16 * ds, Theme.Current.Accent, 1.9f); x += 22 * ds + 4 * ds;
                AddBtn("zminus", "Less zoom", new RectangleF(x, y, 26 * ds, zh), () => StepZoom(-0.5f), IconPaint("minus", null)); x += 26 * ds + 4 * ds;
                using (var br = new SolidBrush(Theme.Current.Text)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(zoom.ToString("0.0") + "x", Fonts.Semi(13 * ds), br, new RectangleF(x, y, 38 * ds, zh), sf);
                x += 38 * ds + 4 * ds;
                AddBtn("zplus", "More zoom", new RectangleF(x, y, 26 * ds, zh), () => StepZoom(0.5f), IconPaint("plus", null));
            }
            foreach (var b in btns) b.Paint(g, b.R, b == hoverBtn);
            if (hoverBtn != null && !string.IsNullOrEmpty(hoverBtn.Tip))
            {
                var tipAt = new PointF(hoverBtn.R.X + hoverBtn.R.Width / 2, hoverBtn.R.Y - 16 * ds);
                if (tipAt.Y < 20 * ds) tipAt.Y = hoverBtn.R.Bottom + 16 * ds;
                Pill(g, hoverBtn.Tip, Math.Min(Math.Max(tipAt.X, 120 * ds), Width - 120 * ds), tipAt.Y);
            }
        }

        // ------------------------------------------------------------------ interaction

        Btn BtnAt(Point p) { for (int i = btns.Count - 1; i >= 0; i--) if (btns[i].R.Contains(p)) return btns[i]; return null; }
        bool OnCard(Point p) { return cards.Any(c => c.Contains(p)); }

        PointF Clamp(Point p) { return new PointF(Math.Min(Math.Max(p.X, 0), Width), Math.Min(Math.Max(p.Y, 0), Height)); }

        string HandleAt(PointF p)
        {
            return HandleIds.FirstOrDefault(h => { var q = HandlePoint(h, sel); return Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y)) <= 8 * Ds; });
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            var p = Clamp(e.Location);
            if (phase == Phase.Editing)
            {
                var b = BtnAt(e.Location);
                if (b != null) { CommitText(); b.Click(); Invalidate(); return; }
                if (OnCard(e.Location)) return;
            }
            CommitText(); paletteOpen = false; aspectOpen = false;
            if (phase == Phase.Idle) { BeginSelection(p); return; }
            if (phase != Phase.Editing) return;
            var h = HandleAt(p);
            if (h != null) { cutout = null; drag = DragKind.Resize; dragHandle = h; dragOrig = sel; return; }
            if (tool == "move")
            {
                if (sel.Contains(p)) { cutout = null; drag = DragKind.Move; dragFrom = p; dragOrig = sel; }
                else { anns.Clear(); BeginSelection(p); }
                return;
            }
            if (!sel.Contains(p)) return;
            if (tool == "text") { StartText(p); return; }
            cur = new Ann { Kind = tool, Color = color, Units = units, Ds = Ds, S = p, E = p, Zoom = zoom };
            cur.Points.Add(p); drag = DragKind.Draw;
        }

        void BeginSelection(PointF p)
        {
            phase = Phase.Selecting; quiet = false; cutout = null; drag = DragKind.Select; anchor = p; sel = new RectangleF(p.X, p.Y, 0, 0);
            if (SelectionBegan != null) SelectionBegan();
            Invalidate();
        }

        // A rectangle anchored at `a`, stretched toward `p`, locked to ratio r (width / height) and kept on screen.
        RectangleF LockedRect(PointF a, PointF p, float r)
        {
            float dx = p.X >= a.X ? 1 : -1, dy = p.Y >= a.Y ? 1 : -1;
            float availW = dx > 0 ? Width - a.X : a.X, availH = dy > 0 ? Height - a.Y : a.Y;
            float w = Math.Min(Math.Max(Math.Abs(p.X - a.X), Math.Abs(p.Y - a.Y) * r), Math.Min(availW, availH * r)), h = w / r;
            return new RectangleF(dx > 0 ? a.X : a.X - w, dy > 0 ? a.Y : a.Y - h, w, h);
        }

        RectangleF LockedEdge(string h, RectangleF o, PointF p, float r)
        {
            if (h == "l" || h == "r")
            {
                float ax = h == "r" ? o.Left : o.Right, avail = h == "r" ? Width - ax : ax, midY = o.Top + o.Height / 2, maxH = 2 * Math.Min(midY, Height - midY);
                float w = Math.Min(Math.Min(Math.Abs(p.X - ax), avail), maxH * r), ht = w / r;
                return new RectangleF(h == "r" ? ax : ax - w, midY - ht / 2, w, ht);
            }
            float ay = h == "b" ? o.Top : o.Bottom, av = h == "b" ? Height - ay : ay, midX = o.Left + o.Width / 2, maxW = 2 * Math.Min(midX, Width - midX);
            float hh = Math.Min(Math.Min(Math.Abs(p.Y - ay), av), maxW / r), ww = hh * r;
            return new RectangleF(midX - ww / 2, h == "b" ? ay : ay - hh, ww, hh);
        }

        void SetLocked(PointF center, float width, float r)
        {
            cutout = null;
            float w = Math.Max(20, Math.Min(Math.Min(width, Width), Height * r)), h = w / r;
            sel = new RectangleF(Math.Min(Math.Max(center.X - w / 2, 0), Width - w), Math.Min(Math.Max(center.Y - h / 2, 0), Height - h), w, h);
            Invalidate();
        }

        void SetAspect(string id)
        {
            aspect = id; Prefs.Set("aspectRatio", id);
            var r = Ratio;
            if (phase == Phase.Editing && r.HasValue) SetLocked(new PointF(sel.X + sel.Width / 2, sel.Y + sel.Height / 2), Math.Min(sel.Width, sel.Height * r.Value), r.Value);
            else Invalidate();
        }

        static PointF Squared(PointF a, PointF b) { float s = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)); return new PointF(a.X + (b.X >= a.X ? s : -s), a.Y + (b.Y >= a.Y ? s : -s)); }

        static PointF Snapped(PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, len = (float)Math.Sqrt(dx * dx + dy * dy), step = (float)(Math.PI / 4);
            float ang = (float)Math.Round(Math.Atan2(dy, dx) / step) * step;
            return new PointF(a.X + (float)Math.Cos(ang) * len, a.Y + (float)Math.Sin(ang) * len);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouse = e.Location;
            var hb = phase == Phase.Editing ? BtnAt(e.Location) : null;
            Cursor = hb != null || (phase == Phase.Editing && OnCard(e.Location)) ? Cursors.Default : Cursors.Cross;
            if (hb != hoverBtn) { hoverBtn = hb; Invalidate(); }
            if (drag == DragKind.None) return;
            var p = Clamp(e.Location); var r = Ratio; bool shift = (ModifierKeys & Keys.Shift) != 0;
            switch (drag)
            {
                case DragKind.Select:
                    sel = r.HasValue ? LockedRect(anchor, p, r.Value) : new RectangleF(Math.Min(anchor.X, p.X), Math.Min(anchor.Y, p.Y), Math.Abs(p.X - anchor.X), Math.Abs(p.Y - anchor.Y)); break;
                case DragKind.Move:
                    sel = new RectangleF(Math.Min(Math.Max(dragOrig.X + p.X - dragFrom.X, 0), Width - dragOrig.Width), Math.Min(Math.Max(dragOrig.Y + p.Y - dragFrom.Y, 0), Height - dragOrig.Height), dragOrig.Width, dragOrig.Height); break;
                case DragKind.Resize:
                {
                    var h = dragHandle; var o = dragOrig;
                    if (r.HasValue)
                    {
                        if (h.Length == 2) sel = LockedRect(new PointF(h.Contains("l") ? o.Right : o.Left, h.StartsWith("t") ? o.Bottom : o.Top), p, r.Value);
                        else sel = LockedEdge(h, o, p, r.Value);
                    }
                    else
                    {
                        float minX = o.Left, maxX = o.Right, minY = o.Top, maxY = o.Bottom;
                        if (h.Contains("l")) minX = p.X;
                        if (h.Contains("r")) maxX = p.X;
                        if (h == "tl" || h == "t" || h == "tr") minY = p.Y;
                        if (h == "bl" || h == "b" || h == "br") maxY = p.Y;
                        sel = new RectangleF(Math.Min(minX, maxX), Math.Min(minY, maxY), Math.Abs(maxX - minX), Math.Abs(maxY - minY));
                    }
                    break;
                }
                case DragKind.Draw:
                    if (cur != null)
                    {
                        var q = new PointF(Math.Min(Math.Max(p.X, sel.Left), sel.Right), Math.Min(Math.Max(p.Y, sel.Top), sel.Bottom));
                        if (cur.Kind == "pen" || cur.Kind == "marker") cur.Points.Add(q);
                        else if (cur.Kind == "rect" || cur.Kind == "ellipse" || cur.Kind == "magnifier" || cur.Kind == "pixelate") cur.E = shift ? Squared(cur.S, q) : q;
                        else if (cur.Kind == "line" || cur.Kind == "arrow") cur.E = shift ? Snapped(cur.S, q) : q;
                    }
                    break;
            }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            switch (drag)
            {
                case DragKind.Select:
                    if (sel.Width < 5 || sel.Height < 5) { phase = Phase.Idle; sel = RectangleF.Empty; } else phase = Phase.Editing; break;
                case DragKind.Draw:
                    if (cur != null)
                    {
                        bool ok = cur.Kind == "pen" || cur.Kind == "marker" ? cur.Points.Count > 1
                            : Math.Sqrt(Math.Pow(cur.E.X - cur.S.X, 2) + Math.Pow(cur.E.Y - cur.S.Y, 2)) > (cur.Kind == "magnifier" || cur.Kind == "pixelate" ? 8 : 2);
                        if (ok) anns.Add(cur);
                        cur = null;
                    }
                    break;
            }
            drag = DragKind.None; Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (phase != Phase.Editing) return;
            var r = Ratio; float delta = e.Delta / 120f;
            if (r.HasValue && (tool == "move" || (ModifierKeys & Keys.Alt) != 0))
            {
                SetLocked(new PointF(sel.X + sel.Width / 2, sel.Y + sel.Height / 2), sel.Width * (float)Math.Exp(delta * 0.08), r.Value);
                return;
            }
            if (tool == "move") return;
            wheelAcc += delta; int steps = (int)wheelAcc; if (steps == 0) return; wheelAcc -= steps;
            AdjustWidth(steps, e.Location);
        }

        void AdjustWidth(int steps, Point? at = null)
        {
            units = Math.Min(16, Math.Max(1, units + steps));
            if (cur != null) cur.Units = units;
            widthHud = at.HasValue ? new PointF(at.Value.X, at.Value.Y) : new PointF(sel.X + sel.Width / 2, sel.Y + sel.Height / 2);
            hudUntil = DateTime.UtcNow.AddMilliseconds(900);
            var t = new Timer { Interval = 950 }; t.Tick += (s, ev) => { t.Stop(); t.Dispose(); Invalidate(); }; t.Start();
            Invalidate();
        }

        void SetTool(string t) { CommitText(); tool = t; paletteOpen = false; aspectOpen = false; Invalidate(); }
        void StepZoom(float d) { zoom = Math.Min(6, Math.Max(1.5f, zoom + d)); Invalidate(); }

        void Undo()
        {
            if (textAnn != null) { textAnn = null; Invalidate(); return; }
            if (anns.Count == 0 && cutout != null) { ToggleCutout(); return; }
            if (anns.Count > 0) anns.RemoveAt(anns.Count - 1);
            Invalidate();
        }

        /// <summary>Removes the background around the main subject in the selection (or puts it back).</summary>
        void ToggleCutout()
        {
            CommitText();
            if (cutout != null) { cutout.Dispose(); cutout = null; Invalidate(); return; }
            if (phase != Phase.Editing || cutoutBusy) return;
            var rect = Rectangle.Intersect(Rectangle.Round(sel), new Rectangle(0, 0, snap.Width, snap.Height));
            if (rect.Width < 2 || rect.Height < 2) return;
            cutoutBusy = true; Say("Removing background…", 0);
            CutoutTask = RunCutout(rect);
        }

        /// <summary>Reads the text in the selection with Windows OCR and hands it to the app to put on the clipboard.</summary>
        void CopyText()
        {
            CommitText();
            if (phase != Phase.Editing || textBusy) return;
            textBusy = true; Say("Reading text…", 0);
            CopyTextTask = RunCopyText();
        }

        async Task RunCopyText()
        {
            string text = null, problem = null;
            try
            {
                using (var crop = Render(false))
                {
                    var r = await Ocr.Recognize(Gfx.Png(crop));
                    if (r.Error != null) problem = r.Error; else text = string.Join("\n", r.Lines.Select(l => l.Text)).Trim();
                }
            }
            catch (Exception e) { problem = e.Message; }
            textBusy = false;
            if (IsDisposed) return;
            if (problem != null) Say("Couldn't read text: " + problem, 3500);
            else if (string.IsNullOrEmpty(text)) Say("No text found", 1600);
            else { Say(null, 0); var h = Finished; if (h != null) h(new OverlayResult { Action = OverlayAction.CopyText, Text = text }); }
            Invalidate();
        }

        async Task RunCutout(Rectangle rect)
        {
            Bitmap result = null; string problem = null;
            try { using (var crop = Render(false)) result = await Cutout.Remove(crop); } catch (Exception e) { problem = e.Message; }
            cutoutBusy = false;
            if (IsDisposed) { if (result != null) result.Dispose(); return; }
            if (problem != null) Say("Cut out unavailable: " + problem, 3500);
            else if (result == null) Say("No subject found", 1600);
            else if (Rectangle.Round(sel) == rect) { cutout = result; cutoutRect = rect; Say(null, 0); }
            else { result.Dispose(); Say(null, 0); }
            Invalidate();
        }

        void Say(string text, int ms)
        {
            notice = text; Invalidate();
            if (text == null || ms <= 0) return;
            var t = new Timer { Interval = ms }; t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (notice == text) { notice = null; Invalidate(); } }; t.Start();
        }

        // ------------------------------------------------------------------ text tool

        void StartText(PointF p) { textAnn = new Ann { Kind = "text", Color = color, Units = units, Ds = Ds, S = p, E = p, Text = "" }; Invalidate(); }

        void CommitText()
        {
            if (textAnn == null) return;
            var a = textAnn; textAnn = null;
            if (a.Text.Trim().Length > 0) anns.Add(a);
            Invalidate();
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (textAnn != null && !char.IsControl(e.KeyChar)) { textAnn.Text += e.KeyChar; e.Handled = true; Invalidate(); }
            base.OnKeyPress(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            bool ctrl = e.Control;
            if (textAnn != null)
            {
                if (e.KeyCode == Keys.Enter) { CommitText(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { textAnn = null; e.Handled = true; Invalidate(); }
                else if (e.KeyCode == Keys.Back) { if (textAnn.Text.Length > 0) textAnn.Text = textAnn.Text.Substring(0, textAnn.Text.Length - 1); e.Handled = true; Invalidate(); }
                else if (ctrl && e.KeyCode == Keys.V) { try { textAnn.Text += Clipboard.GetText().Replace("\r", ""); } catch { } e.Handled = true; Invalidate(); }
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Escape) Finish(OverlayAction.Cancel);
            else if (phase == Phase.Editing && ctrl && e.KeyCode == Keys.C) { Finish(OverlayAction.Copy); e.SuppressKeyPress = true; }
            else if (phase == Phase.Editing && ctrl && e.KeyCode == Keys.S) { Finish(OverlayAction.Save); e.SuppressKeyPress = true; }
            else if (phase == Phase.Editing && ctrl && e.KeyCode == Keys.Z) { Undo(); e.SuppressKeyPress = true; }
            else if (phase == Phase.Editing && e.KeyCode == Keys.OemCloseBrackets) AdjustWidth(1);
            else if (phase == Phase.Editing && e.KeyCode == Keys.OemOpenBrackets) AdjustWidth(-1);
        }

        // ------------------------------------------------------------------ result

        /// <summary>Renders the selected region at native pixel resolution.</summary>
        Bitmap Render(bool annotated)
        {
            var r = Rectangle.Intersect(Rectangle.Round(sel), new Rectangle(0, 0, snap.Width, snap.Height));
            var b = new Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                if (annotated && cutout != null && cutoutRect == r) g.DrawImage(cutout, 0, 0, r.Width, r.Height);
                else g.DrawImage(snap, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
                if (annotated)
                {
                    g.TranslateTransform(-r.X, -r.Y);
                    foreach (var a in anns) a.Draw(g, snap, anns);
                }
            }
            return b;
        }

        /// <summary>The only picture naming and the search index may read: no annotations to get in the way of text
        /// recognition, and nothing the saved picture hides by pixelating or cutting out. Pixelated areas are painted
        /// solid, because text recognition can sometimes read through a mosaic.</summary>
        Bitmap RenderReadable()
        {
            var r = Rectangle.Intersect(Rectangle.Round(sel), new Rectangle(0, 0, snap.Width, snap.Height));
            var b = new Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height), PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                if (cutout != null && cutoutRect == r) g.DrawImage(cutout, 0, 0, r.Width, r.Height);
                else g.DrawImage(snap, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
                g.TranslateTransform(-r.X, -r.Y);
                foreach (var h in Ann.Hidden(anns)) g.FillRectangle(Brushes.Black, Rectangle.Inflate(Rectangle.Round(h.Rect), 1, 1));
            }
            return b;
        }

        void Finish(OverlayAction action)
        {
            CommitText();
            var res = new OverlayResult { Action = action };
            if (action != OverlayAction.Cancel && phase == Phase.Editing) { res.Annotated = Render(true); res.Readable = RenderReadable(); }
            else res.Action = OverlayAction.Cancel;
            var h = Finished; if (h != null) h(res);
        }

        // ------------------------------------------------------------------ test hooks (used by --e2e)

        public void SimMouse(string kind, int x, int y)
        {
            var args = new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
            if (kind == "down") OnMouseDown(args); else if (kind == "move") OnMouseMove(args); else OnMouseUp(args);
        }

        public void SimDrag(int x1, int y1, int x2, int y2, bool shift = false)
        {
            SimMouse("down", x1, y1);
            for (int i = 1; i <= 8; i++) SimMouse("move", x1 + (x2 - x1) * i / 8, y1 + (y2 - y1) * i / 8);
            SimMouse("up", x2, y2);
        }

        public void SimWheel(int delta, int x, int y) { OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, x, y, delta)); }
        public void SimKey(Keys key, bool ctrl = false) { OnKeyDown(new KeyEventArgs(key | (ctrl ? Keys.Control : Keys.None))); }
        public void SimChars(string s) { foreach (var c in s) OnKeyPress(new KeyPressEventArgs(c)); }

        /// <summary>Clicks the toolbar button with this id (move, rect, ..., color, aspect, undo, copy, save, close, c0..c7, azquare, zplus...).</summary>
        public bool ClickButton(string id)
        {
            Refresh();
            var b = btns.FirstOrDefault(x => x.Id == id);
            if (b == null) return false;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, (int)(b.R.X + b.R.Width / 2), (int)(b.R.Y + b.R.Height / 2), 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, (int)(b.R.X + b.R.Width / 2), (int)(b.R.Y + b.R.Height / 2), 0));
            Refresh();
            return true;
        }

        public List<string> ButtonIds() { Refresh(); return btns.Select(b => b.Id).ToList(); }

        public Dictionary<string, object> State()
        {
            return new Dictionary<string, object> { { "phase", phase.ToString() }, { "x", sel.X }, { "y", sel.Y }, { "w", sel.Width }, { "h", sel.Height }, { "tool", tool },
                { "annotations", anns.Count }, { "color", ColorTranslator.ToHtml(color) }, { "aspect", aspect }, { "zoom", zoom }, { "units", units },
                { "cutout", cutout != null }, { "cutoutBusy", cutoutBusy }, { "textBusy", textBusy }, { "paletteOpen", paletteOpen }, { "aspectOpen", aspectOpen }, { "ds", Ds }, { "width", Width }, { "height", Height }, { "buttons", btns.Count } };
        }

        public Bitmap Screenshot() { var b = new Bitmap(Width, Height); DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); return b; }

        protected override void Dispose(bool disposing) { if (disposing) { if (snap != null) snap.Dispose(); if (cutout != null) cutout.Dispose(); } base.Dispose(disposing); }
    }
}
