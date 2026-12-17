using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using LamTester.Model;

namespace LamTester.Data
{
    public static class RunResults
    {
        public const string Running = "RUNNING";
        public const string Pass = "PASS";
        public const string Fail = "FAIL";
        public const string Stopped = "STOPPED";
        public const string Incomplete = "INCOMPLETE";
    }

    public class RunInfo
    {
        public long Id { get; set; }
        public string Uid { get; set; }
        public string Serial { get; set; }
        /// <summary>Số WO ("" = không nhập; null = lần test của bản chương trình cũ).</summary>
        public string WorkOrder { get; set; }
        public string ProcedureName { get; set; }
        public int ProcedureVersion { get; set; }
        /// <summary>Operation ID (mã số nhân viên, users.username) của người test. Tên: UserRepo.FullNameOf.</summary>
        public string Operator { get; set; }
        public string Station { get; set; }
        public string PsuIdn { get; set; }
        public bool Simulated { get; set; }
        public string StartedAt { get; set; }
        public string FinishedAt { get; set; }
        public string Result { get; set; }
        public string Remark { get; set; }
        /// <summary>File log trong thư mục logs của máy test, ví dụ WO0029289\SN123_20261215_101500_PASS.html (null = chưa ghi).</summary>
        public string LogFile { get; set; }

        /// <summary>Lần test không nhập serial (Admin tắt ô nhập S/N trong Cài đặt).</summary>
        public bool NoSerial
        {
            get { return Serial == RunRepo.NoSerial; }
        }
    }

    /// <summary>Log test: mỗi lần test 1 dòng test_runs, mỗi kết quả module 1 dòng step_results (ghi ngay khi bấm TIẾP).
    /// Luôn ghi vào database máy này (test được cả khi mất mạng). Lần test đã kết thúc có synced=0 sẽ được SyncService
    /// gửi lên database chung; các hàm đọc có bản nhận SqliteDb để xem log của mọi trạm trên database chung.</summary>
    public static class RunRepo
    {
        /// <summary>Ghi vào cột serial khi Admin tắt ô nhập S/N. Không tính là 1 board (không kiểm tra "đã PASS").</summary>
        public const string NoSerial = "NO-SN";

        private static RunInfo Map(System.Data.SQLite.SQLiteDataReader r)
        {
            var x = new RunInfo();
            x.Id = Db.Long(r, "id");
            x.Uid = Db.Str(r, "uid");
            x.Serial = Db.Str(r, "serial");
            x.WorkOrder = Db.Str(r, "work_order");
            x.LogFile = Db.Str(r, "log_file");
            x.ProcedureName = Db.Str(r, "procedure_name");
            x.ProcedureVersion = (int)Db.Long(r, "procedure_version");
            x.Operator = Db.Str(r, "operator");
            x.Station = Db.Str(r, "station");
            x.PsuIdn = Db.Str(r, "psu_idn");
            x.Simulated = Db.Long(r, "simulated") != 0;
            x.StartedAt = Db.Str(r, "started_at");
            x.FinishedAt = Db.Str(r, "finished_at");
            x.Result = Db.Str(r, "result");
            x.Remark = Db.Str(r, "remark");
            return x;
        }

        /// <param name="serial">Serial number; trống = không nhập (lưu là NoSerial).</param>
        /// <param name="workOrder">Số WO; trống = không nhập.</param>
        public static long StartRun(string serial, string workOrder, TestProcedure p, string op, string station, string psuIdn, bool simulated)
        {
            return Db.Insert("INSERT INTO test_runs(uid, serial, work_order, procedure_name, procedure_version, operator, station, psu_idn, simulated, started_at, result, synced) " +
                             "VALUES(@uid,@s,@wo,@pn,@pv,@op,@st,@psu,@sim,@t,@r,0)",
                "@uid", Db.NewUid(), "@s", string.IsNullOrEmpty(serial) ? NoSerial : serial, "@wo", workOrder ?? "", "@pn", p.Name, "@pv", p.Version, "@op", op, "@st", station, "@psu", psuIdn,
                "@sim", simulated ? 1 : 0, "@t", Db.Now(), "@r", RunResults.Running);
        }

