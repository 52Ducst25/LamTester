using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.Modules;
using LamTester.UI;

namespace LamTester
{
    /// <summary>Tự kiểm tra việc soạn quy trình: chọn model và cổng ngay trong module, quy trình cũ, chữ có định dạng.</summary>
    internal static partial class SelfTest
    {
        private static void EditingTests()
        {
            Log.AppendLine("--- Soạn quy trình: 3 module thiết bị, quy trình cũ, chữ có định dạng");
            string back = AppPaths.BaseDir;
            AppSettings backSettings = Session.Settings;
            User backUser = Session.CurrentUser;
            NewStation(Path.Combine(_out, "baseE"), "TRAM-E", "adminE", "adminE");
            try
            {
                OldProcedureTests();
                ModelAndPortTests();
                TextTests();
                EditorTests();
            }
            finally
            {
                Session.Hardware.Instruments.ReleaseAll();
                UseStation(back);
                Session.Settings = backSettings;
                Session.CurrentUser = backUser;
            }
        }

        // ------------------------------------------------------------------ quy trình và cài đặt của các bản trước

        private static void OldProcedureTests()
        {
            var p = new TestProcedure();
            var s = new TestStep { Number = "1", Text = "x" };
            s.Modules.Add(new InstructionModule { Text = ProcedureSerializer.OldWarning, Style = InstructionStyle.Warning, RequireAck = true });
            s.Modules.Add(new InstructionModule { Text = "High voltage!", Style = InstructionStyle.Warning });
            s.Modules.Add(new PowerSupplyModule { Instrument = "PSU1", Channel = 2, Voltage = 12, CurrentLimit = 1.5, CheckVoltage = true, VoltageMin = 11, VoltageMax = 13 });
            s.Modules.Add(new PowerSupplyModule { CheckCurrent = true, CurrentMaxA = 2 });
            p.Steps.Add(s);
            string xml = ProcedureSerializer.ToXml(p);
            // module nguồn thứ nhất: kiểu "SupplyModule" của bản 16/12/2026; module thứ hai: nguồn OWON, chưa có mục Instrument
            int first = xml.IndexOf("xsi:type=\"PowerSupplyModule\"", StringComparison.Ordinal);
            string old = xml.Substring(0, first) + "xsi:type=\"SupplyModule\"" + xml.Substring(first + "xsi:type=\"PowerSupplyModule\"".Length);
            int at = old.IndexOf("xsi:type=\"PowerSupplyModule\"", StringComparison.Ordinal);
            old = old.Substring(0, at) + Regex.Replace(old.Substring(at), @"<(Instrument|Channel|CheckVoltage|VoltageMin|VoltageMax)>[^<]*</\1>", "");
            TestStep back = ProcedureSerializer.FromXml(old).Steps[0];
            List<PowerSupplyModule> psu = back.Modules.OfType<PowerSupplyModule>().ToList();
            Check(psu.Count == 2 && psu[0].Instrument == "PSU1" && psu[0].Channel == 2 && psu[0].Voltage == 12 && psu[0].CheckVoltage && psu[0].VoltageMax == 13 && !psu[0].UsesPowerSupply && psu[0].Needs.Alias == "PSU1" &&
                  psu[1].UsesPowerSupply && psu[1].Needs == null && psu[1].CheckCurrent && psu[1].CurrentMaxA == 2 && psu[1].Title() == "Power supply",
                "Quy trình của bản trước: 2 loại module nguồn đều thành 1 module Power supply, giữ đủ giá trị");
            Check(back.Modules.OfType<InstructionModule>().Count() == 1 && back.Modules.OfType<InstructionModule>().Single().Text == "High voltage!" &&
                  !ProcedureSerializer.ToXml(Seed.Lam007Procedure.Build()).Contains("has been blown"), "Cảnh báo 'U32 has been blown' đã bỏ, kể cả trong quy trình đã lưu; cảnh báo khác vẫn còn");

            var st = new AppSettings { InstrumentsXml = "<Instruments><Item Alias=\"DMM1\" Driver=\"DMM: Keithley 2000\" Address=\"COM5\" Baud=\"0\" Match=\"\" /></Instruments>" };
            InstrumentDriver d = InstrumentLibrary.DriverOf(st, "DMM1");
            Check(InstrumentLibrary.Instruments(st)[0].Driver == "Keithley 2000" && d != null && d.Name == "Keithley 2000" && InstrumentLibrary.PortOf(st, "Keithley 2000") == "COM5" &&
                  InstrumentLibrary.ModelName("DMM: 34401A compatible") == InstrumentLibrary.BuiltIn()[0].Name && InstrumentLibrary.BuiltIn().All(x => InstrumentLibrary.ModelName(x.Name) == x.Name),
                "Thiết bị khai báo ở bản trước vẫn dùng được theo tên cũ và theo model");
        }

