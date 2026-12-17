using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.Modules;

namespace LamTester.UI
{
    /// <summary>
    /// Trình sửa quy trình (chỉ Admin).
    ///   Trái: danh sách bước (kéo để đổi thứ tự).  Giữa: thuộc tính bước + các module của bước.
    ///   Phải: hộp công cụ module (kéo vào bước, hoặc double-click) + thuộc tính module.
    /// Lưu = tạo phiên bản mới (bản cũ vẫn giữ trong database, log test ghi rõ phiên bản đã dùng).
    /// </summary>
    [DesignerCategory("Code")]
    public class ProcedureEditorForm : Form
    {
        private class DragPayload
        {
            public string Kind;      // "tool", "step", "module"
            public int Index;
            public ModuleType Type;
        }

        private TestProcedure _proc;
        private string _loadedName = "";
        private int _loadedVersion;
        /// <summary>Phiên bản mới nhất (của quy trình tên _loadedName) mà Admin đã thấy lúc mở – để phát hiện Admin máy khác lưu chen vào.
        /// Khác _loadedVersion khi mở bản cũ để khôi phục.</summary>
        private int _baseLatest;
        private bool _dirty;
        private bool _loadingCombo;

        private readonly ComboBox _procCombo;
        private readonly Label _status;
        private readonly ListBox _steps;
        private readonly ListBox _modules;
        private readonly ListBox _toolbox;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Dictionary<Type, Color> _toolColors = new Dictionary<Type, Color>();
        private int _lastTool = -1, _hoverTool = -1;
        private readonly PropertyGrid _stepGrid;
        private readonly PropertyGrid _moduleGrid;
        private readonly Label _moduleHeader;
        private readonly FlowLayoutPanel _testBar;

        /// <summary>Đã đổi cổng hoặc thử kết nối thiết bị → MainForm phải kiểm tra lại thiết bị.</summary>
        public bool HardwareTouched { get; private set; }

        private Point _dragStart;
        private int _dragIndex = -1;

        public ProcedureEditorForm()
        {
            Text = "Edit test procedure";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1500, 900);
            WindowState = FormWindowState.Maximized;
            ShowInTaskbar = false;
            BackColor = Theme.Back;
            KeyPreview = true;

            // ================= Khung chính =================
            var mainSplit = new SplitContainer();
            mainSplit.Dock = DockStyle.Fill;
            mainSplit.FixedPanel = FixedPanel.Panel1;
            Controls.Add(mainSplit);

            var rightSplit = new SplitContainer();
            rightSplit.Dock = DockStyle.Fill;
            rightSplit.FixedPanel = FixedPanel.Panel2;
            mainSplit.Panel2.Controls.Add(rightSplit);

            var centerSplit = new SplitContainer();
            centerSplit.Dock = DockStyle.Fill;
            centerSplit.Orientation = Orientation.Horizontal;
            rightSplit.Panel1.Controls.Add(centerSplit);

            var toolSplit = new SplitContainer();
            toolSplit.Dock = DockStyle.Fill;
            toolSplit.Orientation = Orientation.Horizontal;
            rightSplit.Panel2.Controls.Add(toolSplit);

            // ----- Danh sách bước -----
            _steps = MakeList(48);
            _steps.DrawItem += DrawStep;
            _steps.SelectedIndexChanged += (s, e) => OnStepSelected();
            _steps.AllowDrop = true;
            _steps.MouseDown += (s, e) => BeginDragTrack(_steps, e);
            _steps.MouseMove += (s, e) => DragMove(_steps, e, "step");
            _steps.DragOver += StepsDragOver;
            _steps.DragDrop += StepsDragDrop;
            AddWithHeader(mainSplit.Panel1, _steps, "Steps (drag to change the order)",
                Buttons(
                    Btn("+ Add step", (s, e) => AddStep()),
                    Btn("Duplicate", (s, e) => DuplicateStep()),
                    Btn("Delete", (s, e) => DeleteStep()),
                    Btn("▲", (s, e) => MoveStep(-1), 40),
                    Btn("▼", (s, e) => MoveStep(1), 40)));

            // ----- Thuộc tính bước -----
            _stepGrid = new PropertyGrid();
            _stepGrid.ToolbarVisible = false;
            _stepGrid.PropertySort = PropertySort.Categorized;
            _stepGrid.PropertyValueChanged += (s, e) => { StoreTypedPicture(_stepGrid, e); MarkDirty(); _steps.Invalidate(); };
            AddWithHeader(centerSplit.Panel1, _stepGrid, "Selected step", null);

            // ----- Module của bước -----
            _modules = MakeList(46);
            _modules.DrawItem += DrawModule;
            _modules.SelectedIndexChanged += (s, e) => OnModuleSelected();
            _modules.AllowDrop = true;
            _modules.MouseDown += (s, e) => BeginDragTrack(_modules, e);
            _modules.MouseMove += (s, e) => DragMove(_modules, e, "module");
            _modules.DragOver += ModulesDragOver;
            _modules.DragDrop += ModulesDragDrop;
            _moduleHeader = AddWithHeader(centerSplit.Panel2, _modules, "Modules of the step (drag from the toolbox to here)",
                Buttons(
                    Btn("Delete module", (s, e) => DeleteModule()),
                    Btn("Duplicate", (s, e) => DuplicateModule()),
                    Btn("▲", (s, e) => MoveModule(-1), 40),
                    Btn("▼", (s, e) => MoveModule(1), 40),
                    Btn("▶ Preview step", (s, e) => Preview(), 140)));

