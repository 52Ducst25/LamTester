namespace LamTester.Model
{
    public static class Verdict
    {
        public const string Pass = "PASS";
        public const string Fail = "FAIL";
        /// <summary>Đã thực hiện (không có tiêu chí đạt/không đạt).</summary>
        public const string Done = "DONE";
        /// <summary>Chỉ ghi lại thông tin.</summary>
        public const string Info = "INFO";
    }

    /// <summary>1 kết quả của module (1 dòng trong log / phiếu kết quả).</summary>
    public class ModuleResult
    {
        public ModuleResult() { }

        public ModuleResult(string label, string expected, string measured, string unit, string result)
        {
            Label = label;
            Expected = expected;
            Measured = measured;
            Unit = unit;
            Result = result;
        }

        public string Label { get; set; }
        public string Expected { get; set; }
        public string Measured { get; set; }
        public string Unit { get; set; }
        public string Result { get; set; }
        /// <summary>Công nhân tự quan sát rồi chọn / nhập: không hiện giá trị mong đợi cho công nhân (chỉ có trong log và phiếu kết quả).</summary>
        public bool HideExpected { get; set; }

        public bool IsFail
        {
            get { return Result == Verdict.Fail; }
        }
    }
}
