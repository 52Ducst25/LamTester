using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;

namespace LamTester.UI
{
    /// <summary>Cài đặt trạm (chỉ Admin): cổng COM, lệnh SCPI, chế độ giả lập, ổ mạng chung... kèm cửa sổ thử lệnh nguồn / UUT,
    /// đồng bộ, phát hành chương trình và sao lưu database.
    /// Khi dùng ổ mạng chung: cài đặt chung đã đổi được ghi lên database chung (mọi máy nhận theo), cài đặt riêng chỉ lưu ở máy này.</summary>
    [DesignerCategory("Code")]
    public class SettingsForm : Form
    {
        private readonly AppSettings _orig;
        private readonly AppSettings _edit;
        private readonly PropertyGrid _grid;
        private readonly TextBox _cmd;
        private readonly TextBox _out;
        private ContextMenuStrip _backupMenu;
        private Button _uutButton;
        private TermiteLink _termite; // chỉ có khi đã thử lệnh UUT trong cửa sổ này

        public bool Saved { get; private set; }

        /// <summary>Đã quét / kết nối lại nguồn bằng cài đặt trong cửa sổ này (kể cả chưa Lưu) → MainForm kiểm tra lại thiết bị.</summary>
        public bool HardwareTouched { get; private set; }

        public SettingsForm()
        {
            Text = "Settings";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 720);
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;
            _orig = Session.Settings.Clone();
            _edit = Session.Settings.Clone();

            var split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.SplitterDistance = 560;
            split.FixedPanel = FixedPanel.None;
            Controls.Add(split);

            _grid = new PropertyGrid();
            _grid.Dock = DockStyle.Fill;
            _grid.SelectedObject = _edit;
            _grid.ToolbarVisible = false;
            _grid.PropertySort = PropertySort.Categorized;
            split.Panel1.Controls.Add(_grid);

            // ----- Bên phải: thử lệnh -----
            var right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Padding = new Padding(10);
            split.Panel2.Controls.Add(right);

            _out = new TextBox();
            _out.Multiline = true;
            _out.ReadOnly = true;
            _out.ScrollBars = ScrollBars.Vertical;
            _out.Font = Theme.Mono;
            _out.Dock = DockStyle.Fill;
            _out.BackColor = Color.FromArgb(248, 249, 250);
            right.Controls.Add(_out);

            var tools = new FlowLayoutPanel();
            tools.Dock = DockStyle.Top;
            tools.Height = 200; // đủ 4 hàng khi khung phải hẹp (nút TẮT output nguồn không bị che)
            right.Controls.Add(tools);

            var lbl = UiUtil.MakeLabel("Try a command (uses the settings on the left, Save not needed):", Theme.BaseBold, Theme.Text);
            tools.SetFlowBreak(lbl, true);
            tools.Controls.Add(lbl);
            _cmd = new TextBox();
            _cmd.Font = Theme.Mono;
            _cmd.Width = 260;
            _cmd.Text = "*IDN?";
            tools.Controls.Add(_cmd);
            Button q = UiUtil.NeutralButton("Query supply (?)", 120, 30);
            q.Click += async (s, e) => await PsuCommand(true);
            tools.Controls.Add(q);
            Button w = UiUtil.NeutralButton("Send to supply", 130, 30);
            w.Click += async (s, e) => await PsuCommand(false);
            tools.SetFlowBreak(w, true);
            tools.Controls.Add(w);
            Button scan = UiUtil.NeutralButton("Scan / connect supply", 170, 32);
            scan.Click += async (s, e) => await ScanPsu();
            tools.Controls.Add(scan);
            Button uut = UiUtil.NeutralButton("Send to UUT (Termite)", 180, 32);
            uut.Click += async (s, e) => await UutCommand();
            _uutButton = uut;
            FormClosed += (s, e) => { if (_termite != null) _termite.Dispose(); };
            tools.Controls.Add(uut);
            Button off = UiUtil.DangerButton("Supply output OFF", 160, 32);
            off.Font = Theme.BaseBold;
            off.Click += (s, e) =>
            {
                Session.Hardware.EmergencyOff();
                string on = Session.Hardware.StillOn();
                Log(on.Length == 0 ? "Output OFF command sent." : HardwareManager.NotOffText(on));
            };
            tools.SetFlowBreak(off, true);
            tools.Controls.Add(off);

