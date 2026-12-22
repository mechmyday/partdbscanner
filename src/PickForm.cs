using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>
    /// Chooses a category or location one level at a time. A tap opens a level or marks an entry
    /// that has none below it. The top line always shows what the Choose menu would take.
    /// Up and Down mark an entry too, Right opens it, Left goes back, and Enter opens or chooses it.
    /// </summary>
    public sealed class PickForm : Form
    {
        /// <summary>Said of a scanned location. The lists can be a day old, so it may just be new.</summary>
        public const string NotListed = "Location not in the list. If it is new: main screen, Menu > Refresh lists.";

        private readonly LevelRow _at;
        private readonly RowList _list = new RowList();
        private readonly TextBox _keys = new TextBox(); // out of sight, holds the focus and takes the scans
        private readonly bool _scan;
        private Level _level; // the one whose children are listed
        private string _typed = "";
        private bool _byKeys; // the arrows marked an entry, so Enter may take it

        public Level Chosen { get { return _at.Level; } }

        /// <param name="start">the current choice, or the top of the tree</param>
        /// <param name="none">what to call the top of the tree</param>
        /// <param name="scan">whether these are locations, whose labels can be scanned</param>
        public PickForm(string title, Level start, string none, bool scan)
        {
            Text = title;
            ControlBox = false; // Windows Mobile's OK in the corner would choose
            _scan = scan;
            _at = new LevelRow("Selected", none, "Up", 62); // room for a long path, so that a tap seldom moves the list
            _at.Button.Click += delegate { Open(_level.Parent, _level); };

            _list.Tapped += delegate { Tapped((Level)_list.TappedRow.Tag); };

            _keys.Bounds = new Rectangle(-100, 0, 50, 20);
            _keys.KeyPress += new KeyPressEventHandler(OnKey);
            _keys.KeyDown += new KeyEventHandler(OnArrow);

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
            Load += delegate { GoTo(start); };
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
            _level = level;
            _byKeys = false;
            _at.Level = level;
            _at.Button.Enabled = level.Parent != null;
            List<Row> rows = new List<Row>();
            foreach (Level l in level.Children)
            {
                Row row = new Row();
                row.Text = l.Name;
                row.Opens = l.Children.Count > 0;
                row.Tag = l;
                rows.Add(row);
            }
            _list.Show(rows);
            int i = show == null ? -1 : level.Children.IndexOf(show);
            if (i >= 0)
            {
                if (show.Children.Count == 0) Mark(rows[i]);
                _list.EnsureVisible(rows[i]);
            }
            _keys.Focus();
        }

        private void Tapped(Level l)
        {
            if (l.Children.Count > 0) Open(l, null);
            else
            {
                Mark(_list.TappedRow);
                _keys.Focus();
            }
        }

        /// <summary>Shows the entry that would be chosen.</summary>
        private void Mark(Row row)
        {
            _byKeys = false;
            _list.Selected = row;
            _at.Level = (Level)row.Tag;
        }

        private void MarkByKey(Row row)
        {
            if (row == null) return;
            Mark(row);
            _list.EnsureVisible(row);
            _byKeys = true;
        }

        private void OnArrow(object sender, KeyEventArgs e)
        {
            Row row = _list.Selected;
            switch (e.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                    MarkByKey(_list.Next(e.KeyCode));
                    break;
                case Keys.Right:
                    if (row != null && row.Opens) Open((Level)row.Tag, null);
                    break;
                case Keys.Left:
                    if (_level.Parent == null) break;
                    Level from = _level;
                    Open(from.Parent, from);
                    MarkByKey(_list.Rows[_level.Children.IndexOf(from)]);
                    break;
                default: return;
            }
            e.Handled = true;
        }

        /// <summary>Takes a scanned location label, and keeps all other typing from doing anything.</summary>
        private void OnKey(object sender, KeyPressEventArgs e)
        {
            e.Handled = true;
            if (e.KeyChar != '\r') { _typed += e.KeyChar; return; }
            if (_typed.Length == 0) // not the end of a scan
            {
                if (!_byKeys) return;
                if (_list.Selected.Opens) Open((Level)_list.Selected.Tag, null); else Choose();
                return;
            }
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
    public sealed class LevelRow : Card
    {
        public readonly TapButton Button;
        public readonly string None;
        private readonly string _caption;
        private Level _level;
        private string _note = "";
        private bool _brief;

        public LevelRow(string caption, string none, string button, int minHeight) : base(minHeight, 2)
        {
            _caption = caption;
            None = none;
            Button = new TapButton(button, Ui.Pale, Ui.Blue);
            Reserved = Ui.Px(this, 70);
            Controls.Add(Button);
            PlaceButton();
        }

        public Level Level
        {
            get { return _level; }
            set { _level = value; Note(""); }
        }

        /// <summary>Adds an error below the path, until the level is set again.</summary>
        public void Note(string error)
        {
            _note = error;
            Write();
        }

        /// <param name="shrink">how many points smaller the letters may get</param>
        /// <param name="brief">whether to leave out the levels above</param>
        public void Fit(int shrink, bool brief)
        {
            Shrink = shrink;
            _brief = brief;
            Write();
        }

        private void Write()
        {
            string way, end;
            Ui.SplitPath(_level.Parent == null ? None : _level.Path, out way, out end);
            Clear(Tone.Info);
            Add(way.Length > 0 && !_brief ? _caption + ": " + way + PartDbScanner.Level.Arrow : _caption, 9, false);
            Add(end, 12, true);
            if (_note.Length > 0) AddNote(_note);
            Fit();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Button != null) PlaceButton();
        }

        private void PlaceButton()
        {
            int gap = Ui.Px(this, 5);
            Button.Bounds = new Rectangle(ClientSize.Width - Reserved + gap, gap, Reserved - 2 * gap, ClientSize.Height - 2 * gap);
        }
    }
}
