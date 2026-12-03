// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva
// Portions adapted from Ohman (https://github.com/P4R1H/Ohman), GPL-3.0-or-later.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SalvaOPM
{
    /// <summary>Colours and fonts of the tray panel and the setup window, "Modern Tech Minimalist": lavender accent on
    /// near-black, surfaces with a thin border, Plus Jakarta Sans (embedded). Red, amber and green keep their meaning
    /// (danger, warning, all good). Coordinates are written for 96 DPI and scaled with D(); fonts are in pixels.</summary>
    public static class Th
    {
        // one colour per job: Bg also fills a button held down; Border also fills a hovered plain button and draws separators;
        // TextHi is all text that is not secondary (Sub); Section is the dim grey of a disabled item
        public static readonly Color Accent = C("#B8A3F5"), Danger = C("#F0565E"),
            Bg = C("#111116"), Surface = C("#1C1B23"), Border = C("#302E39"),
            TextHi = C("#F1EEF7"), Sub = C("#AAA5B5"), Section = C("#6F6A7A"),
            Ok = C("#3FB868"), Warn = C("#F4BE4F"),
            Selected = C("#262238");   // the setup's main button

        private static Color C(string h) { return ColorTranslator.FromHtml(h); }

        public static float K = 1f;
        public static int D(double v) { return (int)Math.Round(v * K); }

        /// <summary>Title (the headers), Small (the panel's lines, the setup's text), Button (the setup's buttons), Card (the mode
        /// cards' names, as in the old window).</summary>
        public static Font Title, Small, Button, Card;

        /// <summary>Fonts for a screen at this scale (1 = 96 DPI). Called again when the panel opens on a screen with another
        /// scale. Fonts are in pixels: a point size would follow the main screen, not this one.</summary>
        public static void Init(float scale)
        {
            if (Title != null && scale == K) return;   // the fonts for this scale exist already
            K = scale;
            LoadFonts();
            Title = Face("Plus Jakarta Sans ExtraBold", FontStyle.Regular, 12.5f);
            Small = Face("Plus Jakarta Sans SemiBold", FontStyle.Regular, 9.75f);
            Button = Face("Plus Jakarta Sans ExtraBold", FontStyle.Regular, 11f);
            Card = Face("Plus Jakarta Sans", FontStyle.Bold, 11f);   // the cards' names: as big as on the cards the owner chose
        }

        private static float Px(float points) { return points * 96f / 72f * K; }

        /// <summary>An embedded face in pixels; Segoe UI Semibold if the embedded font could not be loaded.</summary>
        private static Font Face(string family, FontStyle style, float points)
        {
            if (_jakarta != null)
                foreach (FontFamily f in _jakarta.Families) if (f.Name == family && f.IsStyleAvailable(style)) return new Font(f, Px(points), style, GraphicsUnit.Pixel);
            return new Font("Segoe UI Semibold", Px(points), GraphicsUnit.Pixel);
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern IntPtr AddFontMemResourceEx(IntPtr font, uint size, IntPtr reserved, out uint count);

        private static System.Drawing.Text.PrivateFontCollection _jakarta;
        private static bool _fontsTried;

        /// <summary>The embedded font (third_party/fonts, OFL), for this process only: GDI (TextRenderer) finds it through
        /// AddFontMemResourceEx, a Font object through the private collection. Nothing is installed in Windows. False when
        /// it is not in this build or could not be loaded (Segoe UI is used then).</summary>
        public static bool LoadFonts()
        {
            if (_fontsTried) return _jakarta != null;
            _fontsTried = true;
            try
            {
                System.Drawing.Text.PrivateFontCollection pfc = new System.Drawing.Text.PrivateFontCollection();
                foreach (string file in new string[] { "PlusJakartaSans-SemiBold", "PlusJakartaSans-ExtraBold", "PlusJakartaSans-Bold" })
                    using (System.IO.Stream s = typeof(Th).Assembly.GetManifestResourceStream("SalvaOPM." + file + ".ttf"))
                    {
                        if (s == null) return false;
                        byte[] b = new byte[s.Length];
                        s.Read(b, 0, b.Length);
                        IntPtr p = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(b.Length);   // kept for the app's life
                        System.Runtime.InteropServices.Marshal.Copy(b, 0, p, b.Length);
                        uint n;
                        if (AddFontMemResourceEx(p, (uint)b.Length, IntPtr.Zero, out n) == IntPtr.Zero) return false;
                        pfc.AddMemoryFont(p, b.Length);
                    }
                _jakarta = pfc;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>A card as the setup's buttons draw it: its fill, the thin border, and when ring has any alpha the 2 px ring
        /// of the main button, on the card's outer whole pixel rows (a pen is centred on its path, and pixel rows run from
        /// n - 0.5 to n + 0.5).</summary>
        public static void CardFace(Graphics g, RectangleF r, Color fill, Color ring)
        {
            float rad = D(RSurface);
            Fill(g, fill, r, rad);
            using (Pen edge = new Pen(Border, 1)) using (GraphicsPath p = Round(r, rad)) g.DrawPath(edge, p);
            if (ring.A == 0) return;
            float pw = D(2), inset = (pw - 1) / 2;
            using (Pen b = new Pen(ring, pw)) using (GraphicsPath p = Round(new RectangleF(r.X + inset, r.Y + inset, r.Width - 2 * inset, r.Height - 2 * inset), rad))
                g.DrawPath(b, p);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [System.Runtime.InteropServices.DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

        /// <summary>The scale of the screen under a point (the panel, or a window centred there, opens on that screen).</summary>
        public static float ScaleAt(Point p)
        {
            try
            {
                POINT pt; pt.X = p.X; pt.Y = p.Y;
                uint x, y;
                if (GetDpiForMonitor(MonitorFromPoint(pt, 2), 0, out x, out y) == 0 && x > 0) return x / 96f;   // nearest screen, effective DPI
            }
            catch (Exception) { }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>True once Windows has rounded a window for us (Windows 11): it then draws the border too.</summary>
        public static bool RoundedByWindows;

        /// <summary>Rounded window corners on Windows 11 (DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND) with Windows' own
        /// border in the given colour (DWMWA_BORDER_COLOR); on Windows 10 both calls fail and nothing changes.</summary>
        public static void RoundCorners(IntPtr handle, Color border)
        {
            int round = 2, colour = border.R | (border.G << 8) | (border.B << 16);
            try
            {
                RoundedByWindows = DwmSetWindowAttribute(handle, 33, ref round, 4) == 0;
                if (RoundedByWindows) DwmSetWindowAttribute(handle, 34, ref colour, 4);
            }
            catch (Exception) { RoundedByWindows = false; }
        }

        /// <summary>A dark title bar (DWMWA_USE_IMMERSIVE_DARK_MODE: 20, or 19 on Windows 10 before 20H1).</summary>
        public static void DarkTitleBar(IntPtr handle)
        {
            int on = 1;
            try { if (DwmSetWindowAttribute(handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(handle, 19, ref on, 4); } catch (Exception) { }
        }

        /// <summary>The setup buttons' corner radius (96 DPI units).</summary>
        public const double RSurface = 14;

        public static Color Mix(Color a, Color b, double k)
        {
            k = Math.Max(0, Math.Min(1, k));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * k), (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        }

        /// <summary>The logo's lavender gradient (setup window, tray, taskbar, exe icon).</summary>
        public static readonly Color LogoLight = C("#D4C7FA"), LogoDark = C("#8B73E0");

        /// <summary>The logo: a lavender diamond, centred on (cx, cy).</summary>
        public static void Diamond(Graphics g, float cx, float cy, float r)
        {
            using (LinearGradientBrush b = new LinearGradientBrush(new PointF(cx - r, cy - r), new PointF(cx + r, cy + r), LogoLight, LogoDark))
                g.FillPolygon(b, new PointF[] { new PointF(cx, cy - r), new PointF(cx + r, cy), new PointF(cx, cy + r), new PointF(cx - r, cy) });
        }

        /// <summary>The setup window's header (96-DPI units): the logo, its left tip on the edge, and the name after it, both
        /// centred on the line mid.</summary>
        public static void Header(Graphics g, int edge, int mid)
        {
            Diamond(g, D(edge + 16), D(mid), D(16));
            TextMid(g, "Salva OPM", Title, TextHi, HeaderNameX(edge), D(mid));
        }

        /// <summary>Where the header's name starts: after the 32 px logo and a 10 px gap.</summary>
        public static int HeaderNameX(int edge) { return D(edge + 42); }

        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        /// <summary>Plus Jakarta Sans has a narrow space, which GDI rounds down to 2 px at small sizes ("All good" read as one
        /// word): each space gets a hair space after it (U+200A), about Segoe UI's width, and still a place to wrap.</summary>
        public static string Sp(string s, Font f)
        {
            return s != null && f.FontFamily.Name.StartsWith("Plus Jakarta", StringComparison.Ordinal) ? s.Replace(" ", "  ") : s;
        }

        private static readonly Bitmap _measureBmp = new Bitmap(1, 1);
        private static Graphics _measure;

        /// <summary>The drawn size of a line of text. Measured on a 96-DPI surface: without one, TextRenderer takes a font sized
        /// in pixels for points and reports every width about 4/3 too wide, which pushed centred text off its line.</summary>
        public static Size Measure(string s, Font f)
        {
            lock (_measureBmp)
            {
                if (_measure == null) _measure = Graphics.FromImage(_measureBmp);
                return TextRenderer.MeasureText(_measure, Sp(s, f), f, Size.Empty, Flags);
            }
        }

        private const TextFormatFlags Wrapped = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

        /// <summary>The drawn size of text wrapped at a width (pixels).</summary>
        public static Size MeasureWrapped(string s, Font f, int width)
        {
            lock (_measureBmp)
            {
                if (_measure == null) _measure = Graphics.FromImage(_measureBmp);
                return TextRenderer.MeasureText(_measure, Sp(s, f), f, new Size(width, int.MaxValue), Wrapped);
            }
        }

        /// <summary>Text wrapped inside a box (its top left is where the first line starts, as Text draws it).</summary>
        public static void TextWrapped(Graphics g, string s, Font f, Color c, Rectangle box) { TextRenderer.DrawText(g, Sp(s, f), f, box, c, Wrapped); }
        public static void Text(Graphics g, string s, Font f, Color c, int x, int y) { TextRenderer.DrawText(g, Sp(s, f), f, new Point(x, y), c, Flags); }

        /// <summary>The box around a picture's pixels that are inked; empty when there are none.</summary>
        private static Rectangle Box(Bitmap b, Func<Color, bool> inked)
        {
            int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                    if (inked(b.GetPixel(x, y))) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            return x1 < 0 ? Rectangle.Empty : new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        private static readonly System.Collections.Generic.Dictionary<string, Rectangle> _textInk = new System.Collections.Generic.Dictionary<string, Rectangle>();

        /// <summary>Where a line of text's solid ink lies relative to the point it is drawn at (Text); measured once per string
        /// and font. Empty when nothing is drawn.</summary>
        public static Rectangle TextInk(string s, Font f)
        {
            string key = s + "|" + f.Name + "|" + f.Size;
            Rectangle v;
            if (_textInk.TryGetValue(key, out v)) return v;
            Size sz = Measure(s, f);
            using (Bitmap b = new Bitmap(sz.Width + 8, sz.Height + 8))
            {
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.Black); Text(g, s, f, Color.White, 4, 4); }
                v = Box(b, delegate(Color p) { return p.G > 96; });
                if (!v.IsEmpty) v.Offset(-4, -4);
            }
            _textInk[key] = v;
            return v;
        }

        /// <summary>How far below the top of a drawn line of text the middle of its capitals is, in pixels: from a drawn "H"
        /// (font metrics put the box centre elsewhere, and differently for each face).</summary>
        public static int InkMid(Font f) { Rectangle h = TextInk("H", f); return h.IsEmpty ? Measure("H", f).Height / 2 : (h.Top + h.Bottom) / 2; }

        /// <summary>Text whose capitals are centred on the line mid (so a row of text and marks shares one centre).</summary>
        public static void TextMid(Graphics g, string s, Font f, Color c, int x, int mid) { Text(g, s, f, c, x, mid - InkMid(f)); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, RectangleF r, float rad)
        {
            using (GraphicsPath p = Round(r, rad)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }
    }

    /// <summary>The panel's drawn marks: the modes' icons (res/icons, white masks tinted when drawn) and Exit's door, all in
    /// one style (the door is drawn with the leaf's stem as its stroke).</summary>
    public static class Marks
    {
        /// <summary>The door's size (96-DPI units): the drawing of each icon's 20..235 of 256, square.</summary>
        public const int DoorSize = 12;

        /// <summary>The door's size in pixels at the current scale.</summary>
        public static int DoorPx { get { return Th.D(DoorSize); } }

        /// <summary>Where a drawing of m pixels starts, left or top, when centred on the pixel centre (the left or upper one
        /// of the two middle pixels when m is even).</summary>
        public static int Start(int centre, int m) { return centre - (m - 1) / 2; }

        /// <summary>Exit's mark, DoorPx square, centred on the pixel (col, row): a door (an open bracket) with an arrow leaving
        /// through its open side, drawn with the leaf's stem as its stroke (26 of the icons' 256 units, round ends) inside the
        /// icons' 20..235 box, so it reads as one of them.</summary>
        public static void Door(Graphics g, int col, int row, Color c)
        {
            float m = DoorPx, k = m / 216f, x0 = Start(col, DoorPx) - 20 * k, y0 = Start(row, DoorPx) - 20 * k;
            Func<float, float, PointF> at = delegate(float x, float y) { return new PointF(x0 + x * k, y0 + y * k); };
            PixelOffsetMode was = g.PixelOffsetMode;
            g.PixelOffsetMode = PixelOffsetMode.Half;   // pixel n spans n..n+1: the drawing lands on the same pixels as an icon
            using (Pen p = new Pen(c, 26 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLines(p, new PointF[] { at(112, 33), at(33, 33), at(33, 222), at(112, 222) });   // the door
                g.DrawLine(p, at(92, 128), at(222, 128));                                               // the arrow's shaft
                g.DrawLines(p, new PointF[] { at(165, 71), at(222, 128), at(165, 185) });               // and its head
            }
            g.PixelOffsetMode = was;
        }

        private static readonly System.Collections.Generic.Dictionary<string, byte[]> _masks = new System.Collections.Generic.Dictionary<string, byte[]>();
        private static readonly System.Collections.Generic.Dictionary<string, Bitmap> _sized = new System.Collections.Generic.Dictionary<string, Bitmap>();

        /// <summary>A mode's icon ("leaf" Eco, "scale" Balanced, "bolt" Performance): its drawing m x m pixels with its top left
        /// at (x, y), in colour c, drawn 1:1 from Sized (GDI+'s own scaling put it half a pixel to the right); nothing when it
        /// is not in this build.</summary>
        public static void Icon(Graphics g, string kind, int x, int y, int m, Color c)
        {
            Bitmap b = Sized(kind, m, c);
            if (b == null) return;
            PixelOffsetMode was = g.PixelOffsetMode;
            g.PixelOffsetMode = PixelOffsetMode.Half;   // pixel n spans n..n+1: a bitmap at a whole position lands 1:1
            g.DrawImage(b, x, y, m, m);
            g.PixelOffsetMode = was;
        }

        /// <summary>The icon's drawing (its 216 x 216 px from 20) shrunk to m x m by area: each pixel takes the mask's mean over
        /// the part of the drawing it covers, so the shape keeps its exact place; made once per icon, size and colour.</summary>
        private static Bitmap Sized(string kind, int m, Color c)
        {
            string key = kind + "|" + m + "|" + c.ToArgb();
            Bitmap o;
            if (_sized.TryGetValue(key, out o)) return o;
            byte[] a = Mask(kind);
            if (a != null)
            {
                o = new Bitmap(m, m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                double s = 216.0 / m;
                for (int j = 0; j < m; j++)
                    for (int i = 0; i < m; i++)
                    {
                        double y0 = 20 + j * s, y1 = y0 + s, x0 = 20 + i * s, x1 = x0 + s, sum = 0;
                        for (int sy = (int)y0; sy < Math.Min(256, (int)Math.Ceiling(y1)); sy++)
                        {
                            double wy = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                            for (int sx = (int)x0; sx < Math.Min(256, (int)Math.Ceiling(x1)); sx++)
                                sum += a[sy * 256 + sx] * wy * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        }
                        o.SetPixel(i, j, Color.FromArgb((int)Math.Round(sum / (s * s) * c.A / 255), c.R, c.G, c.B));
                    }
            }
            _sized[key] = o;
            return o;
        }

        /// <summary>An icon's 256 x 256 alpha (its white mask), read once; null when it is not in this build.</summary>
        private static byte[] Mask(string kind)
        {
            byte[] a;
            if (_masks.TryGetValue(kind, out a)) return a;
            using (System.IO.Stream s = typeof(Th).Assembly.GetManifestResourceStream("SalvaOPM.icon-" + kind + ".png"))
                if (s != null)
                    using (Bitmap src = new Bitmap(s))
                    {
                        a = new byte[256 * 256];
                        for (int y = 0; y < 256 && y < src.Height; y++) for (int x = 0; x < 256 && x < src.Width; x++) a[y * 256 + x] = src.GetPixel(x, y).A;
                    }
            _masks[kind] = a;
            return a;
        }
    }

    /// <summary>The setup window's buttons: the main one (Install, Update, Close) with the chosen look (its fill and lavender
    /// ring), the other (Uninstall) plain; hover, pressed and dimmed colours. Still a Windows button, so Tab, Enter and Space
    /// work as usual.</summary>
    public sealed class CardButton : Button
    {
        public bool Primary;
        private bool _hover, _down;

        public CardButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Th.Bg;
            Font = Th.Button;
            Cursor = Cursors.Hand;
        }

        /// <summary>The fill for a state; the ring shows while enabled.</summary>
        public static Color FillFor(bool primary, bool enabled, bool hover, bool down)
        {
            if (!enabled) return Th.Surface;
            if (down) return Th.Bg;
            return primary ? (hover ? Th.Mix(Th.Selected, Th.Accent, 0.12) : Th.Selected) : hover ? Th.Border : Th.Surface;
        }

        /// <summary>The text colour: dim when disabled, bright for the main button or under the mouse.</summary>
        public static Color TextFor(bool primary, bool enabled, bool hover)
        {
            return !enabled ? Th.Section : primary || hover ? Th.TextHi : Th.Sub;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Th.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0, 0, Width - 1, Height - 1);
            Th.CardFace(g, r, FillFor(Primary, Enabled, _hover, _down), Primary && Enabled ? Th.Accent : Color.Empty);
            Th.TextMid(g, Text, Th.Button, TextFor(Primary, Enabled, _hover || _down), (int)Math.Round((Width - Th.Measure(Text, Th.Button).Width) / 2f), Height / 2);
            if (Focused && ShowFocusCues)   // the keyboard focus ring, after keyboard use only
                using (Pen p = new Pen(Th.TextHi, Th.D(1.5)))
                using (GraphicsPath path = Th.Round(new RectangleF(r.X + Th.D(4), r.Y + Th.D(4), r.Width - Th.D(8), r.Height - Th.D(8)), Th.D(Th.RSurface - 4)))
                    g.DrawPath(p, path);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = _down = false; Invalidate(); base.OnEnabledChanged(e); }
    }
}
