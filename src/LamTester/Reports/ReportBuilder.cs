using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using LamTester.Data;
using LamTester.Model;

namespace LamTester.Reports
{
    /// <summary>Phiếu kết quả dạng HTML (giống mục 10 "Test Result" của TPI), mở bằng trình duyệt để in hoặc lưu PDF.
    /// Nội dung này cũng là file log tự ghi sau mỗi lần test (TestLog).</summary>
    public static class ReportBuilder
    {
        private static string H(object o)
        {
            return WebUtility.HtmlEncode(Convert.ToString(o) ?? "");
        }

        /// <summary>Tạo file HTML trong thư mục reports, trả về đường dẫn. Lần test trên database máy này.</summary>
        public static string Build(long runId)
        {
            return Build(Db.Local, runId);
        }

        /// <summary>Tạo phiếu từ database cho trước (database máy này, hoặc database chung khi xem lịch sử mọi trạm).</summary>
        public static string Build(SqliteDb db, long runId)
        {
            RunInfo run = RunRepo.Get(db, runId);
            if (run == null) throw new InvalidOperationException("Test run #" + runId + " not found.");
            string html = Html(db, runId);
            AppPaths.EnsureDirs();
            string file = TestLog.SafeName(run.Serial + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + run.Result) + ".html";
            string path = Path.Combine(AppPaths.ReportsDir, file);
            File.WriteAllText(path, html, new UTF8Encoding(true));
            return path;
        }

        /// <summary>Quy trình (đúng phiên bản) đã dùng cho lần test: lấy mã board và tài liệu ghi vào log. null = không còn trong database.</summary>
        private static TestProcedure ProcedureOf(SqliteDb db, RunInfo run)
        {
            try
            {
                string xml = db.Query("SELECT xml FROM procedures WHERE name=@n AND version=@v", r => Db.Str(r, "xml"),
                    "@n", run.ProcedureName, "@v", run.ProcedureVersion).FirstOrDefault();
                return xml == null ? null : ProcedureSerializer.FromXml(xml);
            }
            catch (InvalidOperationException)
            {
                return null; // XML hỏng: vẫn phải ghi được log
            }
        }

