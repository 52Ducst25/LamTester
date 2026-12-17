using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;

namespace LamTester.UI
{
    /// <summary>
    /// Settings > Instruments (chỉ Admin).
    /// Trang 1: thiết bị nối với máy này (tên, loại, địa chỉ) + thử kết nối, thử lệnh.
    /// Trang 2: thư viện lệnh – xem, sửa lệnh, chép thành loại máy mới.
    /// Bấm OK chỉ ghi vào bản cài đặt đang sửa; phải bấm Save ở cửa sổ Settings mới lưu.
    /// </summary>
    [DesignerCategory("Code")]
    public class InstrumentsForm : Form
    {
        private readonly AppSettings _settings;
        private readonly List<InstrumentConfig> _items;
        private readonly List<InstrumentDriver> _drivers;
        private readonly TabControl _tabs;
        private readonly ListBox _list;
        private readonly PropertyGrid _grid;
        private readonly TextBox _cmd;
        private readonly TextBox _out;
        private readonly ComboBox _type;
        private readonly Label _note;
        private readonly PropertyGrid _typeGrid;
        private readonly DataGridView _cmds;
        private readonly Button _reset;
        private bool _busy;
        private bool _loading;

        /// <summary>Đã ngắt thiết bị đang nối để thử kết nối → MainForm phải kiểm tra lại thiết bị.</summary>
        public bool HardwareTouched { get; private set; }

        public InstrumentsForm(AppSettings settings)
        {
            _settings = settings;
            _items = InstrumentLibrary.Instruments(settings);
            _drivers = InstrumentLibrary.Drivers(settings);

            Text = "Instruments";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1060, 700);
            MinimumSize = new Size(900, 560);
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;

            _tabs = new TabControl();
            _tabs.Dock = DockStyle.Fill;
            _tabs.Padding = new Point(14, 5);
            Controls.Add(_tabs);

            // ================= Trang 1: thiết bị của máy này =================
            var page1 = new TabPage("Instruments of this PC");
            page1.BackColor = Color.White;
            page1.Padding = new Padding(8);
            _tabs.TabPages.Add(page1);

            var right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Padding = new Padding(8, 0, 0, 0);
            page1.Controls.Add(right);
            _out = new TextBox();
            _out.Multiline = true;
            _out.ReadOnly = true;
            _out.ScrollBars = ScrollBars.Vertical;
            _out.Font = Theme.Mono;
            _out.BackColor = Color.FromArgb(248, 249, 250);
            _out.Dock = DockStyle.Fill;
            right.Controls.Add(_out);
            var tools = new FlowLayoutPanel();
            tools.Dock = DockStyle.Top;
            tools.Height = 120;
            right.Controls.Add(tools);
            Button test = UiUtil.NeutralButton("Test connection", 140, 34);
            test.Click += async (s, e) => await Try(null);
            tools.Controls.Add(test);
            Button search = UiUtil.NeutralButton("Search VISA", 120, 34);
            search.Click += async (s, e) => await SearchVisa();
            tools.SetFlowBreak(search, true);
            tools.Controls.Add(search);
            Label l = UiUtil.MakeLabel("Try a command (a command with ? waits for the reply):", Theme.Base, Theme.Muted);
            tools.SetFlowBreak(l, true);
            tools.Controls.Add(l);
            _cmd = new TextBox();
            _cmd.Font = Theme.Mono;
            _cmd.Width = 300;
            _cmd.Margin = new Padding(4, 7, 4, 4);
            _cmd.Text = "*IDN?";
            tools.Controls.Add(_cmd);
            Button send = UiUtil.NeutralButton("Send", 80, 32);
            send.Click += async (s, e) => await Try(_cmd.Text.Trim());
            tools.Controls.Add(send);

