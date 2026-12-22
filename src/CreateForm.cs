using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>
    /// Asks what a label does not say: category, location and, if missing, the amount.
    /// Only the menu creates; Enter never does, because every scan ends with one.
    /// </summary>
    public sealed class CreateForm : Form
    {
        private readonly LevelRow _category = new LevelRow("Category", "(choose a category)", "Choose", 46);
        private readonly LevelRow _location = new LevelRow("Location", "(no location)", "Choose", 46);
        private readonly TextBox _amount = new TextBox();
        private readonly Card _hint = new Card(0, 2), _name = new Card(28, 4);
        private readonly Panel _middle = new Panel();
        private readonly Barcode _label;
        private readonly Level _locations;
        private readonly Dictionary<int, string> _refusedLocations;
        private string _goodAmount = "";
        private LevelRow _marked; // the arrow keys point at it; null for the amount

        /// <summary>Set when the form was closed with Create.</summary>
        public NewPart Result;

        /// <param name="categoryId">the category to start with, or 0</param>
        /// <param name="refusedLocations">what Part-DB had against a location earlier, by ID</param>
        /// <param name="refused">what was entered before and why it was refused, or null</param>
        public CreateForm(Barcode label, List<Choice> categories, List<Choice> locations, int categoryId,
            Dictionary<int, string> refusedLocations, PartRefusedException refused)
        {
            _label = label;
            _refusedLocations = refusedLocations;
            Text = "Create part";
            ControlBox = false; // Windows Mobile's OK in the corner would close it as OK, without Create()
            _category.Level = Level.Tree(categories);
            _category.Level = _category.Level.Find(categoryId) ?? _category.Level;
            _category.Button.Click += delegate { Pick(_category); };
            _locations = Level.Tree(locations);
            _location.Level = _locations;
            _location.Button.Click += delegate { Pick(_location); };
            _amount.TextChanged += delegate { decimal d; if (Barcode.TryAmount(_amount.Text, out d)) _goodAmount = _amount.Text; };
            _amount.KeyPress += new KeyPressEventHandler(OnAmountKey);
            _amount.KeyDown += new KeyEventHandler(OnArrow);
            if (label.Quantity.HasValue) _amount.Text = Barcode.Format(label.Quantity.Value);

            _name.Clear(Tone.Title);
            _name.Add(NewPart.NameFor(label), 13, true);
            _hint.Dock = DockStyle.Fill;
            _middle.BackColor = Ui.Page;
            _middle.Dock = DockStyle.Top;
            Field amount = new Field(_amount, "Amount, or scan a location label here", 13);
            _middle.Controls.Add(amount);
            int gap = Ui.Px(this, 5);
            _middle.Height = amount.Height + 2 * gap;
            _middle.Resize += delegate { amount.Width = _middle.ClientSize.Width - 2 * gap; };
            amount.Bounds = new Rectangle(gap, gap, _middle.ClientSize.Width - 2 * gap, amount.Height);

            // Docked controls stack in reverse order of adding
            Controls.Add(_hint);
            Controls.Add(_middle);
            Controls.Add(_location);
            Controls.Add(_category);
            Controls.Add(_name);

            MainMenu menu = new MainMenu();
            MenuItem create = new MenuItem();
            create.Text = "Create";
            create.Click += delegate { Create(); };
            MenuItem cancel = new MenuItem();
            cancel.Text = "Cancel";
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            menu.MenuItems.Add(create);
            menu.MenuItems.Add(cancel);
            Menu = menu;
            Hint("Tap Create at the bottom to save.", false);
            if (refused != null) Restore(refused);
            Resize += delegate { MakeRoom(); };
            Load += delegate { MakeRoom(); FocusOnAmount(); Log.Memory("Create part: shown"); };
        }

        private void Restore(PartRefusedException refused)
        {
            NewPart p = refused.Part;
            _category.Level = _category.Level.Find(p.Category.Id) ?? _category.Level;
            if (p.Location != null) _location.Level = _locations.Find(p.Location.Id) ?? _locations;
            _amount.Text = Barcode.Format(p.Amount);
            if (refused.Category.Length > 0) _category.Note(refused.Category);
            if (refused.Location.Length > 0) _location.Note(refused.Location);
            Hint(refused.Message, true);
        }

        private void Pick(LevelRow row)
        {
            bool location = row == _location;
            Point(null);
            using (PickForm f = new PickForm(location ? "Choose location" : "Choose category", row.Level, row.None, location))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    row.Level = f.Chosen;
                    if (location) Remind();
                    Hint("Tap Create at the bottom to save.", false);
                }
            }
            FocusOnAmount();
        }

        /// <summary>Only a hint, as the location may have been changed in Part-DB since.</summary>
        private void Remind()
        {
            string why;
            Choice c = _location.Level.Choice;
            if (c != null && _refusedLocations.TryGetValue(c.Id, out why)) _location.Note("Refused before: " + why);
        }

        private void FocusOnAmount()
        {
            _amount.Focus();
            _amount.SelectAll(); // so that a scan replaces it, and can be told from an amount
        }

        private void Hint(string text, bool error)
        {
            _hint.Clear(error ? Tone.Bad : Tone.Info);
            _hint.Add(text, 10, error);
            MakeRoom();
        }

        /// <summary>Makes the letters smaller, and at last leaves out the levels above, if long names would push the hint off the screen.</summary>
        private void MakeRoom()
        {
            for (int i = 1; i <= 5; i++)
            {
                int smaller = Math.Min(i, 4);
                _category.Fit(smaller, i == 5);
                _location.Fit(smaller, i == 5);
                if (_name.Height + _category.Height + _location.Height + _middle.Height + _hint.Needed(smaller) <= ClientSize.Height) break;
            }
            _hint.Fit();
        }

        private void Point(LevelRow row)
        {
            _marked = row;
            _category.Button.Marked = row == _category;
            _location.Button.Marked = row == _location;
        }

        /// <summary>Up and Down move between category, location and amount. The amount keeps the focus, for scans.</summary>
        private void OnArrow(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) Point(_marked == null ? _location : _category);
            else if (e.KeyCode == Keys.Down) Point(_marked == _category ? _location : null);
            else if (e.KeyCode == Keys.Right && _marked != null) Pick(_marked);
            else return;
            e.Handled = true;
        }

        private void OnAmountKey(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar != '\r') { Point(null); return; } // typing, or a scan, is for the amount
            e.Handled = true;
            if (_marked != null) { Pick(_marked); return; }
            Entered(_amount.Text);
        }

        /// <summary>Enter was typed, by hand or at the end of a scan.</summary>
        public void Entered(string text)
        {
            decimal d;
            Barcode b = Barcode.Parse(text);
            if (b.Kind == BarcodeKind.Location)
            {
                Level found = _locations.Find(b.Id);
                if (found != null) { _location.Level = found; Remind(); }
                Hint(found != null ? "Location set." : PickForm.NotListed, found == null);
            }
            else if (Barcode.TryAmount(text, out d)) Hint("Tap Create to save.", false);
            else Hint("Not a location label or an amount.", true);
            _amount.Text = _goodAmount;
            FocusOnAmount();
        }

        private void Create()
        {
            Log.Write("Create part: Create tapped");
            decimal amount;
            Choice category = _category.Level.Choice;
            if (category == null) { Hint("Choose a category.", true); return; }
            if (!Barcode.TryAmount(_amount.Text, out amount))
            {
                Hint("Enter the amount as plain digits, like 25 or 1.5", true);
                FocusOnAmount();
                return;
            }
            Result = new NewPart();
            Result.Label = _label;
            Result.Category = category;
            Result.Location = _location.Level.Choice;
            Result.Amount = amount;
            DialogResult = DialogResult.OK;
        }
    }
}