        public static void SaveStepResults(long runId, int stepIndex, TestStep step, int attempt, IList<StepResultRow> rows)
        {
            string now = Db.Now();
            using (var c = Db.Open())
            using (var tx = c.BeginTransaction())
            {
                foreach (StepResultRow row in rows)
                {
                    Db.ExecuteOn(c, "INSERT INTO step_results(run_id, step_index, section, step_no, step_text, attempt, module, item, expected, measured, unit, result, at) " +
                                    "VALUES(@run,@idx,@sec,@no,@txt,@att,@mod,@item,@exp,@meas,@unit,@res,@at)",
                        "@run", runId, "@idx", stepIndex, "@sec", step.Section, "@no", step.Number, "@txt", UI.RichText.Plain(step.Text),
                        "@att", attempt, "@mod", row.Module, "@item", row.Result.Label, "@exp", row.Result.Expected,
                        "@meas", row.Result.Measured, "@unit", row.Result.Unit, "@res", row.Result.Result, "@at", now);
                }
                Db.ExecuteOn(c, "UPDATE test_runs SET synced=0 WHERE id=@id", "@id", runId);
                tx.Commit();
            }
        }

        public static void Finish(long runId, string result)
        {
            Db.Execute("UPDATE test_runs SET result=@r, finished_at=@t, synced=0 WHERE id=@id", "@r", result, "@t", Db.Now(), "@id", runId);
        }

        public static void AppendRemark(long runId, string text)
        {
            Db.Execute("UPDATE test_runs SET remark = CASE WHEN remark IS NULL OR remark='' THEN @x ELSE remark || ' | ' || @x END, synced=0 WHERE id=@id",
                "@x", text, "@id", runId);
        }

        /// <summary>Đã ghi file log (đường dẫn trong thư mục logs): chờ chép lên ổ mạng chung.</summary>
        public static void SetLogFile(long runId, string logFile)
        {
            Db.Execute("UPDATE test_runs SET log_file=@f, log_synced=0 WHERE id=@id", "@f", logFile, "@id", runId);
        }

        /// <summary>Các lần test đã kết thúc trên máy này mà chưa có file log (mất điện giữa chừng, ổ đĩa đầy lúc ghi...), mới nhất trước.</summary>
        public static List<long> RunsWithoutLogFile(int max)
        {
            return Db.Query("SELECT id FROM test_runs WHERE log_file IS NULL AND work_order IS NOT NULL AND result<>@r ORDER BY id DESC LIMIT @n",
                r => Db.Long(r, "id"), "@r", RunResults.Running, "@n", max);
        }

        public static RunInfo Get(long runId)
        {
            return Get(Db.Local, runId);
        }

        public static RunInfo Get(SqliteDb db, long runId)
        {
            return db.Query("SELECT * FROM test_runs WHERE id=@id", Map, "@id", runId).FirstOrDefault();
        }

        public static List<RunInfo> HistoryForSerial(string serial)
        {
            return HistoryForSerial(Db.Local, serial);
        }

        public static List<RunInfo> HistoryForSerial(SqliteDb db, string serial)
        {
            return db.Query("SELECT * FROM test_runs WHERE serial=@s ORDER BY id DESC", Map, "@s", serial);
        }

        /// <summary>Lịch sử của serial trên máy này + mọi trạm khác (nếu đang dùng ổ mạng chung và kết nối được).
        /// Mới nhất trước. Mất mạng → chỉ có lịch sử của máy này.</summary>
        public static List<RunInfo> HistoryAllStations(string serial)
        {
            List<RunInfo> remote = null;
            if (SyncService.Enabled)
            {
                try
                {
                    remote = SyncService.ReadShared(m => HistoryForSerial(m, serial));
                }
                catch (Exception)
                {
                    // mất kết nối ổ mạng: dùng lịch sử của máy này
                }
            }
            return MergeHistory(HistoryForSerial(Db.Local, serial), remote);
        }

