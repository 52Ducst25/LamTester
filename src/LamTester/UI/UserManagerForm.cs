using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LamTester.Data;

namespace LamTester.UI
{
    /// <summary>Quản lý tài khoản (chỉ Admin): thêm operator, sửa quyền, đặt lại mật khẩu, khóa/mở.</summary>
    [DesignerCategory("Code")]
    public class UserManagerForm : Form
    {
        private readonly DataGridView _grid;
        private List<User> _users = new List<User>();

        public UserManagerForm()
        {
            Text = "Accounts";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(900, 560);
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;

            _grid = new DataGridView();
            UiUtil.StyleGrid(_grid);
            _grid.Dock = DockStyle.Fill;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) EditUser(); };
            Controls.Add(_grid);

            if (SyncService.Enabled)
            {
                var note = new Label();
                note.Dock = DockStyle.Top;
                note.Height = 30;
                note.Padding = new Padding(8, 0, 0, 0);
                note.TextAlign = ContentAlignment.MiddleLeft;
                note.ForeColor = Theme.Primary;
                note.Text = "The accounts are shared by all PCs (shared database). Changes are saved on the network drive – a network connection is needed.";
                Controls.Add(note);
            }

            var bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 60;
            bar.Padding = new Padding(8, 8, 8, 0);
            Controls.Add(bar);

            Button add = UiUtil.PrimaryButton("+ Add account", 180, 42);
            add.Click += (s, e) => AddUser();
            bar.Controls.Add(add);
            Button edit = UiUtil.NeutralButton("Edit name / role", 150, 42);
            edit.Click += (s, e) => EditUser();
            bar.Controls.Add(edit);
            Button pwd = UiUtil.NeutralButton("Reset password", 160, 42);
            pwd.Click += (s, e) => ResetPassword();
            bar.Controls.Add(pwd);
            Button lockBtn = UiUtil.NeutralButton("Lock / Unlock", 150, 42);
            lockBtn.Click += (s, e) => ToggleActive();
            bar.Controls.Add(lockBtn);
            Button close = UiUtil.NeutralButton("Close", 100, 42);
            close.Click += (s, e) => Close();
            bar.Controls.Add(close);

            Reload();
        }

        private void Reload()
        {
            _users = UserRepo.List();
            _grid.DataSource = _users.Select(u => new
            {
                TenDangNhap = u.Username,
                HoTen = u.FullName,
                Quyen = u.Role,
                TrangThai = u.Active ? "Active" : "LOCKED",
                NgayTao = u.CreatedAt,
                DangNhapCuoi = u.LastLogin
            }).ToList();
            string[] headers = { "Operation ID", "Full name", "Role", "Status", "Created", "Last sign-in" };
            for (int i = 0; i < headers.Length && i < _grid.Columns.Count; i++) _grid.Columns[i].HeaderText = headers[i];
        }

        private User Selected()
        {
            if (_grid.CurrentRow == null) return null;
            int i = _grid.CurrentRow.Index;
            return i >= 0 && i < _users.Count ? _users[i] : null;
        }

        private void AddUser()
        {
            using (var d = new UserEditDialog(null))
            {
                if (d.ShowDialog(this) == DialogResult.OK) Reload();
            }
        }

        private void EditUser()
        {
            User u = Selected();
            if (u == null) return;
            using (var d = new UserEditDialog(u))
            {
                if (d.ShowDialog(this) == DialogResult.OK) Reload();
            }
        }

        private void ResetPassword()
        {
            User u = Selected();
            if (u == null) return;
            string p1 = InputBox.Show(this, "Reset password", "New password for '" + u.Username + "' (at least 4 characters):", "", true);
            if (p1 == null) return;
            string p2 = InputBox.Show(this, "Reset password", "Repeat the new password:", "", true);
            if (p2 == null) return;
            if (p1 != p2) { UiUtil.Error(this, "The two passwords are not the same."); return; }
            try
            {
                BusyForm.Run(this, "Changing the password...", () => UserRepo.SetPassword(u.Id, p1));
                UiUtil.Info(this, "Password changed for " + u.Username + ".");
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, ex.Message);
            }
        }

        private void ToggleActive()
        {
            User u = Selected();
            if (u == null) return;
            if (Session.CurrentUser != null && u.Id == Session.CurrentUser.Id && u.Active)
            {
                UiUtil.Error(this, "You cannot lock the account you are signed in with.");
                return;
            }
            try
            {
                BusyForm.Run(this, u.Active ? "Locking the account..." : "Unlocking the account...", () => UserRepo.SetActive(u.Id, !u.Active));
                Reload();
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, ex.Message);
            }
        }
    }
}