            // ----- Dưới -----
            var bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 58;
            bar.FlowDirection = FlowDirection.RightToLeft;
            bar.Padding = new Padding(8, 8, 8, 0);
            Controls.Add(bar);
            Button cancel = UiUtil.NeutralButton("Cancel", 110, 40);
            cancel.Click += (s, e) => Close();
            bar.Controls.Add(cancel);
            Button save = UiUtil.PrimaryButton("Save", 130, 40);
            save.Click += (s, e) => Save();
            bar.Controls.Add(save);
            Button backup = UiUtil.NeutralButton("Back up database...", 180, 40);
            backup.Click += (s, e) => Backup(backup);
            bar.Controls.Add(backup);
            Button sync = UiUtil.NeutralButton("Sync now", 140, 40);
            sync.Click += (s, e) => SyncNowClicked(sync);
            bar.Controls.Add(sync);
            Button publish = UiUtil.NeutralButton("Publish program...", 180, 40);
            publish.Click += (s, e) => PublishApp();
            bar.Controls.Add(publish);
            Button instruments = UiUtil.NeutralButton("Instruments (DMM, load, supply)...", 270, 40);
            instruments.Font = Theme.BaseBold;
            instruments.Click += (s, e) => EditInstruments();
            bar.Controls.Add(instruments);

            Shown += (s, e) => split.SplitterDistance = (int)(split.Width * 0.55);

            if (SyncService.Enabled)
            {
                SyncResult last = SyncService.Last;
                Log("Database: " + SyncService.MasterFile(SyncService.SharedDir) + " (shared by all PCs: accounts, procedures, settings, test logs)");
                Log("This PC keeps a working copy in " + AppPaths.DbFile + " so testing can go on when the network is down.");
                Log(last == null ? "Not synchronized yet." : "Last sync " + last.FinishedAt.ToString("HH:mm:ss") + ": " + last.Summary());
            }
            else
            {
                Log("Database: " + AppPaths.DbFile + " (this PC only)");
                Log("To use one database for all PCs: choose the network folder in group 5 on the left, then press Save.");
            }
            Log("Test log files: " + AppPaths.LogsDir + "\\<WO>");
            Log("Settings of this PC only (not synchronized): " + string.Join(", ", AppSettings.StationLocalNames()) +
                ". All other settings are shared: change them on one PC and every PC gets them.");
            Log("COM ports available: " + string.Join(", ", HardwareManager.PortNames()));
            Log(Session.Hardware.Psu != null ? "Power supply connected: " + Session.Hardware.Psu.Idn + " (" + Session.Hardware.Psu.PortName + ")" : "Power supply not connected.");
            Log("Note: the default SCPI commands are common ones. Try *IDN?, MEAS:VOLT? ... with the real instrument and change them if needed.");
        }