            // ----- Hộp công cụ -----
            // Mỗi module 1 dòng, chia nhóm: phải thấy được hết module mà không cần cuộn
            _toolbox = MakeList(ToolHeight);
            _toolbox.DrawMode = DrawMode.OwnerDrawVariable;
            _toolbox.MeasureItem += (s, e) => e.ItemHeight = e.Index >= 0 && _toolbox.Items[e.Index] is string ? ToolGroupHeight : ToolHeight;
            _toolbox.DrawItem += DrawTool;
            string group = null;
            foreach (ModuleType t in ModuleRegistry.All)
            {
                if (t.Group != group) _toolbox.Items.Add(group = t.Group);
                _toolbox.Items.Add(t);
                _toolColors[t.Type] = Accent(t.Create());
            }
            _toolbox.SelectedIndexChanged += (s, e) => SkipGroupRow();
            _toolbox.MouseDown += (s, e) =>
            {
                BeginDragTrack(_toolbox, e);
                if (_dragIndex >= 0 && !(_toolbox.Items[_dragIndex] is ModuleType)) _dragIndex = -1; // dòng tên nhóm: không kéo được
            };
            _toolbox.MouseMove += (s, e) =>
            {
                ShowToolTip(_toolbox.IndexFromPoint(e.Location));
                DragMove(_toolbox, e, "tool");
            };
            _toolbox.MouseDoubleClick += (s, e) =>
            {
                // xét đúng dòng dưới chuột: bấm vào tên nhóm thì dòng đang chọn đã nhảy sang module bên cạnh (SkipGroupRow)
                int i = _toolbox.IndexFromPoint(e.Location);
                var t = i >= 0 && i < _toolbox.Items.Count ? _toolbox.Items[i] as ModuleType : null;
                if (t != null) InsertModule(t, _modules.Items.Count);
            };
            AddWithHeader(toolSplit.Panel1, _toolbox, "Toolbox: " + ModuleRegistry.All.Count + " modules (drag into the step, or double-click)", null);

            // ----- Thuộc tính module -----
            _moduleGrid = new PropertyGrid();
            _moduleGrid.ToolbarVisible = false;
            _moduleGrid.PropertySort = PropertySort.Categorized;
            _moduleGrid.PropertyValueChanged += (s, e) =>
            {
                if (e.ChangedItem != null && e.ChangedItem.PropertyDescriptor != null && e.ChangedItem.PropertyDescriptor.Name == "Connection")
                {
                    HardwareTouched = true; // cổng là cài đặt của máy này, đã lưu xong; quy trình không đổi
                    return;
                }
                StoreTypedPicture(_moduleGrid, e);
                MarkDirty();
                _modules.Invalidate();
                _steps.Invalidate();
            };
            _testBar = Buttons(Btn("Test connection", async (s, e) => await TestConnection(), 160));
            _testBar.Visible = false;
            AddWithHeader(toolSplit.Panel2, _moduleGrid, "Module properties", _testBar);

            // ================= Thanh công cụ trên =================
            var top = new FlowLayoutPanel();
            top.Dock = DockStyle.Top;
            top.Height = 54;
            top.Padding = new Padding(8, 8, 8, 0);
            top.WrapContents = false;
            top.BackColor = Color.White;
            Controls.Add(top);

            var lp = UiUtil.MakeLabel("Procedure:", Theme.BaseBold, Theme.Text);
            lp.Margin = new Padding(0, 10, 4, 0);
            top.Controls.Add(lp);
            _procCombo = new ComboBox();
            _procCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _procCombo.Font = Theme.Big;
            _procCombo.Width = 180;
            _procCombo.Margin = new Padding(0, 4, 8, 0);
            _procCombo.SelectedIndexChanged += (s, e) => OnComboChanged();
            top.Controls.Add(_procCombo);
            top.Controls.Add(Btn("New procedure", (s, e) => NewProcedure(), 130));
            top.Controls.Add(Btn("Procedure info", (s, e) => EditProcedureInfo(), 130));
            top.Controls.Add(Btn("Version history", (s, e) => ShowVersions(), 130));
            top.Controls.Add(Btn("Import XML", (s, e) => ImportXml(), 100));
            top.Controls.Add(Btn("Export XML", (s, e) => ExportXml(), 100));
            Button save = UiUtil.PrimaryButton("Save new version", 190, 38);
            save.Font = Theme.BaseBold;
            save.Margin = new Padding(16, 0, 8, 0);
            save.Click += (s, e) => SaveVersion();
            top.Controls.Add(save);
            _status = UiUtil.MakeLabel("", Theme.BaseBold, Theme.Muted);
            _status.Margin = new Padding(8, 10, 0, 0);
            top.Controls.Add(_status);

            Shown += (s, e) =>
            {
                mainSplit.SplitterDistance = 430;
                rightSplit.SplitterDistance = Math.Max(300, rightSplit.Width - 430);
                centerSplit.SplitterDistance = (int)(centerSplit.Height * 0.42);
                int tools = HeaderHeight + ModuleRegistry.All.Count * ToolHeight + (_toolbox.Items.Count - ModuleRegistry.All.Count) * ToolGroupHeight + 4;
                toolSplit.SplitterDistance = Math.Min(tools, (int)(toolSplit.Height * 0.6));
            };

            LoadNames(Session.LastProcedure ?? Seed.Lam007Procedure.Name); // mở đúng mã board đang test
        }

