using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PartDbScanner
{
    public sealed class SettingsForm : Form
    {
        private readonly TextBox _url = new TextBox();
        private readonly TextBox _token = new TextBox();
        private readonly Settings _settings;

        public SettingsForm(Settings settings)
        {
            _settings = settings;
            Text = "Settings";
            ControlBox = false; // Windows Mobile's OK in the corner would close it without saving
            _url.Text = settings.Url.Length > 0 ? settings.Url : "https://";
            _token.Text = settings.Token;

            // Docked controls stack in reverse order of adding
            Controls.Add(_token);
            Controls.Add(Caption("API token (Edit scope), or scan a setup code:"));
            Controls.Add(_url);
            Controls.Add(Caption("Part-DB address:"));
            _url.Dock = DockStyle.Top;
            _token.Dock = DockStyle.Top;

            MainMenu menu = new MainMenu();
            MenuItem save = new MenuItem();
            save.Text = "Save";
            save.Click += new EventHandler(OnSave);
            MenuItem cancel = new MenuItem();
            cancel.Text = "Cancel";
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            menu.MenuItems.Add(save);
            menu.MenuItems.Add(cancel);
            Menu = menu;
        }

        private Label Caption(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Dock = DockStyle.Top;
            l.Height = Ui.Px(this, 20);
            return l;
        }

        private void OnSave(object sender, EventArgs e)
        {
            // A setup code scanned into either field fills in both
            Settings code = Settings.FromSetupCode(_token.Text) ?? Settings.FromSetupCode(_url.Text);
            if (code != null)
            {
                _url.Text = code.Url;
                _token.Text = code.Token;
            }
            try
            {
                new PartDbClient(_url.Text, _token.Text, Settings.RootsFile); // validates the address
                _settings.Url = _url.Text.Trim();
                _settings.Token = _token.Text.Trim();
                _settings.Save();
                DialogResult = DialogResult.OK;
            }
            catch (PartDbException ex) { MessageBox.Show(ex.Message, "Settings"); }
            catch (IOException ex) { MessageBox.Show("Could not save: " + ex.Message, "Settings"); }
            catch (UnauthorizedAccessException ex) { MessageBox.Show("Could not save: " + ex.Message, "Settings"); }
        }
    }

    public static class Ui
    {
        /// <summary>Converts 96-dpi units to pixels; the Dolphin's VGA screen is 192 dpi.</summary>
        public static int Px(Control c, int units)
        {
            using (Graphics g = c.CreateGraphics()) return (int)(units * g.DpiX / 96f);
        }
    }
}
