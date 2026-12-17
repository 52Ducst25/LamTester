using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using LamTester.Data;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("COM command to the UUT", "Opens Termite on the UUT COM port, types the command, reads the reply from Termite and compares it with the expected pattern.", Order = 21, Group = ModuleGroups.Commands)]
    public class SerialCommandModule : StepModule
    {
        public SerialCommandModule()
        {
            Command = "GET_BOARD_VERSION";
            ExpectPattern = "";
            ExpectText = "";
            EndMarker = "_RDY";
            TimeoutMs = 3000;
            SimulatedResponse = "";
            AutoRun = true;
        }

        [Category("Command"), DisplayName("Command to send"), Description("Examples: GET_BOARD_VERSION, RQ_VERSION, GET_FAN_RPM")]
        public string Command { get; set; }

        [Category("Check"), DisplayName("Expected pattern (regex)"),
         Description("Regular expression, upper/lower case ignored. Example: VERSION\\s*=\\s*7. Empty = only record the reply.")]
        public string ExpectPattern { get; set; }

        [Category("Check"), DisplayName("Expected result in words"), Description("Readable text shown to the operator and written to the log. Example: VERSION = 7")]
        public string ExpectText { get; set; }

        [Category("Command"), DisplayName("End-of-reply text"), Description("Stop reading when this text is received. The LAM board answers '..._RDY'. Empty = stop after 0.4 s of silence.")]
        public string EndMarker { get; set; }

        [Category("Command"), DisplayName("Timeout (ms)")]
        public int TimeoutMs { get; set; }

        [Category("Simulation"), DisplayName("Simulated reply"), Description("Used in SIMULATION mode."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string SimulatedResponse { get; set; }

        [Category("Run"), DisplayName("Run automatically"), Description("True: sent by itself when the modules above are done.")]
        public bool AutoRun { get; set; }

        [XmlIgnore, Browsable(false)]
        public override bool UsesUutPort
        {
            get { return true; }
        }

        public override string Summary()
        {
            return "COM: " + Command + (string.IsNullOrEmpty(ExpectText) ? (string.IsNullOrEmpty(ExpectPattern) ? "" : "  ~ " + ExpectPattern) : "  → " + ExpectText);
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new SerialCommandView(this, ctx);
        }
    }

    internal class SerialCommandView : ModuleView
    {
        private readonly SerialCommandModule _m;
        private readonly RunContext _ctx;
        private readonly Label _state;
        private readonly Label _verdict;
        private readonly TextBox _response;
        private readonly Button _sendBtn;
        private readonly Button _readBtn;
        private CancellationTokenSource _cts;
        private bool _running;
        private bool _done;
        private string _error;
        private string _text = "";
        private bool _typedByHand;

        public SerialCommandView(SerialCommandModule m, RunContext ctx)
        {
            _m = m;
            _ctx = ctx;
            AddWrapLabel("⇄ Command to the UUT:  " + m.Command, Theme.BigBold, Theme.Text);
            string expect = !string.IsNullOrEmpty(m.ExpectText) ? m.ExpectText : m.ExpectPattern;
            if (!string.IsNullOrEmpty(expect)) AddHint("Expected: " + expect);
            FlowLayoutPanel row = AddRow();
            _state = UiUtil.MakeLabel(m.AutoRun ? "Waiting for its turn..." : "Press Send", Theme.Big, Theme.Muted);
            _state.Margin = new Padding(0, 9, 12, 4);
            row.Controls.Add(_state);
            _verdict = VerdictLabel();
            row.Controls.Add(_verdict);
            _sendBtn = UiUtil.NeutralButton(m.AutoRun ? "Send again" : "Send", 110, 38);
            _sendBtn.Visible = !m.AutoRun;
            _sendBtn.Click += async (s, e) => await RunAutoAsync();
            row.Controls.Add(_sendBtn);
            // Người test tự gõ lệnh trong cửa sổ Termite → bấm nút này để lấy kết quả
            _readBtn = UiUtil.NeutralButton("Read from Termite", 170, 38);
            _readBtn.Visible = false;
            _readBtn.Click += async (s, e) => await RunAsync(true);
            row.Controls.Add(_readBtn);
            _response = new TextBox();
            _response.Multiline = true;
            _response.ReadOnly = true;
            _response.ScrollBars = ScrollBars.Vertical;
            _response.Font = Theme.Mono;
            _response.BackColor = System.Drawing.Color.FromArgb(248, 249, 250);
            _response.Size = new System.Drawing.Size(620, 70);
            _response.Margin = new Padding(0, 2, 0, 2);
            _response.Visible = false;
            Body.Controls.Add(_response);
        }

        public override bool IsAuto
        {
            get { return _m.AutoRun; }
        }

        public override bool IsBusy
        {
            get { return _running; }
        }

        public override bool IsComplete
        {
            get { return _done; }
        }

        private bool HasPattern
        {
            get { return !string.IsNullOrEmpty(_m.ExpectPattern); }
        }

        private bool Matches()
        {
            if (!HasPattern) return true;
            try
            {
                return Regex.IsMatch(_text ?? "", _m.ExpectPattern, RegexOptions.IgnoreCase | RegexOptions.Multiline);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private bool UsesTermite
        {
            get { return !_ctx.Simulated && !(_ctx.Preview && _ctx.Uut == null); }
        }

        public override Task RunAutoAsync()
        {
            return RunAsync(false);
        }

        /// <param name="readOnly">true = không gửi lệnh, chỉ đọc phản hồi đang hiện trong Termite.</param>
        private async Task RunAsync(bool readOnly)
        {
            if (_running) return;
            _typedByHand = readOnly;
            Started = true;
            _running = true;
            _done = false;
            _error = null;
            _text = "";
            _sendBtn.Enabled = false;
            _readBtn.Enabled = false;
            _cts = new CancellationTokenSource();
            SetStatus(ModuleStatus.Running);
            _state.ForeColor = Theme.Running;
            _state.Text = readOnly ? "Reading from Termite..." : (UsesTermite ? "Sending with Termite..." : "Sending...");
            ShowVerdict(_verdict, null, "", "");
            NotifyChanged();
            try
            {
                if (!UsesTermite)
                {
                    await Task.Delay(300, _cts.Token);
                    _text = _m.SimulatedResponse ?? "";
                }
                else
                {
                    if (_ctx.Uut == null) throw new InvalidOperationException("UUT COM port not connected");
                    _text = readOnly
                        ? await _ctx.Uut.ReadAsync(_m.Command, _cts.Token)
                        : await _ctx.Uut.SendAsync(_m.Command, _m.EndMarker, Math.Max(200, _m.TimeoutMs), _cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                _error = "Cancelled";
            }
            catch (Exception ex)
            {
                _error = ex.Message;
                Audit.Log("TERMITE_ERROR", _m.Command + ": " + ex.Message);
            }
            _running = false;
            if (IsDisposed) return;
            _sendBtn.Enabled = true;
            _sendBtn.Visible = true;
            _sendBtn.Text = "Send again";
            _readBtn.Enabled = true;
            _readBtn.Visible = UsesTermite;
            _response.Visible = true;
            _response.Text = (_text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n").Trim();
            if (_error != null)
            {
                _done = false;
                SetStatus(ModuleStatus.Fail);
                _state.ForeColor = Theme.Fail;
                _state.Text = "ERROR: " + _error;
            }
            else
            {
                _done = true;
                bool empty = (_text ?? "").Trim().Length == 0;
                _state.ForeColor = empty ? Theme.Fail : Theme.Muted;
                _state.Text = empty ? "No reply" : "Reply received";
                if (HasPattern)
                {
                    bool ok = Matches();
                    ShowVerdict(_verdict, ok, "CORRECT", "WRONG");
                    SetStatus(ok ? ModuleStatus.Pass : ModuleStatus.Fail);
                }
                else
                {
                    SetStatus(ModuleStatus.Done);
                }
            }
            NotifyChanged();
        }

        public override void Cancel()
        {
            if (_cts != null) _cts.Cancel();
        }

        public override List<ModuleResult> GetResults()
        {
            string resp = (_text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (resp.Length > 250) resp = resp.Substring(0, 250) + "…";
            if (_typedByHand) resp += " (typed by the operator in Termite)";
            if (_error != null) resp = "ERROR: " + _error;
            string expected = !string.IsNullOrEmpty(_m.ExpectText) ? _m.ExpectText : (_m.ExpectPattern ?? "");
            string result = _error != null ? Verdict.Fail : (HasPattern ? (Matches() ? Verdict.Pass : Verdict.Fail) : Verdict.Info);
            return new List<ModuleResult> { new ModuleResult(_m.Command, expected, resp, "", result) };
        }
    }
}