        // ================================================================ Dựng giao diện

        private const int HeaderHeight = 28, ToolHeight = 24, ToolGroupHeight = 22;

        private static ListBox MakeList(int itemHeight)
        {
            var l = new ListBox();
            l.DrawMode = DrawMode.OwnerDrawFixed;
            l.ItemHeight = itemHeight;
            l.IntegralHeight = false;
            l.BorderStyle = BorderStyle.None;
            l.Font = Theme.Base;
            l.HorizontalScrollbar = false;
            return l;
        }

        private static Button Btn(string text, EventHandler click)
        {
            return Btn(text, click, 0);
        }

        private static Button Btn(string text, EventHandler click, int width)
        {
            Button b = UiUtil.NeutralButton(text, width > 0 ? width : 100, 34);
            if (width == 0)
            {
                b.AutoSize = true;
                b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                b.Padding = new Padding(6, 0, 6, 0);
            }
            b.Margin = new Padding(2);
            b.Click += click;
            return b;
        }

        private static FlowLayoutPanel Buttons(params Control[] buttons)
        {
            var f = new FlowLayoutPanel();
            f.Dock = DockStyle.Bottom;
            f.Height = 42;
            f.Padding = new Padding(2, 3, 2, 0);
            f.WrapContents = false;
            f.BackColor = Color.White;
            f.Controls.AddRange(buttons);
            return f;
        }

        private static Label AddWithHeader(Control parent, Control body, string header, Control footer)
        {
            body.Dock = DockStyle.Fill;
            parent.Controls.Add(body);
            if (footer != null) parent.Controls.Add(footer);
            var h = new Label();
            h.Text = header;
            h.Dock = DockStyle.Top;
            h.Height = HeaderHeight;
            h.Font = Theme.BaseBold;
            h.ForeColor = Color.White;
            h.BackColor = Theme.Primary;
            h.TextAlign = ContentAlignment.MiddleLeft;
            h.Padding = new Padding(6, 0, 0, 0);
            parent.Controls.Add(h);
            return h;
        }

        // ================================================================ Nạp / lưu

        private void LoadNames(string select)
        {
            _loadingCombo = true;
            _procCombo.Items.Clear();
            foreach (string n in ProcedureRepo.Names()) _procCombo.Items.Add(n);
            _loadingCombo = false;
            int i = _procCombo.Items.IndexOf(select);
            if (i < 0 && _procCombo.Items.Count > 0) i = 0;
            if (i >= 0) _procCombo.SelectedIndex = i;
            else LoadProcedure(new TestProcedure(), "", 0);
        }

        private void OnComboChanged()
        {
            if (_loadingCombo || _procCombo.SelectedIndex < 0) return;
            string name = Convert.ToString(_procCombo.SelectedItem);
            if (name == _loadedName && _proc != null) return;
            if (!ConfirmDiscard())
            {
                _loadingCombo = true;
                _procCombo.SelectedItem = _loadedName;
                _loadingCombo = false;
                return;
            }
            TestProcedure p = ProcedureRepo.GetLatest(name);
            if (p != null) LoadProcedure(p, p.Name, p.Version);
        }

        private void LoadProcedure(TestProcedure p, string name, int version)
        {
            _proc = p;
            _loadedName = name;
            _loadedVersion = version;
            try
            {
                _baseLatest = string.IsNullOrEmpty(name) ? 0 : Math.Max(version, ProcedureRepo.LocalLatestVersion(name));
            }
            catch (Exception)
            {
                _baseLatest = version;
            }
            _dirty = false;
            _steps.BeginUpdate();
            _steps.Items.Clear();
            foreach (TestStep s in _proc.Steps) _steps.Items.Add(s);
            _steps.EndUpdate();
            if (_steps.Items.Count > 0) _steps.SelectedIndex = 0;
            else OnStepSelected();
            UpdateStatus();
        }

        private void MarkDirty()
        {
            _dirty = true;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            string s = (_proc != null ? _proc.Name : "") + (_loadedVersion > 0 ? "  · editing from version " + _loadedVersion : "  · not saved yet") +
                       "  · " + (_proc != null ? _proc.Steps.Count : 0) + " steps";
            if (_dirty) s += "   ● NOT SAVED";
            _status.Text = s;
            _status.ForeColor = _dirty ? Theme.Warn : Theme.Muted;
        }