        /// <summary>Nội dung HTML của 1 lần test (phiếu in và file log dùng chung).</summary>
        public static string Html(SqliteDb db, long runId)
        {
            RunInfo run = RunRepo.Get(db, runId);
            if (run == null) throw new InvalidOperationException("Test run #" + runId + " not found.");
            DataTable rows = db.Query(
                "SELECT section, step_no, attempt, item, expected, measured, unit, result, at FROM step_results WHERE run_id=@id ORDER BY id",
                "@id", runId);

            // Chỉ lấy lần làm cuối cùng của mỗi bước cho phiếu chính
            var last = rows.Rows.Cast<DataRow>()
                .GroupBy(r => Convert.ToString(r["section"]) + "|" + Convert.ToString(r["step_no"]))
                .ToDictionary(g => g.Key, g => g.Max(r => Convert.ToInt64(r["attempt"])));

            TestProcedure proc = ProcedureOf(db, run);
            string part = proc == null || string.IsNullOrWhiteSpace(proc.PartNumber) ? "(not set)" : proc.PartNumber.Trim();

            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Test result ").Append(H(run.Serial)).Append("</title><style>");
            sb.Append("body{font-family:'Segoe UI',Arial,sans-serif;font-size:12px;margin:24px;color:#222}");
            sb.Append("h1{font-size:20px;margin:0 0 4px}h2{font-size:14px;margin:18px 0 6px}");
            sb.Append("table{border-collapse:collapse;width:100%}td,th{border:1px solid #999;padding:3px 6px;vertical-align:top}");
            sb.Append("th{background:#19558c;color:#fff;text-align:left}.hdr td:first-child{width:180px;background:#f1f3f5;font-weight:600}");
            sb.Append(".PASS{color:#2e7d32;font-weight:700}.FAIL{color:#c62828;font-weight:700}.DONE,.INFO{color:#555}");
            sb.Append(".big{font-size:28px;font-weight:800}.sim{background:#ffc107;padding:4px 8px;font-weight:700;display:inline-block}");
            sb.Append(".retry td{color:#888}.sec td{background:#e3effd;font-weight:700}@media print{.noprint{display:none}}</style></head><body>");

            sb.Append("<h1>Test Result – PCBA ").Append(H(part)).Append("</h1>");
            sb.Append("<div>").Append(H(proc == null ? "" : proc.DocumentRef)).Append("</div>");
            if (run.Simulated) sb.Append("<p class=\"sim\">SIMULATION – not a real test result</p>");

            sb.Append("<h2>General</h2><table class=\"hdr\">");
            Row(sb, "PCBA Part number", part);
            Row(sb, "Work Order", string.IsNullOrEmpty(run.WorkOrder) ? "(not entered)" : run.WorkOrder);
            Row(sb, "Serial Number", run.NoSerial ? "(not entered)" : run.Serial);
            Row(sb, "Date", run.StartedAt + (string.IsNullOrEmpty(run.FinishedAt) ? "" : "  →  " + run.FinishedAt));
            string name = UserRepo.FullNameOf(db, run.Operator);
            Row(sb, "Name of the Test Operator", name.Length == 0 ? "(not set)" : name);
            Row(sb, "Operation ID", run.Operator);
            Row(sb, "Test station", run.Station);
            Row(sb, "Procedure", run.ProcedureName + " v" + run.ProcedureVersion);
            Row(sb, "Test equipment", run.PsuIdn);
            if (!string.IsNullOrEmpty(run.Remark)) Row(sb, "Remark", run.Remark);
            sb.Append("<tr><td>RESULT</td><td class=\"big ").Append(H(run.Result)).Append("\">").Append(H(run.Result)).Append("</td></tr>");
            sb.Append("</table>");

            sb.Append("<h2>Details</h2><table><tr><th>Section</th><th>Step #</th><th>Item</th><th>Accepted level</th><th>Measured / Observed</th><th>Unit</th><th>Result</th><th>Time</th></tr>");
            string lastSection = null;
            foreach (DataRow r in rows.Rows)
            {
                string sec = Convert.ToString(r["section"]);
                string key = sec + "|" + Convert.ToString(r["step_no"]);
                long attempt = Convert.ToInt64(r["attempt"]);
                if (attempt < last[key]) continue;
                if (sec != lastSection)
                {
                    sb.Append("<tr class=\"sec\"><td colspan=\"8\">").Append(H(sec)).Append("</td></tr>");
                    lastSection = sec;
                }
                string res = Convert.ToString(r["result"]);
                sb.Append("<tr><td>").Append(H(sec)).Append("</td><td>").Append(H(r["step_no"]))
                    .Append(attempt > 1 ? " <small>(attempt " + attempt + ")</small>" : "")
                    .Append("</td><td>").Append(H(r["item"])).Append("</td><td>").Append(H(r["expected"]))
                    .Append("</td><td>").Append(H(r["measured"])).Append("</td><td>").Append(H(r["unit"]))
                    .Append("</td><td class=\"").Append(H(res)).Append("\">").Append(H(res))
                    .Append("</td><td>").Append(H(TimeOf(Convert.ToString(r["at"])))).Append("</td></tr>");
            }
            sb.Append("</table>");

            var retries = rows.Rows.Cast<DataRow>().Where(r => Convert.ToInt64(r["attempt"]) < last[Convert.ToString(r["section"]) + "|" + Convert.ToString(r["step_no"])]).ToList();
            if (retries.Count > 0)
            {
                sb.Append("<h2>Earlier attempts (replaced by a later attempt)</h2><table><tr><th>Step #</th><th>Attempt</th><th>Item</th><th>Measured / Observed</th><th>Result</th><th>Time</th></tr>");
                foreach (DataRow r in retries)
                {
                    sb.Append("<tr class=\"retry\"><td>").Append(H(r["step_no"])).Append("</td><td>").Append(H(r["attempt"]))
                        .Append("</td><td>").Append(H(r["item"])).Append("</td><td>").Append(H(r["measured"]))
                        .Append("</td><td>").Append(H(r["result"]))
                        .Append("</td><td>").Append(H(TimeOf(Convert.ToString(r["at"])))).Append("</td></tr>");
                }
                sb.Append("</table>");
            }

            sb.Append("<h2>Approval</h2><table class=\"hdr\"><tr><td>Signature</td><td style=\"height:40px\"></td></tr></table>");
            sb.Append("<p class=\"noprint\" style=\"color:#888\">Press Ctrl+P to print or save as PDF.</p></body></html>");
            return sb.ToString();
        }

        /// <summary>"yyyy-MM-dd HH:mm:ss" → "HH:mm:ss".</summary>
        private static string TimeOf(string at)
        {
            int i = at.IndexOf(' ');
            return i < 0 ? at : at.Substring(i + 1);
        }

        private static void Row(StringBuilder sb, string k, string v)
        {
            sb.Append("<tr><td>").Append(H(k)).Append("</td><td>").Append(H(v)).Append("</td></tr>");
        }

        public static void Open(string path)
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }
}
