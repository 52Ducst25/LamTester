# Kế hoạch: Chương trình test LAM 007 (C# / Visual Studio)

> **Đây là bản thiết kế ban đầu (14/12/2026), giữ lại để tham khảo.** Kế hoạch đang dùng là [PLAN.md](PLAN.md).

> **Trạng thái (14/12/2026): đã làm xong.**
> - Build sạch bằng trình biên dịch C# 5 (giống VS 2012), không có lỗi hay cảnh báo.
> - Selftest giả lập đạt hết: 183/183 bước LAM007 → PASS, có phiếu kết quả và CSV.
> - Còn phải thử với thiết bị thật: lệnh SCPI của OWON SP6101, định dạng phản hồi UUT.
> - Cách dùng: xem `HUONG_DAN.md`.

## 1. Mục tiêu

Công nhân test board 810-231016-007 theo đúng TPI 510-231016-007 rev B (mục 9.1–9.9, bước 1–157). Mỗi màn hình là một bước, công nhân làm theo rồi bấm **TIẾP**. Kết quả từng bước được lưu ngay vào SQLite. Chỉ admin sửa được quy trình, bằng cách kéo thả module vào bước. Khi mở chương trình, máy tự quét nguồn OWON SP6101. Có nguồn thì mới cho quét serial UUT và bắt đầu test.

**Nguyên tắc: đơn giản.** Công nhân chỉ thấy 4 màn hình: Đăng nhập → Kiểm tra thiết bị → Quét serial → Test. Mọi thứ phức tạp nằm trong menu Admin.

## 2. Công nghệ

| Hạng mục | Chọn | Lý do |
|---|---|---|
| IDE | **Visual Studio 2012** (anh đang dùng) | Project kiểu cũ (`ToolsVersion 4.0`), code viết theo C# 5 |
| .NET | **.NET Framework 4.5** | Bản cao nhất VS 2012 hỗ trợ. Chạy được trên Windows 10/11 (đã có sẵn 4.8) |
| UI | WinForms | Kéo thả và PropertyGrid có sẵn, dễ sửa trong VS |
| Database | `System.Data.SQLite` 1.0.119 (bản net45) | Đóng kèm trong `lib\SQLite` (có chữ ký số, không cần NuGet, không cần cài VC++). File cố định `C:\Spartronics\LAM\test_log.db` (hiện rỗng, chưa có bảng) |
| Cổng COM | `System.IO.Ports` (có sẵn trong .NET) | Dùng cho OWON và cáp RS232 tới UUT |
| Lưu quy trình | XML trong bảng SQLite (`XmlSerializer` có sẵn) | Sửa xong lưu thành phiên bản mới; xuất/nhập file `.xml` để chép sang máy khác |
| Mật khẩu | PBKDF2 (100.000 vòng) + salt | Không lưu mật khẩu thô |
| Build kiểm tra | MSBuild 4.0 + trình biên dịch C# 5 có sẵn trong Windows | Đúng trình biên dịch VS 2012 dùng, nên build qua ở đây thì VS 2012 cũng build qua |

## 3. Luồng sử dụng

```
Mở app
 ├─ DB chưa có user → tạo tài khoản Admin đầu tiên
 ├─ Đăng nhập
 ├─ Kiểm tra thiết bị (tự quét, nút "Quét lại")
 │    ✔ OWON SP6101: COM5, *IDN? = OWON,SP6101,…    (bắt buộc)
 │    ✔ Cổng COM tới UUT (RS232-USB): COM7            (bắt buộc nếu quy trình có module gửi lệnh)
 │    → đủ thiết bị mới bật nút "Tiếp tục"; nguồn được đặt OUTPUT OFF
 ├─ Quét serial UUT (máy quét mã vạch / gõ tay + Enter)
 │    kiểm tra định dạng (regex trong Cài đặt), báo nếu SN đã từng PASS
 ├─ Màn hình test: từng bước → TIẾP
 └─ Kết quả PASS/FAIL to, nút "Board tiếp theo" (về màn hình quét SN)
```

Nếu admin đăng nhập thì có thêm menu: **Sửa quy trình · Tài khoản · Lịch sử test · Cài đặt**.

## 4. Màn hình test (công nhân)

