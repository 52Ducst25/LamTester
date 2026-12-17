using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Model;

namespace LamTester.UI.Pages
{
    /// <summary>Chọn mã board (quy trình) trước khi test: mỗi quy trình đang dùng là 1 nút lớn. Hiện sau khi đăng nhập khi có từ 2 quy trình trở lên,
    /// hoặc khi bấm "Change board". Không chọn sẵn quy trình nào, để không test nhầm board. Chọn xong thì kiểm tra thiết bị mà board đó cần.</summary>
    [DesignerCategory("Code")]
    public class BoardPage : UserControl
    {
        private readonly MainForm _main;
        private readonly Panel _card;
        private readonly FlowLayoutPanel _list;
        private readonly Label _msg;

        public BoardPage(MainForm main)
        {
            _main = main;
            BackColor = Theme.Back;

            _card = new Panel();
            _card.Size = new Size(820, 560);
            _card.BackColor = Color.White;
            Controls.Add(_card);

            var title = UiUtil.MakeLabel("Select the board to test", Theme.Title, Theme.Primary);
            title.Location = new Point(28, 22);
            _card.Controls.Add(title);

            _msg = UiUtil.MakeLabel("", Theme.Base, Theme.Muted);
            _msg.Location = new Point(30, 62);
            _msg.MaximumSize = new Size(760, 0);
            _card.Controls.Add(_msg);

            _list = new FlowLayoutPanel();
            _list.FlowDirection = FlowDirection.TopDown;
            _list.WrapContents = false;
            _list.AutoScroll = true;
            _list.SetBounds(28, 94, 776, 446);
            _card.Controls.Add(_list);

            Reload();
        }

        /// <summary>Nạp lại danh sách (Admin vừa thêm / ẩn quy trình, kể cả từ máy khác).</summary>
        public void Reload()
        {
            List<TestProcedure> procs;
            try
            {
                procs = ProcedureRepo.LatestActive();
            }
            catch (Exception ex)
            {
                _msg.ForeColor = Theme.Fail;
                _msg.Text = "Database error: " + ex.Message;
                return;
            }
            _list.SuspendLayout();
            while (_list.Controls.Count > 0) _list.Controls[0].Dispose();
            foreach (TestProcedure p in procs)
            {
                string name = p.Name;
                Button b = UiUtil.NeutralButton(name + "\n" + Details(p), 744, 72);
                b.UseMnemonic = false;
                b.Font = Theme.BigBold;
                b.TextAlign = ContentAlignment.MiddleLeft;
                b.Padding = new Padding(14, 0, 8, 0);
                b.Margin = new Padding(0, 0, 0, 10);
                b.Click += (s, e) => _main.SelectBoard(name);
                _list.Controls.Add(b);
            }
            _list.ResumeLayout();
            _msg.ForeColor = Theme.Muted;
            _msg.Text = procs.Count > 0
                ? "The selected procedure is used for every board until you press \"Change board\" or sign out."
                : "No procedure available. An Admin must create one in \"Edit procedure\".";
        }

        internal static string Details(TestProcedure p)
        {
            return (string.IsNullOrWhiteSpace(p.PartNumber) ? "no part number" : "Part number " + p.PartNumber.Trim()) +
                   "   ·   version " + p.Version + ", " + p.Steps.Count + (p.Steps.Count == 1 ? " step" : " steps");
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            _card.Location = new Point(Math.Max(0, (Width - _card.Width) / 2), Math.Max(0, (Height - _card.Height) / 2 - 20));
        }
    }
}
