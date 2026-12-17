using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;

namespace LamTester.UI.Pages
{
    /// <summary>Tự quét thiết bị test khi mở: nguồn OWON SP6101, cổng COM tới UUT và các thiết bị đo (DMM, tải...), mỗi thứ chỉ khi quy trình đang chọn cần.</summary>
    [DesignerCategory("Code")]
    public class EquipmentPage : UserControl
    {
        private readonly MainForm _main;
        private readonly Panel _card;
        private readonly Label _psuIcon;
        private readonly Label _psuText;
        private readonly Label _uutIcon;
        private readonly Label _uutText;
        private readonly Label _uutName;
        private readonly Label _status;
        private readonly Label _ports;
        private readonly Button _rescan;
        private readonly Button _next;
        private readonly Timer _auto;
        private bool _scanning;

        /// <summary>Dòng của các thiết bị trong Settings > Instruments (dựng lại mỗi lần quét theo quy trình đang chọn).</summary>
        private sealed class InstrumentRow
        {
            public Label Icon, Name, Text;
        }

        private const int FirstInstrumentY = 260, InstrumentStep = 66;
        private readonly Dictionary<string, InstrumentRow> _rows = new Dictionary<string, InstrumentRow>(StringComparer.OrdinalIgnoreCase);

        public EquipmentPage(MainForm main)
        {
            _main = main;
            BackColor = Theme.Back;
            AutoScroll = true; // nhiều thiết bị quá thì cuộn

            _card = new Panel();
            _card.Size = new Size(820, 430);
            _card.BackColor = Color.White;
            Controls.Add(_card);

            var title = UiUtil.MakeLabel("Test equipment check", Theme.Title, Theme.Primary);
            title.Location = new Point(28, 22);
            _card.Controls.Add(title);

            AddRow(80, "OWON SP6101 power supply", out _psuIcon, out _psuText);
            _uutName = AddRow(170, "COM port to the UUT (RS232-USB)", out _uutIcon, out _uutText);

            _ports = UiUtil.MakeLabel("", Theme.Small, Theme.Muted);
            _card.Controls.Add(_ports);

            _status = UiUtil.MakeLabel("", Theme.BigBold, Theme.Muted);
            _status.MaximumSize = new Size(770, 0);
            _card.Controls.Add(_status);

            _rescan = UiUtil.NeutralButton("↻  Scan again", 180, 52);
            _rescan.Font = Theme.BigBold;
            _rescan.Click += async (s, e) => await Scan();
            _card.Controls.Add(_rescan);

            _next = UiUtil.PrimaryButton("CONTINUE  ▶", 240, 52);
            _next.Enabled = false;
            _next.Click += (s, e) => { _auto.Stop(); _main.GoScan(); };
            _card.Controls.Add(_next);

            _auto = new Timer();
            _auto.Interval = 1200;
            _auto.Tick += (s, e) => { _auto.Stop(); if (!IsDisposed) _main.GoScan(); };
            PlaceBottom();
        }

        /// <summary>Đặt phần dưới của thẻ (cổng COM, trạng thái, nút) ngay sau dòng thiết bị cuối cùng.</summary>
        private void PlaceBottom()
        {
            int y = FirstInstrumentY + 2 + _rows.Count * InstrumentStep;
            _ports.Location = new Point(28, y);
            _status.Location = new Point(28, y + 30);
            _rescan.Location = new Point(28, y + 104);
            _next.Location = new Point(552, y + 104);
            _card.Height = y + 182;
        }

        /// <summary>1 dòng cho mỗi thiết bị quy trình cần.</summary>
        private void BuildRows(IEnumerable<InstrumentNeed> needs)
        {
            _card.SuspendLayout();
            foreach (InstrumentRow r in _rows.Values)
            {
                r.Icon.Dispose();
                r.Name.Dispose();
                r.Text.Dispose();
            }
            _rows.Clear();
            foreach (InstrumentNeed n in needs)
            {
                var r = new InstrumentRow();
                string kind = n.Kind.HasValue ? InstrumentHub.TitleOf(n.Kind.Value) : "instrument";
                r.Name = AddRow(FirstInstrumentY + _rows.Count * InstrumentStep, n.Alias + "  –  " + kind, out r.Icon, out r.Text);
                SetRow(r.Icon, r.Text, null, "Connecting...");
                _rows[n.Alias] = r;
            }
            PlaceBottom();
            _card.ResumeLayout();
            PerformLayout();
        }

