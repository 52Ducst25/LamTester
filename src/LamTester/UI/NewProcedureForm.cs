using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LamTester.Model;

namespace LamTester.UI
{
    /// <summary>Tạo quy trình cho 1 mã board mới: tên, mã board, tài liệu, bắt đầu từ quy trình trống hoặc chép từ quy trình có sẵn.</summary>
    [DesignerCategory("Code")]
    public class NewProcedureForm : Form
    {
        private readonly List<string> _names;
        private readonly TextBox _name;
        private readonly TextBox _part;
        private readonly TextBox _doc;
        private readonly ComboBox _from;
        private readonly Label _msg;

        /// <param name="names">Tên các quy trình đã có (không được trùng; cũng là danh sách để chép).</param>
        public NewProcedureForm(IEnumerable<string> names)
        {
            _names = names.ToList();
            Text = "New procedure";
            Font = Theme.Base;
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 400);

            _name = AddBox("Procedure name, shown to the operator (example: LAM008)", 16);
            _part = AddBox("Part number of the board, written to the test log", 84);
            _doc = AddBox("Reference document, for example the TPI number (optional)", 152);

            AddCaption("Start from", 220);
            _from = new ComboBox();
            _from.DropDownStyle = ComboBoxStyle.DropDownList;
            _from.Font = Theme.Big;
            _from.SetBounds(16, 242, 488, 32);
            _from.Items.Add("Empty procedure");
            foreach (string n in _names) _from.Items.Add("Copy of " + n);
            _from.SelectedIndex = 0;
            Controls.Add(_from);

            _msg = UiUtil.MakeLabel("", Theme.BaseBold, Theme.Fail);
            _msg.Location = new Point(16, 288);
            _msg.MaximumSize = new Size(488, 0);
            Controls.Add(_msg);

            Button ok = UiUtil.PrimaryButton("Create", 130, 40);
            ok.Location = new Point(236, 344);
            ok.Click += (s, e) => Accept();
            Controls.Add(ok);
            Button cancel = UiUtil.NeutralButton("Cancel", 130, 40);
            cancel.Location = new Point(374, 344);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public string ProcedureName
        {
            get { return _name.Text.Trim(); }
        }

        public string PartNumber
        {
            get { return _part.Text.Trim(); }
        }

        public string DocumentRef
        {
            get { return _doc.Text.Trim(); }
        }

        /// <summary>Tên quy trình dùng làm mẫu; null = bắt đầu từ quy trình trống.</summary>
        public string CopyOf
        {
            get { return _from.SelectedIndex <= 0 ? null : _names[_from.SelectedIndex - 1]; }
        }

        private void AddCaption(string text, int y)
        {
            Label l = UiUtil.MakeLabel(text, Theme.BaseBold, Theme.Text);
            l.Location = new Point(14, y);
            Controls.Add(l);
        }

        private TextBox AddBox(string caption, int y)
        {
            AddCaption(caption, y);
            var t = new TextBox();
            t.Font = Theme.Big;
            t.SetBounds(16, y + 22, 488, 30);
            t.TextChanged += (s, e) => _msg.Text = "";
            Controls.Add(t);
            return t;
        }

        private void Accept()
        {
            string error = Check(ProcedureName, PartNumber, _names);
            if (error != null)
            {
                _msg.Text = error;
                return;
            }
            DialogResult = DialogResult.OK;
        }

        /// <summary>Lý do chưa tạo được; null = được.</summary>
        internal static string Check(string name, string part, IEnumerable<string> names)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Enter the procedure name.";
            if (names.Any(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase))) return "There is already a procedure named \"" + name.Trim() + "\".";
            if (string.IsNullOrWhiteSpace(part)) return "Enter the part number of the board.";
            return null;
        }

        /// <summary>Quy trình mới. source = null: trống, có sẵn 1 bước để kéo module vào.</summary>
        internal static TestProcedure Build(string name, string part, string doc, TestProcedure source)
        {
            TestProcedure p = source == null ? new TestProcedure() : ProcedureSerializer.FromXml(ProcedureSerializer.ToXml(source));
            p.Name = name;
            p.PartNumber = part;
            p.DocumentRef = doc;
            p.Description = ""; // mô tả của board mẫu không đúng cho board mới
            p.Active = true;
            p.Version = 0;
            p.DbId = 0;
            if (source == null)
            {
                var s = new TestStep();
                s.Number = "1";
                s.Text = "New step";
                p.Steps.Add(s);
            }
            return p;
        }
    }
}