        /// <summary>Gộp lịch sử máy này với lịch sử đọc từ database chung (remote có thể null), bỏ trùng theo uid
        /// (lần test của máy này đã gửi lên có mặt ở cả hai), mới nhất trước.</summary>
        public static List<RunInfo> MergeHistory(List<RunInfo> local, List<RunInfo> remote)
        {
            var list = new List<RunInfo>(local);
            if (remote != null)
            {
                var known = new HashSet<string>(list.Where(x => !string.IsNullOrEmpty(x.Uid)).Select(x => x.Uid));
                list.AddRange(remote.Where(x => string.IsNullOrEmpty(x.Uid) || !known.Contains(x.Uid)));
            }
            return list.OrderByDescending(x => x.StartedAt, StringComparer.Ordinal).ToList();
        }

        public static DataTable Search(string serial, DateTime from, DateTime to, string result)
        {
            return Search(Db.Local, serial, from, to, result);
        }

        /// <param name="serial">Tìm theo 1 phần serial hoặc số WO.</param>
        public static DataTable Search(SqliteDb db, string serial, DateTime from, DateTime to, string result)
        {
            string sql = "SELECT id AS [ID], serial AS [Serial], COALESCE(work_order,'') AS [Work order], result AS [Result], started_at AS [Started], finished_at AS [Finished], " +
                         "operator AS [Operation ID], COALESCE((SELECT u.full_name FROM users u WHERE u.username = test_runs.operator),'') AS [Operator name], procedure_name || ' v' || procedure_version AS [Procedure], station AS [Station], " +
                         "CASE simulated WHEN 1 THEN 'SIMULATED' ELSE '' END AS [Simulated], remark AS [Remark] " +
                         "FROM test_runs WHERE started_at >= @f AND started_at < @t";
            var args = new List<object> { "@f", from.ToString("yyyy-MM-dd 00:00:00"), "@t", to.AddDays(1).ToString("yyyy-MM-dd 00:00:00") };
            if (!string.IsNullOrWhiteSpace(serial))
            {
                sql += " AND (serial LIKE @s OR work_order LIKE @s)";
                args.Add("@s");
                args.Add("%" + serial.Trim() + "%");
            }
            if (!string.IsNullOrEmpty(result))
            {
                sql += " AND result=@r";
                args.Add("@r");
                args.Add(result);
            }
            sql += " ORDER BY started_at DESC, id DESC LIMIT 2000";
            return db.Query(sql, args.ToArray());
        }

        public static DataTable StepResults(long runId)
        {
            return StepResults(Db.Local, runId);
        }

        public static DataTable StepResults(SqliteDb db, long runId)
        {
            return db.Query("SELECT section AS [Section], step_no AS [Step], attempt AS [Attempt], module AS [Module], item AS [Item], " +
                            "expected AS [Expected], measured AS [Measured / observed], unit AS [Unit], result AS [Result], at AS [Time] " +
                            "FROM step_results WHERE run_id=@id ORDER BY id", "@id", runId);
        }

        public static DataTable Recent(int count)
        {
            return Db.Query("SELECT serial AS [Serial], COALESCE(work_order,'') AS [Work order], result AS [Result], started_at AS [Started], operator AS [Operation ID] " +
                            "FROM test_runs ORDER BY id DESC LIMIT @n", "@n", count);
        }

        /// <summary>Số lần test đã kết thúc trên máy này nhưng chưa gửi được lên database chung.</summary>
        public static int PendingUpload()
        {
            return Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM test_runs WHERE synced=0 AND result<>@r", "@r", RunResults.Running));
        }
    }

    /// <summary>1 dòng kết quả kèm tên module, để ghi vào step_results.</summary>
    public class StepResultRow
    {
        public StepResultRow(string module, ModuleResult result)
        {
            Module = module;
            Result = result;
        }

        public string Module { get; private set; }
        public ModuleResult Result { get; private set; }
    }
}