        private Label AddRow(int y, string name, out Label icon, out Label text)
        {
            icon = UiUtil.MakeLabel("●", new Font("Segoe UI", 26f, FontStyle.Bold), Theme.Pending);
            icon.Location = new Point(26, y - 6);
            _card.Controls.Add(icon);
            Label n = UiUtil.MakeLabel(name, Theme.BigBold, Theme.Text);
            n.Location = new Point(74, y);
            _card.Controls.Add(n);
            text = UiUtil.MakeLabel("Waiting...", Theme.Base, Theme.Muted);
            text.Location = new Point(76, y + 30);
            text.MaximumSize = new Size(720, 0);
            _card.Controls.Add(text);
            return n;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_card == null) return; // AutoScroll = true trong hàm dựng đã gọi vào đây
            Point scroll = AutoScrollPosition;
            _card.Location = new Point(Math.Max(0, (ClientSize.Width - _card.Width) / 2) + scroll.X, Math.Max(0, (ClientSize.Height - _card.Height) / 2 - 30) + scroll.Y);
        }

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            await Scan();
        }

        /// <summary>Thiết bị mà quy trình đang chọn cần. Chưa biết quy trình nào (lỗi đọc database, chưa chọn): coi như cần cả hai.</summary>
        private static void Needs(out bool psu, out bool uut, out List<InstrumentNeed> instruments)
        {
            psu = uut = true;
            instruments = new List<InstrumentNeed>();
            try
            {
                TestProcedure p = ProcedureRepo.Selected(ProcedureRepo.LatestActive());
                if (p == null) return;
                psu = p.UsesPowerSupply();
                uut = p.UsesUutPort();
                instruments = p.Instruments();
            }
            catch (Exception)
            {
            }
        }

        private static void SetRow(Label icon, Label text, bool? ok, string msg)
        {
            icon.ForeColor = ok == null ? Theme.Running : (ok.Value ? Theme.Pass : Theme.Fail);
            text.ForeColor = ok == false ? Theme.Fail : Theme.Text;
            text.Text = msg;
        }

        private async System.Threading.Tasks.Task Scan()
        {
            if (_scanning) return;
            _scanning = true;
            _auto.Stop();
            _rescan.Enabled = false;
            _next.Enabled = false;
            _status.ForeColor = Theme.Running;
            _status.Text = "Scanning equipment...";
            bool needPsu, needUut;
            List<InstrumentNeed> instruments;
            Needs(out needPsu, out needUut, out instruments);
            BuildRows(instruments);
            SetRow(_psuIcon, _psuText, null, needPsu ? "Looking for the power supply on the COM ports..." : "Not needed for this board");
            SetRow(_uutIcon, _uutText, null, needUut ? "Checking..." : "Not needed for this board");
            ScanReport r;
            try
            {
                r = await Session.Hardware.ScanAsync(Session.Settings, needPsu, needUut, instruments);
            }
            catch (Exception ex)
            {
                r = new ScanReport();
                r.PsuText = "Scan error: " + ex.Message;
                r.Instruments = instruments.Select(n => new InstrumentStatus { Alias = n.Alias, Text = "Scan error: " + ex.Message }).ToList();
                needPsu = true; // luôn hiện lỗi ở dòng đầu
            }
            _scanning = false;
            if (IsDisposed) return;

            if (needPsu) SetRow(_psuIcon, _psuText, r.PsuOk, r.PsuText);
            else SetRow(_psuIcon, _psuText, true, "Not needed for this board");
            if (needUut) SetRow(_uutIcon, _uutText, r.UutOk, r.UutText);
            else SetRow(_uutIcon, _uutText, true, "Not needed for this board");
            foreach (InstrumentStatus st in r.Instruments)
            {
                InstrumentRow row;
                if (_rows.TryGetValue(st.Alias, out row)) SetRow(row.Icon, row.Text, st.Ok, st.Text);
            }
            _ports.Text = "COM ports available: " + (r.Ports.Length == 0 ? "(none)" : string.Join(", ", r.Ports));
            _rescan.Enabled = true;
            _next.Enabled = r.AllOk;
            if (r.AllOk)
            {
                _status.ForeColor = Theme.Pass;
                _status.Text = "✔ Equipment ready. Going to the test start page...";
                _auto.Start();
            }
            else
            {
                _status.ForeColor = Theme.Fail;
                _status.Text = "Equipment missing. Check: every instrument switched on, USB cables connected, RS232-USB cable connected, no other program uses these COM ports. Then press Scan again." +
                               (Session.IsAdmin ? "\r\n(Admin: set the COM port in Settings, or switch on SIMULATION mode to try the program.)" : "");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _auto.Dispose();
            base.Dispose(disposing);
        }
    }
}
