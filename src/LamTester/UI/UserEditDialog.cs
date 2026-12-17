using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using LamTester.Data;

namespace LamTester.UI
{
    /// <summary>Admin tạo tài khoản mới hoặc sửa tên/quyền (mở từ màn hình Accounts).</summary>
    [DesignerCategory("Code")]
    public class UserEditDialog : Form
    {
        private readonly User _user;
        private readonly TextBox _username;
        private readonly TextBox _fullName;
        private readonly ComboBox _role;
        private readonly TextBox _pwd;
        private readonly TextBox _pwd2;
        private readonly Label _err;

        public UserEditDialog(User user)
        {
            _user = user;
            bool isNew = user == null;
            Text = isNew ? "Add account" : "Edit account";
            Font = Theme.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;

            int y = 16;
            _username = Field("Operation ID", ref y);
            _username.Text = isNew ? "" : user.Username;
            _username.ReadOnly = !isNew;
            _fullName = Field("Full name", ref y);
            _fullName.Text = isNew ? "" : user.FullName;

            var lr = UiUtil.MakeLabel("Role", Theme.BaseBold, Theme.Text);
            lr.Location = new Point(16, y);
            Controls.Add(lr);
            _role = new ComboBox();
            _role.DropDownStyle = ComboBoxStyle.DropDownList;
            _role.Font = Theme.Big;
            _role.Items.Add(Roles.Operator);
            _role.Items.Add(Roles.Admin);
            _role.SelectedItem = isNew ? Roles.Operator : user.Role;
            if (_role.SelectedIndex < 0) _role.SelectedIndex = 0;
            _role.SetBounds(16, y + 22, 408, 30);
            Controls.Add(_role);
            y += 62;

            if (isNew)
            {
                _pwd = Field("Password (at least 4 characters)", ref y);
                _pwd.UseSystemPasswordChar = true;
                _pwd2 = Field("Repeat password", ref y);
                _pwd2.UseSystemPasswordChar = true;
            }

            _err = UiUtil.MakeLabel("", Theme.BaseBold, Theme.Fail);
            _err.Location = new Point(16, y);
            _err.MaximumSize = new Size(408, 0);
            Controls.Add(_err);

            // chiều cao theo số ô nhập: chừa 2 dòng báo lỗi + hàng nút
            ClientSize = new Size(440, y + 44 + 60);

            Button ok = UiUtil.PrimaryButton(isNew ? "Create" : "Save", 120, 40);
            ok.Location = new Point(188, ClientSize.Height - 56);
            ok.Click += (s, e) => Save();
            Controls.Add(ok);
            Button cancel = UiUtil.NeutralButton("Cancel", 110, 40);
            cancel.Location = new Point(314, ClientSize.Height - 56);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        private TextBox Field(string label, ref int y)
        {
            var l = UiUtil.MakeLabel(label, Theme.BaseBold, Theme.Text);
            l.Location = new Point(16, y);
            Controls.Add(l);
            var t = new TextBox();
            t.Font = Theme.Big;
            t.SetBounds(16, y + 22, 408, 30);
            Controls.Add(t);
            y += 62;
            return t;
        }

        private void Save()
        {
            _err.Text = "";
            try
            {
                string role = Convert.ToString(_role.SelectedItem);
                string username = _username.Text;
                string fullName = UserRepo.CheckName(_fullName.Text);
                // ghi lên ổ mạng chung có thể mất vài giây: chạy nền trong hộp chờ
                if (_user == null)
                {
                    // ô mật khẩu chỉ có khi tạo tài khoản mới (sửa tài khoản thì không có ô này: _pwd = null)
                    string pwd = _pwd.Text;
                    if (pwd != _pwd2.Text) { _err.Text = "The two passwords are not the same."; return; }
                    BusyForm.Run(this, "Saving the account...", () => UserRepo.Create(username, fullName, role, pwd));
                }
                else
                {
                    long id = _user.Id;
                    BusyForm.Run(this, "Saving the account...", () => UserRepo.Update(id, fullName, role));
                }
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                _err.Text = ex.Message;
            }
        }
    }
}
