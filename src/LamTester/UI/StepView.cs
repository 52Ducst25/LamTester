using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Model;
using LamTester.Modules;

namespace LamTester.UI
{
    /// <summary>
    /// Giao diện 1 bước khi chạy test: tiêu đề, chữ TPI, ghi chú, ảnh, rồi các module xếp dọc.
    /// Module tự chạy (nguồn, lệnh COM, đếm ngược) chỉ chạy khi mọi module phía trên đã xong;
    /// các module phía dưới 1 module tự chạy chưa xong sẽ bị khóa (tránh xác nhận LED trước khi bật nguồn).
    /// </summary>
    [DesignerCategory("Code")]
    public class StepView : VStackPanel
    {
        private readonly TestStep _step;
        private readonly List<ModuleView> _views = new List<ModuleView>();
        private bool _started;
        private bool _updating;

        public event EventHandler StateChanged;

        public StepView(TestStep step, RunContext ctx, int index, int total)
        {
            _step = step;
            BackColor = Theme.Back;
            Gap = 0;

            string head = (string.IsNullOrEmpty(step.Section) ? "" : step.Section + "  ·  ") + (step.SectionTitle ?? "");
            Label sec = UiUtil.WrapLabel(head, Theme.Base, Theme.Muted);
            sec.Margin = new Padding(0, 0, 0, 2);
            Controls.Add(sec);

            Label title = UiUtil.WrapLabel("Step " + step.Number + "     (" + (index + 1) + "/" + total + ")", Theme.Title, Theme.Primary);
            title.Margin = new Padding(0, 0, 0, 6);
            Controls.Add(title);

            Control text = UiUtil.TextBlock(step.Text, Theme.Step, Theme.Text);
            text.Margin = new Padding(0, 0, 0, 10);
            Controls.Add(text);

            if (!string.IsNullOrWhiteSpace(step.Note))
            {
                Control note = UiUtil.TextBlock("ⓘ  " + step.Note, Theme.Big, Color.FromArgb(13, 71, 161));
                note.BackColor = Theme.NoteBack;
                note.Padding = new Padding(10, 8, 10, 8);
                note.Margin = new Padding(0, 0, 0, 10);
                Controls.Add(note);
            }

            Image img = AppPaths.LoadImage(step.Image);
            if (img != null)
            {
                var pb = new PictureBox();
                pb.Image = img;
                pb.SizeMode = PictureBoxSizeMode.Zoom;
                pb.Height = Math.Min(380, img.Height);
                pb.Margin = new Padding(0, 0, 0, 10);
                pb.BackColor = Color.White;
                Controls.Add(pb);
            }

            foreach (StepModule m in step.Modules)
            {
                ModuleView v;
                try
                {
                    v = m.CreateView(ctx);
                }
                catch (Exception ex)
                {
                    v = new ErrorView(ModuleRegistry.NameOf(m.GetType()) + ": " + ex.Message);
                }
                v.Tag = m;
                v.StateChanged += (s, e) => OnModuleChanged();
                _views.Add(v);
                Controls.Add(v);
            }

            if (_views.Count == 0)
            {
                Label none = UiUtil.WrapLabel("Nothing to check in this step. Follow the instruction, then press NEXT.", Theme.Big, Theme.Muted);
                Controls.Add(none);
            }
        }

        public TestStep Step
        {
            get { return _step; }
        }

        public IList<ModuleView> Views
        {
            get { return _views; }
        }

        public bool IsComplete
        {
            get { return _views.All(v => v.IsComplete); }
        }

        public bool IsBusy
        {
            get { return _views.Any(v => v.IsBusy); }
        }

        /// <summary>Gọi sau khi bước đã hiện lên màn hình: bắt đầu chạy các module tự chạy.</summary>
        public void Start()
        {
            _started = true;
            UpdateFlow();
        }

        private void OnModuleChanged()
        {
            UpdateFlow();
            EventHandler h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void UpdateFlow()
        {
            if (_updating || IsDisposed) return;
            _updating = true;
            try
            {
                bool allBeforeComplete = true;
                bool blocked = false;
                foreach (ModuleView v in _views)
                {
                    bool enable = !blocked;
                    if (v.Enabled != enable) v.Enabled = enable;
                    if (_started && v.IsAuto && !v.Started && !v.IsBusy && allBeforeComplete)
                    {
                        RunAuto(v);
                    }
                    if (!v.IsComplete)
                    {
                        allBeforeComplete = false;
                        if (v.IsAuto) blocked = true;
                    }
                }
            }
            finally
            {
                _updating = false;
            }
        }

        private async void RunAuto(ModuleView v)
        {
            try
            {
                await v.RunAutoAsync();
            }
            catch (Exception ex)
            {
                Audit.Log("MODULE_ERROR", ex.Message);
            }
        }

        /// <summary>Kết quả để ghi log. Bước không có module nào → 1 dòng DONE.</summary>
        public List<StepResultRow> CollectResults()
        {
            var rows = new List<StepResultRow>();
            foreach (ModuleView v in _views)
            {
                var m = v.Tag as StepModule;
                string name = m != null ? ModuleRegistry.NameOf(m.GetType()) : "?";
                foreach (ModuleResult r in v.GetResults()) rows.Add(new StepResultRow(name, r));
            }
            if (rows.Count == 0) rows.Add(new StepResultRow("Step", new ModuleResult("Done", "", "", "", Verdict.Done)));
            return rows;
        }

        public void CancelAll()
        {
            foreach (ModuleView v in _views)
            {
                try { v.Cancel(); }
                catch (Exception) { }
            }
        }

        /// <summary>Hiện khi 1 module bị lỗi lúc tạo giao diện (ví dụ dữ liệu quy trình sai).</summary>
        private class ErrorView : ModuleView
        {
            public ErrorView(string msg)
            {
                AddWrapLabel("Module error: " + msg, Theme.BaseBold, Theme.Fail);
                SetStatus(ModuleStatus.Fail);
            }

            public override List<ModuleResult> GetResults()
            {
                return new List<ModuleResult> { new ModuleResult("Module error", "", "", "", Verdict.Fail) };
            }
        }
    }
}