        private bool ConfirmDiscard()
        {
            return !_dirty || UiUtil.Confirm(this, "There are unsaved changes. Discard them?");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ConfirmDiscard()) e.Cancel = true;
            base.OnFormClosing(e);
        }

        private List<string> CheckProcedure(TestProcedure p)
        {
            var issues = new List<string>();
            if (string.IsNullOrWhiteSpace(p.Name)) issues.Add("The procedure has no name.");
            if (string.IsNullOrWhiteSpace(p.PartNumber)) issues.Add("No part number (Procedure info). It is written to the test log.");
            if (p.Steps.Count == 0) issues.Add("The procedure has no steps.");
            for (int i = 0; i < p.Steps.Count; i++)
            {
                TestStep s = p.Steps[i];
                string where = "Step " + (s.Number ?? "") + " (#" + (i + 1) + "): ";
                if (string.IsNullOrWhiteSpace(s.Text)) issues.Add(where + "no text.");
                if (!string.IsNullOrWhiteSpace(s.Image) && AppPaths.ResolveImage(s.Image) == null) issues.Add(where + "picture not found: " + s.Image);
                foreach (StepModule m in s.Modules)
                {
                    var pic = m as IHasPicture;
                    if (pic != null && !string.IsNullOrWhiteSpace(pic.Image) && AppPaths.ResolveImage(pic.Image) == null) issues.Add(where + "picture not found: " + pic.Image);
                    if (m is PictureModule && string.IsNullOrWhiteSpace(pic.Image)) issues.Add(where + "picture module without a picture.");
                    string problem = m.Problem();
                    if (problem != null) issues.Add(where + problem);
                    var mm = m as MeasureModule;
                    if (mm != null && mm.Min > mm.Max) issues.Add(where + "measurement '" + mm.Label + "' has Min > Max.");
                    var sc = m as SerialCommandModule;
                    if (sc != null)
                    {
                        if (string.IsNullOrWhiteSpace(sc.Command)) issues.Add(where + "empty COM command.");
                        if (!string.IsNullOrEmpty(sc.ExpectPattern))
                        {
                            try { new Regex(sc.ExpectPattern); }
                            catch (ArgumentException ex) { issues.Add(where + "invalid regex: " + ex.Message); }
                        }
                    }
                    var st = m as StateCheckModule;
                    if (st != null && st.ParseRows().Count == 0) issues.Add(where + "state check without items.");
                    var cl = m as ChecklistModule;
                    if (cl != null && UiUtil.Lines(cl.Items).Length == 0) issues.Add(where + "checklist without items.");
                }
            }
            return issues;
        }

        private void SaveVersion()
        {
            if (_proc == null) return;
            List<string> issues = CheckProcedure(_proc);
            if (issues.Count > 0)
            {
                string msg = "Problems found: " + issues.Count + "\n\n" + string.Join("\n", issues.Take(15)) + (issues.Count > 15 ? "\n..." : "") + "\n\nSave anyway?";
                if (!UiUtil.Confirm(this, msg)) return;
            }
            string note = InputBox.Show(this, "Save new version", "What was changed (example: added the DS30 check in step 55):", "");
            if (note == null) return;
            note = note.Trim();
            TestProcedure proc = _proc;
            string user = Session.UserName;

            // Kiểm tra ngay trước khi ghi (sau khi nhập ghi chú): Admin ở máy khác có thể vừa lưu phiên bản mới hơn.
            // Lúc ghi, database còn kiểm tra lại lần nữa (expected) – ai đó lưu chen vào giữa thì hỏi lại.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                ProcedureVersionInfo latest;
                try
                {
                    latest = BusyForm.Run(this, "Checking the latest version...", () => ProcedureRepo.LatestInfo(proc.Name));
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, (SyncService.Enabled
                        ? "Not saved: the shared drive is not available (your changes are still on the screen, try again when the network is back):\n\n"
                        : "Not saved: the database cannot be read (your changes are still on the screen):\n\n") + ex.Message);
                    return;
                }
                bool sameName = proc.Name == _loadedName;
                if (latest != null && (!sameName || latest.Version > _baseLatest))
                {
                    string msg = sameName
                        ? "Version " + latest.Version + " was saved by " + latest.CreatedBy + " at " + latest.CreatedAt +
                          (string.IsNullOrEmpty(latest.Note) ? "" : " – \"" + latest.Note + "\"") +
                          ",\nafter you opened this procedure (the latest version was then " + _baseLatest + "). Maybe an Admin on another PC just changed it.\n\n" +
                          "Save your version as the latest one anyway? (The changes of version " + latest.Version + " will NOT be in it.)"
                        : "There is already a procedure named \"" + proc.Name + "\" (version " + latest.Version + "). Saving creates a new version of that procedure.\n\nContinue?";
                    if (!UiUtil.Confirm(this, msg)) return;
                }
                int expected = latest == null ? 0 : latest.Version;
                try
                {
                    bool newName = proc.Name != _loadedName;
                    int v = BusyForm.Run(this, "Saving the new version...", () => ProcedureRepo.SaveNewVersion(proc, note, user, expected));
                    _dirty = false;
                    _loadedName = proc.Name;
                    _loadedVersion = v;
                    _baseLatest = v;
                    if (newName) LoadNames(proc.Name);
                    UpdateStatus();
                    UiUtil.Info(this, "Saved " + proc.Name + " version " + v + ".\nThe next test uses this version." +
                                      (SyncService.Enabled ? "\nOther PCs are updated within " + SyncService.IntervalSeconds + " seconds (or when they start the next test)." : ""));
                    return;
                }
                catch (ProcedureConflictException)
                {
                    // có người lưu chen vào giữa lúc kiểm tra và lúc ghi: kiểm tra lại (hỏi Admin với thông tin mới)
                    _baseLatest = Math.Min(_baseLatest, expected);
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, "Not saved (your changes are still on the screen):\n" + ex.Message);
                    return;
                }
            }
            UiUtil.Error(this, "Another PC keeps saving this procedure, so it could not be saved. Try again later.");
        }

        /// <summary>Tạo quy trình cho 1 mã board mới (trống hoặc chép từ quy trình có sẵn). Chỉ có trong database sau khi bấm "Save new version".</summary>
        private void NewProcedure()
        {
            if (!ConfirmDiscard()) return;
            try
            {
                using (var f = new NewProcedureForm(ProcedureRepo.Names()))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    TestProcedure source = f.CopyOf == null ? null : ProcedureRepo.GetLatest(f.CopyOf);
                    OpenUnsaved(NewProcedureForm.Build(f.ProcedureName, f.PartNumber, f.DocumentRef, source));
                }
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, ex.Message);
            }
        }

        /// <summary>Mở 1 quy trình chưa lưu: danh sách ở trên bỏ chọn, để chọn lại được quy trình vừa mở trước đó.</summary>
        private void OpenUnsaved(TestProcedure p)
        {
            _loadingCombo = true;
            _procCombo.SelectedIndex = -1;
            _loadingCombo = false;
            LoadProcedure(p, "", 0);
            MarkDirty();
        }

        private void EditProcedureInfo()
        {
            if (_proc == null) return;
            using (var f = new Form())
            {
                f.Text = "Procedure info";
                f.Font = Theme.Base;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Size = new Size(620, 420);
                f.ShowInTaskbar = false;
                var g = new PropertyGrid();
                g.Dock = DockStyle.Fill;
                g.ToolbarVisible = false;
                g.SelectedObject = _proc;
                g.PropertyValueChanged += (s, e) => MarkDirty();
                f.Controls.Add(g);
                var hint = new Label();
                hint.Dock = DockStyle.Bottom;
                hint.Height = 40;
                hint.Text = "Changing the name and saving creates a new procedure (the old one stays as it is).";
                hint.ForeColor = Theme.Muted;
                hint.Padding = new Padding(8, 0, 0, 0);
                hint.TextAlign = ContentAlignment.MiddleLeft;
                f.Controls.Add(hint);
                f.ShowDialog(this);
            }
            UpdateStatus();
        }

        private void ShowVersions()
        {
            if (string.IsNullOrEmpty(_loadedName)) return;
            using (var f = new Form())
            {
                f.Text = "Version history – " + _loadedName;
                f.Font = Theme.Base;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Size = new Size(820, 480);
                f.ShowInTaskbar = false;
                var g = new DataGridView();
                UiUtil.StyleGrid(g);
                g.Dock = DockStyle.Fill;
                g.DataSource = ProcedureRepo.Versions(_loadedName);
                f.Controls.Add(g);
                var bar = new FlowLayoutPanel();
                bar.Dock = DockStyle.Bottom;
                bar.Height = 50;
                bar.Padding = new Padding(6);
                f.Controls.Add(bar);
                Button open = UiUtil.PrimaryButton("Open this version to edit / restore", 280, 36);
                open.Font = Theme.BaseBold;
                open.Click += (s, e) =>
                {
                    if (g.CurrentRow == null) return;
                    int v = Convert.ToInt32(g.CurrentRow.Cells[0].Value);
                    if (!ConfirmDiscard()) return;
                    TestProcedure p = ProcedureRepo.GetVersion(_loadedName, v);
                    if (p != null)
                    {
                        LoadProcedure(p, p.Name, v);
                        MarkDirty();
                        f.Close();
                        UiUtil.Info(this, "Opened version " + v + ". Press \"Save new version\" to use it again.");
                    }
                };
                bar.Controls.Add(open);
                f.ShowDialog(this);
            }
        }

        private void ImportXml()
        {
            if (!ConfirmDiscard()) return;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "Procedure XML (*.xml)|*.xml";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    List<string> problems;
                    TestProcedure p = PictureFiles.Import(dlg.FileName, out problems);
                    OpenUnsaved(p);
                    UiUtil.Info(this, "Imported " + p.Steps.Count + " steps. Check them, then press \"Save new version\"." +
                                      (problems.Count == 0 ? "" : "\n\nPictures that could not be read:\n" + string.Join("\n", problems.Take(10))));
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, "Invalid file: " + ex.Message);
                }
            }
        }

        private void ExportXml()
        {
            if (_proc == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "Procedure XML (*.xml)|*.xml";
                dlg.FileName = _proc.Name + "_v" + _loadedVersion + ".xml";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    List<string> missing = PictureFiles.Export(_proc, dlg.FileName);
                    if (missing.Count > 0) UiUtil.Info(this, "Exported, but these pictures are not on this PC and are not in the file:\n" + string.Join("\n", missing.Take(10)));
                }
                catch (Exception ex)
                {
                    UiUtil.Error(this, ex.Message);
                }
            }
        }

        // ================================================================ Bước

        private TestStep CurrentStep
        {
            get { return _steps.SelectedItem as TestStep; }
        }

        private void RefreshSteps(int select)
        {
            _steps.BeginUpdate();
            _steps.Items.Clear();
            foreach (TestStep s in _proc.Steps) _steps.Items.Add(s);
            _steps.EndUpdate();
            if (_proc.Steps.Count > 0) _steps.SelectedIndex = Math.Max(0, Math.Min(select, _proc.Steps.Count - 1));
            else OnStepSelected();
            UpdateStatus();
        }

        private void OnStepSelected()
        {
            TestStep s = CurrentStep;
            _stepGrid.SelectedObject = s;
            RefreshModules(0);
        }

        private void AddStep()
        {
            if (_proc == null) return;
            TestStep cur = CurrentStep;
            var s = new TestStep();
            s.Section = cur != null ? cur.Section : "";
            s.SectionTitle = cur != null ? cur.SectionTitle : "";
            s.Number = "";
            s.Text = "New step";
            int at = _steps.SelectedIndex + 1;
            _proc.Steps.Insert(at, s);
            MarkDirty();
            RefreshSteps(at);
        }

        private void DuplicateStep()
        {
            TestStep cur = CurrentStep;
            if (cur == null) return;
            TestStep copy = ProcedureSerializer.Clone(cur);
            int at = _steps.SelectedIndex + 1;
            _proc.Steps.Insert(at, copy);
            MarkDirty();
            RefreshSteps(at);
        }

        private void DeleteStep()
        {
            TestStep cur = CurrentStep;
            if (cur == null) return;
            if (!UiUtil.Confirm(this, "Delete step " + cur.Number + "?")) return;
            int i = _steps.SelectedIndex;
            _proc.Steps.RemoveAt(i);
            MarkDirty();
            RefreshSteps(i);
        }

        private void MoveStep(int delta)
        {
            int i = _steps.SelectedIndex;
            int j = i + delta;
            if (i < 0 || j < 0 || j >= _proc.Steps.Count) return;
            TestStep s = _proc.Steps[i];
            _proc.Steps.RemoveAt(i);
            _proc.Steps.Insert(j, s);
            MarkDirty();
            RefreshSteps(j);
        }

        // ================================================================ Module

        private StepModule CurrentModule
        {
            get { return _modules.SelectedItem as StepModule; }
        }

        private void RefreshModules(int select)
        {
            _modules.BeginUpdate();
            _modules.Items.Clear();
            TestStep s = CurrentStep;
            if (s != null) foreach (StepModule m in s.Modules) _modules.Items.Add(m);
            _modules.EndUpdate();
            if (_modules.Items.Count > 0) _modules.SelectedIndex = Math.Max(0, Math.Min(select, _modules.Items.Count - 1));
            else OnModuleSelected();
            _moduleHeader.Text = s == null ? "Modules of the step" : "Modules of step " + s.Number + " (drag from the toolbox to here)";
        }

        private void OnModuleSelected()
        {
            _moduleGrid.SelectedObject = CurrentModule;
            _testBar.Visible = CurrentModule is InstrumentModule;
        }

        /// <summary>Thử nối thiết bị của module đang chọn (hỏi *IDN?), dùng model và cổng đang ghi trong module.</summary>
        private async System.Threading.Tasks.Task TestConnection()
        {
            var m = CurrentModule as InstrumentModule;
            if (m == null || !_testBar.Enabled) return;
            if (string.IsNullOrWhiteSpace(m.Instrument)) { UiUtil.Error(this, "Select the model first."); return; }
            HardwareTouched = true;
            _testBar.Enabled = false;
            UseWaitCursor = true;
            bool ok = false;
            string text;
            try
            {
                var needs = new List<InstrumentNeed>();
                if (m.Needs != null) needs.Add(m.Needs);
                ScanReport r = await Session.Hardware.ScanAsync(Session.Settings, m.UsesPowerSupply, false, needs);
                ok = needs.Count == 0 ? r.PsuOk : r.Instruments[0].Ok;
                text = needs.Count == 0 ? r.PsuText : r.Instruments[0].Text;
            }
            catch (Exception ex)
            {
                text = ex.Message;
            }
            if (IsDisposed) return;
            _testBar.Enabled = true;
            UseWaitCursor = false;
            if (ok) UiUtil.Info(this, m.Instrument + " is connected.\n\n" + text);
            else UiUtil.Error(this, m.Instrument + " is not connected.\n\n" + text);
        }

        private void InsertModule(ModuleType t, int at)
        {
            TestStep s = CurrentStep;
            if (s == null) { UiUtil.Info(this, "Select a step first."); return; }
            StepModule m = t.Create();
            var instrument = m as InstrumentModule;
            if (instrument != null) instrument.SetDefaults(Session.Settings, _proc.Steps.SelectMany(x => x.Modules));
            at = Math.Max(0, Math.Min(at, s.Modules.Count));
            s.Modules.Insert(at, m);
            MarkDirty();
            _steps.Invalidate();
            RefreshModules(at);
            _moduleGrid.Focus();
            // hỏi ảnh / mở hộp soạn chữ ngay, khỏi phải tìm nút "..."; chờ xong thao tác kéo thả rồi mới mở
            var pic = m as PictureModule;
            if (pic != null) BeginInvoke(new Action(() => PickPicture(pic)));
            var text = m as InstructionModule;
            if (text != null) BeginInvoke(new Action(() => WriteText(text)));
        }

        private void WriteText(InstructionModule m)
        {
            string text = RichTextDialog.Edit(this, "Instruction", "");
            if (string.IsNullOrWhiteSpace(text)) return; // Cancel: module vẫn còn, soạn sau bằng nút "..."
            m.Text = text;
            MarkDirty();
            _moduleGrid.Refresh();
            _modules.Invalidate();
        }

        private void PickPicture(PictureModule m)
        {
            string file = ImageFileEditor.Pick();
            if (file == null) return; // Cancel: module vẫn còn, chọn sau bằng nút "..."
            m.Image = file;
            MarkDirty();
            _moduleGrid.Refresh();
            _modules.Invalidate();
        }

        /// <summary>Gõ / dán đường dẫn vào ô Picture: chép ảnh vào chương trình và chỉ giữ tên file, vì máy khác không có đường dẫn đó.</summary>
        private static void StoreTypedPicture(PropertyGrid grid, PropertyValueChangedEventArgs e)
        {
            var x = grid.SelectedObject as IHasPicture;
            if (x == null || e.ChangedItem == null || e.ChangedItem.PropertyDescriptor == null || e.ChangedItem.PropertyDescriptor.Name != "Image") return;
            string typed = (x.Image ?? "").Trim().Trim('"'); // Windows "Copy as path" có dấu ngoặc kép
            if (typed.IndexOfAny(new[] { '\\', '/' }) >= 0) typed = ImageFileEditor.StoreOrTell(typed) ?? Convert.ToString(e.OldValue);
            x.Image = typed;
            grid.Refresh();
        }

        private void DeleteModule()
        {
            TestStep s = CurrentStep;
            StepModule m = CurrentModule;
            if (s == null || m == null) return;
            int i = _modules.SelectedIndex;
            s.Modules.Remove(m);
            MarkDirty();
            _steps.Invalidate();
            RefreshModules(i);
        }

        private void DuplicateModule()
        {
            TestStep s = CurrentStep;
            StepModule m = CurrentModule;
            if (s == null || m == null) return;
            int i = _modules.SelectedIndex + 1;
            s.Modules.Insert(i, ProcedureSerializer.Clone(m));
            MarkDirty();
            _steps.Invalidate();
            RefreshModules(i);
        }

        private void MoveModule(int delta)
        {
            TestStep s = CurrentStep;
            int i = _modules.SelectedIndex;
            int j = i + delta;
            if (s == null || i < 0 || j < 0 || j >= s.Modules.Count) return;
            StepModule m = s.Modules[i];
            s.Modules.RemoveAt(i);
            s.Modules.Insert(j, m);
            MarkDirty();
            RefreshModules(j);
        }

        private void Preview()
        {
            TestStep s = CurrentStep;
            if (s == null) return;
            using (var f = new StepPreviewForm(s, _proc.Steps.IndexOf(s), _proc.Steps.Count))
            {
                f.ShowDialog(this);
            }
        }

        // ================================================================ Kéo thả

        private void BeginDragTrack(ListBox list, MouseEventArgs e)
        {
            _dragStart = e.Location;
            _dragIndex = e.Button == MouseButtons.Left ? list.IndexFromPoint(e.Location) : -1;
        }

        private void DragMove(ListBox list, MouseEventArgs e, string kind)
        {
            if (e.Button != MouseButtons.Left || _dragIndex < 0) return;
            Size d = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragStart.X) < d.Width && Math.Abs(e.Y - _dragStart.Y) < d.Height) return;
            var p = new DragPayload();
            p.Kind = kind;
            p.Index = _dragIndex;
            p.Type = kind == "tool" ? list.Items[_dragIndex] as ModuleType : null;
            _dragIndex = -1;
            list.DoDragDrop(new DataObject(typeof(DragPayload).FullName, p), kind == "tool" ? DragDropEffects.Copy : DragDropEffects.Move);
        }

        private static DragPayload Payload(DragEventArgs e)
        {
            return e.Data.GetDataPresent(typeof(DragPayload).FullName) ? e.Data.GetData(typeof(DragPayload).FullName) as DragPayload : null;
        }

        private static int DropIndex(ListBox list, DragEventArgs e)
        {
            Point pt = list.PointToClient(new Point(e.X, e.Y));
            int i = list.IndexFromPoint(pt);
            return i < 0 ? list.Items.Count : i;
        }

        private void StepsDragOver(object sender, DragEventArgs e)
        {
            DragPayload p = Payload(e);
            if (p == null) { e.Effect = DragDropEffects.None; return; }
            e.Effect = p.Kind == "tool" ? DragDropEffects.Copy : DragDropEffects.Move;
            // Kéo module/công cụ lên 1 bước: tô đậm bước đó
            if (p.Kind != "step")
            {
                int i = DropIndex(_steps, e);
                if (i < _steps.Items.Count && _steps.SelectedIndex != i && p.Kind == "tool") _steps.SelectedIndex = i;
            }
        }

        private void StepsDragDrop(object sender, DragEventArgs e)
        {
            DragPayload p = Payload(e);
            if (p == null || _proc == null) return;
            int target = DropIndex(_steps, e);
            if (p.Kind == "step")
            {
                if (target >= _proc.Steps.Count) target = _proc.Steps.Count - 1;
                if (target == p.Index || p.Index < 0 || p.Index >= _proc.Steps.Count) return;
                TestStep s = _proc.Steps[p.Index];
                _proc.Steps.RemoveAt(p.Index);
                _proc.Steps.Insert(target, s);
                MarkDirty();
                RefreshSteps(target);
            }
            else if (p.Kind == "tool" && p.Type != null)
            {
                if (target >= _proc.Steps.Count) return;
                _steps.SelectedIndex = target;
                InsertModule(p.Type, int.MaxValue);
            }
            else if (p.Kind == "module")
            {
                TestStep from = CurrentStep;
                if (from == null || target >= _proc.Steps.Count || p.Index < 0 || p.Index >= from.Modules.Count) return;
                TestStep to = _proc.Steps[target];
                if (to == from) return;
                StepModule m = from.Modules[p.Index];
                from.Modules.RemoveAt(p.Index);
                to.Modules.Add(m);
                MarkDirty();
                _steps.SelectedIndex = target;
                _steps.Invalidate();
                RefreshModules(to.Modules.Count - 1);
            }
        }

        private void ModulesDragOver(object sender, DragEventArgs e)
        {
            DragPayload p = Payload(e);
            if (p == null || p.Kind == "step") { e.Effect = DragDropEffects.None; return; }
            e.Effect = p.Kind == "tool" ? DragDropEffects.Copy : DragDropEffects.Move;
        }

        private void ModulesDragDrop(object sender, DragEventArgs e)
        {
            DragPayload p = Payload(e);
            TestStep s = CurrentStep;
            if (p == null || s == null) return;
            int target = DropIndex(_modules, e);
            if (p.Kind == "tool" && p.Type != null)
            {
                InsertModule(p.Type, target);
            }
            else if (p.Kind == "module")
            {
                if (p.Index < 0 || p.Index >= s.Modules.Count) return;
                if (target >= s.Modules.Count) target = s.Modules.Count - 1;
                if (target == p.Index) return;
                StepModule m = s.Modules[p.Index];
                s.Modules.RemoveAt(p.Index);
                s.Modules.Insert(target, m);
                MarkDirty();
                RefreshModules(target);
            }
        }

        // ================================================================ Vẽ danh sách

        private static void DrawTwoLines(DrawItemEventArgs e, string line1, string line2, Color accent, bool selected)
        {
            Rectangle r = e.Bounds;
            using (var b = new SolidBrush(selected ? Theme.NoteBack : Color.White)) e.Graphics.FillRectangle(b, r);
            using (var b = new SolidBrush(accent)) e.Graphics.FillRectangle(b, r.X, r.Y + 3, 4, r.Height - 6);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
            const TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int half = r.Height / 2;
            TextRenderer.DrawText(e.Graphics, line1, Theme.BaseBold, new Rectangle(r.X + 10, r.Y + 3, r.Width - 14, half), Theme.Text, f);
            TextRenderer.DrawText(e.Graphics, line2, Theme.Small, new Rectangle(r.X + 10, r.Y + half, r.Width - 14, half - 2), Theme.Muted, f);
        }

        private void DrawStep(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _steps.Items.Count) return;
            var s = (TestStep)_steps.Items[e.Index];
            string l1 = (s.Section ?? "") + "   " + (s.Number ?? "") + "      " + s.Modules.Count + (s.Modules.Count == 1 ? " module" : " modules") + (s.StopOnFail ? "  · stop on FAIL" : "");
            string l2 = UiUtil.Shorten(RichText.Plain(s.Text), 200);
            DrawTwoLines(e, l1, l2, s.Modules.Count == 0 ? Theme.Pending : Theme.Primary, (e.State & DrawItemState.Selected) != 0);
        }

        private void DrawModule(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _modules.Items.Count) return;
            var m = (StepModule)_modules.Items[e.Index];
            string l2;
            try { l2 = m.Summary(); }
            catch (Exception ex) { l2 = "Error: " + ex.Message; }
            DrawTwoLines(e, (e.Index + 1) + ".  " + ModuleRegistry.NameOf(m.GetType()), l2, Accent(m), (e.State & DrawItemState.Selected) != 0);
        }

        private void DrawTool(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _toolbox.Items.Count) return;
            const TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            Rectangle r = e.Bounds;
            var t = _toolbox.Items[e.Index] as ModuleType;
            if (t == null)
            {
                using (var b = new SolidBrush(Theme.Back)) e.Graphics.FillRectangle(b, r);
                TextRenderer.DrawText(e.Graphics, (string)_toolbox.Items[e.Index], Theme.Small, new Rectangle(r.X + 6, r.Y, r.Width - 8, r.Height), Theme.Muted, f);
                return;
            }
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(selected ? Theme.NoteBack : Color.White)) e.Graphics.FillRectangle(b, r);
            using (var b = new SolidBrush(_toolColors[t.Type])) e.Graphics.FillRectangle(b, r.X, r.Y + 2, 4, r.Height - 4);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
            int w = Math.Min(r.Width - 14, ToolNameWidth(e.Graphics, t.Name));
            TextRenderer.DrawText(e.Graphics, t.Name, Theme.BaseBold, new Rectangle(r.X + 10, r.Y, w, r.Height), Theme.Text, f);
            TextRenderer.DrawText(e.Graphics, t.Description, Theme.Small, new Rectangle(r.X + 16 + w, r.Y, Math.Max(0, r.Width - w - 20), r.Height), Theme.Muted, f);
        }

        /// <summary>Bề rộng để hiện đủ tên module. Không đo với EndEllipsis: khi đó Windows trả về bề rộng của chữ đã bị cắt ("D...").</summary>
        private static int ToolNameWidth(Graphics g, string name)
        {
            return TextRenderer.MeasureText(g, name, Theme.BaseBold, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        }

        private static Color Accent(StepModule m)
        {
            return m is InstrumentModule ? Theme.Warn : (m.UsesUutPort ? Theme.Running : Theme.Pass);
        }

        /// <summary>Dòng tên nhóm không chọn được: nhảy sang module kế tiếp theo chiều đang đi (phím ▲ ▼).</summary>
        private void SkipGroupRow()
        {
            int i = _toolbox.SelectedIndex;
            if (i < 0) return;
            if (_toolbox.Items[i] is ModuleType) { _lastTool = i; return; }
            int next = i > _lastTool || i == 0 ? i + 1 : i - 1;
            _toolbox.SelectedIndex = next < _toolbox.Items.Count ? next : -1;
        }

        private void ShowToolTip(int index)
        {
            if (index == _hoverTool) return;
            _hoverTool = index;
            var t = index >= 0 && index < _toolbox.Items.Count ? _toolbox.Items[index] as ModuleType : null;
            _toolTip.SetToolTip(_toolbox, t == null ? "" : t.Description);
        }
    }
}
