using System;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Reports;

namespace LamTester.UI
{
    /// <summary>Xem lịch sử test: lọc theo serial / WO / ngày / kết quả, xem chi tiết từng bước, xuất CSV, in phiếu.
    /// Chỉ có 1 nguồn dữ liệu: dùng ổ mạng chung thì đọc database chung (log của mọi trạm, chạy nền), mất mạng thì tạm đọc
    /// database máy này và báo rõ; không dùng ổ mạng thì đọc database máy này.</summary>
    [DesignerCategory("Code")]
    public class LogViewerForm : Form
    {
        private SqliteDb _db;          // database của danh sách đang hiện
        private bool _dbShared;
        private int _stepsRequest;
        private int _searchRequest;
        private readonly TextBox _serial;
        private readonly DateTimePicker _from;
        private readonly DateTimePicker _to;
        private readonly ComboBox _result;
        private readonly DataGridView _runs;
        private readonly DataGridView _steps;
        private readonly Label _count;

        public LogViewerForm()
        {
            Text = "Test history";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1280, 800);
            ShowInTaskbar = false;
            BackColor = Color.White;

            var split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            Controls.Add(split);

            var filter = new FlowLayoutPanel();
            filter.Dock = DockStyle.Top;
            filter.Height = 50;
            filter.Padding = new Padding(8, 10, 8, 0);
            filter.WrapContents = false;
            Controls.Add(filter);

            filter.Controls.Add(Cap("Serial / WO"));
            _serial = new TextBox();
            _serial.Width = 180;
            _serial.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
            filter.Controls.Add(_serial);
            filter.Controls.Add(Cap("From"));
            _from = new DateTimePicker();
            _from.Format = DateTimePickerFormat.Short;
            _from.Width = 120;
            _from.Value = DateTime.Today.AddDays(-30);
            filter.Controls.Add(_from);
            filter.Controls.Add(Cap("To"));
            _to = new DateTimePicker();
            _to.Format = DateTimePickerFormat.Short;
            _to.Width = 120;
            filter.Controls.Add(_to);
            filter.Controls.Add(Cap("Result"));
            _result = new ComboBox();
            _result.DropDownStyle = ComboBoxStyle.DropDownList;
            _result.Width = 130;
            _result.Items.AddRange(new object[] { "All", RunResults.Pass, RunResults.Fail, RunResults.Stopped, RunResults.Incomplete, RunResults.Running });
            _result.SelectedIndex = 0;
            filter.Controls.Add(_result);
            Button find = UiUtil.PrimaryButton("Search", 90, 30);
            find.Font = Theme.BaseBold;
            find.Margin = new Padding(10, 0, 4, 0);
            find.Click += (s, e) => Search();
            filter.Controls.Add(find);
            _count = UiUtil.MakeLabel("", Theme.Base, Theme.Muted);
            _count.Margin = new Padding(16, 12, 0, 0);

            _runs = new DataGridView();
            UiUtil.StyleGrid(_runs);
            _runs.Dock = DockStyle.Fill;
            _runs.CellFormatting += (s, e) => UiUtil.ColorResultCell(e);
            _runs.SelectionChanged += (s, e) => ShowSteps();
            split.Panel1.Controls.Add(_runs);

            _steps = new DataGridView();
            UiUtil.StyleGrid(_steps);
            _steps.Dock = DockStyle.Fill;
            _steps.CellFormatting += (s, e) => UiUtil.ColorResultCell(e);
            split.Panel2.Controls.Add(_steps);

            var bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 56;
            bar.Padding = new Padding(8, 8, 8, 0);
            Controls.Add(bar);
            Button report = UiUtil.PrimaryButton("Print test report", 170, 40);
            report.Font = Theme.BaseBold;
            report.Click += (s, e) => Report();
            bar.Controls.Add(report);
            Button csv1 = UiUtil.NeutralButton("Export list (CSV)", 170, 40);
            csv1.Click += (s, e) => Export(_runs.DataSource as DataTable, "test_history");
            bar.Controls.Add(csv1);
            Button csv2 = UiUtil.NeutralButton("Export details (CSV)", 170, 40);
            csv2.Click += (s, e) => Export(_steps.DataSource as DataTable, "test_details_" + SelectedSerial());
            bar.Controls.Add(csv2);
            Button close = UiUtil.NeutralButton("Close", 100, 40);
            close.Click += (s, e) => Close();
            bar.Controls.Add(close);
            bar.Controls.Add(_count);

