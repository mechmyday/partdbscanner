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

            Card question = new Card(0, 6);
            string[] text = Question(label).Split('\n'); // the second line is the part number
            for (int i = 0; i < text.Length; i++) question.Add(text[i], i == 1 ? 16 : 11, i > 0);
            question.Dock = DockStyle.Fill;

            Panel bottom = new Panel();
            bottom.BackColor = Color.White;
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = Ui.Px(this, 64);
            TapButton yes = new TapButton("Yes", Ui.Green, Color.White), no = new TapButton("No", Ui.Pale, Ui.Ink);
            yes.Click += delegate { DialogResult = DialogResult.Yes; };
            no.Click += delegate { DialogResult = DialogResult.No; };
            bottom.Controls.Add(no);
            bottom.Controls.Add(yes);
            int gap = Ui.Px(this, 6);
            EventHandler layOut = delegate
            {
                int w = (bottom.ClientSize.Width - 3 * gap) / 2, h = bottom.ClientSize.Height - 2 * gap;
                yes.Bounds = new Rectangle(gap, gap, w, h);
                no.Bounds = new Rectangle(2 * gap + w, gap, w, h);
            };
            bottom.Resize += layOut;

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
            Load += delegate { layOut(null, null); question.Fit(); _keys.Focus(); };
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
}
