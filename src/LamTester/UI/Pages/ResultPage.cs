using System;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Reports;

namespace LamTester.UI.Pages
{
    /// <summary>Kết quả cuối: PASS/FAIL thật to, danh sách mục FAIL, nơi lưu file log, in phiếu, test board tiếp theo.</summary>
    [DesignerCategory("Code")]
    public class ResultPage : UserControl
    {
        private readonly MainForm _main;
        private readonly long _runId;
        private readonly Panel _card;

        public ResultPage(MainForm main, long runId)
        {
            _main = main;
            _runId = runId;
            BackColor = Theme.Back;

            RunInfo run = RunRepo.Get(runId);
            string result = run != null ? run.Result : "?";
            bool pass = result == RunResults.Pass;
            bool fail = result == RunResults.Fail;

            _card = new Panel();
            _card.Size = new Size(860, 600);
            _card.BackColor = Color.White;
            Controls.Add(_card);

            var banner = new Label();
            banner.Text = result;
            banner.Font = Theme.Huge;
            banner.ForeColor = Color.White;
            banner.BackColor = pass ? Theme.Pass : (fail ? Theme.Fail : Theme.Warn);
            banner.TextAlign = ContentAlignment.MiddleCenter;
            banner.SetBounds(0, 0, 860, 130);
            _card.Controls.Add(banner);

            string line = run == null ? "" :
                (run.NoSerial ? "" : "SN: " + run.Serial + "     ·     ") +
                (string.IsNullOrEmpty(run.WorkOrder) ? "" : "WO: " + run.WorkOrder + "     ·     ") +
                run.ProcedureName + " v" + run.ProcedureVersion + "     ·     " + run.Operator +
                "\r\n" + run.StartedAt + "  →  " + run.FinishedAt + (run.Simulated ? "     ·     SIMULATION" : "");
            var info = UiUtil.MakeLabel(line, Theme.Big, Theme.Text);
            info.Location = new Point(24, 146);
            info.MaximumSize = new Size(810, 0);
            _card.Controls.Add(info);

            if (run != null && !string.IsNullOrEmpty(run.Remark))
            {
                var rem = UiUtil.MakeLabel("Remark: " + run.Remark, Theme.Base, Theme.Muted);
                rem.Location = new Point(24, 204);
                rem.MaximumSize = new Size(810, 0);
                _card.Controls.Add(rem);
            }

            var grid = new DataGridView();
            UiUtil.StyleGrid(grid);
            grid.SetBounds(24, 260, 812, 222);
            grid.CellFormatting += (s, e) => UiUtil.ColorResultCell(e);
            bool anyFail = fail; // không đọc được dữ liệu: vẫn hiện bảng khi lượt test FAIL
            try
            {
                DataTable fails = Db.Query(
                    "SELECT section AS [Section], step_no AS [Step], attempt AS [Attempt], item AS [Item], expected AS [Expected], " +
                    "measured AS [Measured / observed], unit AS [Unit], result AS [Result] FROM step_results WHERE run_id=@id AND result='FAIL' ORDER BY id",
                    "@id", runId);
                anyFail = fails.Rows.Count > 0;
                grid.DataSource = fails;
            }
            catch (Exception) { }
            grid.Visible = anyFail;
            _card.Controls.Add(grid);

            var lf = UiUtil.MakeLabel(anyFail ? "FAIL items:" : "No FAIL items.", Theme.BaseBold, anyFail ? Theme.Fail : (pass ? Theme.Pass : Theme.Muted));
            lf.Location = new Point(24, 236);
            _card.Controls.Add(lf);

            // File log đã tự ghi lúc kết thúc test (RunnerPage.Finish): hiện nơi lưu, bấm để mở thư mục
            string log = TestLog.PathOf(run);
            var path = UiUtil.MakeLabel(log != null ? "Log saved: " + log : "The log file could not be saved. It will be written again the next time the program starts.",
                Theme.Small, log != null ? Theme.Primary : Theme.Fail);
            path.AutoSize = false;
            path.AutoEllipsis = true;
            path.SetBounds(24, 488, 812, 20);
            if (log != null)
            {
                path.Cursor = Cursors.Hand;
                path.Click += (s, e) => OpenFolder(log);
            }
            _card.Controls.Add(path);

            Button print = UiUtil.NeutralButton("Open / print test log", 240, 60);
            print.Font = Theme.BigBold;
            print.Location = new Point(24, 514);
            print.Click += (s, e) => PrintReport();
            _card.Controls.Add(print);

            Button next = UiUtil.PrimaryButton("TEST NEXT BOARD  ▶", 380, 60);
            next.Location = new Point(456, 514);
            next.Click += (s, e) => _main.GoScan();
            _card.Controls.Add(next);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            _card.Location = new Point(Math.Max(0, (Width - _card.Width) / 2), Math.Max(0, (Height - _card.Height) / 2 - 20));
        }

        private void OpenFolder(string file)
        {
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\"");
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, ex.Message);
            }
        }

        private void PrintReport()
        {
            try
            {
                ReportBuilder.Open(TestLog.PathOf(RunRepo.Get(_runId)) ?? ReportBuilder.Build(_runId));
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, "Cannot open the test log: " + ex.Message);
            }
        }
    }
}