            Shown += (s, e) => { split.SplitterDistance = (int)(split.Height * 0.45); Search(); };
        }

        private static Label Cap(string text)
        {
            var l = UiUtil.MakeLabel(text, Theme.BaseBold, Theme.Text);
            l.Margin = new Padding(8, 5, 4, 0);
            return l;
        }

        private async void Search()
        {
            string res = _result.SelectedIndex <= 0 ? "" : Convert.ToString(_result.SelectedItem);
            string serial = _serial.Text;
            DateTime from = _from.Value.Date;
            DateTime to = _to.Value.Date;
            bool shared = SyncService.Enabled;
            int request = ++_searchRequest; // bấm Search nhiều lần: chỉ kết quả của lần bấm cuối được hiện
            _count.ForeColor = Theme.Muted;
            _count.Text = "Searching...";
            try
            {
                SqliteDb db = null;
                DataTable t = null;
                string note = "";
                if (shared)
                {
                    try
                    {
                        Tuple<SqliteDb, DataTable> found = await Task.Run(() =>
                            SyncService.ReadShared(m => Tuple.Create(m, RunRepo.Search(m, serial, from, to, res))));
                        db = found.Item1;
                        t = found.Item2;
                        int pending = RunRepo.PendingUpload();
                        if (pending > 0) note = "  –  " + pending + " more on this PC, not sent to the shared drive yet";
                    }
                    catch (SharedUnavailableException)
                    {
                        shared = false; // mất mạng: tạm xem log còn trên máy này
                        note = "  –  SHARED DRIVE OFFLINE: showing the tests of this PC only";
                    }
                    if (IsDisposed || request != _searchRequest) return;
                }
                if (!shared)
                {
                    db = Db.Local;
                    t = RunRepo.Search(db, serial, from, to, res);
                }
                _db = db;
                _dbShared = shared;
                _runs.DataSource = t;
                _count.ForeColor = note.Length > 0 ? Theme.Warn : Theme.Muted;
                _count.Text = t.Rows.Count + " test(s)" + (shared ? " – all stations" : "") + note;
                ShowSteps();
            }
            catch (Exception ex)
            {
                if (IsDisposed || request != _searchRequest) return;
                _count.Text = "";
                UiUtil.Error(this, ex.Message);
            }
        }

        private long SelectedRunId()
        {
            if (_runs.CurrentRow == null || _runs.Columns.Count == 0) return -1;
            object v = _runs.CurrentRow.Cells[0].Value;
            return v == null || v == DBNull.Value ? -1 : Convert.ToInt64(v);
        }

        private string SelectedSerial()
        {
            if (_runs.CurrentRow == null || _runs.Columns.Count < 2) return "";
            return Convert.ToString(_runs.CurrentRow.Cells[1].Value);
        }

        private async void ShowSteps()
        {
            long id = SelectedRunId();
            SqliteDb db = _db;
            int request = ++_stepsRequest;
            if (id < 0 || db == null)
            {
                _steps.DataSource = null;
                return;
            }
            try
            {
                DataTable t = _dbShared ? await Task.Run(() => RunRepo.StepResults(db, id)) : RunRepo.StepResults(db, id);
                if (IsDisposed || request != _stepsRequest) return; // đã chọn dòng khác trong lúc chờ
                _steps.DataSource = t;
            }
            catch (Exception ex)
            {
                if (IsDisposed || request != _stepsRequest) return;
                _steps.DataSource = null;
                _count.Text = "Cannot read the details: " + ex.Message;
            }
        }

        private async void Report()
        {
            long id = SelectedRunId();
            SqliteDb db = _db;
            if (id < 0 || db == null) return;
            try
            {
                string path = _dbShared ? await Task.Run(() => ReportBuilder.Build(db, id)) : ReportBuilder.Build(db, id);
                ReportBuilder.Open(path);
            }
            catch (Exception ex)
            {
                if (!IsDisposed) UiUtil.Error(this, ex.Message);
            }
        }

        private void Export(DataTable t, string name)
        {
            if (t == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "CSV (*.csv)|*.csv";
                foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                dlg.FileName = name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CsvExport.Save(t, dlg.FileName);
                    UiUtil.Info(this, "Exported: " + dlg.FileName);
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, ex.Message);
                }
            }
        }
    }
}