            var left = new Panel();
            left.Dock = DockStyle.Left;
            left.Width = 470;
            page1.Controls.Add(left);
            _grid = new PropertyGrid();
            _grid.Dock = DockStyle.Fill;
            _grid.ToolbarVisible = false;
            _grid.PropertySort = PropertySort.Alphabetical;
            _grid.PropertyValueChanged += (s, e) => RefreshList();
            left.Controls.Add(_grid);
            _list = new ListBox();
            _list.Dock = DockStyle.Top;
            _list.Height = 170;
            _list.IntegralHeight = false;
            _list.Font = Theme.Big;
            _list.FormattingEnabled = true;
            _list.Format += (s, e) =>
            {
                var c = e.ListItem as InstrumentConfig;
                if (c != null) e.Value = c.Alias + "   –   " + (c.Driver.Length > 0 ? c.Driver : "(no type)") + "   –   " + (c.Address.Length > 0 ? c.Address : "(no address)");
            };
            _list.SelectedIndexChanged += (s, e) => { if (!_loading) _grid.SelectedObject = _list.SelectedItem; };
            left.Controls.Add(_list);
            var bar1 = new FlowLayoutPanel();
            bar1.Dock = DockStyle.Top;
            bar1.Height = 44;
            left.Controls.Add(bar1);
            foreach (InstrumentKind k in new[] { InstrumentKind.DMM, InstrumentKind.Load, InstrumentKind.Supply, InstrumentKind.Other })
            {
                InstrumentKind kind = k;
                Button add = UiUtil.NeutralButton("+ " + (k == InstrumentKind.DMM ? "DMM" : k == InstrumentKind.Load ? "Load" : k == InstrumentKind.Supply ? "Supply" : "Other"), 84, 34);
                add.Click += (s, e) => Add(kind);
                bar1.Controls.Add(add);
            }
            Button del = UiUtil.NeutralButton("Delete", 80, 34);
            del.Click += (s, e) => DeleteItem();
            bar1.Controls.Add(del);

            // ================= Trang 2: thư viện lệnh =================
            var page2 = new TabPage("Command library");
            page2.BackColor = Color.White;
            page2.Padding = new Padding(8);
            _tabs.TabPages.Add(page2);

            _cmds = new DataGridView();
            UiUtil.StyleGrid(_cmds);
            _cmds.ReadOnly = false;
            _cmds.Dock = DockStyle.Fill;
            _cmds.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _cmds.EditMode = DataGridViewEditMode.EditOnEnter;
            _cmds.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            var cName = new DataGridViewTextBoxColumn { HeaderText = "Task", ReadOnly = true, Width = 270, SortMode = DataGridViewColumnSortMode.NotSortable };
            var cText = new DataGridViewTextBoxColumn { HeaderText = "SCPI command  ({0} = value,  | = next command,  empty = not available)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable };
            cText.DefaultCellStyle.Font = Theme.Mono;
            _cmds.Columns.Add(cName);
            _cmds.Columns.Add(cText);
            _cmds.CellValueChanged += (s, e) => { if (e.ColumnIndex == 1) StoreCommand(e.RowIndex); }; // không dùng CellEndEdit: ở chế độ EditOnEnter, bấm OK lúc con trỏ còn trong ô thì sự kiện đó không chạy
            page2.Controls.Add(_cmds);
            _typeGrid = new PropertyGrid();
            _typeGrid.Dock = DockStyle.Right;
            _typeGrid.Width = 350;
            _typeGrid.ToolbarVisible = false;
            _typeGrid.PropertySort = PropertySort.Alphabetical;
            _typeGrid.PropertyValueChanged += (s, e) => ShowType();
            page2.Controls.Add(_typeGrid);
            _note = new Label();
            _note.Dock = DockStyle.Top;
            _note.Height = 46;
            _note.Padding = new Padding(4, 4, 4, 4);
            _note.UseMnemonic = false;
            page2.Controls.Add(_note);
            var bar2 = new FlowLayoutPanel();
            bar2.Dock = DockStyle.Top;
            bar2.Height = 46;
            page2.Controls.Add(bar2);
            _type = new ComboBox();
            _type.DropDownStyle = ComboBoxStyle.DropDownList;
            _type.Font = Theme.Big;
            _type.Width = 400;
            _type.Margin = new Padding(4, 5, 8, 4);
            _type.SelectedIndexChanged += (s, e) => { if (!_loading) ShowType(); };
            bar2.Controls.Add(_type);
            Button copy = UiUtil.NeutralButton("Copy as new type...", 160, 34);
            copy.Click += (s, e) => CopyType();
            bar2.Controls.Add(copy);
            _reset = UiUtil.NeutralButton("Reset", 190, 34);
            _reset.Click += (s, e) => ResetType();
            bar2.Controls.Add(_reset);

            // ================= Dưới =================
            var bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 58;
            bar.FlowDirection = FlowDirection.RightToLeft;
            bar.Padding = new Padding(8, 8, 8, 0);
            Controls.Add(bar);
            Button cancel = UiUtil.NeutralButton("Cancel", 110, 40);
            cancel.Click += (s, e) => Close();
            bar.Controls.Add(cancel);
            Button ok = UiUtil.PrimaryButton("OK", 130, 40);
            ok.Click += (s, e) => Accept();
            bar.Controls.Add(ok);

            DriverNameConverter.Source = () => _drivers.Select(d => d.Name);
            FormClosed += (s, e) => DriverNameConverter.Source = null;
            FormClosing += (s, e) => { if (_busy) e.Cancel = true; }; // đang thử kết nối: chờ xong (vài giây)

            FillList(0);
            FillTypes(0);
            Log("1. Press + DMM, + Load or + Supply.  2. Choose the type and the address on the left.  3. Press Test connection.");
            Log("The name (DMM1, LOAD1, PSU1...) is what the modules of the procedures use.");
            Log("COM ports available: " + string.Join(", ", HardwareManager.PortNames()));
        }

