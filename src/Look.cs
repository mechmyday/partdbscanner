using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>What a card says, told by its colour.</summary>
    public enum Tone { Info, Busy, Good, Bad, Title }

    /// <summary>Colours, fonts and drawing for all screens. Only for the thread that shows them.</summary>
    public static class Ui
    {
        // The colours of the icon, with enough contrast to read them in the sun
        public static readonly Color Ink = Color.FromArgb(24, 44, 68);
        public static readonly Color Muted = Color.FromArgb(74, 92, 112);
        public static readonly Color Page = Color.FromArgb(228, 235, 242);
        public static readonly Color Line = Color.FromArgb(188, 201, 214);
        public static readonly Color Pale = Color.FromArgb(208, 224, 240);
        public static readonly Color Blue = Color.FromArgb(24, 88, 152);
        public static readonly Color Bright = Color.FromArgb(47, 128, 196);
        public static readonly Color Green = Color.FromArgb(16, 110, 56);
        public static readonly Color Orange = Color.FromArgb(176, 78, 0);
        public static readonly Color Red = Color.FromArgb(190, 24, 24);
        public static readonly Color Beam = Color.FromArgb(232, 48, 42); // the scanner's line

        private static readonly Dictionary<int, Font> _fonts = new Dictionary<int, Font>();
        private static readonly SolidBrush _brush = new SolidBrush(Color.White);
        private static readonly Bitmap _dot = new Bitmap(1, 1);
        private static readonly Graphics _measure = Graphics.FromImage(_dot);
        private static float _dpi;
        private static Bitmap _buffer;

        /// <summary>Converts 96-dpi units to pixels; the Dolphin's VGA screen is 192 dpi.</summary>
        public static int Px(Control c, int units)
        {
            if (_dpi == 0) using (Graphics g = c.CreateGraphics()) _dpi = g.DpiX;
            return (int)(units * _dpi / 96f);
        }

        /// <summary>Fonts are kept, as the same few are used everywhere.</summary>
        public static Font Font(int size, bool bold)
        {
            Font f;
            int key = 2 * size + (bold ? 1 : 0);
            if (!_fonts.TryGetValue(key, out f)) _fonts[key] = f = new Font("Tahoma", size, bold ? FontStyle.Bold : FontStyle.Regular);
            return f;
        }

        public static int Width(string text, Font f) { return (int)Math.Ceiling(_measure.MeasureString(text, f).Width); }

        public static int Height(Font f) { return (int)Math.Ceiling(_measure.MeasureString("Xg", f).Height); }

        public static void Write(Graphics g, string text, Font f, Color c, int x, int y)
        {
            _brush.Color = c;
            g.DrawString(text, f, _brush, x, y);
        }

        public static void Fill(Graphics g, Color c, int x, int y, int width, int height)
        {
            _brush.Color = c;
            g.FillRectangle(_brush, x, y, width, height);
        }

        /// <summary>A filled rectangle with its corners taken off.</summary>
        public static void Tile(Graphics g, Color c, Rectangle r, int corner)
        {
            int a = corner, b = corner / 3, right = r.Right - 1, bottom = r.Bottom - 1;
            _brush.Color = c;
            g.FillPolygon(_brush, new Point[] {
                new Point(r.X, r.Y + a), new Point(r.X + b, r.Y + b), new Point(r.X + a, r.Y),
                new Point(right - a, r.Y), new Point(right - b, r.Y + b), new Point(right, r.Y + a),
                new Point(right, bottom - a), new Point(right - b, bottom - b), new Point(right - a, bottom),
                new Point(r.X + a, bottom), new Point(r.X + b, bottom - b), new Point(r.X, bottom - a) });
        }

        /// <summary>Divides the path of a location or category into the way there and the last name.</summary>
        public static void SplitPath(string path, out string way, out string end)
        {
            int i = path.LastIndexOf(Level.Arrow);
            way = i < 0 ? "" : path.Substring(0, i);
            end = i < 0 ? path : path.Substring(i + Level.Arrow.Length);
        }

        public static List<string> Wrap(string text, Font f, int width)
        {
            bool torn;
            return Wrap(text, f, width, out torn);
        }

        /// <summary>Breaks text into lines, at spaces if possible and within long part numbers if not, so that nothing is cut off.</summary>
        /// <param name="torn">whether a word had to be broken where it has no hyphen</param>
        public static List<string> Wrap(string text, Font f, int width, out bool torn)
        {
            torn = false;
            List<string> lines = new List<string>();
            int widest = Width("W", f);
            foreach (string part in text.Replace("\r", "").Split('\n'))
            {
                string rest = part;
                while (rest.Length > 1 && rest.Length * widest > width && Width(rest, f) > width)
                {
                    int fits = 1, tooLong = rest.Length;
                    while (tooLong - fits > 1)
                    {
                        int n = (fits + tooLong) / 2;
                        if (Width(rest.Substring(0, n), f) > width) tooLong = n; else fits = n;
                    }
                    int cut = fits;
                    while (cut > 0 && (rest[cut] != ' ' || rest.IndexOf(Level.Arrow, cut) == cut)) cut--;
                    int arrow = rest.Substring(0, fits).LastIndexOf(Level.Arrow); // paths rather break after an arrow, never before it
                    if (arrow >= cut / 3) cut = arrow + 2;
                    if (cut <= 0) cut = rest.LastIndexOfAny(new char[] { '-', '/', '_', ',' }, fits - 1) + 1;
                    if (cut <= 0) { cut = fits; torn = true; }
                    lines.Add(rest.Substring(0, cut).Trim());
                    rest = rest.Substring(cut).TrimStart();
                }
                lines.Add(rest);
            }
            return lines;
        }

        /// <summary>One bitmap for all controls, as big as the biggest needs; a VGA screen has 600 KB.</summary>
        public static Bitmap Buffer(int width, int height)
        {
            if (_buffer != null && _buffer.Width >= width && _buffer.Height >= height) return _buffer;
            if (_buffer != null)
            {
                width = Math.Max(width, _buffer.Width);
                height = Math.Max(height, _buffer.Height);
                _buffer.Dispose();
                _buffer = null;
            }
            return _buffer = new Bitmap(width, height);
        }
    }

    /// <summary>A control that draws itself in one go, without flicker, and never takes the focus.</summary>
    public abstract class Painted : Panel
    {
        protected abstract void Draw(Graphics g);

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            Bitmap b;
            try { b = Ui.Buffer(w, h); }
            catch (OutOfMemoryException) { Draw(e.Graphics); return; }
            using (Graphics g = Graphics.FromImage(b)) Draw(g);
            e.Graphics.DrawImage(b, 0, 0, new Rectangle(0, 0, w, h), GraphicsUnit.Pixel);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }
    }

    /// <summary>A button that never takes the focus, so that no key can press it.</summary>
    public sealed class TapButton : Painted
    {
        private readonly Color _back, _ink;
        private bool _down, _pressed, _marked;

        public TapButton(string text, Color back, Color ink)
        {
            Text = text;
            _back = back;
            _ink = ink;
        }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, Parent.BackColor, 0, 0, ClientSize.Width, ClientSize.Height);
            Color back = !Enabled ? Ui.Line : _pressed ? Ui.Ink : _marked ? Ui.Blue : _back;
            Ui.Tile(g, back, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), Ui.Px(this, 4));
            Font f = Ui.Font(Ui.Width(Text, Ui.Font(11, true)) > ClientSize.Width - Ui.Px(this, 2) ? 10 : 11, true);
            Ui.Write(g, Text, f, !Enabled ? Ui.Muted : _pressed || _marked ? Color.White : _ink,
                (ClientSize.Width - Ui.Width(Text, f)) / 2, (ClientSize.Height - Ui.Height(f)) / 2);
        }

        /// <summary>Shown in a strong colour while the arrow keys point at it.</summary>
        public bool Marked
        {
            set { _marked = value; Invalidate(); }
        }

        private void Press(bool pressed)
        {
            if (_pressed == pressed) return;
            _pressed = pressed;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _down = true;
            Press(true);
            Update(); // shown before the work of the tap starts
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_down) Press(ClientRectangle.Contains(e.X, e.Y)); // sliding off cancels
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _down = false;
            Press(false);
            base.OnMouseUp(e);
        }

        // The second of two quick taps comes as a double click only
        protected override void OnDoubleClick(EventArgs e) { OnClick(e); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            _down = _pressed = false;
            Invalidate();
        }
    }

    /// <summary>A text box in a frame that shows whether the next scan goes there.</summary>
    public sealed class Field : Painted
    {
        private readonly TextBox _box;
        private readonly string _caption;

        /// <param name="caption">shown above the text, or empty</param>
        public Field(TextBox box, string caption, int fontSize)
        {
            _box = box;
            _caption = caption;
            box.BorderStyle = BorderStyle.None;
            box.Font = Ui.Font(fontSize, true);
            box.BackColor = Color.White;
            box.ForeColor = Ui.Ink;
            box.GotFocus += delegate { Invalidate(); };
            box.LostFocus += delegate { Invalidate(); };
            Controls.Add(box);
            Height = CaptionHeight + Ui.Height(box.Font) + Ui.Px(this, 8);
            Click += delegate { _box.Focus(); };
        }

        private int CaptionHeight { get { return _caption.Length == 0 ? 0 : Ui.Height(Ui.Font(8, false)); } }

        protected override void Draw(Graphics g)
        {
            int edge = Ui.Px(this, _box.Focused ? 2 : 1), corner = Ui.Px(this, 4);
            Rectangle r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            Ui.Fill(g, Parent.BackColor, 0, 0, r.Width, r.Height);
            Ui.Tile(g, _box.Focused ? Ui.Bright : Ui.Muted, r, corner);
            Ui.Tile(g, Color.White, new Rectangle(edge, edge, r.Width - 2 * edge, r.Height - 2 * edge), corner - edge / 2);
            if (_caption.Length > 0) Ui.Write(g, _caption, Ui.Font(8, false), Ui.Muted, Ui.Px(this, 5), Ui.Px(this, 3));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_box == null) return;
            int side = Ui.Px(this, 5), top = CaptionHeight + (_caption.Length > 0 ? Ui.Px(this, 2) : 0);
            _box.Height = Ui.Height(_box.Font);
            _box.Bounds = new Rectangle(side, top + (ClientSize.Height - top - _box.Height) / 2, ClientSize.Width - 2 * side, _box.Height);
        }
    }

    /// <summary>
    /// Text on a coloured ground, wrapped in full: in smaller letters if it is long, and then higher
    /// if it is docked at the top. Can end with a place and a large quantity.
    /// </summary>
    public class Card : Painted
    {
        private sealed class Part
        {
            public string Text;
            public int Size;
            public bool Bold, Note;
            public List<string> Lines;
            public Font Font;
        }

        private const int Smallest = 8;

        private readonly List<Part> _parts = new List<Part>();
        private readonly int _minHeight;
        private Part _place;
        private string _qty = "", _qtyLabel = "";
        private Font _qtyFont;
        private int _width = -1;
        protected int Reserved; // taken by something else at the right

        /// <summary>How many points smaller the letters may get before the card grows.</summary>
        public int Shrink;

        public Tone Tone;

        public Card(int minHeight, int shrink)
        {
            _minHeight = Ui.Px(this, minHeight);
            Shrink = shrink;
            Dock = DockStyle.Top;
            Height = _minHeight;
        }

        public void Clear(Tone tone)
        {
            Tone = tone;
            _parts.Clear();
            _place = null;
            _qty = "";
        }

        public void Add(string text, int size, bool bold) { _parts.Add(New(text, size, bold)); }

        /// <summary>Adds an error below the rest.</summary>
        public void AddNote(string text)
        {
            Part p = New(text, 9, true);
            p.Note = true;
            _parts.Add(p);
        }

        /// <summary>Ends the card with where the part is and how much is there.</summary>
        public void SetStock(string place, string qtyLabel, string qty)
        {
            string way, end;
            Ui.SplitPath(place, out way, out end);
            if (way.Length > 0) Add(way + Level.Arrow, 9, false);
            _place = New(end, 13, true);
            _qtyLabel = qtyLabel;
            _qty = qty;
        }

        private static Part New(string text, int size, bool bold)
        {
            Part p = new Part();
            p.Text = text;
            p.Size = size;
            p.Bold = bold;
            return p;
        }

        private int Side { get { return Ui.Px(this, 7); } }
        private int Edge { get { return Ui.Px(this, 4); } }

        /// <summary>Call this after changing the text.</summary>
        public void Fit()
        {
            _width = ClientSize.Width;
            if (_width <= Reserved + 2 * Side) return;
            int room = Dock == DockStyle.Fill ? ClientSize.Height : _minHeight, height = 0;
            for (int smaller = 0; smaller <= Shrink; smaller++)
            {
                height = Needed(smaller);
                if (height <= room) break;
            }
            if (Dock == DockStyle.Top && Height != Math.Max(_minHeight, height)) Height = Math.Max(_minHeight, height);
            Invalidate();
        }

        /// <summary>Lays the text out in smaller letters and returns the height that this takes.</summary>
        public int Needed(int smaller)
        {
            int width = ClientSize.Width - Reserved - 2 * Side, height = 2 * Edge + StockHeight(width, smaller);
            foreach (Part p in _parts) height += Wrap(p, width, smaller);
            return height;
        }

        private int Wrap(Part p, int width, int smaller)
        {
            bool torn;
            do // a long part number gets smaller still, before it is broken in the middle
            {
                p.Font = Ui.Font(Math.Max(Smallest, p.Size - smaller), p.Bold);
                p.Lines = Ui.Wrap(p.Text, p.Font, width, out torn);
            }
            while (torn && ++smaller <= Shrink);
            return p.Lines.Count * Ui.Height(p.Font);
        }

        private int StockHeight(int width, int smaller)
        {
            if (_place == null) return 0;
            int size = Math.Max(18, 24 - smaller);
            while (Ui.Width(_qty, _qtyFont = Ui.Font(size, true)) > width * 6 / 10 && size > 12) size--;
            int left = width - Ui.Width(_qty, _qtyFont) - Ui.Width(_qtyLabel, Ui.Font(9, false)) - Side;
            return Math.Max(Ui.Height(_qtyFont), Wrap(_place, left, smaller));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_width != ClientSize.Width || Dock == DockStyle.Fill) Fit();
        }

        protected override void Draw(Graphics g)
        {
            int w = ClientSize.Width, h = ClientSize.Height, y = Edge;
            bool white = Tone != Tone.Info;
            Color ink = white ? Color.White : Ui.Ink;
            Ui.Fill(g, BackColor, 0, 0, w, h);
            foreach (Part p in _parts)
            {
                if (p.Lines == null) return; // no width yet
                y = Write(g, p, p.Note ? Ui.Red : p.Bold || white ? ink : Ui.Muted, y);
            }
            if (_place != null && _place.Lines != null)
            {
                int x = w - Reserved - Side - Ui.Width(_qty, _qtyFont), high = Ui.Height(_qtyFont);
                Ui.Write(g, _qty, _qtyFont, ink, x, h - Edge - high);
                Font small = Ui.Font(9, false);
                Ui.Write(g, _qtyLabel, small, white ? ink : Ui.Muted, x - Ui.Width(_qtyLabel, small), h - Edge - high / 2 - Ui.Height(small) / 2);
                Write(g, _place, white ? ink : Ui.Blue, y);
            }
            if (Tone == Tone.Info && Dock == DockStyle.Top) Ui.Fill(g, Ui.Line, 0, h - Ui.Px(this, 1), w, Ui.Px(this, 1));
        }

        private int Write(Graphics g, Part p, Color c, int y)
        {
            foreach (string line in p.Lines)
            {
                Ui.Write(g, line, p.Font, c, Side, y);
                y += Ui.Height(p.Font);
            }
            return y;
        }

        public override Color BackColor
        {
            get
            {
                switch (Tone)
                {
                    case Tone.Busy: return Ui.Blue;
                    case Tone.Good: return Ui.Green;
                    case Tone.Bad: return Ui.Red;
                    case Tone.Title: return Ui.Ink;
                    default: return Color.White;
                }
            }
        }
    }

    /// <summary>One line of a list. Text and Below are wrapped, Right is large.</summary>
    public sealed class Row
    {
        public string Text = "", Below = "", Right = "";
        public bool Opens; // shows an arrow
        public object Tag;

        internal List<string> Lines, BelowLines;
        internal int Top, Height;
    }

    /// <summary>
    /// A list that shows long names in full. A tap picks a row, dragging scrolls. It never takes the focus,
    /// because a scan would be lost there.
    /// </summary>
    public sealed class RowList : Painted
    {
        private readonly List<Row> _rows = new List<Row>();
        private Row _selected;
        private int _width = -1;
        private int _scrolled, _height; // in pixels
        private bool _down, _dragging, _onBar;
        private int _downY, _downScrolled;

        /// <summary>A row was tapped; it is not selected by that alone.</summary>
        public event EventHandler Tapped;
        public Row TappedRow;

        public RowList() { Dock = DockStyle.Fill; }

        public Row Selected
        {
            get { return _selected; }
            set { _selected = value; Invalidate(); }
        }

        public IList<Row> Rows { get { return _rows; } }

        public void Clear() { Show(new List<Row>()); }

        /// <summary>The row that an arrow key leads to, or null if there is none.</summary>
        public Row Next(Keys arrow)
        {
            if (_rows.Count == 0) return null;
            int i = _rows.IndexOf(_selected);
            if (i < 0) i = arrow == Keys.Down ? 0 : _rows.Count - 1;
            else i = Math.Max(0, Math.Min(_rows.Count - 1, i + (arrow == Keys.Down ? 1 : -1)));
            return _rows[i];
        }

        public void Show(List<Row> rows)
        {
            _rows.Clear();
            _rows.AddRange(rows);
            _selected = null;
            _scrolled = 0;
            _down = false;
            Arrange();
        }

        public void EnsureVisible(Row row)
        {
            if (row.Top + row.Height > _scrolled + ClientSize.Height) ScrollTo(row.Top + row.Height - ClientSize.Height);
            if (row.Top < _scrolled) ScrollTo(row.Top);
        }

        private Font NameFont { get { return Ui.Font(10, true); } }
        private Font BelowFont { get { return Ui.Font(9, false); } }
        private Font Large { get { return Ui.Font(13, true); } }
        private int Side { get { return Ui.Px(this, 7); } }
        private int Bar { get { return Ui.Px(this, 12); } } // room for the scroll bar

        /// <summary>Call this after changing a row.</summary>
        public void Arrange()
        {
            _width = ClientSize.Width;
            _height = 0;
            foreach (Row r in _rows)
            {
                int right = r.Opens ? Ui.Px(this, 16) : r.Right.Length > 0 ? Ui.Width(r.Right, Large) + Side : 0;
                int width = Math.Max(Ui.Px(this, 40), _width - Side - Bar - right);
                r.Lines = Ui.Wrap(r.Text, NameFont, width);
                r.BelowLines = r.Below.Length > 0 ? Ui.Wrap(r.Below, BelowFont, width) : new List<string>();
                r.Top = _height;
                r.Height = Math.Max(Ui.Px(this, 31), r.Lines.Count * Ui.Height(NameFont) + r.BelowLines.Count * Ui.Height(BelowFont) + Ui.Px(this, 7));
                _height += r.Height;
            }
            ScrollTo(_scrolled);
        }

        private void ScrollTo(int y)
        {
            _scrolled = Math.Max(0, Math.Min(y, _height - ClientSize.Height));
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_width != ClientSize.Width) Arrange(); else ScrollTo(_scrolled);
        }

        protected override void Draw(Graphics g)
        {
            int w = ClientSize.Width, h = ClientSize.Height, line = Ui.Px(this, 1);
            Ui.Fill(g, Ui.Page, 0, 0, w, h);
            foreach (Row r in _rows)
            {
                int y = r.Top - _scrolled;
                if (y >= h) break;
                if (y + r.Height <= 0) continue;
                bool on = r == _selected;
                Color ink = on ? Color.White : Ui.Ink;
                Ui.Fill(g, on ? Ui.Blue : Color.White, 0, y, w, r.Height - line);
                Ui.Fill(g, Ui.Line, 0, y + r.Height - line, w, line);
                int text = y + (r.Height - r.Lines.Count * Ui.Height(NameFont) - r.BelowLines.Count * Ui.Height(BelowFont)) / 2;
                foreach (string s in r.Lines)
                {
                    Ui.Write(g, s, NameFont, ink, Side, text);
                    text += Ui.Height(NameFont);
                }
                foreach (string s in r.BelowLines)
                {
                    Ui.Write(g, s, BelowFont, on ? Color.White : Ui.Muted, Side, text);
                    text += Ui.Height(BelowFont);
                }
                if (r.Right.Length > 0) Ui.Write(g, r.Right, Large, ink, w - Bar - Ui.Width(r.Right, Large), y + (r.Height - Ui.Height(Large)) / 2);
                if (r.Opens) DrawArrow(g, on ? Color.White : Ui.Bright, w - Bar - Ui.Px(this, 8), y + r.Height / 2);
            }
            if (_height <= h) return;
            int bar = Ui.Px(this, 5), size = BarSize;
            Ui.Fill(g, Ui.Line, w - bar, 0, bar, h);
            Ui.Fill(g, Ui.Muted, w - bar, (int)((long)_scrolled * (h - size) / (_height - h)), bar, size);
        }

        private int BarSize { get { return Math.Max(Ui.Px(this, 20), (int)((long)ClientSize.Height * ClientSize.Height / _height)); } }

        private void DrawArrow(Graphics g, Color c, int x, int y)
        {
            int a = Ui.Px(this, 6);
            using (Brush b = new SolidBrush(c)) g.FillPolygon(b, new Point[] { new Point(x, y - a), new Point(x + a, y), new Point(x, y + a) });
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _down = true;
            Capture = true;
            _downY = e.Y;
            _downScrolled = _scrolled;
            _dragging = _onBar = _height > ClientSize.Height && e.X > ClientSize.Width - Bar;
            if (_onBar) Drag(e.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_down) return;
            if (Math.Abs(e.Y - _downY) > Ui.Px(this, 8)) _dragging = true; // a finger is never quite still
            if (_dragging) Drag(e.Y);
        }

        private void Drag(int y)
        {
            int size = BarSize, free = ClientSize.Height - size;
            if (!_onBar) ScrollTo(_downScrolled + _downY - y);
            else if (free > 0) ScrollTo((int)((long)(y - size / 2) * (_height - ClientSize.Height) / free));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool tap = _down && !_dragging;
            _down = false;
            Capture = false;
            if (!tap || !Enabled || !ClientRectangle.Contains(e.X, e.Y)) return;
            foreach (Row r in _rows)
            {
                if (e.Y + _scrolled < r.Top || e.Y + _scrolled >= r.Top + r.Height) continue;
                TappedRow = r;
                if (Tapped != null) Tapped(this, EventArgs.Empty);
                return;
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            _down = false;
        }
    }
}
