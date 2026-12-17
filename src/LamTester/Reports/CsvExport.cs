using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;

namespace LamTester.Reports
{
    /// <summary>Xuất bảng ra CSV (UTF-8 có BOM để Excel đọc đúng tiếng Việt).</summary>
    public static class CsvExport
    {
        public static void Save(DataTable table, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", table.Columns.Cast<DataColumn>().Select(c => Quote(c.ColumnName))));
            foreach (DataRow row in table.Rows)
            {
                sb.AppendLine(string.Join(",", row.ItemArray.Select(v => Quote(Convert.ToString(v)))));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }

        private static string Quote(string s)
        {
            s = s ?? "";
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