        private void Log(string s)
        {
            if (IsDisposed || _out.IsDisposed) return;
            _out.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
        }

        // ------------------------------------------------------------------ Trang 1

        private void FillList(int select)
        {
            _loading = true;
            _list.Items.Clear();
            foreach (InstrumentConfig c in _items) _list.Items.Add(c);
            _loading = false;
            if (_items.Count > 0) _list.SelectedIndex = Math.Max(0, Math.Min(select, _items.Count - 1));
            _grid.SelectedObject = _list.SelectedItem;
        }

        private void RefreshList()
        {
            int i = _list.SelectedIndex;
            if (i >= 0)
            {
                _loading = true;
                _list.Items[i] = _list.Items[i]; // vẽ lại chữ
                _list.SelectedIndex = i;
                _loading = false;
            }
        }

        internal void Add(InstrumentKind kind)
        {
            string prefix = kind == InstrumentKind.DMM ? "DMM" : kind == InstrumentKind.Load ? "LOAD" : kind == InstrumentKind.Supply ? "PSU" : "INST";
            int n = 1;
            while (_items.Any(i => InstrumentLibrary.Same(i.Alias, prefix + n))) n++;
            _items.Add(new InstrumentConfig { Alias = prefix + n, Driver = _drivers.First(d => d.Kind == kind).Name });
            FillList(_items.Count - 1);
        }

        private void DeleteItem()
        {
            int i = _list.SelectedIndex;
            if (i < 0) return;
            if (!UiUtil.Confirm(this, "Delete '" + _items[i].Alias + "' from this PC?")) return;
            _items.RemoveAt(i);
            FillList(i);
        }