        private void Log(string s)
        {
            // cửa sổ đã đóng trong lúc chờ quét nguồn / gửi lệnh: bỏ qua (không ném lỗi ra ngoài)
            if (IsDisposed || _out.IsDisposed) return;
            _out.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + (s ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n"); // TextBox chỉ xuống dòng với \r\n
        }

        /// <summary>DMM, tải điện tử, nguồn khác: khai báo ở cửa sổ riêng, lưu cùng các cài đặt khác khi bấm Save.</summary>
        private void EditInstruments()
        {
            string before = _edit.InstrumentsXml + _edit.InstrumentDriversXml;
            using (var f = new InstrumentsForm(_edit))
            {
                f.ShowDialog(this);
                if (f.HardwareTouched) HardwareTouched = true;
            }
            if (_edit.InstrumentsXml + _edit.InstrumentDriversXml != before) Log("Instruments changed. Press Save to keep the changes.");
        }

        private async System.Threading.Tasks.Task PsuCommand(bool query)
        {
            IPowerSupply p = Session.Hardware.Psu;
            if (p == null) { Log("Power supply not connected. Press \"Scan / connect supply\"."); return; }
            string c = _cmd.Text.Trim();
            if (c.Length == 0) return;
            try
            {
                if (query) Log(c + "  →  " + await p.QueryRawAsync(c));
                else { await p.WriteRawAsync(c); Log(c + "  (sent)"); }
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task ScanPsu()
        {
            Log("Scanning for the power supply...");
            HardwareTouched = true;
            try
            {
                ScanReport r = await Session.Hardware.ScanAsync(_edit, false);
                Log((r.PsuOk ? "OK: " : "NOT FOUND: ") + r.PsuText);
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task UutCommand()
        {
            string c = _cmd.Text.Trim();
            if (c.Length == 0 || c == "*IDN?") c = "GET_BOARD_VERSION";
            string port = (_edit.UutPort ?? "").Trim();
            if (port.Length == 0) { Log("UUT COM port not selected."); return; }
            TermiteLink u = _termite;
            if (u == null || u.PortName != port || u.Baud != _edit.UutBaud || u.Ending != _edit.TermiteLineEnding)
            {
                if (u != null) await System.Threading.Tasks.Task.Run(() => u.Dispose()); // đổi cài đặt: đóng Termite cũ, mở lại với cài đặt mới
                u = _termite = new TermiteLink(port, _edit.UutBaud, _edit.TermiteLineEnding);
            }
            u.Place(_out.RectangleToScreen(_out.ClientRectangle), Handle);
            Log("UUT " + port + " ← " + c + "  (Termite)");
            _uutButton.Enabled = false;
            try
            {
                string resp = await u.SendAsync(c, "_RDY", 3000, CancellationToken.None);
                Log(string.IsNullOrWhiteSpace(resp) ? "(no reply)" : resp.Trim() + "\n(read from the " + u.LastSource + ")");
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message);
            }
            finally
            {
                if (IsDisposed) u.Release(); // cửa sổ Cài đặt đã đóng trong lúc chờ
                else _uutButton.Enabled = true;
            }
        }

        /// <summary>Thư mục có truy cập được không và đã có file dữ liệu chung chưa (chạy trong hộp chờ, ổ mạng treo tối đa 8 giây).
        /// Trả về null (đã báo lỗi) nếu thư mục không truy cập được / không trả lời.</summary>
        private bool? MasterExists(string dir)
        {
            Tuple<bool?, bool?> check = BusyForm.Run(this, "Checking the shared folder...", () =>
            {
                bool? d = NetPath.DirectoryExists(dir, 8000);
                bool? f = d == true ? NetPath.FileExists(SyncService.MasterFile(dir), 8000) : (bool?)null;
                return Tuple.Create(d, f);
            });
            if (check.Item1 == false)
            {
                UiUtil.Error(this, "Cannot access the folder:\n" + dir);
                return null;
            }
            if (check.Item1 == null || check.Item2 == null)
            {
                UiUtil.Error(this, "The folder does not respond (network drive disconnected?):\n" + dir);
                return null;
            }
            return check.Item2;
        }

        private void Save()
        {
            string newDir = NetPath.Clean(_edit.SharedDir);
            _edit.SharedDir = newDir;
            string oldDir = NetPath.Clean(_orig.SharedDir);
            bool dirChanged = !NetPath.Same(newDir, oldDir);
            List<string> sharedChanged = _edit.ChangedSharedKeys(_orig);
            bool exists = false;

            if (dirChanged && newDir.Length > 0)
            {
                // Nối máy này vào thư mục chung (mới tạo hoặc đã có dữ liệu của máy khác)
                bool? found = MasterExists(newDir);
                if (found == null) return;
                exists = found.Value;
                string msg = exists
                    ? "This folder already has a shared database.\n\nThis PC will use the procedures, accounts and shared settings from the network drive " +
                      "(the old data of this PC is saved in the backup folder; Operator accounts that exist only on this PC are added to the shared database). " +
                      "The test results of this PC are sent to the network drive." +
                      (sharedChanged.Count > 0 ? "\nThe shared settings you just changed are replaced with the ones on the network drive." : "") + "\n\nContinue?"
                    : "This folder has no shared database (LAM007_shared.db) yet.\n\nThis PC will CREATE it from its own accounts, procedures, settings and test logs. " +
                      "Other PCs that select the same folder will use the same database.\n\nContinue?";
                if (!UiUtil.Confirm(this, msg)) return;
            }
            else if (!dirChanged && newDir.Length > 0 && sharedChanged.Count > 0)
            {
                // Cài đặt chung đã đổi: ghi lên ổ mạng trước (mọi máy nhận theo)
                try
                {
                    BusyForm.Run(this, "Saving the shared settings on the network drive...", () => SyncService.SaveSharedSettings(_edit, sharedChanged));
                }
                catch (Exception ex)
                {
                    if (!UiUtil.Confirm(this, "The shared settings could not be saved on the network drive:\n" + ex.Message +
                                              "\n\nSave only the settings of this PC (COM ports, station name...) and drop the changes of the shared settings?")) return;
                    _edit.CopySharedFrom(_orig);
                }
            }

            string oldMasterId = "";
            try
            {
                // Chỉ ghi những cài đặt Admin đã sửa trong cửa sổ này, lên trên cài đặt mới nhất của máy
                // (trong lúc cửa sổ mở, đồng bộ nền có thể đã nhận cài đặt chung mới từ máy khác – không được ghi đè bằng giá trị cũ).
                Action save = () =>
                {
                    AppSettings cur = AppSettings.Load();
                    cur.CopyFrom(_edit, _edit.ChangedKeys(_orig));
                    cur.Save();
                    Session.Settings = AppSettings.Load();
                    if (dirChanged) SyncService.ForgetMaster(); // lần nối tới sẽ sao lưu + lấy lại toàn bộ dữ liệu chung
                };
                if (dirChanged)
                {
                    oldMasterId = SyncService.RememberedMaster();
                    // Đổi thư mục chung: lưu + quên mã database chung cũ lúc không có lần đồng bộ nào chạy dở (lần đồng bộ dở với thư mục cũ
                    // có thể ghi lại mã cũ sau khi đã quên → lần nối thư mục mới bị coi là bản sao và đẩy dữ liệu máy này lên).
                    BusyForm.Run(this, "Saving the settings...", () => SyncService.UnderGate(save));
                }
                else
                {
                    save();
                }
                Saved = true;
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, "Cannot save: " + ex.Message);
                return;
            }

            if (dirChanged && newDir.Length > 0)
            {
                SyncResult r = BusyForm.Run(this, exists ? "Connecting to the shared database..." : "Creating the shared database...",
                    () => SyncService.SyncNow(!exists));
                if (!r.Ok && r.NeedsAdopt && ConfirmAdopt(newDir))
                {
                    r = BusyForm.Run(this, "Preparing the shared database file...", () => SyncService.SyncNow(true));
                }
                Session.Settings = AppSettings.Load();
                if (r.Ok)
                {
                    UiUtil.Info(this, "Connected to the shared database:\n" + r.Summary());
                }
                else if (!exists)
                {
                    // Đã tạo xong file dữ liệu chung (r.Created: lỗi ở bước sau) thì chắc chắn đã có; chưa chắc thì xem lại thư mục
                    bool masterOnShare = r.Created;
                    if (!masterOnShare)
                    {
                        bool? createdAnyway = BusyForm.Run(this, "Checking the shared folder...", () => NetPath.FileExists(SyncService.MasterFile(newDir), 8000));
                        masterOnShare = createdAnyway == true;
                    }
                    if (masterOnShare)
                    {
                        // File dữ liệu chung đã có (đã tạo xong, lỗi ở bước sau – hoặc máy khác vừa tạo): giữ thư mục mới, đồng bộ nền tự làm tiếp
                        UiUtil.Error(this, "The shared database is in the new folder but the synchronization did not finish:\n" + ErrorWithWarning(r) +
                                           "\n\nThe program tries again every " + SyncService.IntervalSeconds + " seconds.");
                    }
                    else
                    {
                        // Chưa tạo được: trả thư mục chung về như cũ (đồng bộ nền không bao giờ tự tạo dữ liệu chung, giữ lại sẽ báo lỗi mãi)
                        bool revertShared = oldDir.Length > 0 && sharedChanged.Count > 0;
                        string revertError = null;
                        try
                        {
                            BusyForm.Run(this, "Restoring the old settings...", () => SyncService.UnderGate(() =>
                            {
                                AppSettings back = AppSettings.Load();
                                back.SharedDir = oldDir;
                                // cài đặt chung sửa trong lần này chưa được ghi lên ổ mạng cũ → bỏ (nếu giữ, lần đồng bộ sau cũng bị thay lại)
                                if (revertShared) back.CopyFrom(_orig, sharedChanged);
                                back.Save();
                                Session.Settings = AppSettings.Load();
                                SyncService.RememberMaster(oldMasterId); // vẫn là bản sao của database chung cũ như trước
                            }));
                        }
                        catch (Exception ex)
                        {
                            revertError = ex.Message;
                        }
                        if (revertError == null)
                        {
                            UiUtil.Error(this, "The shared database could not be created:\n" + ErrorWithWarning(r) +
                                               "\n\nThe shared folder stays as before (" + (oldDir.Length == 0 ? "this PC works alone" : oldDir) + "). " +
                                               (revertShared ? "The changes of the SHARED settings were NOT applied. " : "") +
                                               "The settings of this PC were saved. Check that you can write to the folder, then try again.");
                        }
                        else
                        {
                            try { Session.Settings = AppSettings.Load(); }
                            catch (Exception) { }
                            UiUtil.Error(this, "The shared database could not be created:\n" + ErrorWithWarning(r) +
                                               "\n\nThe old shared folder could NOT be restored (" + revertError + ").\nThe shared folder of this PC is still:\n" +
                                               newDir + "\nOpen Settings, correct \"Shared folder\" and press Save.");
                        }
                    }
                }
                else
                {
                    UiUtil.Error(this, "The settings were saved but the shared database could not be connected:\n" + ErrorWithWarning(r) +
                                       "\n\nThe program tries again every " + SyncService.IntervalSeconds + " seconds.");
                }
            }
            Close();
        }

        /// <summary>Lỗi đồng bộ kèm các cảnh báo đã có trước khi lỗi (ví dụ ảnh đã đổi tên lúc chép dữ liệu lên – việc đó đã xong).</summary>
        private static string ErrorWithWarning(SyncResult r)
        {
            return r.Error + (string.IsNullOrEmpty(r.Warning) ? "" : "\n\nWarning: " + r.Warning);
        }

        private void SyncNowClicked(Button b)
        {
            if (!SyncService.Enabled)
            {
                Log("No shared database in use. Select the \"Shared folder\" (group 5), then press Save.");
                return;
            }
            if (!NetPath.Same(_edit.SharedDir, Session.Settings.SharedDir))
            {
                Log("The shared folder was changed: press Save first.");
                return;
            }
            string dir = SyncService.SharedDir;
            bool? exists = MasterExists(dir);
            if (exists == null) return;
            bool create = false;
            if (exists == false)
            {
                // File chung bị xóa / đổi tên (ví dụ để khôi phục): chỉ tạo mới khi Admin xác nhận
                if (!UiUtil.Confirm(this, "Shared database file not found:\n" + SyncService.MasterFile(dir) +
                                          "\n\nCREATE a NEW shared database from the data of this PC?\n" +
                                          "The other PCs will connect to the new database (the data of each PC is backed up first).\n" +
                                          "To use a backup instead: choose No, copy the backup to the shared folder with the name " +
                                          SyncService.MasterFileName + " and press Sync now.")) return;
                create = true;
            }
            Log("Synchronizing with " + dir + " ...");
            SyncResult r = BusyForm.Run(this, "Synchronizing with the shared database...", () => SyncService.SyncNow(create));
            if (!r.Ok && r.NeedsAdopt && ConfirmAdopt(dir))
            {
                Log("Using the existing file as the shared database...");
                r = BusyForm.Run(this, "Preparing the shared database file...", () => SyncService.SyncNow(true));
            }
            Log(r.Ok ? "Done: " + r.Summary() : r.Summary());
        }

        /// <summary>File dữ liệu chung có sẵn nhưng chưa có mã nhận diện: hỏi Admin có nhận file đó làm dữ liệu chung không.</summary>
        private bool ConfirmAdopt(string dir)
        {
            return UiUtil.Confirm(this, "The file " + SyncService.MasterFile(dir) + " has not been used as a shared database before.\n\n" +
                                        "This is normal when you copied test_log.db from a PC and renamed it.\n\n" +
                                        "Use this file as the shared database for all PCs? (Tables that are still empty are filled from this PC.)\n\n" +
                                        "If you are not sure, choose No, rename or delete that file, then press \"Sync now\" to create a new shared database.");
        }

        private void PublishApp()
        {
            if (!SyncService.Enabled)
            {
                Log("No shared folder in use, so the program cannot be published.");
                return;
            }
            string shared = SyncService.SharedDir;
            string dir = AppUpdater.AppDir(shared);
            if (!UiUtil.Confirm(this, "Copy the program running on this PC to:\n" + dir + "\\<version code>" +
                                      "\n\nOther PCs (with \"Update the program automatically\" on) change to exactly this version when the program starts " +
                                      "(also when it is older than their version).\nOnly do this when this version has been checked carefully. Continue?")) return;
            try
            {
                int n = BusyForm.Run(this, "Publishing the program...", () => AppUpdater.Publish(shared));
                Log("Published " + n + " file(s) to " + dir);
            }
            catch (Exception ex)
            {
                Log("Publish ERROR: " + ex.Message);
                UiUtil.Error(this, "The program could not be published:\n" + ex.Message);
            }
        }

        private void Backup(Control anchor)
        {
            if (!SyncService.Enabled)
            {
                BackupTo(false);
                return;
            }
            if (_backupMenu == null)
            {
                _backupMenu = new ContextMenuStrip();
                _backupMenu.Items.Add("Shared database (" + SyncService.MasterFileName + ")", null, (s, e) => BackupTo(true));
                _backupMenu.Items.Add("Working copy of this PC (test_log.db)", null, (s, e) => BackupTo(false));
            }
            _backupMenu.Show(anchor, new Point(0, anchor.Height));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _backupMenu != null) _backupMenu.Dispose();
            base.Dispose(disposing);
        }

        private void BackupTo(bool shared)
        {
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "SQLite database (*.db)|*.db";
                dlg.FileName = (shared ? "LAM007_shared_backup_" : "test_log_backup_") + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".db";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string file = dlg.FileName;
                try
                {
                    BusyForm.Run(this, "Backing up the database...", () =>
                    {
                        if (shared) SyncService.BackupShared(file);
                        else Db.Local.BackupTo(file);
                    });
                    Audit.Log("DB_BACKUP", (shared ? "shared → " : "") + file);
                    UiUtil.Info(this, "Backup saved:\n" + file);
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, "Backup failed: " + ex.Message);
                }
            }
        }
    }
}
