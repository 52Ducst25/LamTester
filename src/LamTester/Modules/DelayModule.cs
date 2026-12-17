using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("Wait / countdown", "Countdown (for example 220 s to discharge the high voltage). NEXT stays locked until the time is over.", Order = 22, Group = ModuleGroups.Commands)]
    public class DelayModule : StepModule
    {
        public DelayModule()
        {
            Seconds = 5;
            Message = "Wait...";
        }

        [Category("Content"), DisplayName("Seconds")]
        public int Seconds { get; set; }

        [Category("Content"), DisplayName("Message")]
        public string Message { get; set; }

        public override string Summary()
        {
            return "Wait " + Seconds + " s: " + UiUtil.Shorten(Message, 50);
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new DelayView(this, ctx);
        }
    }

    internal class DelayView : ModuleView
    {
        private readonly DelayModule _m;
        private readonly Label _count;
        private readonly ProgressBar _bar;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _running;
        private bool _done;
        private bool _skip;

        public DelayView(DelayModule m, RunContext ctx)
        {
            _m = m;
            AddWrapLabel(m.Message, Theme.BigBold, Theme.Text);
            FlowLayoutPanel row = AddRow();
            _count = UiUtil.MakeLabel(Format(m.Seconds), Theme.Title, Theme.Primary);
            _count.Margin = new Padding(0, 4, 16, 4);
            row.Controls.Add(_count);
            _bar = new ProgressBar();
            _bar.Size = new System.Drawing.Size(320, 22);
            _bar.Margin = new Padding(0, 12, 12, 4);
            _bar.Maximum = Math.Max(1, m.Seconds * 10);
            row.Controls.Add(_bar);
            if (ctx.Preview)
            {
                Button skip = UiUtil.NeutralButton("Skip (preview)", 150, 34);
                skip.Click += (s, e) => { _skip = true; _cts.Cancel(); };
                row.Controls.Add(skip);
            }
        }

        private static string Format(int seconds)
        {
            return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }

        public override bool IsAuto
        {
            get { return true; }
        }

        public override bool IsBusy
        {
            get { return _running; }
        }

        public override bool IsComplete
        {
            get { return _done; }
        }

        public override async Task RunAutoAsync()
        {
            if (_running || _done) return;
            Started = true;
            _running = true;
            SetStatus(ModuleStatus.Running);
            NotifyChanged();
            int totalMs = Math.Max(0, _m.Seconds) * 1000;
            DateTime start = DateTime.Now;
            bool cancelled = false;
            while (true)
            {
                int elapsed = (int)(DateTime.Now - start).TotalMilliseconds;
                if (elapsed >= totalMs) break;
                int left = (totalMs - elapsed + 999) / 1000;
                _count.Text = Format(left);
                _bar.Value = Math.Min(_bar.Maximum, elapsed / 100);
                try
                {
                    await Task.Delay(200, _cts.Token);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    break;
                }
                if (IsDisposed) return;
            }
            if (IsDisposed) return;
            if (cancelled && !_skip)
            {
                // Rời bước / dừng test: không tính là đã chờ xong
                _running = false;
                SetStatus(ModuleStatus.Pending);
                return;
            }
            _running = false;
            _done = true;
            _count.Text = cancelled ? "Skipped" : "Done";
            _bar.Value = _bar.Maximum;
            SetStatus(ModuleStatus.Done);
            NotifyChanged();
        }

        public override void Cancel()
        {
            _cts.Cancel();
        }

        public override List<ModuleResult> GetResults()
        {
            return new List<ModuleResult> { new ModuleResult("Wait: " + _m.Message, _m.Seconds + " s", _done ? "Waited" : "Not finished", "", _done ? Verdict.Done : Verdict.Fail) };
        }
    }
}