        /// <summary>Nối thử thiết bị đang chọn. command = null: chỉ hỏi *IDN?.</summary>
        private async Task Try(string command)
        {
            var c = _list.SelectedItem as InstrumentConfig;
            if (c == null) { Log("Select an instrument first."); return; }
            if (_busy || command == "") return;
            InstrumentDriver d = _drivers.FirstOrDefault(x => InstrumentLibrary.Same(x.Name, c.Driver));
            if (d == null) { Log("Select the instrument type."); return; }
            string error = InstrumentLink.CheckAddress(c.Address);
            if (error != null) { Log(error); return; }
            _busy = true;
            UseWaitCursor = true;
            Log(c.Alias + " (" + c.Address + ")  ←  " + (command ?? "*IDN?"));
            try
            {
                HardwareTouched = true;
                string reply = await Task.Run(() =>
                {
                    Session.Hardware.Instruments.ReleaseAll(); // chương trình đang giữ cổng này thì nhả ra
                    using (Instrument x = Instrument.Open(c, d))
                    {
                        if (command == null) return "Connected: " + x.Idn;
                        string r = x.SendRawAsync(new[] { command }, 5000, CancellationToken.None).Result;
                        return r.Length > 0 ? r : "(sent)";
                    }
                });
                Log(reply);
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.GetBaseException().Message);
            }
            _busy = false;
            UseWaitCursor = false;
        }

        private async Task SearchVisa()
        {
            if (_busy) return;
            _busy = true;
            UseWaitCursor = true;
            Log("Searching for VISA instruments...");
            try
            {
                List<string> found = await Task.Run(() => VisaNative.Find());
                InstrumentAddressConverter.Found.Clear();
                InstrumentAddressConverter.Found.AddRange(found);
                Log(found.Count == 0 ? "No VISA instrument found." : "Found (now in the Address list):\r\n   " + string.Join("\r\n   ", found));
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
            }
            _busy = false;
            UseWaitCursor = false;
        }

        // ------------------------------------------------------------------ Trang 2

        private InstrumentDriver Type
        {
            get { return _type.SelectedIndex < 0 ? null : _drivers[_type.SelectedIndex]; }
        }

        private void FillTypes(int select)
        {
            _loading = true;
            _type.Items.Clear();
            foreach (InstrumentDriver d in _drivers) _type.Items.Add(d.Name);
            _type.SelectedIndex = Math.Max(0, Math.Min(select, _drivers.Count - 1));
            _loading = false;
            ShowType();
        }

        private static InstrumentDriver BuiltIn(string name)
        {
            return InstrumentLibrary.BuiltIn().FirstOrDefault(b => InstrumentLibrary.Same(b.Name, name));
        }

        private static bool Equal(InstrumentDriver a, InstrumentDriver b)
        {
            return InstrumentLibrary.ToXml(new[] { Clean(a) }) == InstrumentLibrary.ToXml(new[] { Clean(b) });
        }

        /// <summary>Bản sao bỏ các lệnh trống, theo thứ tự cố định (để so sánh và lưu gọn).</summary>
        private static InstrumentDriver Clean(InstrumentDriver d)
        {
            var c = new InstrumentDriver
            {
                Name = d.Name, Kind = d.Kind, Baud = d.Baud, TcpPort = d.TcpPort, Ending = d.Ending, Echo = d.Echo,
                GapMs = d.GapMs, SwitchMs = d.SwitchMs, Channels = d.Channels, Note = d.Note
            };
            foreach (CommandKey k in InstrumentLibrary.Keys)
            {
                if (d.Get(k.Key).Length > 0) c.Set(k.Key, d.Get(k.Key));
            }
            return c;
        }

        private void ShowType()
        {
            InstrumentDriver d = Type;
            if (d == null) return;
            InstrumentDriver b = BuiltIn(d.Name);
            bool changed = b != null && !Equal(b, d);
            _note.Text = (b == null ? "Your own type. " : changed ? "Changed by an Admin. " : "") + d.Note;
            _note.ForeColor = d.Note.Contains("NOT CHECKED") ? Theme.Fail : Theme.Muted;
            _reset.Text = b == null ? "Delete this type" : "Reset to the default";
            _reset.Enabled = b == null || changed;
            if (_typeGrid.SelectedObject != d) _typeGrid.SelectedObject = d;
            _cmds.Rows.Clear();
            foreach (CommandKey k in InstrumentLibrary.Keys.Where(x => x.For(d.Kind)))
            {
                int i = _cmds.Rows.Add(k.Text, d.Get(k.Key));
                _cmds.Rows[i].Tag = k.Key;
            }
        }

