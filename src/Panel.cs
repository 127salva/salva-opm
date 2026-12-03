// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 127salva

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SalvaOPM
{
    /// <summary>What the tray panel shows, read from the engine on the tray's thread.</summary>
    public struct PanelState
    {
        public bool Booted, Halted, AutoEco, PerformanceAllowed;
        public string Fault;   // the warning (null: none)
        public Mode Shown;     // the chosen mode, or the one just clicked
    }

    /// <summary>
    /// The app's only UI: a dark panel above the tray icon, in the old window's look. The header (the logo and the name, and
    /// the status circle on the right), the three modes as cards (the icon above the name; the chosen card with the lavender
    /// ring), and Exit. The status circle is plain green when all is well and grey while starting; when there is something
    /// to say it takes the warning's colour (amber, red after the fail safe) with an "i" on it, and the message shows while
    /// the mouse is on it. Only the left button acts. A click on a mode keeps the panel open; a click elsewhere, Esc or a
    /// second click on the tray icon closes it.
    /// </summary>
    public sealed class TrayPanel : Form
    {
        // the layout (96-DPI units): 20 px edges that everything lines up on (the logo, the cards, the lines, the door on the
        // left; the status circle, the cards, the lines on the right); the header and Exit rows with their content on their
        // middle line, as much room above as below; the lines 16 px from the cards. The cards are 122 x 74 with a 26 px icon
        // (owner 2026-12-03: big enough at that size); the panel is as wide as its row of cards
        public const int Edge = 20, Gap = 16, CardW = 122, CardH = 74, W = 2 * Edge + 3 * CardW + 2 * Gap,
            HeaderMid = 26, Line1 = 2 * HeaderMid, CardsTop = Line1 + 16, Line2 = CardsTop + CardH + 16, ExitMid = Line2 + 22, H = ExitMid + 22;
        /// <summary>The panel is drawn at 80 % of the units above (owner, 2026-12-03: the old window's size was too big for a
        /// tray panel, 70 % too small).</summary>
        public const float Shrink = 0.8f;
        /// <summary>The logo's, the status circle's (a little smaller than the logo: owner, 2026-12-03) and the mode icons' size
        /// (96-DPI units); the gap between an icon and its name.</summary>
        public const int LogoSize = 20, StatusSize = 16, IconSize = 26, IconGap = 7;
        /// <summary>What the mouse is on: 0..2 a mode's card, Exit, the status circle, nothing.</summary>
        public const int ExitTarget = 3, StatusTarget = 4, Nothing = -1;

        public static readonly string[] Icons = { "leaf", "scale", "bolt" };

        public Action<Mode> Choose;
        public Action ExitApp;
        private PanelState _state;
        private int _hover = Nothing, _press = Nothing;
        private int _hiddenAt = Environment.TickCount - 60000;

        public TrayPanel()
        {
            Text = "Salva OPM";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            BackColor = Th.Bg;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        /// <summary>A tool window: not in Alt+Tab or the taskbar.</summary>
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80; return p; }   // WS_EX_TOOLWINDOW
        }

        public PanelState State
        {
            get { return _state; }
            set { _state = value; if (Visible) Invalidate(); }
        }

        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

        /// <summary>A click on the tray icon: opens the panel above it on that screen, or closes it when open. The click that
        /// closed it (the panel loses the focus first) does not open it again.</summary>
        public void Toggle(Point near)
        {
            if (Visible) { HidePanel(); return; }
            if (unchecked(Environment.TickCount - _hiddenAt) < 400) return;
            Th.Init(Th.ScaleAt(near) * Shrink);
            Size s = new Size(Th.D(W), Th.D(H));
            Rectangle place = new Rectangle(Place(near, s, Screen.FromPoint(near).WorkingArea, Th.D(12)), s);
            _hover = _press = Nothing;
            Bounds = place;
            Show();
            Bounds = place;   // again once shown: a window made on a screen with another scale keeps the size asked for
            Th.RoundCorners(Handle, Th.Border);
            Activate();
            SetForegroundWindow(Handle);   // a tray app may: the click on its icon allows it
        }

        /// <summary>Where the panel goes: centred on the point (the tray icon) and 12 px inside the screen's work area, so over
        /// a taskbar at the bottom, under one at the top, beside one on a side.</summary>
        public static Point Place(Point near, Size s, Rectangle work, int margin)
        {
            int x = Math.Max(work.Left + margin, Math.Min(near.X - s.Width / 2, work.Right - s.Width - margin));
            int y = Math.Max(work.Top + margin, Math.Min(near.Y - s.Height - margin, work.Bottom - s.Height - margin));
            return new Point(x, y);
        }

        public void HidePanel()
        {
            if (!Visible) return;
            Hide();
            _hiddenAt = Environment.TickCount;
        }

        protected override void OnDeactivate(EventArgs e) { HidePanel(); base.OnDeactivate(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) HidePanel();
            base.OnKeyDown(e);
        }

        // ---------------- the layout (pixels at the current scale) ----------------

        /// <summary>The edge lines in pixels: the first column inside the left edge, and the first column past the right one.</summary>
        public static int EdgeL { get { return Th.D(Edge); } }
        public static int EdgeR { get { return Th.D(W) - Th.D(Edge); } }

        public static Rectangle Card(int i)
        {
            float cw = (EdgeR - EdgeL - 2 * Th.D(Gap)) / 3f;   // CardW, in whole pixels across the row from edge to edge
            int x = (int)Math.Round(EdgeL + i * (cw + Th.D(Gap))), right = (int)Math.Round(EdgeL + i * (cw + Th.D(Gap)) + cw);
            return new Rectangle(x, Th.D(CardsTop), right - x, Th.D(CardH));   // whole pixels: crisp sides
        }

        /// <summary>An odd size in pixels: a drawing with a middle pixel centres exactly on a line.</summary>
        private static int OddPx(int units) { int n = Th.D(units); return n % 2 == 0 ? n - 1 : n; }

        /// <summary>The status circle's and the logo's sizes in pixels (odd).</summary>
        public static int StatusPx { get { return OddPx(StatusSize); } }
        public static int LogoPx { get { return OddPx(LogoSize); } }

        /// <summary>The status circle's middle pixel: its right edge on the right edge line, on the header's centre line.</summary>
        public static Point StatusCentre { get { return new Point(EdgeR - 1 - StatusPx / 2, Th.D(HeaderMid)); } }

        /// <summary>Where the name starts: 8 px after the logo.</summary>
        public static int NameX { get { return EdgeL + LogoPx + Th.D(8); } }

        public const string ExitText = "Exit Salva OPM";

        /// <summary>The door's middle column (its left edge on the left edge line), and where Exit's name starts.</summary>
        public static int DoorCol { get { return EdgeL + (Marks.DoorPx - 1) / 2; } }
        public static int ExitTextX { get { return EdgeL + Marks.DoorPx + Th.D(8); } }

        /// <summary>Exit's row, as the mouse finds it and its highlight shows: from the door to the end of its name.</summary>
        public static Rectangle ExitRow()
        {
            int x = EdgeL - Th.D(8), right = ExitTextX + Th.Measure(ExitText, Th.Small).Width + Th.D(8);
            return new Rectangle(x, Th.D(ExitMid) - Th.D(13), right - x, Th.D(26));
        }

        public static int HitTest(Point p)
        {
            for (int i = 0; i < 3; i++) if (Card(i).Contains(p)) return i;
            if (ExitRow().Contains(p)) return ExitTarget;
            Point c = StatusCentre;
            int r = StatusPx / 2 + Th.D(6);
            if (Math.Abs(p.X - c.X) <= r && Math.Abs(p.Y - c.Y) <= r) return StatusTarget;
            return Nothing;
        }

        /// <summary>Whether a card can be chosen now: Performance only on the charger.</summary>
        public static bool Choosable(PanelState s, int i) { return !s.Halted && (i != (int)Mode.Performance || s.PerformanceAllowed); }

        public static string CardName(PanelState s, int i) { return i == 0 && s.AutoEco ? "Eco (auto)" : ((Mode)i).ToString(); }

        /// <summary>The status circle's colour: grey while starting, green when all is well, amber with a warning, red after
        /// the fail safe.</summary>
        public static Color StatusColor(PanelState s) { return !s.Booted ? Th.Sub : s.Fault == null ? Th.Ok : s.Halted ? Th.Danger : Th.Warn; }

        /// <summary>Whether there is something to say: then the circle has an "i" and the mouse on it shows the message.</summary>
        public static bool HasMessage(PanelState s) { return s.Booted && s.Fault != null; }

        // ---------------- the mouse: only the left button acts ----------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hover)
            {
                _hover = h;
                Cursor = h == ExitTarget || (h >= 0 && h < 3 && Choosable(_state, h)) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = _press = Nothing;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = e.Button == MouseButtons.Left ? HitTest(e.Location) : Nothing;
            if (h >= 0 && h < 3 && Choosable(_state, h)) { _press = h; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int pressed = _press;
            _press = Nothing;
            Invalidate();
            if (e.Button == MouseButtons.Left) Act(HitTest(e.Location), pressed);
            base.OnMouseUp(e);
        }

        /// <summary>A left click on a target: a mode (pressed and released on the same card) is chosen and the panel stays
        /// open; Exit closes it and ends the app.</summary>
        internal void Act(int target, int pressed)
        {
            if (target >= 0 && target < 3 && target == pressed && Choosable(_state, target)) { if (Choose != null) Choose((Mode)target); }
            else if (target == ExitTarget) { HidePanel(); if (ExitApp != null) ExitApp(); }
        }

        // ---------------- drawing ----------------

        protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics, _state, _hover, _press, Th.RoundedByWindows); }

        /// <summary>The whole panel at the current scale (the self-checks and the README picture draw it this way too).</summary>
        public static void Draw(Graphics g, PanelState s, int hover, int press, bool roundedByWindows)
        {
            g.Clear(Th.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!roundedByWindows)   // Windows 11 rounds the window and draws its border itself
                using (Pen p = new Pen(Th.Border)) g.DrawRectangle(p, 0, 0, Th.D(W) - 1, Th.D(H) - 1);

            // the header: the logo (its left tip on the edge line) and the name, both centred on the header's middle line
            PixelOffsetMode was = g.PixelOffsetMode;
            g.PixelOffsetMode = PixelOffsetMode.Half;   // pixel n spans n..n+1: an odd logo centred on n + 0.5 is centred on row n
            Th.Diamond(g, EdgeL + LogoPx / 2f, Th.D(HeaderMid) + 0.5f, LogoPx / 2f);
            g.PixelOffsetMode = was;
            Th.TextMid(g, "Salva OPM", Th.Title, Th.TextHi, NameX, Th.D(HeaderMid));
            StatusMark(g, StatusCentre, StatusPx, StatusColor(s), HasMessage(s));
            Line(g, Line1);

            for (int i = 0; i < 3; i++)
            {
                // after the fail safe no card is chosen and none can be: the laptop's own settings are in charge
                bool on = !s.Halted && i == (int)s.Shown, off = !Choosable(s, i), hov = i == hover && !on && !off, down = i == press && i == hover;
                Rectangle cell = Card(i);
                RectangleF r = down ? new RectangleF(cell.X + Th.D(2), cell.Y + Th.D(2), cell.Width - 2 * Th.D(2), cell.Height - 2 * Th.D(2)) : cell;
                Th.CardFace(g, r, on ? Th.Selected : down ? Th.Bg : hov ? Th.Border : Th.Surface, on ? Th.Accent : Color.Empty);
                Color c = off ? Th.Section : on || hov ? Th.TextHi : Th.Sub;   // the old window's one colour for icon and name
                // the icon above the name as one group, centred in the card by their ink: from the icon's top to the name's
                // capitals' baseline, and each of them across the card
                string name = CardName(s, i);
                Rectangle cap = Th.TextInk("H", Th.Card), ink = Th.TextInk(name, Th.Card);
                int m = Th.D(IconSize), gap = Th.D(IconGap), top = cell.Y + (cell.Height - (m + gap + cap.Height)) / 2;
                Marks.Icon(g, Icons[i], cell.X + (cell.Width - m) / 2, top, m, c);
                Th.Text(g, name, Th.Card, c, cell.X + (cell.Width - ink.Width) / 2 - ink.Left, top + m + gap - cap.Top);
            }
            Line(g, Line2);

            bool exitHover = hover == ExitTarget;
            if (exitHover) Th.Fill(g, Th.Border, ExitRow(), Th.D(6));
            Color ec = exitHover ? Th.TextHi : Th.Sub;
            Marks.Door(g, DoorCol, Th.D(ExitMid), ec);
            Th.TextMid(g, ExitText, Th.Small, ec, ExitTextX, Th.D(ExitMid));

            if (hover == StatusTarget && HasMessage(s)) Message(g, s);
        }

        private static void Line(Graphics g, int y)
        {
            using (Pen p = new Pen(Th.Border)) g.DrawLine(p, EdgeL, Th.D(y), EdgeR - 1, Th.D(y));
        }

        /// <summary>The status circle, d pixels (odd) centred on the pixel c; with info, an "i" cut out of it in the icons' style
        /// (owner's pick, 2026-12-03): a stem with round ends as thick as the leaf's stem relative to its drawing (26 of 150),
        /// and a round dot over it, both on the middle column.</summary>
        public static void StatusMark(Graphics g, Point c, int d, Color colour, bool info)
        {
            PixelOffsetMode was = g.PixelOffsetMode;
            SmoothingMode sm = g.SmoothingMode;
            g.PixelOffsetMode = PixelOffsetMode.Half;   // pixel n spans n..n+1: a circle centred on n + 0.5 is centred on pixel n
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = c.X + 0.5f, cy = c.Y + 0.5f;
            using (SolidBrush b = new SolidBrush(colour)) g.FillEllipse(b, cx - d / 2f, cy - d / 2f, d, d);
            if (info)
            {
                float sw = d * 26f / 150f, dr = sw * 0.6f;
                using (Pen p = new Pen(Th.Bg, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(p, cx, cy - d * 0.02f, cx, cy + d * 0.24f);                   // the stem
                using (SolidBrush l = new SolidBrush(Th.Bg)) g.FillEllipse(l, cx - dr, cy - d * 0.25f - dr, 2 * dr, 2 * dr);   // the dot
            }
            g.SmoothingMode = sm;
            g.PixelOffsetMode = was;
        }

        /// <summary>Where the status's message goes: under the circle, its right edge on the right edge line (under the circle's),
        /// the lines wrapped to stay inside the edge lines.</summary>
        public static Rectangle MessageBox(PanelState s)
        {
            string hint = Hints.For(s.Fault) ?? "";
            int pad = Th.D(12), maxText = EdgeR - EdgeL - 2 * pad;
            Size a = Th.MeasureWrapped(s.Fault, Th.Small, maxText), b = Th.MeasureWrapped(hint, Th.Small, maxText);
            int w = Math.Max(a.Width, b.Width) + 2 * pad, h = a.Height + (hint.Length > 0 ? Th.D(4) + b.Height : 0) + 2 * Th.D(9);
            return new Rectangle(EdgeR - w, StatusCentre.Y + StatusPx / 2 + Th.D(8), w, h);
        }

        /// <summary>The status's message: the warning in its colour, then what to do.</summary>
        private static void Message(Graphics g, PanelState s)
        {
            string hint = Hints.For(s.Fault) ?? "";
            int pad = Th.D(12), maxText = EdgeR - EdgeL - 2 * pad, gap = Th.D(4);
            Size a = Th.MeasureWrapped(s.Fault, Th.Small, maxText), b = Th.MeasureWrapped(hint, Th.Small, maxText);
            Rectangle box = MessageBox(s);
            Th.Fill(g, Th.Surface, box, Th.D(6));
            using (Pen p = new Pen(Th.Border)) using (GraphicsPath path = Th.Round(box, Th.D(6))) g.DrawPath(p, path);
            Th.TextWrapped(g, s.Fault, Th.Small, StatusColor(s), new Rectangle(box.X + pad, box.Y + Th.D(9), maxText, a.Height));
            if (hint.Length > 0) Th.TextWrapped(g, hint, Th.Small, Th.TextHi, new Rectangle(box.X + pad, box.Y + Th.D(9) + a.Height + gap, maxText, b.Height));
        }
    }
}