        // ------------------------------------------------------------------ chọn model, chọn cổng

        private static void ModelAndPortTests()
        {
            var s = new AppSettings { UutPort = "COM4" };
            string e1 = InstrumentLibrary.SetPort(s, "Keithley 2000", "COM4");
            string e2 = InstrumentLibrary.SetPort(s, "Keithley 2000", "com5");
            string e3 = InstrumentLibrary.SetPort(s, "Keithley 2380", "COM5");
            string e4 = InstrumentLibrary.SetPort(s, InstrumentLibrary.MainSupply, "COM5");
            string e5 = InstrumentLibrary.SetPort(s, InstrumentLibrary.MainSupply, "com6");
            string e6 = InstrumentLibrary.SetPort(s, "Keithley 2380", "COM6");
            string e7 = InstrumentLibrary.SetPort(s, InstrumentLibrary.MainSupply, "192.168.1.5");
            string e8 = InstrumentLibrary.SetPort(s, "No such model", "COM8");
            Check(e1.Contains("UUT") && e2 == null && e3.Contains("already used for Keithley 2000") && e4.Contains("already used") && e5 == null && s.PsuPort == "COM6" && e6.Contains("OWON SP6101") && e7 != null && e8 != null &&
                  InstrumentLibrary.PortOf(s, "Keithley 2000") == "COM5" && InstrumentLibrary.Instruments(s).Count == 1, "Chọn cổng: không cho trùng cổng UUT, nguồn OWON, thiết bị khác (" + string.Join(" / ", new[] { e1, e3, e6, e7 }) + ")");
            InstrumentLibrary.SetPort(s, "Keithley 2000", "192.168.1.50:5025");
            InstrumentLibrary.SetPort(s, InstrumentLibrary.MainSupply, "");
            bool moved = InstrumentLibrary.PortOf(s, "Keithley 2000") == "192.168.1.50:5025" && InstrumentLibrary.PortOf(s, InstrumentLibrary.MainSupply) == "AUTO";
            InstrumentLibrary.SetPort(s, "Keithley 2000", "");
            Check(moved && InstrumentLibrary.Instruments(s).Count == 0 && s.InstrumentsXml == "", "Đổi cổng, bỏ cổng: danh sách thiết bị của máy theo đúng");

            // module lưu cổng ngay cho máy này
            var m = new DmmModule { Instrument = "Keithley DMM6500" };
            string shared = AppSettings.Load().InstrumentDriversXml;
            m.Connection = "192.168.1.60";
            Check(m.Connection == "192.168.1.60" && AppSettings.Load().InstrumentsXml == Session.Settings.InstrumentsXml && InstrumentLibrary.Instruments(AppSettings.Load()).Single().Name == "Keithley DMM6500" &&
                  AppSettings.Load().InstrumentDriversXml == shared && !ProcedureSerializer.ToXml(Wrap(m)).Contains("192.168"), "Chọn cổng trong module: lưu ngay cho máy này, không nằm trong quy trình");

            // module mới lấy sẵn model
            var next = new DmmModule();
            next.SetDefaults(Session.Settings, new StepModule[0]);
            var third = new DmmModule();
            third.SetDefaults(Session.Settings, new StepModule[] { new DmmModule { Instrument = "Keithley 2000" }, new LoadModule { Instrument = "Keithley 2380" }, third });
            var load = new LoadModule();
            load.SetDefaults(Session.Settings, new StepModule[] { m });
            var psu = new PowerSupplyModule();
            psu.SetDefaults(Session.Settings, new StepModule[] { m });
            Check(next.Instrument == "Keithley DMM6500" && third.Instrument == "Keithley 2000" && load.Instrument == "" && load.Problem().Contains("select the model") && psu.UsesPowerSupply && psu.Voltage == 0 && psu.CurrentLimit == 0 && psu.Problem() == null,
                "Module mới: lấy model đang dùng trong quy trình hoặc đã nối với máy; nguồn là OWON SP6101 với mức mặc định trong Settings");
            psu.Instrument = "Keithley 2260B";
            Check((psu.Problem() ?? "").Contains("set the voltage"), "Đổi sang nguồn khác OWON: phải tự nhập điện áp, không lấy sẵn 24 V");

            // 2 máy cùng model: máy có tên riêng không bị sửa nhầm
            s = new AppSettings();
            s.InstrumentsXml = InstrumentLibrary.ToXml(new[] { new InstrumentConfig { Alias = "DMM left", Driver = "Keithley 2000", Address = "COM5", Match = "SN1" } });
            string clear = InstrumentLibrary.SetPort(s, "Keithley 2000", "");
            string same = InstrumentLibrary.SetPort(s, "Keithley 2000", "COM5");
            string second = InstrumentLibrary.SetPort(s, "Keithley 2000", "COM7");
            bool both = InstrumentLibrary.PortOf(s, "DMM left") == "COM5" && InstrumentLibrary.PortOf(s, "Keithley 2000") == "COM7";
            InstrumentLibrary.SetPort(s, "DMM left", "");
            InstrumentConfig left = InstrumentLibrary.Instruments(s).FirstOrDefault(c => c.Alias == "DMM left");
            bool kept = left != null && left.Address == "" && left.Match == "SN1";
            string supply = InstrumentLibrary.SetPort(s, InstrumentLibrary.MainSupply, "");
            string back = InstrumentLibrary.SetPort(s, "DMM left", "COM8");
            string unknown = InstrumentLibrary.SetPort(s, "DMM right", "COM9");
            Check(clear.Contains("belongs to 'DMM left'") && same.Contains("already used for DMM left") && second == null && both && kept && supply == null && back == null && InstrumentLibrary.PortOf(s, "DMM left") == "COM8" && unknown.Contains("own name"),
                "2 máy cùng model: chọn cổng cho máy này không đổi cổng máy kia; bỏ cổng vẫn giữ tên riêng (" + clear + " / " + unknown + ")");

            var unplugged = new List<InstrumentConfig> { new InstrumentConfig { Alias = "DMM left", Driver = "Keithley 2000", Address = "" } };
            string noPort = InstrumentsForm.Check(unplugged, InstrumentLibrary.BuiltIn());
            unplugged[0].Alias = "";
            string noPort2 = InstrumentsForm.Check(unplugged, InstrumentLibrary.BuiltIn());
            using (var f = new InstrumentsForm(new AppSettings(), new InstrumentNeed("DMM right", InstrumentKind.DMM), null))
            {
                f.Show();
                Pump(100);
                var pick = (InstrumentConfig)((ListBox)PrivateField(f, "_list")).SelectedItem;
                List<string> offered = DriverNameConverter.Source().Select(d => d.Name).ToList();
                Check(noPort == null && noPort2 != null && pick.Alias == "DMM right" && pick.Driver == "" && offered.Contains("Keithley 2000") && !offered.Contains("Keithley 2380") && ((TextBox)PrivateField(f, "_out")).Text.Contains("Select the model and the port of DMM right"),
                    "Set up... cho tên riêng: phải chọn model, chỉ hiện model đúng loại; máy có tên riêng đang không cắm thì không chặn nút OK");
                f.Hide();
            }

            // quy trình lưu bằng bản cũ: tắt nguồn OWON có kiểm tra dòng vẫn được chấm
            var offCheck = new PowerSupplyModule { Action = PsuAction.OutputOff, CheckCurrent = true, CurrentMinA = 0, CurrentMaxA = 0.05 };
            var elsewhere = new PowerSupplyModule { Instrument = "PSU1" };
            Check(offCheck.ChecksI && offCheck.Shows("CheckCurrent") && offCheck.Shows("CurrentMaxA") && !new PowerSupplyModule { Action = PsuAction.OutputOff }.Shows("CheckCurrent") && elsewhere.Shows("Channel"),
                "Power OFF có kiểm tra dòng: vẫn chấm và vẫn sửa được; tên riêng chưa khai báo ở máy này vẫn đổi được kênh");
            Check(InstrumentView.Limits(0.0002, 0.0004, "A") == "0.0002 – 0.0004 A" && InstrumentView.Limits(4.9875, 24, "V") == "4.9875 – 24 V", "Giới hạn nhỏ hiện đủ số lẻ, không thành 0 – 0");
        }

