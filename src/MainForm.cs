using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PartDbScanner
{
    /// <summary>
    /// The scanner "types" into whichever field has the focus and ends with Enter.
    /// Two rules keep a stray scan from changing stock: Enter never saves anything,
    /// and no button keeps the focus (Enter would press it).
    /// </summary>
    public sealed class MainForm : Form
    {
        private delegate object Work();
        private delegate void Done(object result);

        private readonly TextBox _scan = new TextBox();
        private readonly Panel _top = new Panel();
        private readonly Button _clear = new Button();
        private readonly Label _status = new Label();
        private readonly ListView _list = new ListView();
        private readonly Panel _bottom = new Panel();
        private readonly TextBox _amount = new TextBox();
        private readonly Button[] _buttons = new Button[3];
        private readonly MenuItem _find = new MenuItem();
        private readonly MenuItem _menu = new MenuItem();
        private readonly MenuItem _create = new MenuItem();

        private Settings _settings = new Settings();
        private PartDbClient _client; // kept, so that its connection can be used again
        private Barcode _unknown; // the supplier label that was not found, if it was the last scan
        private PartRefusedException _refused; // the last try to create it, if Part-DB refused that
        private AddForm _asking; // open now
        private int _categoryId; // chosen last, as the next one is often the same
        private bool _busy;
        private bool _filling;
        private bool _closed;

        public MainForm()
        {
            Text = "Part-DB";

            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            AddColumn("Part", HorizontalAlignment.Left);
            AddColumn("Location", HorizontalAlignment.Left);
            AddColumn("Qty", HorizontalAlignment.Right);
            _list.Dock = DockStyle.Fill;
            _list.SelectedIndexChanged += delegate { if (!_filling && Selected() != null) FocusOn(_amount); };

            _status.Dock = DockStyle.Top;
            _status.Height = Ui.Px(this, 46);
            _status.Font = new Font("Tahoma", 10F, FontStyle.Bold);

            // The scan line, with X at its end to clear it
            _top.Dock = DockStyle.Top;
            _top.Height = _scan.Height;
            _scan.Dock = DockStyle.Fill;
            _scan.KeyPress += new KeyPressEventHandler(OnScanKey);
            _clear.Text = "X";
            _clear.Dock = DockStyle.Right;
            _clear.Width = Ui.Px(this, 24);
            _clear.Click += delegate { _scan.Text = ""; FocusOn(_scan); };
            _top.Controls.Add(_scan);
            _top.Controls.Add(_clear);

            _bottom.Dock = DockStyle.Bottom;
            _bottom.Height = Ui.Px(this, 38);
            _amount.KeyPress += new KeyPressEventHandler(OnAmountKey);
            _bottom.Controls.Add(_amount);
            AddButton(0, "Count", StockAction.Count);
            AddButton(1, "Add", StockAction.Add);
            AddButton(2, "Take", StockAction.Take);
            _bottom.Resize += delegate { LayoutBottom(); };

            Controls.Add(_list);
            Controls.Add(_bottom);
            Controls.Add(_status);
            Controls.Add(_top);

            MainMenu main = new MainMenu();
            _find.Text = "Find";
            _find.Click += delegate { LookUp(_scan.Text); };
            _menu.Text = "Menu";
            _create.Text = "Create part";
            _create.Enabled = false;
            _create.Click += delegate { AskNewPart(); };
            _menu.MenuItems.Add(_create);
            AddMenu("Test connection", delegate { TestConnection(); });
            AddMenu("Refresh lists", delegate
            {
                Run("Loading categories and locations...", delegate { return Client().RefreshLists(); }, delegate(object o) { Say((string)o, false); });
            });
            AddMenu("Settings", delegate { EditSettings(); });
            AddMenu("Where is the log?", delegate { MessageBox.Show(Settings.LogFile, "Log file"); });
            AddMenu("Exit", delegate { Close(); });
            main.MenuItems.Add(_find);
            main.MenuItems.Add(_menu);
            Menu = main;

            _list.Resize += delegate { SizeColumns(); };
            Closed += delegate { _closed = true; };
            Load += delegate { Start(); };
        }

        private void Start()
        {
            LayoutBottom();
            SizeColumns();
            try { _settings = Settings.Load(); }
            catch (Exception ex)
            {
                Log.Error("settings.txt", ex);
                MessageBox.Show("Cannot read settings.txt: " + ex.Message, Text);
            }
            Say(_settings.Complete ? "Scan a lot, part, location or supplier label." : "Open Menu > Settings first.", false);
            FocusOn(_scan);
            try { if (_settings.Complete) Client().Prepare(); }
            catch (PartDbException) { } // a wrong address, shown at the first scan
        }

        // ---------------------------------------------------------------- layout

        private void AddColumn(string title, HorizontalAlignment align)
        {
            ColumnHeader h = new ColumnHeader();
            h.Text = title;
            h.TextAlign = align;
            _list.Columns.Add(h);
        }

        private void AddMenu(string text, EventHandler onClick)
        {
            MenuItem m = new MenuItem();
            m.Text = text;
            m.Click += onClick;
            _menu.MenuItems.Add(m);
        }

        private void AddButton(int i, string text, StockAction action)
        {
            Button b = new Button();
            b.Text = text;
            b.Click += delegate { Change(action); };
            _buttons[i] = b;
            _bottom.Controls.Add(b);
        }

        private void LayoutBottom()
        {
            int gap = Ui.Px(this, 3);
            int w = (_bottom.ClientSize.Width - 5 * gap) / 4;
            int h = _bottom.ClientSize.Height - 2 * gap;
            _amount.Bounds = new Rectangle(gap, gap + (h - _amount.Height) / 2, w, _amount.Height);
            for (int i = 0; i < 3; i++) _buttons[i].Bounds = new Rectangle(gap + (i + 1) * (w + gap), gap, w, h);
        }

        private void SizeColumns()
        {
            int w = _list.ClientSize.Width - Ui.Px(this, 16); // leave room for the scroll bar
            _list.Columns[0].Width = w * 42 / 100;
            _list.Columns[1].Width = w * 36 / 100;
            _list.Columns[2].Width = w * 22 / 100;
        }

        private static void FocusOn(TextBox t)
        {
            t.Focus();
            t.SelectAll(); // so that the next scan replaces what is there
        }

        private void Say(string text, bool error)
        {
            _status.ForeColor = error ? Color.Firebrick : SystemColors.WindowText;
            _status.Text = text;
        }

        // ---------------------------------------------------------------- input

        private static void KeepSeparators(TextBox t, KeyPressEventArgs e)
        {
            char c = Barcode.StandIn(e.KeyChar);
            if (c == '\0') return;
            t.SelectedText = c.ToString();
            e.Handled = true;
        }

        private void OnScanKey(object sender, KeyPressEventArgs e)
        {
            KeepSeparators(_scan, e);
            if (e.KeyChar != '\r') return;
            e.Handled = true;
            LookUp(_scan.Text);
        }

        private void OnAmountKey(object sender, KeyPressEventArgs e)
        {
            KeepSeparators(_amount, e);
            if (e.KeyChar != '\r') return;
            e.Handled = true;
            decimal qty;
            string text = _amount.Text;
            if (text.Trim().Length == 0) return;
            if (text.Trim().Length <= 6 && Barcode.TryAmount(text, out qty))
            {
                Say("Tap Count, Add or Take to save " + Barcode.Format(qty) + ".", false);
                return;
            }
            // Too long or not a number: the user scanned the next label
            _amount.Text = "";
            _scan.Text = text;
            LookUp(text);
        }

        // ---------------------------------------------------------------- actions

        private void LookUp(string code)
        {
            if (_busy || code.Trim().Length == 0) return;
            if (_asking != null) _asking.DialogResult = DialogResult.No; // scanned here while the question was opening
            SetUnknown(null);
            Settings setup = Settings.FromSetupCode(code);
            if (setup != null) { UseSetupCode(setup); return; }
            if (code.Trim().StartsWith(Settings.SetupPrefix, StringComparison.OrdinalIgnoreCase))
            {
                // Never look it up: that would send the token in it to the server
                _scan.Text = "";
                Log.Write("Unreadable setup code");
                Say("This setup code is not valid. Make a new one.", true);
                return;
            }
            // Clear at once, so that a failed lookup cannot leave the old part selected
            _list.Items.Clear();
            _amount.Text = "";
            Run("Looking up...", delegate { return Client().Lookup(code); }, delegate(object o) { Show((LookupResult)o); });
        }

        private void Show(LookupResult r)
        {
            _filling = true;
            foreach (StockRow row in r.Rows)
            {
                ListViewItem item = new ListViewItem(row.PartName);
                item.SubItems.Add(row.Location);
                item.SubItems.Add(QtyText(row));
                item.Tag = row;
                _list.Items.Add(item);
            }
            if (r.Rows.Count == 1) _list.Items[0].Selected = true;
            _filling = false;

            string hint = r.Rows.Count == 1 ? "\n" + r.Rows[0].Location + "   Qty " + QtyText(r.Rows[0])
                : r.Rows.Count > 1 ? "\nTap a line to choose a lot." : "";
            Say(r.Title + hint, false);
            if (r.Quantity.HasValue) _amount.Text = Barcode.Format(r.Quantity.Value);
            FocusOn(r.Rows.Count == 1 ? _amount : _scan);
        }

        private static string QtyText(StockRow row)
        {
            if (row.LotId == 0) return "-";
            return row.AmountUnknown ? "?" : Barcode.Format(row.Amount);
        }

        private ListViewItem Selected()
        {
            return _list.SelectedIndices.Count == 0 ? null : _list.Items[_list.SelectedIndices[0]];
        }

        private void Change(StockAction action)
        {
            if (_busy) return;
            ListViewItem item = Selected();
            if (item == null)
            {
                Say("Scan something or tap a line first.", true);
                FocusOn(_scan);
                return;
            }
            StockRow row = (StockRow)item.Tag;
            if (row.LotId == 0)
            {
                Say("This part has no lot yet. Create one in Part-DB.", true);
                FocusOn(_scan);
                return;
            }
            decimal qty;
            if (!Barcode.TryAmount(_amount.Text, out qty))
            {
                Say("Enter the amount as plain digits, like 25 or 1.5", true);
                FocusOn(_amount);
                return;
            }
            Run("Saving...",
                delegate { return Client().ChangeStock(row.LotId, action, qty); },
                delegate(object o)
                {
                    StockRow saved = (StockRow)o;
                    item.Tag = saved;
                    item.SubItems[2].Text = QtyText(saved);
                    _amount.Text = "";
                    Say("Saved: " + saved.PartName + "\nQty now " + QtyText(saved), false);
                    FocusOn(_scan);
                });
        }

        private void SetUnknown(Barcode label)
        {
            _unknown = label;
            _refused = null;
            _create.Enabled = label != null;
        }

        /// <summary>Runs something that opens a form, after the thread whose result led to it has ended.</summary>
        private void Later(EventHandler action)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 1;
            t.Tick += delegate
            {
                t.Enabled = false;
                t.Dispose();
                if (!_busy && !_closed) action(null, null);
            };
            t.Enabled = true;
        }

        /// <param name="before">what the scan line showed when the label was not found</param>
        private void AskToAdd(Barcode label, string before)
        {
            if (_unknown != label || _scan.Text != before) return; // the next scan has started
            DialogResult answer;
            string next;
            using (_asking = new AddForm(label))
            {
                answer = _asking.ShowDialog();
                next = _asking.Scanned;
            }
            _asking = null;
            Log.Write("Add it? " + (next.Length > 0 ? "Next scan" : answer.ToString()));
            if (_busy || _closed) return;
            if (answer == DialogResult.Yes) { AskNewPart(); return; }
            FocusOn(_scan);
            if (next.Length == 0) return;
            if (_scan.Text != before) next = _scan.Text + next; // its start was typed here
            _scan.Text = next;
            LookUp(next);
        }

        private void AskNewPart()
        {
            Barcode label = _unknown;
            if (_busy || label == null) return;
            Run("Loading categories...",
                delegate { return new List<Choice>[] { Client().Categories(), Client().Locations() }; },
                delegate(object o) { Later(delegate { ShowNewPart(label, (List<Choice>[])o); }); });
        }

        private void ShowNewPart(Barcode label, List<Choice>[] lists)
        {
            NewPart part;
            Log.Memory("Create part: opening, " + lists[0].Count + " categories, " + lists[1].Count + " locations");
            using (CreateForm f = new CreateForm(label, lists[0], lists[1], _categoryId, Client().RefusedLocations, _refused))
            {
                DialogResult answer = f.ShowDialog();
                Log.Memory("Create part: closed with " + answer);
                if (answer != DialogResult.OK || f.Result == null)
                {
                    Say("Not created.", false);
                    FocusOn(_scan);
                    return;
                }
                part = f.Result;
            }
            _refused = null;
            _categoryId = part.Category.Id;
            Run("Creating...", delegate { return Client().CreatePart(part); }, delegate(object made)
            {
                SetUnknown(null);
                LookupResult r = (LookupResult)made;
                r.Title = "Created: " + r.Title;
                Show(r); // leaves the amount empty: the label's quantity is in stock already
            });
        }

        private void TestConnection()
        {
            Run("Connecting...", delegate { return Client().TestConnection(); }, delegate(object o) { Say((string)o, false); });
        }

        /// <summary>
        /// A setup code holds the address and token. Asked first, with No as the default,
        /// because a stray Enter must not switch the scanner to someone else's server.
        /// </summary>
        private void UseSetupCode(Settings setup)
        {
            _scan.Text = ""; // the token should not stay on screen
            Log.Write("Setup code scanned for " + setup.Url);
            try { new PartDbClient(setup.Url, setup.Token, Settings.RootsFile); } // checks the address
            catch (PartDbException ex)
            {
                Say("Setup code not used: " + ex.Message, true);
                FocusOn(_scan);
                return;
            }
            string replaces = _settings.Complete ? "\n\nThis replaces " + _settings.Url + " and its token." : "";
            DialogResult answer = MessageBox.Show("Use this Part-DB server?\n\n" + setup.Url + replaces, "Setup code",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                Log.Write("Setup code not used");
                Say("Setup code not used.", false);
                FocusOn(_scan);
                return;
            }
            try { setup.Save(); }
            catch (Exception ex)
            {
                Log.Error("settings.txt", ex);
                Say("Could not save settings.txt: " + ex.Message, true);
                FocusOn(_scan);
                return;
            }
            Log.Write("Setup code saved");
            _settings = setup;
            _client = null;
            TestConnection();
        }

        private void EditSettings()
        {
            if (_busy) return;
            using (SettingsForm f = new SettingsForm(_settings))
            {
                if (f.ShowDialog() != DialogResult.OK) return;
                _client = null;
                _refused = null; // its category and location belong to the old server
                TestConnection();
            }
        }

        private PartDbClient Client()
        {
            if (!_settings.Complete) throw new PartDbException("Open Menu > Settings first.");
            if (_client == null) _client = new PartDbClient(_settings.Url, _settings.Token, Settings.RootsFile);
            return _client;
        }

        // ---------------------------------------------------------------- background work

        private void Run(string message, Work work, Done done)
        {
            if (_busy) return;
            SetBusy(true);
            Say(message, false);
            Thread t = new Thread(delegate()
            {
                object result = null;
                Exception error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                if (_closed) return;
                try { Invoke(new EventHandler(delegate { Finish(result, error, done); })); }
                catch (ObjectDisposedException) { } // closed in the meantime
            });
            t.IsBackground = true;
            t.Start();
        }

        private void Finish(object result, Exception error, Done done)
        {
            if (_closed) return;
            SetBusy(false);
            FocusOn(_scan);
            if (error == null) { done(result); return; }

            PartDbException known = error as PartDbException;
            string text = known != null ? known.Message : error.GetType().Name + ": " + error.Message;
            if (known != null && known.OutcomeUnknown)
            {
                // Repeating an Add that did arrive would book it twice
                _list.Items.Clear();
                _amount.Text = "";
                text += "\nThe change MAY be saved. Scan again to check.";
            }
            PartNotFoundException missing = error as PartNotFoundException;
            if (missing != null)
            {
                SetUnknown(missing.Label);
                text = "Not found: " + NewPart.NameFor(missing.Label) + "\nTo add it: Menu > Create part"; // two lines fit
            }
            if (known != null) Log.Write("Shown: " + text);
            else Log.Error("unexpected", error);
            Say(text, true);
            if (missing != null)
            {
                string scanned = _scan.Text;
                Later(delegate { AskToAdd(missing.Label, scanned); });
            }
            PartRefusedException refused = error as PartRefusedException;
            if (refused != null)
            {
                _refused = refused;
                AskNewPart(); // shows why, with everything that was entered
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _scan.Enabled = _clear.Enabled = _amount.Enabled = _list.Enabled =_find.Enabled = _menu.Enabled = !busy;
            foreach (Button b in _buttons) b.Enabled = !busy;
        }
    }

    public static class Program
    {
        [MTAThread]
        public static void Main()
        {
            Log.Start();
            try { Application.Run(new MainForm()); }
            catch (Exception ex)
            {
                Log.Error("crash", ex);
                MessageBox.Show("The program has to close. Details are in\n" + Settings.LogFile, "Part-DB");
            }
        }
    }
}
