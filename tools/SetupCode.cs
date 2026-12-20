using System;
using System.Drawing;
using System.Windows.Forms;

namespace PartDbSetup
{
    /// <summary>
    /// Shows a setup code for the Dolphin on the PC's screen: "PARTDB-SETUP address token"
    /// as a QR code. Nothing is saved and nothing is sent anywhere.
    /// </summary>
    public sealed class SetupForm : Form
    {
        private readonly TextBox _url = new TextBox();
        private readonly TextBox _token = new TextBox();
        private readonly Label _status = new Label();
        private readonly PictureBox _picture = new PictureBox();
        private QrCode _code;

        public SetupForm()
        {
            Text = "Part-DB scanner setup code";
            Font = new Font("Segoe UI", 10F);
            ClientSize = new Size(520, 720);
            StartPosition = FormStartPosition.CenterScreen;

            _url.Text = "https://";
            _token.UseSystemPasswordChar = true;
            _url.Dock = _token.Dock = DockStyle.Top;
            _url.TextChanged += delegate { Redraw(); };
            _token.TextChanged += delegate { Redraw(); };
            _status.Dock = DockStyle.Top;
            _status.Height = 64;
            _status.Padding = new Padding(0, 6, 0, 0);
            _picture.Dock = DockStyle.Fill;
            _picture.BackColor = Color.White;
            _picture.Paint += new PaintEventHandler(OnPaintCode);
            _picture.Resize += delegate { _picture.Invalidate(); };

            // Docked controls stack in reverse order of adding
            Controls.Add(_picture);
            Controls.Add(_status);
            Controls.Add(_token);
            Controls.Add(Caption("API token (paste it from Part-DB):"));
            Controls.Add(_url);
            Controls.Add(Caption("Part-DB address, without /api:"));
            Padding = new Padding(10);
            Redraw();
        }

        private static Label Caption(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Dock = DockStyle.Top;
            l.Height = 26;
            l.TextAlign = ContentAlignment.BottomLeft;
            return l;
        }

        private void Redraw()
        {
            _code = null;
            string url = _url.Text.Trim(), token = _token.Text.Trim();
            bool http = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
            if (!(http || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) || url.Length <= 8 || url.Contains(" "))
                Say("Enter the Part-DB address, starting with https://", false);
            else if (token.Length == 0)
                Say("Paste the API token.", false);
            else if (token.Contains(" "))
                Say("The token cannot contain spaces.", true);
            else
            {
                try
                {
                    _code = QrCode.Encode("PARTDB-SETUP " + url + " " + token);
                    Say("Scan this on the Dolphin's main screen and tap Yes. Then close this window."
                        + (http ? "\nhttp:// sends the token unencrypted." : ""), http);
                }
                catch (ArgumentException ex) { Say(ex.Message, true); }
            }
            _picture.Invalidate();
        }

        private void Say(string text, bool warning)
        {
            _status.Text = text;
            _status.ForeColor = warning ? Color.Firebrick : SystemColors.ControlText;
        }

        private void OnPaintCode(object sender, PaintEventArgs e)
        {
            if (_code == null) return;
            int modules = _code.Size + 8; // 4 light modules around the code
            int scale = Math.Min(_picture.ClientSize.Width, _picture.ClientSize.Height) / modules;
            if (scale < 1) return;
            int left = (_picture.ClientSize.Width - _code.Size * scale) / 2;
            int top = (_picture.ClientSize.Height - _code.Size * scale) / 2;
            for (int y = 0; y < _code.Size; y++)
                for (int x = 0; x < _code.Size; x++)
                    if (_code.Dark(x, y)) e.Graphics.FillRectangle(Brushes.Black, left + x * scale, top + y * scale, scale, scale);
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.Run(new SetupForm());
        }
    }
}
