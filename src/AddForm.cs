using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>
    /// Asks whether to add the part of a supplier label that is not in Part-DB.
    /// Only a tap or the menu answers. A scan closes it as No and is kept for the main screen.
    /// </summary>
    public sealed class AddForm : Form
    {
        private readonly TextBox _keys = new TextBox(); // out of sight, the only control that can have the focus
        private readonly TypedScan _typed = new TypedScan();

        /// <summary>The next label, if one was scanned instead of an answer.</summary>
        public string Scanned = "";

        public AddForm(Barcode label)
        {
            Text = "Add part?";
            ControlBox = false; // Windows Mobile's OK in the corner would close it as OK
            _keys.Bounds = new Rectangle(-100, 0, 50, 20);
            _keys.KeyPress += new KeyPressEventHandler(OnKey);

            Label question = new Label();
            question.Text = Question(label);
            question.Font = new Font("Tahoma", 10F, FontStyle.Bold);
            question.Dock = DockStyle.Fill;

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = Ui.Px(this, 64);
            TapButton yes = new TapButton("Yes"), no = new TapButton("No");
            yes.Click += delegate { DialogResult = DialogResult.Yes; };
            no.Click += delegate { DialogResult = DialogResult.No; };
            yes.Dock = DockStyle.Left;
            no.Dock = DockStyle.Fill;
            bottom.Controls.Add(no);
            bottom.Controls.Add(yes);
            bottom.Resize += delegate { yes.Width = bottom.ClientSize.Width / 2; };

            Controls.Add(_keys);
            Controls.Add(question);
            Controls.Add(bottom);

            MainMenu menu = new MainMenu();
            MenuItem add = new MenuItem();
            add.Text = "Yes";
            add.Click += delegate { DialogResult = DialogResult.Yes; };
            MenuItem leave = new MenuItem();
            leave.Text = "No";
            leave.Click += delegate { DialogResult = DialogResult.No; };
            menu.MenuItems.Add(add);
            menu.MenuItems.Add(leave);
            Menu = menu;
            Load += delegate { yes.Width = bottom.ClientSize.Width / 2; _keys.Focus(); };
        }

        public static string Question(Barcode label)
        {
            return "Not in Part-DB:\n" + NewPart.NameFor(label)
                + (label.Quantity.HasValue ? "\nQuantity " + Barcode.Format(label.Quantity.Value) : "") + "\n\nAdd it?";
        }

        private void OnKey(object sender, KeyPressEventArgs e)
        {
            e.Handled = true;
            string scan = _typed.Add(e.KeyChar, Environment.TickCount);
            if (scan == null) return;
            Scanned = scan;
            DialogResult = DialogResult.No;
        }
    }

    /// <summary>Collects a scan that is typed where it cannot be seen.</summary>
    public sealed class TypedScan
    {
        private const int PauseMs = 2000; // a scan has no such gap, so what came before it was a stray key
        private readonly StringBuilder _text = new StringBuilder();
        private int _last;

        /// <summary>Returns the text when Enter ends it, otherwise null. Enter alone is ignored.</summary>
        public string Add(char c, int tickCount)
        {
            if (unchecked(tickCount - _last) > PauseMs) _text.Length = 0;
            _last = tickCount;
            if (c != '\r')
            {
                char standIn = Barcode.StandIn(c);
                if (standIn != '\0') _text.Append(standIn);
                else if (c >= ' ') _text.Append(c);
                return null;
            }
            string scan = _text.ToString();
            _text.Length = 0;
            return scan.Trim().Length == 0 ? null : scan;
        }
    }

    /// <summary>A button that never takes the focus, so that no key can press it.</summary>
    public sealed class TapButton : Panel
    {
        public TapButton(string text)
        {
            Text = text;
            Font = new Font("Tahoma", 12F, FontStyle.Bold);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int gap = Ui.Px(this, 4);
            Rectangle r = new Rectangle(gap, gap, ClientSize.Width - 2 * gap, ClientSize.Height - 2 * gap);
            using (Brush back = new SolidBrush(SystemColors.Control)) e.Graphics.FillRectangle(back, r);
            using (Pen edge = new Pen(SystemColors.ControlText)) e.Graphics.DrawRectangle(edge, r);
            using (Brush ink = new SolidBrush(SystemColors.ControlText))
            {
                SizeF size = e.Graphics.MeasureString(Text, Font);
                e.Graphics.DrawString(Text, Font, ink, (ClientSize.Width - size.Width) / 2, (ClientSize.Height - size.Height) / 2);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }
    }
}
