using System;
using System.Drawing;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>
    /// Chooses a category or location one level at a time. A tap opens a level or marks an entry
    /// that has none below it. The top line always shows what the Choose menu would take.
    /// </summary>
    public sealed class PickForm : Form
    {
        /// <summary>Said of a scanned location. The lists can be a day old, so it may just be new.</summary>
        public const string NotListed = "Location not in the list. If it is new: main screen, Menu > Refresh lists.";

        private readonly LevelRow _at;
        private readonly ListView _list = new ListView();
        private readonly TextBox _keys = new TextBox(); // out of sight, holds the focus so that scans do not reach the list
        private readonly Timer _tapped = new Timer();
        private readonly bool _scan;
        private Level _level; // the one whose children are listed
        private string _typed = "";
        private ListViewItem _marked;
        private bool _filling;

        public Level Chosen { get { return _at.Level; } }

        /// <param name="start">the current choice, or the top of the tree</param>
        /// <param name="none">what to call the top of the tree</param>
        /// <param name="scan">whether these are locations, whose labels can be scanned</param>
        public PickForm(string title, Level start, string none, bool scan)
        {
            Text = title;
            ControlBox = false; // Windows Mobile's OK in the corner would choose
            _scan = scan;
            _at = new LevelRow(none, "Up", 60); // four lines, so that a tap seldom moves the list
            _at.Button.Click += delegate { Open(_level.Parent, _level); };

            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HeaderStyle = ColumnHeaderStyle.None;
            _list.Font = new Font("Tahoma", 10F, FontStyle.Regular);
            _list.Dock = DockStyle.Fill;
            _list.Columns.Add(new ColumnHeader());
            _list.Columns.Add(new ColumnHeader());
            // The rows get as high as the images, so an empty one makes them fit a finger
            ImageList rows = new ImageList();
            rows.ImageSize = new Size(1, Ui.Px(this, 28));
            Bitmap empty = new Bitmap(rows.ImageSize.Width, rows.ImageSize.Height);
            using (Graphics g = Graphics.FromImage(empty)) g.Clear(SystemColors.Window);
            rows.Images.Add(empty);
            _list.SmallImageList = rows;
            _list.SelectedIndexChanged += delegate { Tapped(); };
            _list.Resize += delegate { SizeColumns(); };

            _keys.Bounds = new Rectangle(-100, 0, 50, 20);
            _keys.KeyPress += new KeyPressEventHandler(OnKey);
            _list.KeyPress += new KeyPressEventHandler(OnKey);

            // The list cannot be filled again, or lose the focus, while it is still handling the tap
            _tapped.Interval = 1;
            _tapped.Tick += delegate
            {
                _tapped.Enabled = false;
                if (_at.Level != _level && _at.Level.Children.Count > 0) Open(_at.Level, null); else _keys.Focus();
            };
            Closed += delegate { _tapped.Enabled = false; };

            Controls.Add(_keys); // first, so that it starts with the focus
            Controls.Add(_list);
            Controls.Add(_at);

            MainMenu menu = new MainMenu();
            MenuItem choose = new MenuItem();
            choose.Text = "Choose";
            choose.Click += delegate { Choose(); };
            MenuItem cancel = new MenuItem();
            cancel.Text = "Cancel";
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            menu.MenuItems.Add(choose);
            menu.MenuItems.Add(cancel);
            Menu = menu;
            Load += delegate { SizeColumns(); GoTo(start); };
        }

        private void SizeColumns()
        {
            int arrow = Ui.Px(this, 24);
            _list.Columns[1].Width = arrow;
            _list.Columns[0].Width = _list.ClientSize.Width - arrow - Ui.Px(this, 20); // leave room for the scroll bar
        }

        private void GoTo(Level l)
        {
            if (l.Children.Count > 0 || l.Parent == null) Open(l, null);
            else
            {
                Open(l.Parent, l);
            }
        }

        /// <summary>Lists what is in a level, scrolled to one entry, which is marked if it has none below it.</summary>
        private void Open(Level level, Level show)
        {
            _filling = true;
            _level = level;
            _at.Level = level;
            _list.BeginUpdate();
            _list.Items.Clear();
            _marked = null;
            foreach (Level l in level.Children)
            {
                ListViewItem item = new ListViewItem(l.Name);
                item.SubItems.Add(l.Children.Count > 0 ? ">" : "");
                item.Tag = l;
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            int i = show == null ? -1 : level.Children.IndexOf(show);
            if (i >= 0)
            {
                _list.EnsureVisible(i);
                if (show.Children.Count == 0) Mark(_list.Items[i]);
            }
            _keys.Focus();
            _at.Button.Enabled = level.Parent != null;
            _filling = false;
        }

        private void Tapped()
        {
            if (_filling) return;
            Mark(_list.SelectedIndices.Count == 0 ? null : _list.Items[_list.SelectedIndices[0]]);
            _tapped.Enabled = true;
        }

        /// <summary>Shows what would be chosen: an entry, or with null the level itself.</summary>
        private void Mark(ListViewItem item)
        {
            if (_marked != null) _marked.BackColor = SystemColors.Window;
            _marked = item;
            if (item != null) item.BackColor = Color.LightBlue; // the selection is not visible without the focus
            _at.Level = item == null ? _level : (Level)item.Tag;
        }

        /// <summary>Takes a scanned location label, and keeps all other typing from doing anything.</summary>
        private void OnKey(object sender, KeyPressEventArgs e)
        {
            e.Handled = true;
            if (e.KeyChar != '\r') { _typed += e.KeyChar; return; }
            Barcode b = Barcode.Parse(_typed);
            _typed = "";
            if (!_scan || b.Kind != BarcodeKind.Location) return;
            Level l = _at.Level;
            while (l.Parent != null) l = l.Parent;
            l = l.Find(b.Id);
            if (l != null) GoTo(l); else _at.Note(NotListed);
        }

        private void Choose()
        {
            if (_at.Level.Parent != null && _at.Level.Choice == null) _at.Note("Cannot be chosen, only opened.");
            else DialogResult = DialogResult.OK;
        }
    }

    /// <summary>The full path of a level, wrapped and as high as that needs, with a button at its right.</summary>
    public sealed class LevelRow : Panel
    {
        public readonly Button Button = new Button();
        public readonly string None;
        private readonly Label _path = new Label();
        private readonly int _minHeight;
        private Level _level;

        public LevelRow(string none, string button, int minHeight)
        {
            None = none;
            _minHeight = Ui.Px(this, minHeight);
            Dock = DockStyle.Top;
            Button.Text = button;
            Button.Dock = DockStyle.Right;
            Button.Width = Ui.Px(this, 56);
            _path.Dock = DockStyle.Fill;
            _path.Font = new Font("Tahoma", 9F, FontStyle.Bold);
            Controls.Add(_path);
            Controls.Add(Button);
        }

        public Level Level
        {
            get { return _level; }
            set { _level = value; Say("", false); }
        }

        /// <summary>Adds an error below the path, until the level is set again.</summary>
        public void Note(string error) { Say("\n" + error, true); }

        private void Say(string note, bool error)
        {
            _path.ForeColor = error ? Color.Firebrick : SystemColors.WindowText;
            _path.Text = (_level.Parent == null ? None : _level.Path) + note;
            Fit();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Fit();
        }

        private void Fit()
        {
            int width = ClientSize.Width - Button.Width - Ui.Px(this, 6);
            float height = 0;
            using (Graphics g = CreateGraphics())
            {
                float line = g.MeasureString("Xg", _path.Font).Height;
                foreach (string part in _path.Text.Split('\n'))
                {
                    height += line;
                    string row = "";
                    foreach (string word in part.Split(' '))
                    {
                        if (row.Length > 0 && g.MeasureString(row + word, _path.Font).Width > width)
                        {
                            height += line;
                            row = "";
                        }
                        row += word + " ";
                    }
                }
            }
            int h = Math.Max(_minHeight, (int)height + Ui.Px(this, 2));
            if (Height != h) Height = h;
        }
    }
}