```
┌──────────────────────────────────────────────────────────────────────┐
│ SN: 12345678 │ Op: nguyenvana │ LAM007 v3 │ 00:12:31 │ 24.00V 0.152A ON │
│                                              [ ■ TẮT NGUỒN KHẨN CẤP ]   │
├─────────────┬────────────────────────────────────────────────────────┤
│ ✓ 46        │ 9.2  Testing U41 to U45, U57, K12     Bước 48  (52/190) │
│ ✓ 47        │ Check LED DS27 turns ON Yellow.                       │
│ ► 48        │ Ghi chú: DS27 là LED trên board (không phải trên P17) │
│   49        │ [hình minh họa nếu có]                                 │
│   50        │ DS27   Mong đợi: YELLOW   [ON] [OFF] [YELLOW] [GREEN] │
├─────────────┴────────────────────────────────────────────────────────┤
│ [Dừng test]   [◄ Quay lại]               [Làm lại bước]  [ TIẾP ► ] │
└──────────────────────────────────────────────────────────────────────┘
```

- Nút **TIẾP** chỉ sáng khi mọi module trong bước đã xong (đã tick, đã chọn, đã nhập số).
- Bước bị FAIL thì hiện hộp thoại: **Làm lại bước / Ghi FAIL và đi tiếp / Dừng test**. Mỗi bước có tùy chọn "Dừng khi FAIL".
- **Quay lại** để làm lại bước trước khi lỡ bấm nhầm. Lần làm mới được lưu thành attempt mới, không xóa lần cũ.
- Nút **TẮT NGUỒN KHẨN CẤP** luôn hiện. Nguồn cũng tự OFF khi dừng test, đóng app hoặc app lỗi.
- Thanh trạng thái đọc V/I của nguồn mỗi giây. Nếu dòng vượt ngưỡng đặt trong Cài đặt thì tự OFF và báo (liên quan sự cố U32; mặc định tắt chức năng này vì chưa biết dòng bình thường của board).

## 5. Module (khối kéo thả vào bước)

Chỉ 9 loại, đủ cho toàn bộ TPI:

| Module | Công nhân làm gì | Ví dụ trong TPI |
|---|---|---|
| **Hướng dẫn** | Đọc chữ và xem hình (có kiểu cảnh báo màu đỏ) | Bước 21–26 iMPACT, cảnh báo U32 trước 9.4 |
| **Checklist** | Tick đủ các ý mới đi tiếp | "SA = OFF, SB = P3", cắm P10/P12/P17, jumper J13 |
| **Xác nhận Có/Không** | Bấm Đúng/Sai | "MiniProg3 hiện trong cửa sổ?", "Quạt quay?" |
| **Kiểm tra trạng thái** | Chọn trạng thái quan sát được cho từng mục | LED ON/OFF/BLINK/YELLOW/GREEN, OPEN/SHORT, OUT1/OUT2 trong 9.4 |
| **Đo giá trị** | Nhập số từ đồng hồ, so với Min–Max | 20–24 V (77–86), 0–1 Ω, 95–105 kΩ |
| **Nhập chữ** | Nhập chuỗi, so với giá trị mong đợi (nếu có) | Checksum hex `30f967` (bước 8) |
| **Nguồn OWON** | Tự chạy: ON / OFF / đặt V-I / power cycle / đo dòng | "Turn ON the power supply", bước 76 power cycle |
| **Gửi lệnh UUT** | Tự gửi lệnh qua COM, kiểm tra phản hồi (thay Termite) | `GET_BOARD_VERSION` → `VERSION=7`, `GET_FAN_RPM` |
| **Chờ / đếm ngược** | Đợi hết giờ mới được đi tiếp | 220 s sau test cao áp (bước 156) |

Module **Kiểm tra trạng thái** nhận mỗi dòng một mục. Dùng `>>` để gộp nhiều quan sát vào một điều kiện:
```
DS27=YELLOW
SA OFF, SB P3, S1 ON  >> OUT1=OFF, OUT2=OFF
SA OFF, SB P3, S1 OFF >> OUT1=ON,  OUT2=ON
```

**Thêm module mới sau này:** tạo 1 file class kế thừa `StepModule` và gắn `[ModuleInfo("Tên", "Mô tả")]`. Module tự hiện trong hộp công cụ của trình sửa, không phải sửa chỗ nào khác.

## 6. Trình sửa quy trình (chỉ Admin)

```
┌ Danh sách bước ──────┬ Bước đang chọn ─────────────────┬ Hộp module ─────┐
│ (kéo để đổi thứ tự)  │ Mục / Số bước / Tiêu đề / Ghi chú│ ▣ Hướng dẫn     │
│ 9.2  46  Turn SA…    │ Hình minh họa: [Chọn ảnh…]       │ ▣ Checklist     │
│ 9.2  47  Turn ON…    │ Module trong bước:  ← thả vào đây │ ▣ Xác nhận      │
│ 9.2  48  Check DS27  │  1. Kiểm tra trạng thái: DS27…    │ ▣ Trạng thái    │
│ …                    │ Thuộc tính module (PropertyGrid) │ ▣ Đo giá trị …  │
└──────────────────────┴─────────────────────────────────┴─────────────────┘
[+Bước] [Nhân bản] [Xóa] [▲][▼]  [Xem thử bước]  [Lưu phiên bản mới]  [Xuất/Nhập JSON]
```