        private void StoreCommand(int row)
        {
            InstrumentDriver d = Type;
            if (d == null || row < 0) return;
            var key = (string)_cmds.Rows[row].Tag;
            string text = Convert.ToString(_cmds.Rows[row].Cells[1].Value);
            if (key == null || text.Trim() == d.Get(key)) return;
            d.Set(key, text);
            InstrumentDriver b = BuiltIn(d.Name);
            _reset.Enabled = b == null || !Equal(b, d);
        }

        private void CopyType()
        {
            InstrumentDriver d = Type;
            if (d == null) return;
            string name = InputBox.Show(this, "New instrument type", "Name of the new type (same kind as \"" + d.Name + "\"):", d.Name + " - copy");
            if (string.IsNullOrWhiteSpace(name)) return;
            AddType(d, name.Trim());
        }

        internal void AddType(InstrumentDriver from, string name)
        {
            if (_drivers.Any(x => InstrumentLibrary.Same(x.Name, name)))
            {
                UiUtil.Error(this, "There is already a type with the name '" + name + "'.");
                return;
            }
            InstrumentDriver c = Clean(from);
            c.Name = name;
            c.Note = "Copied from " + from.Name + ".";
            _drivers.Add(c);
            FillTypes(_drivers.Count - 1);
        }

        private void ResetType()
        {
            InstrumentDriver d = Type;
            if (d == null) return;
            int i = _type.SelectedIndex;
            InstrumentDriver b = BuiltIn(d.Name);
            if (b != null)
            {
                if (!UiUtil.Confirm(this, "Use the default commands of '" + d.Name + "' again?")) return;
                _drivers[i] = b;
            }
            else
            {
                InstrumentConfig user = _items.FirstOrDefault(x => InstrumentLibrary.Same(x.Driver, d.Name));
                if (user != null) { UiUtil.Error(this, "This type is used by '" + user.Alias + "'."); return; }
                if (!UiUtil.Confirm(this, "Delete the type '" + d.Name + "' on all PCs?")) return;
                _drivers.RemoveAt(i);
            }
            FillTypes(i);
        }

        // ------------------------------------------------------------------ OK

        /// <summary>null = khai báo hợp lệ; ngược lại là câu báo lỗi.</summary>
        internal static string Check(IList<InstrumentConfig> items, IList<InstrumentDriver> drivers)
        {
            foreach (InstrumentConfig c in items)
            {
                if (string.IsNullOrWhiteSpace(c.Alias)) return "An instrument has no name.";
                if (items.Count(x => InstrumentLibrary.Same(x.Alias, c.Alias)) > 1) return "The name '" + c.Alias + "' is used twice.";
                if (!drivers.Any(d => InstrumentLibrary.Same(d.Name, c.Driver))) return "'" + c.Alias + "': select the instrument type.";
                string e = InstrumentLink.CheckAddress(c.Address);
                if (e != null) return "'" + c.Alias + "': " + e;
                InstrumentConfig twin = items.FirstOrDefault(x => x != c && InstrumentLibrary.Same(x.Address, c.Address));
                if (twin != null) return "'" + c.Alias + "' and '" + twin.Alias + "' have the same address.";
            }
            return null;
        }

        internal bool Accept()
        {
            _cmds.EndEdit();
            foreach (InstrumentConfig c in _items)
            {
                c.Alias = (c.Alias ?? "").Trim();
                c.Address = (c.Address ?? "").Trim();
                c.Match = (c.Match ?? "").Trim();
            }
            string error = Check(_items, _drivers);
            if (error != null)
            {
                _tabs.SelectedIndex = 0;
                UiUtil.Error(this, error);
                return false;
            }
            _settings.InstrumentsXml = InstrumentLibrary.ToXml(_items);
            _settings.InstrumentDriversXml = InstrumentLibrary.ToXml(_drivers.Where(d =>
            {
                InstrumentDriver b = BuiltIn(d.Name);
                return b == null || !Equal(b, d);
            }).Select(Clean));
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
    }
}
