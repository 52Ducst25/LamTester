using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;

namespace LamTester.UI.Pages
{
    /// <summary>Trang đầu tiên khi mở chương trình: bên trái đăng nhập, bên phải tạo tài khoản mới.
    /// Tài khoản tự tạo ở đây luôn là Operator (UserRepo.Register); quyền Admin chỉ do Admin cấp trong màn hình Accounts.</summary>
    [DesignerCategory("Code")]
    public class LoginPage : UserControl
    {
        private const int FieldWidth = 360;

        private readonly MainForm _main;
        private readonly Panel _card;
        private readonly ComboBox _user;
        private readonly TextBox _pwd;
        private readonly Label _err;
        private readonly TextBox _newUser;
        private readonly TextBox _newName;
        private readonly TextBox _newPwd;
        private readonly TextBox _newPwd2;
        private readonly Label _newMsg;
        private readonly Button _create;

        public LoginPage(MainForm main)
        {
            _main = main;
            BackColor = Theme.Back;

            _card = new Panel();
            _card.Size = new Size(880, 464);
            _card.BackColor = Color.White;
            Controls.Add(_card);

            // ----- Trái: đăng nhập -----
            const int left = 36;
            AddLabel("Sign in", Theme.Title, Theme.Primary, left, 24);
            AddLabel("Functional test of LAM boards", Theme.Base, Theme.Muted, left + 2, 60);

            AddLabel("Operation ID", Theme.BaseBold, Theme.Text, left, 116);
            _user = new ComboBox();
            _user.Font = Theme.Big;
            _user.DropDownStyle = ComboBoxStyle.DropDown;
            _user.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            _user.AutoCompleteSource = AutoCompleteSource.ListItems;
            _user.SetBounds(left, 140, FieldWidth, 32);
            FillUsers();
            _card.Controls.Add(_user);

            AddLabel("Password", Theme.BaseBold, Theme.Text, left, 196);
            _pwd = AddPassword(left, 220);
            _pwd.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoLogin(); } };
            _user.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _pwd.Focus(); } };

            _err = AddMessage(left);
            Button login = UiUtil.PrimaryButton("SIGN IN", FieldWidth, 48);
            login.Location = new Point(left, 392);
            login.Click += (s, e) => DoLogin();
            _card.Controls.Add(login);

            // ----- Vạch ngăn -----
            var line = new Panel();
            line.BackColor = Theme.Border;
            line.SetBounds(440, 28, 1, 408);
            _card.Controls.Add(line);

            // ----- Phải: tạo tài khoản -----
            const int right = 484;
            AddLabel("Create account", Theme.Title, Theme.Primary, right, 24);

            AddLabel("Operation ID", Theme.BaseBold, Theme.Text, right, 68);
            _newUser = AddText(right, 92);
            AddLabel("Full name", Theme.BaseBold, Theme.Text, right, 132);
            _newName = AddText(right, 156);
            AddLabel("Password (at least 4 characters)", Theme.BaseBold, Theme.Text, right, 196);
            _newPwd = AddPassword(right, 220);
            AddLabel("Repeat password", Theme.BaseBold, Theme.Text, right, 260);
            _newPwd2 = AddPassword(right, 284);
            _newUser.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _newName.Focus(); } };
            _newName.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _newPwd.Focus(); } };
            _newPwd.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _newPwd2.Focus(); } };
            _newPwd2.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoCreate(); } };

            _newMsg = AddMessage(right);
            _create = UiUtil.NeutralButton("CREATE ACCOUNT", FieldWidth, 48);
            _create.Font = Theme.BigBold;
            _create.Location = new Point(right, 392);
            _create.Click += (s, e) => DoCreate();
            _card.Controls.Add(_create);
        }

        private void AddLabel(string text, Font font, Color color, int x, int y)
        {
            Label l = UiUtil.MakeLabel(text, font, color);
            l.Location = new Point(x, y);
            _card.Controls.Add(l);
        }

        private TextBox AddText(int x, int y)
        {
            var t = new TextBox();
            t.Font = Theme.Big;
            t.SetBounds(x, y, FieldWidth, 32);
            _card.Controls.Add(t);
            return t;
        }

        private TextBox AddPassword(int x, int y)
        {
            TextBox t = AddText(x, y);
            t.UseSystemPasswordChar = true;
            return t;
        }

        /// <summary>Chỗ báo lỗi / báo kết quả (tự xuống dòng, tối đa 3 dòng phía trên nút).</summary>
        private Label AddMessage(int x)
        {
            Label l = UiUtil.MakeLabel("", Theme.BaseBold, Theme.Fail);
            l.AutoSize = false;
            l.SetBounds(x, 326, FieldWidth, 62);
            _card.Controls.Add(l);
            return l;
        }

        private void FillUsers()
        {
            _user.Items.Clear();
            try
            {
                foreach (User u in UserRepo.List().Where(x => x.Active)) _user.Items.Add(u.Username);
            }
            catch (Exception) { }
        }

        /// <summary>Nạp lại danh sách tài khoản (sau khi đồng bộ từ ổ mạng chung, hoặc vừa tạo tài khoản), giữ chữ đang gõ.</summary>
        public void RefreshUsers()
        {
            string typed = _user.Text;
            _user.BeginUpdate();
            FillUsers();
            _user.EndUpdate();
            _user.Text = typed;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            _card.Location = new Point(Math.Max(0, (Width - _card.Width) / 2), Math.Max(0, (Height - _card.Height) / 2 - 40));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) BeginInvoke(new Action(() => { if (_user.Items.Count == 1) { _user.SelectedIndex = 0; _pwd.Focus(); } else _user.Focus(); }));
        }

        private void DoLogin()
        {
            _err.Text = "";
            User u;
            try
            {
                u = UserRepo.Authenticate(_user.Text, _pwd.Text);
            }
            catch (Exception ex)
            {
                _err.Text = "Database error: " + ex.Message;
                return;
            }
            if (u == null)
            {
                _err.Text = "Wrong Operation ID or password (or the account is locked).";
                Audit.Log("LOGIN_FAIL", _user.Text);
                _pwd.SelectAll();
                _pwd.Focus();
                return;
            }
            Session.CurrentUser = u;
            _main.OnLoggedIn();
        }

        private async void DoCreate()
        {
            if (!_create.Enabled) return;
            string id = _newUser.Text.Trim();
            string name = _newName.Text.Trim();
            string pwd = _newPwd.Text;
            if (pwd != _newPwd2.Text) { ShowCreated(false, "The two passwords are not the same."); return; }
            _create.Enabled = false;
            ShowCreated(true, "Creating account...");
            string error = null;
            bool sent = true;
            try
            {
                sent = await Task.Run(() => UserRepo.Register(id, name, pwd)); // ghi lên ổ mạng chung có thể mất vài giây
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            if (IsDisposed) return; // đã đăng nhập (chuyển trang) trong lúc chờ
            _create.Enabled = true;
            if (error != null) { ShowCreated(false, error); return; }
            ShowCreated(true, "Account " + id + " - " + name + " created." + (sent ? "" : " Shared drive offline: it will be sent there automatically.") + " You can sign in now.");
            _newUser.Text = _newName.Text = _newPwd.Text = _newPwd2.Text = "";
            RefreshUsers();
            _user.Text = id;
            _pwd.Text = "";
            _pwd.Focus();
        }

        private void ShowCreated(bool ok, string text)
        {
            _newMsg.ForeColor = ok ? Theme.Pass : Theme.Fail;
            _newMsg.Text = text;
        }
    }
}
