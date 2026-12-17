using System;
using System.Threading.Tasks;

namespace LamTester.Hardware
{
    /// <summary>Nguồn lập trình (OWON thật hoặc giả lập).</summary>
    public interface IPowerSupply : IDisposable
    {
        /// <summary>Phản hồi *IDN? (tên máy, serial, firmware).</summary>
        string Idn { get; }

        string PortName { get; }

        bool IsSimulated { get; }

        /// <summary>Trạng thái output lần cuối chương trình đặt (null = chưa biết).</summary>
        bool? LastOutputState { get; }

        Task SetVoltageAsync(double volts);

        Task SetCurrentAsync(double amps);

        Task SetOutputAsync(bool on);

        Task<double> MeasureVoltageAsync();

        Task<double> MeasureCurrentAsync();

        /// <summary>Gửi lệnh thô (cửa sổ thử lệnh trong Cài đặt).</summary>
        Task WriteRawAsync(string command);

        /// <summary>Gửi lệnh thô và đọc 1 dòng trả lời.</summary>
        Task<string> QueryRawAsync(string command);

        /// <summary>Tắt output ngay lập tức (đồng bộ, không ném lỗi). Dùng khi dừng khẩn / lỗi / thoát.</summary>
        void EmergencyOff();
    }
}
