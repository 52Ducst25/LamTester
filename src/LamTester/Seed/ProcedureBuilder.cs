using System.Linq;
using LamTester.Model;
using LamTester.Modules;

namespace LamTester.Seed
{
    /// <summary>Hàm viết tắt để dựng quy trình bằng code (dùng cho quy trình mặc định LAM007).</summary>
    public class ProcedureBuilder
    {
        private string _section = "";
        private string _sectionTitle = "";

        public ProcedureBuilder(string name, string partNumber, string documentRef, string description)
        {
            Procedure = new TestProcedure();
            Procedure.Name = name;
            Procedure.PartNumber = partNumber;
            Procedure.DocumentRef = documentRef;
            Procedure.Description = description;
        }

        public TestProcedure Procedure { get; private set; }

        public ProcedureBuilder Section(string number, string title)
        {
            _section = number;
            _sectionTitle = title;
            return this;
        }

        public StepBuilder Step(string number, string text)
        {
            var s = new TestStep();
            s.Section = _section;
            s.SectionTitle = _sectionTitle;
            s.Number = number;
            s.Text = text;
            Procedure.Steps.Add(s);
            return new StepBuilder(s);
        }
    }

    public class StepBuilder
    {
        public StepBuilder(TestStep step)
        {
            Step = step;
        }

        public TestStep Step { get; private set; }

        public StepBuilder Add(StepModule m)
        {
            Step.Modules.Add(m);
            return this;
        }

        public StepBuilder Note(string note)
        {
            Step.Note = string.IsNullOrEmpty(Step.Note) ? note : Step.Note + "\r\n" + note;
            return this;
        }

        public StepBuilder Image(string file)
        {
            Step.Image = file;
            return this;
        }

        public StepBuilder StopOnFail()
        {
            Step.StopOnFail = true;
            return this;
        }

        public StepBuilder Info(string text)
        {
            var m = new InstructionModule();
            m.Text = text;
            m.Style = InstructionStyle.Note;
            m.RequireAck = false;
            return Add(m);
        }

        /// <summary>Cảnh báo an toàn (nền đỏ, phải tick "Đã đọc").</summary>
        public StepBuilder Warn(string text)
        {
            var m = new InstructionModule();
            m.Text = text;
            m.Style = InstructionStyle.Warning;
            m.RequireAck = true;
            return Add(m);
        }

        /// <summary>Danh sách việc cần làm, công nhân tick từng mục.</summary>
        public StepBuilder Check(params string[] items)
        {
            return Checklist("", items);
        }

        public StepBuilder Checklist(string title, params string[] items)
        {
            var m = new ChecklistModule();
            m.Title = title;
            m.Items = string.Join("\r\n", items);
            return Add(m);
        }

        public StepBuilder Confirm(string question)
        {
            return Confirm(question, true);
        }

        public StepBuilder Confirm(string question, bool expectYes)
        {
            var m = new ConfirmModule();
            m.Question = question;
            m.ExpectYes = expectYes;
            return Add(m);
        }

        /// <summary>Kiểm tra trạng thái. options ví dụ "ON,OFF"; lines ví dụ "DS27 (board)=YELLOW".</summary>
        public StepBuilder State(string options, params string[] lines)
        {
            return StateTitled("", options, lines);
        }

        public StepBuilder StateTitled(string title, string options, params string[] lines)
        {
            var m = new StateCheckModule();
            m.Title = title;
            m.Options = options;
            m.Items = string.Join("\r\n", lines);
            return Add(m);
        }

        /// <summary>Kiểm tra nhiều LED cùng 1 trạng thái mong đợi (ON hoặc OFF).</summary>
        public StepBuilder Leds(string expected, params string[] names)
        {
            return State("ON,OFF", names.Select(n => n + "=" + expected).ToArray());
        }

        public StepBuilder Measure(string label, double min, double max, string unit)
        {
            return Measure(label, min, max, unit, "");
        }

        public StepBuilder Measure(string label, double min, double max, string unit, string hint)
        {
            var m = new MeasureModule();
            m.Label = label;
            m.Min = min;
            m.Max = max;
            m.Unit = unit;
            m.Hint = hint;
            return Add(m);
        }

        public StepBuilder Input(string label, string expected, string hint)
        {
            var m = new TextInputModule();
            m.Label = label;
            m.Expected = expected;
            m.Hint = hint;
            return Add(m);
        }

        public StepBuilder PsuOn()
        {
            var m = new PowerSupplyModule();
            m.Action = PsuAction.OutputOn;
            return Add(m);
        }

        public StepBuilder PsuOff()
        {
            var m = new PowerSupplyModule();
            m.Action = PsuAction.OutputOff;
            return Add(m);
        }

        public StepBuilder PsuSet()
        {
            var m = new PowerSupplyModule();
            m.Action = PsuAction.SetLevels;
            return Add(m);
        }

        public StepBuilder PsuCycle(int offMs)
        {
            var m = new PowerSupplyModule();
            m.Action = PsuAction.PowerCycle;
            m.OffTimeMs = offMs;
            return Add(m);
        }

        public StepBuilder Uut(string command, string pattern, string expectText, string simulatedResponse)
        {
            var m = new SerialCommandModule();
            m.Command = command;
            m.ExpectPattern = pattern;
            m.ExpectText = expectText;
            m.SimulatedResponse = simulatedResponse;
            return Add(m);
        }

        public StepBuilder Delay(int seconds, string message)
        {
            var m = new DelayModule();
            m.Seconds = seconds;
            m.Message = message;
            return Add(m);
        }
    }
}
