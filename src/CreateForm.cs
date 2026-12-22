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
        private readonly LevelRow _category = new LevelRow("(choose a category)", "Choose", 32);
        private readonly LevelRow _location = new LevelRow("(no location)", "Choose", 32);
        private readonly TextBox _amount = new TextBox();
        private readonly Label _hint = new Label();
        private readonly Barcode _label;
        private readonly Level _locations;
        private string _goodAmount = "";

        /// <summary>Set when the form was closed with Create.</summary>
        public NewPart Result;

        /// <param name="categoryId">the category to start with, or 0</param>
        public CreateForm(Barcode label, List<Choice> categories, List<Choice> locations, int categoryId)
        {
            _label = label;
            Text = "Create part";
            ControlBox = false; // Windows Mobile's OK in the corner would close it as OK, without Create()
            _category.Level = Level.Tree(categories);
            _category.Level = _category.Level.Find(categoryId) ?? _category.Level;
            _category.Button.Click += delegate { Pick("Choose category", _category, false); };
            _locations = Level.Tree(locations);
            _location.Level = _locations;
            _location.Button.Click += delegate { Pick("Choose location", _location, true); };
            _amount.TextChanged += delegate { decimal d; if (Barcode.TryAmount(_amount.Text, out d)) _goodAmount = _amount.Text; };
            _amount.KeyPress += new KeyPressEventHandler(OnAmountKey);
            if (label.Quantity.HasValue) _amount.Text = Barcode.Format(label.Quantity.Value);

            Label name = Caption(NewPart.NameFor(label), 24);
            name.Font = new Font("Tahoma", 10F, FontStyle.Bold);
            _hint.Dock = DockStyle.Top;
            _hint.Height = Ui.Px(this, 34);

            // Docked controls stack in reverse order of adding
            Controls.Add(_hint);
            Controls.Add(_amount);
            Controls.Add(Caption("Amount, or scan a location label here:", 20));
            Controls.Add(_location);
            Controls.Add(Caption("Location:", 20));
            Controls.Add(_category);
            Controls.Add(Caption("Category:", 20));
            Controls.Add(name);
            _amount.Dock = DockStyle.Top;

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
            Load += delegate { FocusOnAmount(); Log.Memory("Create part: shown"); };
        }

        private Label Caption(string text, int height)
        {
            Label l = new Label();
            l.Text = text;
            l.Dock = DockStyle.Top;
            l.Height = Ui.Px(this, height);
            return l;
        }

        private void Pick(string title, LevelRow row, bool scan)
        {
            using (PickForm f = new PickForm(title, row.Level, row.None, scan))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    row.Level = f.Chosen;
                    Hint("Tap Create at the bottom to save.", false);
                }
            }
            FocusOnAmount();
        }

        private void FocusOnAmount()
        {
            _amount.Focus();
            _amount.SelectAll(); // so that a scan replaces it, and can be told from an amount
        }

        private void Hint(string text, bool error)
        {
            _hint.ForeColor = error ? Color.Firebrick : SystemColors.WindowText;
            _hint.Text = text;
        }

        private void OnAmountKey(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar != '\r') return;
            e.Handled = true;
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
                if (found != null) _location.Level = found;
                Hint(found != null ? "Location set." : "This location is not in Part-DB.", found == null);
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