- Kéo module từ hộp bên phải thả vào bước; kéo để đổi thứ tự; phím Delete để xóa.
- Bấm vào module thì sửa thuộc tính ở bảng PropertyGrid (nhãn, Min/Max, danh sách LED, lệnh COM…).
- **Xem thử bước:** mở bước đó y như công nhân sẽ thấy, ở chế độ giả lập.
- Lưu thì tạo **phiên bản mới**. Mỗi lần test ghi lại tên và phiên bản quy trình đã dùng. Có thể có nhiều quy trình (ví dụ "LAM007 Full" và "LAM007 chỉ 9.2–9.8"). Nếu có hơn một quy trình, công nhân chọn ở màn hình quét SN.

## 7. Quy trình mặc định nạp sẵn (LAM007 Full)

Nạp sẵn từ TPI cộng ghi chú của tài liệu bàn giao. Chữ của TPI giữ nguyên tiếng Anh, ghi chú thêm bằng tiếng Việt.

- **Chuẩn bị (mục 7):** checklist ESD, khe hở cầu chì F1/F2/F15/F18 ≥ 1.7 mm; nguồn tự đặt 24 V / 5 A, OUTPUT OFF.
- **9.1 (1–45):** lập trình PSoC/FPGA dùng Hướng dẫn và Xác nhận. Checksum `30f967` dùng Nhập chữ. Bước 39–42 dùng module Gửi lệnh UUT.
- **Thêm bước "45A"** (theo bàn giao): cắm lại P10, P12, P17; mọi switch OFF; SB ở P3; 2 dây chờ INTLK/VAC đã bọc; SW1/SW2 ở RUN.
- **9.2–9.3:** checklist switch/jumper, kiểm tra LED. Ở bước 57 kiểm cả DS13, DS14 (theo bàn giao).
- **9.4:** cảnh báo U32 và checklist an toàn (không jumper J13/J14/J16, không kẹp dây chờ). Sinh tự động 33 test case, mỗi case 1 bước:
  - hiện bảng A5…A0 (ON = bit 0, OFF = bit 1) và nhắc chốt AL: OFF → ON → OFF
  - các dòng OUT1/OUT2 theo bảng TPI; SW-Dn = Sn trên P17
  - cộng 2 case MAPPER ở bước 75 (theo bảng bước 75: 22 = B, 23 = A)
  - bước 77–86: Đo giá trị 20–24 V, kèm cảnh báo "thang DC V, không chạm chân +24V"
- **9.5–9.6:** bước 87/96/109 dùng dây chờ INTLK, bước 118 dùng dây chờ VAC. Đo Ω/V theo phiếu kết quả mục 10.
- **9.7:** LED + R 4.7 kΩ rời. Bước 134 bật nguồn trước khi xem LED (theo bàn giao).
- **9.8:** `GET_FAN_RPM`. Lần đầu phải khác 0, sau khi rút quạt phải bằng 0.
- **9.9:** checklist cao áp, đếm ngược 220 s, xác nhận DS3 tắt trước khi mở nắp.

**Lỗi thứ tự trong TPI mới phát hiện:** bước 4 kiểm DS7–DS9 sáng, nhưng bước 5 mới bật nguồn. Chương trình sẽ bật nguồn ngay ở bước 4 và ghi chú lại. Nên báo khách cùng danh sách ở tài liệu bàn giao.

## 8. Database (`C:\Spartronics\LAM\test_log.db`)

| Bảng | Cột chính |
|---|---|
| `users` | username, full_name, role (Admin/Operator), pwd_hash, salt, active, last_login |
| `procedures` | name, version, json, created_by, created_at |
| `test_runs` | serial, procedure_name/version, operator, station, psu_idn, simulated, started_at, finished_at, result (PASS/FAIL/ABORTED/INCOMPLETE) |
| `step_results` | run_id, section, step_no, module, label, expected, measured, unit, result, attempt, time |
| `settings` | key/value: cổng COM, baud, regex SN, ngưỡng dòng, tên trạm… |
| `audit` | ai làm gì lúc nào: đăng nhập, lưu quy trình, tạo/khóa tài khoản |

- Kết quả được ghi ngay khi bấm TIẾP, nên mất điện cũng không mất dữ liệu. Run bị dở sẽ hiện là INCOMPLETE.
- Lược đồ có số phiên bản (`PRAGMA user_version`) để sau này nâng cấp không mất dữ liệu.