        private static TestProcedure Wrap(params StepModule[] modules)
        {
            var p = new TestProcedure { Name = "EDIT-TEST", PartNumber = "810-000000-200" };
            var s = new TestStep { Section = "1", SectionTitle = "Editing", Number = "1", Text = "Check the output." };
            s.Modules.AddRange(modules);
            p.Steps.Add(s);
            return p;
        }

        // ------------------------------------------------------------------ chữ có định dạng

        private static void TextTests()
        {
            string[] samples =
            {
                "", "Plain text, pin [5] and [x] stay.", "[b]Bold[/b] and [i]italic[/i]", "[b]a[i]b[/b]c[/i]", "[red]R[green]G[/green] end", "Line 1\r\n[mark][b]Line 2[/b][/mark]\r\nLine 3", "[b]not closed", "x[/b]y", "LED must be [GREEN] now, switch in [B]", "S19–S22 — OFF", "[big][blue]Ω[/blue][/big]"
            };
            var bad = new List<string>();
            foreach (string x in samples)
            {
                string again = RichText.ToText(RichText.Parse(x));
                if (RichText.ToText(RichText.Parse(again)) != again || RichText.Plain(again) != RichText.Plain(x) || string.Concat(RichText.Parse(x).Select(r => r.Text)) != RichText.Plain(x)) bad.Add(x + " → " + again);
                using (var d = new RichTextDialog("Test", x))
                {
                    if (d.Value != RichText.ToText(RichText.Parse(x))) bad.Add("hộp soạn: " + x + " → " + d.Value);
                }
            }
            Check(bad.Count == 0 && RichText.Plain("[b]DS27[/b] ON") == "DS27 ON" && !RichText.HasMarks("pin [5], [x]"), "Chữ có định dạng: đọc, ghi lại, mở trong hộp soạn rồi OK đều không đổi " + string.Join(" | ", bad));

            // gõ tay chữ trông giống thẻ: vẫn là chữ
            string typed;
            using (var d = new RichTextDialog("Test", "[red]x[/red]"))
            {
                d.Box.Select(1, 0);
                d.Box.SelectedText = " set [b] and [green]";
                typed = d.Value;
                d.Box.Clear();
                d.Show();
                d.ToggleBullets();
                d.Box.SelectedText = "Connect";
                string one = d.Value;
                d.Box.Text = "One\nTwo";
                d.Box.Select(d.Box.TextLength, 0);
                d.ToggleBullets();
                d.Box.SelectedText = "X";
                Check(RichText.Plain(one) == "• Connect" && RichText.Plain(d.Value) == "One\r\n• TwoX", "Nút • List rồi gõ tiếp: dấu đầu dòng không bị xóa (" + one + " / " + d.Value.Replace("\r\n", "⏎") + ")");
                d.Hide();
            }
            string closed = null;
            var ok = new System.Windows.Forms.Timer { Interval = 100 };
            ok.Tick += (o, e) =>
            {
                RichTextDialog d = Application.OpenForms.OfType<RichTextDialog>().FirstOrDefault(x => x.Visible);
                if (d == null) return;
                ok.Stop();
                d.AcceptOk();
            };
            ok.Start();
            closed = RichTextDialog.Edit(null, "Test", "S19–S22 — [b]OFF[/b]");
            ok.Dispose();
            Check(RichText.Plain(typed) == "x set [b] and [green]" && RichText.Parse(typed).All(r => r.Mark == TextMark.Red) && closed == "S19–S22 — [b]OFF[/b]" && RichTextDialog.EditBox.Clean("a\fb\u001fc\td\r\n") == "a\nbc d\r\n",
                "Hộp soạn chữ: giữ chữ trong ngoặc vuông, giữ dấu gạch dài sau khi bấm OK, bỏ ký tự điều khiển khi dán (" + typed + " / " + closed + ")");

            using (var d = new RichTextDialog("Instruction", "Switch SA ON\r\nCheck LED DS27\r\nMeasure 24 V"))
            {
                d.Show();
                Pump(100);
                RichTextBox box = d.Box;
                box.Select(0, 9);
                d.Toggle(TextMark.Bold);
                box.Select(7, 5);
                d.Toggle(TextMark.Red);
                box.Select(box.Text.IndexOf("DS27", StringComparison.Ordinal), 4);
                d.Toggle(TextMark.Highlight);
                d.Toggle(TextMark.Green);
                d.Toggle(TextMark.Red); // đổi màu: chỉ còn màu mới
                box.Select(0, box.TextLength);
                d.ToggleBullets();
                string value = d.Value;
                d.ToggleBullets(); // bấm lần nữa: bỏ dấu đầu dòng (vùng chọn hiện tại là dòng cuối)
                Shot(d, "40_text_dialog");
                Check(value == "• [b]Switch [red]SA[/b] ON[/red]\r\n• Check LED [mark][red]DS27[/red][/mark]\r\n• Measure 24 V", "Hộp soạn chữ: đậm, màu, tô nền, dấu đầu dòng (" + value.Replace("\r\n", "⏎") + ")");
                box.Select(0, box.TextLength);
                foreach (ToolStripItem b in UiUtil.FindAll<ToolStrip>(d).First().Items) if (b.Text == "Clear format") b.PerformClick();
                Check(!RichText.HasMarks(d.Value), "Hộp soạn chữ: Clear format bỏ hết định dạng");
                d.Hide();
            }

            // ----- nhãn: chiều cao theo bề rộng, không cắt chữ
            const string text = "• [b]Switch SA[/b] to position [red]ON[/red], then check that LED [mark]DS27[/mark] on the board turns YELLOW and stays on.\n• Short line";
            using (var f = new Form { Size = new Size(900, 500) })
            {
                var label = new RichLabel(text, Theme.Step, Theme.Text);
                f.Controls.Add(label);
                f.Show();
                label.Width = 800;
                int wide = label.Height;
                label.Width = 260;
                int narrow = label.Height;
                var pieces = (System.Collections.IEnumerable)PrivateField(label, "_pieces");
                int right = 0, bottom = 0;
                var shown = new StringBuilder();
                foreach (object p in pieces)
                {
                    Type t = p.GetType();
                    right = Math.Max(right, (int)t.GetField("X").GetValue(p) + (int)t.GetField("Width").GetValue(p));
                    bottom = Math.Max(bottom, (int)t.GetField("Y").GetValue(p) + (int)t.GetField("Height").GetValue(p));
                    shown.Append((string)t.GetField("Text").GetValue(p));
                }
                Check(narrow > wide + 40 && right <= 260 + 8 && bottom <= narrow && shown.ToString().Replace(" ", "") == RichText.Plain(text).Replace("\n", "").Replace(" ", "") && label.Text == RichText.Plain(text),
                    "Nhãn có định dạng: tự xuống dòng, đủ chữ (" + wide + " → " + narrow + " px, rộng " + right + ")");
                int gap = 0;
                using (Graphics g = label.CreateGraphics())
                {
                    foreach (object p in pieces)
                    {
                        Type t = p.GetType();
                        Font font = RichText.FontOf((TextMark)t.GetField("Mark").GetValue(p), label.Font);
                        int real = TextRenderer.MeasureText(g, (string)t.GetField("Text").GetValue(p), font, new Size(9999, 99), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                        gap = Math.Max(gap, Math.Abs((int)t.GetField("Width").GetValue(p) - real));
                    }
                }
                Check(gap <= 4, "Nhãn có định dạng: các đoạn chữ nằm sát nhau, không hở khoảng trắng (lệch " + gap + " px)");
                label.Width = 60;
                Check(label.Height > narrow, "Nhãn có định dạng: từ dài hơn bề rộng thì cắt xuống dòng, không treo");
                f.Hide();
            }
            Check(UiUtil.TextBlock("plain", Theme.Base, Theme.Text) is Label && UiUtil.TextBlock("[b]x[/b]", Theme.Base, Theme.Text) is RichLabel, "Chữ không có định dạng vẫn hiện bằng nhãn như trước");

            // ----- bước test: màn hình có định dạng, log chỉ có chữ
            var step = new TestStep
            {
                Section = "9.3", SectionTitle = "Text", Number = "T1", Text = "Turn [b]ON[/b] switch [blue][b]SA[/b][/blue]. LED [mark]DS27[/mark] must be [big]YELLOW[/big].",
                Note = "[b]Careful:[/b] the board is powered. Keep the probes away from [red][b]+24V[/b][/red], J13 pin 1. A long note has to wrap to the next line like the normal text of a step does, without cutting any word at the end of the line."
            };
            step.Modules.Add(new InstructionModule { Text = "• [b]Connect[/b] P12\r\n• Set [u]SB[/u] to [green]P3[/green]\r\n• Resistance ≤ 10 Ω" });
            step.Modules.Add(new InstructionModule { Text = "Do [u]not[/u] touch the [big]heat sink[/big].", Style = InstructionStyle.Warning, RequireAck = true });
            step.Modules.Add(new DelayModule { Seconds = 1 });
            step.Modules.Add(new MeasureModule { Label = "J13 pin 5", Hint = "Meter in the [b]DC V[/b] range, [red]red[/red] probe on pin 5" });
            using (var f = new StepPreviewForm(step, 0, 1))
            {
                f.Show();
                Pump(200);
                Shot(f, "41_step_formatted_text");
                StepView v = Find<StepView>(f);
                Check(UiUtil.FindAll<RichLabel>(f).Count == 5 && UiUtil.FindAll<RichLabel>(f).All(x => x.Height > 10 && !x.Text.Contains("[b]")) && !v.Views[3].Enabled, "Bước có chữ định dạng: hiện đủ 5 chỗ (chữ bước, ghi chú, 2 hướng dẫn, cách đo)");
                f.Hide();
            }
            Check(!step.Title().Contains("[") && !step.Modules[0].Summary().Contains("[b]"), "Danh sách bước / module chỉ hiện phần chữ");
            long run = RunRepo.StartRun("SN-TEXT", "WO0000001", ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name), "adminE", "TRAM-E", "", true);
            RunRepo.SaveStepResults(run, 0, step, 1, new List<StepResultRow> { new StepResultRow("Step", new ModuleResult("Done", "", "", "", Verdict.Done)) });
            Check(Convert.ToString(Db.Scalar("SELECT step_text FROM step_results WHERE run_id=@r", "@r", run)) == "Turn ON switch SA. LED DS27 must be YELLOW.", "Log test chỉ ghi phần chữ, không có thẻ định dạng");
        }

