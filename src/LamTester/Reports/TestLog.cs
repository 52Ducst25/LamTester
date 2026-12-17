using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LamTester.Data;

namespace LamTester.Reports
{
    /// <summary>File log của từng lần test (HTML, mở bằng trình duyệt), tự ghi khi test kết thúc (PASS / FAIL / STOPPED):
    ///   C:\Spartronics\LAM\logs\WO0029289\SN123_20261215_101500_PASS.html
    /// Mỗi WO 1 thư mục; không nhập WO thì vào thư mục NO-WO. Dùng ổ mạng chung: SyncService chép thêm 1 bản lên &lt;thư mục chung&gt;\logs\&lt;WO&gt;.</summary>
    public static class TestLog
    {
        public const string NoWorkOrderFolder = "NO-WO";

        /// <summary>Tên thư mục / file an toàn: bỏ ký tự Windows không cho dùng, dấu chấm / dấu cách ở 2 đầu (tránh "..").</summary>
        internal static string SafeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return sb.ToString().Trim(' ', '.');
        }

        public static string FolderName(string workOrder)
        {
            string s = SafeName(workOrder);
            return s.Length == 0 ? NoWorkOrderFolder : s;
        }

        /// <summary>Đường dẫn đầy đủ của file log trên máy này; null nếu chưa ghi hoặc file không còn.</summary>
        public static string PathOf(RunInfo run)
        {
            if (run == null || string.IsNullOrEmpty(run.LogFile)) return null;
            string p = Path.Combine(AppPaths.LogsDir, run.LogFile);
            return File.Exists(p) ? p : null;
        }

        /// <summary>Ghi file log của 1 lần test đã kết thúc trên máy này. Trả về đường dẫn đầy đủ.</summary>
        public static string Write(long runId)
        {
            RunInfo run = RunRepo.Get(runId);
            if (run == null) throw new InvalidOperationException("Test run #" + runId + " not found.");
            string folder = FolderName(run.WorkOrder);
            // giờ bắt đầu "yyyy-MM-dd HH:mm:ss" → yyyyMMdd_HHmmss; không có serial thì thêm tên trạm để 2 máy không trùng tên file
            string time = (run.StartedAt ?? "").Replace("-", "").Replace(":", "").Replace(' ', '_');
            string name = SafeName(run.Serial + (run.NoSerial ? "_" + run.Station : "") + "_" + time + "_" + run.Result);
            string relative = Path.Combine(folder, name + ".html");
            string path = Path.Combine(AppPaths.LogsDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, ReportBuilder.Html(Db.Local, runId), new UTF8Encoding(true));
            RunRepo.SetLogFile(runId, relative);
            return path;
        }

        /// <summary>Như Write nhưng không ném lỗi (lỗi ghi file không được làm hỏng việc kết thúc test): trả về false + ghi nhật ký.
        /// Lần mở chương trình sau sẽ ghi lại (WriteMissing).</summary>
        public static bool TryWrite(long runId)
        {
            try
            {
                Write(runId);
                return true;
            }
            catch (Exception ex)
            {
                Audit.Log("LOG_FILE_ERROR", "run#" + runId + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>Lúc mở chương trình: ghi file log còn thiếu (lần test bị dở do mất điện → INCOMPLETE, hoặc lần trước không ghi được file).</summary>
        public static void WriteMissing()
        {
            List<long> ids;
            try
            {
                ids = RunRepo.RunsWithoutLogFile(50);
            }
            catch (Exception ex)
            {
                Audit.Log("LOG_FILE_ERROR", ex.Message);
                return;
            }
            foreach (long id in ids)
            {
                if (!TryWrite(id)) return; // ổ đĩa đầy / không có quyền: thử lại lần mở sau
            }
        }
    }
}
