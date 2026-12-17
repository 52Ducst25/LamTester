using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>Hộp nhập 1 dòng chữ đơn giản.</summary>
    [DesignerCategory("Code")]
    public class InputBox : Form
    {
        private readonly TextBox _box;

        private InputBox(string title, string prompt, string value, bool password)
        {
            Text = title;
            Font = Theme.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(460, 150);

            var lbl = UiUtil.MakeLabel(prompt, Theme.Base, Theme.Text);
            lbl.Location = new Point(16, 14);
            lbl.MaximumSize = new Size(428, 0);
            Controls.Add(lbl);

            _box = new TextBox();
            _box.Font = Theme.Big;
            _box.Text = value ?? "";
            _box.UseSystemPasswordChar = password;
            _box.SetBounds(16, 52, 428, 30);
            Controls.Add(_box);

            Button ok = UiUtil.PrimaryButton("OK", 110, 36);
            ok.Location = new Point(218, 102);
            ok.DialogResult = DialogResult.OK;
            Controls.Add(ok);
            Button cancel = UiUtil.NeutralButton("Cancel", 110, 36);
            cancel.Location = new Point(334, 102);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        /// <summary>Trả về chuỗi đã nhập, hoặc null nếu bấm Hủy.</summary>
        public static string Show(IWin32Window owner, string title, string prompt, string value, bool password)
        {
            using (var f = new InputBox(title, prompt, value, password))
            {
                return f.ShowDialog(owner) == DialogResult.OK ? f._box.Text : null;
            }
        }

        public static string Show(IWin32Window owner, string title, string prompt, string value)
        {
            return Show(owner, title, prompt, value, false);
        }
    }
}