        // ------------------------------------------------------------------ trình sửa quy trình

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr wnd, uint msg, IntPtr w, IntPtr l);

        private static void DoubleClickRow(ListBox list, int index)
        {
            Rectangle r = list.GetItemRectangle(index);
            var at = (IntPtr)((r.Top + r.Height / 2) << 16 | (r.Left + 30));
            foreach (uint msg in new uint[] { 0x0201, 0x0202, 0x0203, 0x0202 }) SendMessage(list.Handle, msg, (IntPtr)(msg == 0x0202 ? 0 : 1), at); // nhấn, nhả, nhấn đúp, nhả
            Pump(100);
        }

        private static void EditorTests()
        {
            ProcedureRepo.SaveNewVersion(Wrap(new PowerSupplyModule { Voltage = 24, CurrentLimit = 5 }), "selftest", "adminE");
            Session.LastProcedure = "EDIT-TEST";
            var fake = new FakeInstrument(Driver("OWON XDM1041"));
            using (var f = new ProcedureEditorForm())
            {
                f.WindowState = FormWindowState.Normal;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(0, 0);
                f.Size = new Size(1500, 900);
                f.Show();
                Pump(400);
                var tools = (ListBox)PrivateField(f, "_toolbox");
                var mods = (ListBox)PrivateField(f, "_modules");
                var grid = (PropertyGrid)PrivateField(f, "_moduleGrid");
                Func<List<GridItem>> rows = () =>
                {
                    GridItem root = grid.SelectedGridItem;
                    while (root != null && root.Parent != null) root = root.Parent;
                    return root == null ? new List<GridItem>() : AllItems(root).Where(i => i.GridItemType == GridItemType.Property).ToList();
                };
                Func<string> labels = () => string.Join(", ", rows().Select(i => i.Label));

                string first = string.Join(", ", tools.Items.Cast<object>().Take(4).Select(x => x.ToString()));
                Check(first == ModuleGroups.Equipment + ", Power supply, DMM, Electronic load", "Hộp công cụ: 3 module thiết bị ở trên cùng (" + first + ")");

                // nhấn đúp vào tên nhóm: không thêm gì; vào module: thêm đúng module đó
                int before = mods.Items.Count;
                for (int i = 0; i < tools.Items.Count; i++) if (tools.Items[i] is string) DoubleClickRow(tools, i);
                bool none = mods.Items.Count == before;
                DoubleClickRow(tools, tools.Items.Cast<object>().ToList().FindIndex(x => x.ToString() == "DMM"));
                Check(none && mods.Items.Count == before + 1 && mods.Items[before] is DmmModule, "Nhấn đúp trong hộp công cụ: tên nhóm không thêm gì, DMM thêm đúng 1 module DMM");

                // bảng thuộc tính: danh sách model đúng loại, chỉ hiện mục có tác dụng
                mods.SelectedIndex = 0;
                Pump(100);
                string on = labels();
                var psu = (PowerSupplyModule)mods.Items[0];
                psu.Action = PsuAction.OutputOff;
                grid.SelectedObject = psu;
                Pump(50);
                string off = labels();
                psu.Action = PsuAction.PowerCycle;
                psu.Instrument = "Keithley 2230G (3 channels)";
                psu.CheckVoltage = true;
                grid.SelectedObject = psu;
                Pump(50);
                string cycle = labels();
                Check(on == "Model, Connected to (this PC), Action, Voltage (V), Current limit (A), Check the voltage, Check the current, Settling time (ms), Max wait for voltage (ms), Run automatically" &&
                      off == "Model, Connected to (this PC), Action, Run automatically" && cycle.Contains("Channel") && cycle.Contains("Off time (ms)") && cycle.Contains("Voltage min (V)") && !cycle.Contains("Current min"),
                    "Module nguồn chỉ hiện mục cần dùng: ON [" + on + "]  OFF [" + off + "]  CYCLE [" + cycle + "]");
                Shot(f, "42_editor_power_supply");
                psu.Instrument = InstrumentLibrary.MainSupply;
                psu.Action = PsuAction.OutputOn;
                psu.CheckVoltage = false;

                mods.SelectedIndex = before;
                Pump(100);
                var dmm = (DmmModule)mods.Items[before];
                dmm.Instrument = "";
                grid.SelectedObject = dmm;
                Pump(50);
                GridItem model = rows().First(i => i.Label == "Model"), port = rows().First(i => i.Label.StartsWith("Connected")), function = rows().First(i => i.Label == "Function");
                List<string> models = model.PropertyDescriptor.Converter.GetStandardValues((ITypeDescriptorContext)model).Cast<string>().ToList();
                string shownModel = model.PropertyDescriptor.Converter.ConvertToString(""), shownPort = port.PropertyDescriptor.Converter.ConvertToString("");
                List<string> functions = function.PropertyDescriptor.Converter.GetStandardValues((ITypeDescriptorContext)function).Cast<object>().Select(x => function.PropertyDescriptor.Converter.ConvertToString(x)).ToList();
                Check(models[0] == "Keithley DMM6500" && models.Contains("OWON XDM1041 / 1241 / 2041") && models.Contains("BK Precision 2831E / 5491B") && !models.Any(x => x.Contains("2380") || x.Contains("SP6101")) &&
                      shownModel.Contains("select the model") && shownPort.Contains("select the port") && functions[0] == "DC voltage" && (DmmFunction)function.PropertyDescriptor.Converter.ConvertFromString("Resistance (2-wire)") == DmmFunction.Resistance2W,
                    "Module DMM: chọn đúng model DMM (" + string.Join(", ", models) + "), máy đã nối nằm trên cùng");

                // chọn model và cổng trong bảng thuộc tính, thử kết nối bằng nút
                dmm.Instrument = "OWON XDM1041 / 1241 / 2041";
                grid.SelectedObject = dmm;
                Pump(50);
                rows().First(i => i.Label.StartsWith("Connected")).PropertyDescriptor.SetValue(dmm, fake.Address);
                Session.Settings.Simulation = false;
                string box = "";
                var closer = new System.Windows.Forms.Timer { Interval = 200 };
                closer.Tick += (o, e) => { if (CloseMessageBox(out box)) closer.Stop(); };
                closer.Start();
                f.BeginInvoke(new Action(() => FindButton(f, "Test connection").PerformClick()));
                for (int i = 0; i < 200 && box.Length == 0; i++) Pump(50);
                string okText = box;
                fake.Dispose();
                Pump(200);
                box = "";
                closer.Start();
                f.BeginInvoke(new Action(() => FindButton(f, "Test connection").PerformClick()));
                for (int i = 0; i < 400 && box.Length == 0; i++) Pump(50);
                closer.Dispose();
                Pump(200);
                Shot(f, "43_editor_dmm");
                Check(okText.Contains("is connected") && okText.Contains("FAKE") && box.Contains("is not connected") && f.HardwareTouched, "Nút Test connection: báo đã nối / không nối được (" + okText.Replace("\n", " ") + " / " + box.Replace("\n", " ") + ")");
                mods.SelectedIndex = 0;
                Pump(50);

                // lưu quy trình: nhắc module chưa chọn model
                dmm.Instrument = "";
                dmm.Min = 5;
                var issues = (List<string>)typeof(ProcedureEditorForm).GetMethod("CheckProcedure", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new[] { PrivateField(f, "_proc") });
                dmm.Instrument = "Keithley 2000";
                var issues2 = (List<string>)typeof(ProcedureEditorForm).GetMethod("CheckProcedure", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new[] { PrivateField(f, "_proc") });
                Check(issues.Any(x => x.Contains("select the model")) && issues2.Any(x => x.Contains("Min > Max")), "Lưu quy trình: nhắc chưa chọn model, Min > Max (" + string.Join(" / ", issues.Concat(issues2)) + ")");
                f.Hide();
            }
            Session.LastProcedure = null;
        }
    }
}