## 9. Nguồn OWON SP6101

- **Đã chốt:** nguồn nối qua USB, hiện thành cổng COM ảo. Driver gửi SCPI qua cổng COM đó, dòng kết thúc `\n`, baud cài được (mặc định 115200).
- **Đã chốt:** chương trình tự gửi lệnh UUT qua cáp RS232-USB (thay Termite). Giao diện tiếng Việt, chữ của bước TPI giữ tiếng Anh.
- Lệnh dự kiến (theo dòng SP/SPE của OWON): `*IDN?`, `VOLT <v>`, `CURR <a>`, `OUTP ON|OFF`, `OUTP?`, `MEAS:VOLT?`, `MEAS:CURR?`. Có thể cần `SYST:REM` trước khi điều khiển.
- **Chưa có manual SP6101 để đối chiếu.** Trang Cài đặt sẽ có ô "Console nguồn" để gửi lệnh thử. Tên lệnh để trong Cài đặt, nếu SP6101 khác thì sửa được mà không cần build lại.
- Tự quét: thử từng cổng COM, gửi `*IDN?` và tìm chữ `SP6101`.
- **Chế độ giả lập** (chỉ Admin bật) để thử chương trình không cần phần cứng. Run giả lập được đánh dấu rõ trong log và có băng rôn đỏ trên màn hình.

## 10. Lịch sử test và báo cáo

- Lọc theo SN, ngày, operator, PASS/FAIL. Bấm đúp một lần test để xem từng bước.
- Xuất CSV, và **In phiếu kết quả** dạng HTML giống mục 10 của TPI để in hoặc lưu PDF upload SharePoint.

## 11. Cấu trúc code

```
C:\Spartronics\LAM\
  LamTester.sln                      (mở bằng VS 2012)
  lib\SQLite\                        System.Data.SQLite.dll + x86/x64\SQLite.Interop.dll
  src\LamTester\
    Program.cs, AppPaths.cs, Session.cs
    Data\        Db.cs (tạo bảng/migrate), UserRepo, ProcedureRepo, RunRepo, SettingsRepo
    Security\    PasswordHasher.cs
    Model\       TestProcedure.cs, TestStep.cs, ModuleResult.cs
    Modules\     StepModule.cs (lớp gốc + ModuleInfo + registry), ModuleView.cs
                 InstructionModule.cs, ChecklistModule.cs, ConfirmModule.cs, StateCheckModule.cs,
                 MeasureModule.cs, TextInputModule.cs, PowerSupplyModule.cs,
                 SerialCommandModule.cs, DelayModule.cs
    Instruments\ IPowerSupply.cs, OwonSp6101.cs, SimulatedPowerSupply.cs, PortScanner.cs, UutSerial.cs
    Seed\        ProcedureBuilder.cs, Lam007Procedure.cs
    Forms\       LoginForm, FirstAdminForm, EquipmentCheckForm, ScanSerialForm, TestRunnerForm,
                 ResultForm, AdminMenuForm, ProcedureEditorForm, UserManagerForm, SettingsForm, LogViewerForm
  images\        ảnh minh họa của các bước (admin chọn trong trình sửa)
```

## 12. Thứ tự làm

1. Khung project, DB, đăng nhập, tạo admin đầu tiên, quản lý tài khoản
2. Driver OWON, nguồn giả lập, màn hình kiểm tra thiết bị
3. 9 module và màn hình test (runner), quét SN, ghi log
4. Quy trình mặc định LAM007 (190 bước)
5. Trình sửa kéo thả
6. Lịch sử, xuất CSV, in phiếu kết quả, Cài đặt
7. Build, chạy thử toàn bộ ở chế độ giả lập

## 13. Kiểm tra

- `dotnet build` không lỗi, không cảnh báo nghiêm trọng.
- Chạy ở chế độ giả lập: tạo admin → tạo operator → đăng nhập operator → quét SN → chạy hết quy trình, cố tình làm FAIL vài bước → xem log và in phiếu.
- Kiểm tra quyền: operator không vào được menu Admin.
- Sửa quy trình: kéo thêm module vào một bước, lưu, test lại thấy thay đổi và phiên bản tăng.
- Khi có nguồn thật: dùng Console nguồn thử `*IDN?`, ON/OFF, đo V/I trước khi test board.

## 14. Để sau (không làm ở bản đầu, cho đơn giản)

- Tiếp tục một lần test đang dở sau khi app bị tắt
- Đồng hồ đo điều khiển qua máy (tự đọc số thay cho gõ tay)
- Nhiều trạm dùng chung một DB qua mạng (SQLite không hợp chia sẻ qua ổ mạng)
- Giao diện song ngữ Anh/Việt
