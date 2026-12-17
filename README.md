# LAM Tester

Chương trình Windows để công nhân test board theo từng bước: làm theo hướng dẫn trên màn hình, bấm **NEXT**, chương trình tự chấm PASS/FAIL và lưu log theo WO. Admin tạo và sửa chương trình test bằng cách kéo thả module, không cần sửa code.

Có sẵn quy trình **LAM007** (board 810-231016-007, TPI bước 34–148).

- [Vận hành](#vận-hành)
- [Dành cho Admin](#dành-cho-admin)
- [Lấy code về máy công ty](#lấy-code-về-máy-công-ty-visual-studio-2022)
- [Đẩy thay đổi từ máy ở nhà](#đẩy-thay-đổi-từ-máy-ở-nhà)
- [Build và chạy](#build-và-chạy)
- [Dữ liệu không nằm trên GitHub](#dữ-liệu-không-nằm-trên-github)
- [Tài liệu](#tài-liệu)

## Vận hành

1. Bật nguồn và thiết bị đo, cắm cáp USB và cáp RS232-USB tới board.
2. Mở `LamTester.exe`, **đăng nhập** bằng **Operation ID** (mã số nhân viên). Chưa có tài khoản thì tạo ở phần **Create account**: nhập ID, họ tên và mật khẩu.
3. **Chọn board** cần test (trang này chỉ hiện khi có từ 2 quy trình trở lên).
4. Chờ trang **Test equipment check** báo đủ thiết bị. Thiếu thì kiểm tra cáp rồi bấm **Scan again**.
5. Nhập **WO** (chỉ cần gõ số) và **S/N**, bấm **START TEST**.
6. Làm từng bước theo màn hình, xong hết các ô thì bấm **NEXT** (phím F5).
7. Bước có **FAIL** thì chọn làm lại (**Repeat step**), ghi FAIL rồi đi tiếp, hoặc dừng test.
8. Cuối quy trình hiện **PASS** hoặc **FAIL**. Log tự lưu vào `C:\Spartronics\LAM\logs\<WO>\`.

> Có sự cố điện: bấm **POWER OFF** (nút đỏ, góc trên bên phải). Nguồn và tải điện tử tắt ngay.

Ở bước gửi lệnh tới board, chương trình tự mở Termite, nhập lệnh, đọc phản hồi rồi chấm PASS/FAIL. Đừng gõ vào Termite trong lúc đó.

> Góc trên có chữ vàng **SIMULATION MODE** là đang chạy thử: không mở Termite, không điều khiển nguồn, kết quả không phải của board thật. Admin tắt trong **Settings → SIMULATION mode = False**, rồi chọn **UUT COM port**.

## Dành cho Admin

| Việc | Vào đâu |
|---|---|
| Sửa bước test, viết hướng dẫn, thêm quy trình cho mã board khác | **Edit procedure** |
| Cổng COM, tên trạm, bật/tắt nhập WO và S/N, ổ chung | **Settings** |
| Chọn model và cổng của nguồn, DMM, tải điện tử | **Edit procedure**, trong module **Power supply**, **DMM**, **Electronic load** |
| Tài khoản, xem mã số nhân viên là của ai, điền họ tên còn thiếu | **Accounts** |
| Xem lại kết quả, xuất CSV, in log | **Test history** |

Quy trình và tài khoản lưu trong database trên ổ chung, sửa ở một máy thì các máy khác tự nhận. Những thứ này **không** đi qua GitHub; GitHub chỉ chứa code.

## Lấy code về máy công ty (Visual Studio 2022)

Không cần cài Git riêng: Visual Studio 2019 và 2022 đã có Git bên trong. Visual Studio cần có workload **.NET desktop development** (xem trong Visual Studio Installer).

### Máy mới, hoặc máy chưa từng lấy code từ GitHub

1. Đóng LAM Tester. Nếu đã có thư mục `C:\Spartronics\LAM` thì đổi tên thành `C:\Spartronics\LAM_cu`.
2. Mở Visual Studio, ở màn hình đầu chọn **Clone a repository**.
3. **Repository location:** `https://github.com/52Ducst25/LamTester.git`
   **Path:** `C:\Spartronics\LAM`
4. Bấm **Clone**. Visual Studio hỏi thì đăng nhập tài khoản GitHub (repo để riêng tư thì phải là tài khoản có quyền xem).
5. Có `LAM_cu` thì chép `test_log.db` cùng 2 thư mục `logs` và `images` (nếu có) từ đó sang `C:\Spartronics\LAM`.
6. Mở `LamTester.sln`. Trên thanh công cụ, đổi ô **Debug** thành **Release**, rồi **Build → Rebuild Solution**.
7. Chạy `C:\Spartronics\LAM\src\LamTester\bin\Release\LamTester.exe`. Nên tạo shortcut ra màn hình.
8. Đăng nhập Admin, vào **Settings** kiểm tra **Station name**, **Shared folder** và hai cổng COM, rồi bấm **Save**.

### Mỗi lần có thay đổi mới

> Lần Pull đầu tiên sau ngày 17/12/2026, trên máy đã lấy code từ GitHub trước đó: làm theo mục [Riêng lần Pull đầu tiên](#riêng-lần-pull-đầu-tiên-sau-ngày-17122026) thay cho mục này.

1. Đóng LAM Tester.
2. Trong Visual Studio, mở `LamTester.sln`, chọn **Git → Pull**.
3. Visual Studio hỏi tải lại file hay project thì chọn **Reload All**.
4. Chọn **Release** trên thanh công cụ, bấm **Build → Rebuild Solution**, rồi chạy chương trình.

Cập nhật chương trình trên **mọi máy test** trước khi lưu quy trình có module mới. Bản cũ không đọc được quy trình đó.

### Riêng lần Pull đầu tiên sau ngày 17/12/2026

Trước đây `test_log.db` của máy bị đưa lên GitHub. Bản mới bỏ file này khỏi GitHub, nên máy đã có code từ trước phải làm thêm **một lần**:

1. Đóng LAM Tester.
2. Trong `C:\Spartronics\LAM`, đổi tên `test_log.db` thành `test_log_giu.db`.
3. **Git → Pull**.
4. Đổi tên `test_log_giu.db` lại thành `test_log.db`.
5. Chọn **Release**, bấm **Build → Rebuild Solution**, rồi chạy chương trình.

Bỏ qua bước đổi tên thì Visual Studio báo lỗi *Your local changes… would be overwritten by merge*, hoặc file bị xóa khỏi máy.

### Khi gặp lỗi

| Visual Studio báo | Cách xử lý |
|---|---|
| *Your local changes to the following files would be overwritten by merge* | File được báo là `test_log.db`: **không** bấm Undo Changes và không commit, làm theo mục *Riêng lần Pull đầu tiên* ở trên.<br>File khác: máy này đã sửa file đó. Không cần giữ: mở **View → Git Changes**, bấm phải vào file, chọn **Undo Changes**, rồi Pull lại. Cần giữ: commit và push trước (xem phần dưới) |
| *Repository not found* hoặc hỏi đăng nhập liên tục | Tài khoản GitHub trong Visual Studio chưa có quyền. Vào **File → Account Settings**, thêm đúng tài khoản GitHub |
| Không copy được `LamTester.exe` khi build | LAM Tester đang mở. Đóng rồi build lại |
| Thiếu `SQLite.Interop.dll` | Code trên máy là bản cũ. Pull lại |
| Pull xong nhưng chương trình vẫn như cũ (ví dụ **Toolbox** trong Edit procedure không ghi *13 modules*) | Chưa build lại, build nhầm **Debug**, hoặc đang mở file `.exe` ở thư mục khác. Chọn **Release**, bấm **Build → Rebuild Solution**, rồi chạy `src\LamTester\bin\Release\LamTester.exe` |
| Mạng công ty chặn GitHub | Ở máy khác vào được GitHub: bấm **Code → Download ZIP**, mang file sang và giải nén. Mở thư mục `LamTester-master`, chọn tất cả, chép đè vào `C:\Spartronics\LAM`, rồi build **Release** như trên |

## Đẩy thay đổi từ máy ở nhà

**Luôn Pull trước khi bắt đầu sửa**, nhất là khi vừa sửa code ở công ty.

Lần đẩy đầu tiên trên mỗi máy, trình duyệt mở trang đăng nhập GitHub: đăng nhập và cho phép một lần, các lần sau không hỏi lại.

- **VS Code:** mở thư mục `C:\Spartronics\LAM` → biểu tượng **Source Control** → ghi vài chữ mô tả → **Commit** → **Sync Changes**.
- **Visual Studio 2019/2022:** **View → Git Changes** → ghi mô tả → mũi tên cạnh **Commit All** → **Commit All and Push**.
- **Dòng lệnh** (máy đã cài Git):

  ```
  cd C:\Spartronics\LAM
  git pull
  git add -A
  git commit -m "Mô tả thay đổi"
  git push
  ```

Visual Studio 2012 vẫn mở, sửa và build được, nhưng không dùng để Pull/Push.

## Build và chạy

- Visual Studio 2022 build bằng **.NET Framework 4.8**. Máy chỉ có Visual Studio 2012 thì dự án tự chuyển sang 4.5.
- File chạy: `src\LamTester\bin\Release\LamTester.exe`.
- Máy chỉ dùng để test **không cần Visual Studio**: chép cả thư mục `Release` sang, hoặc Admin bấm **Settings → Publish program...** để các máy tự cập nhật qua ổ chung.
- Code phải viết theo **C# 5**, để cả Visual Studio 2012 và 2022 đều build được.

Đường dẫn ổ chung của công ty ghi trong `src\LamTester\shared_folder.txt`. Máy mới tự nối vào database ở đó nếu đọc được; ở nhà không vào được ổ chung thì chương trình chạy độc lập.

## Dữ liệu không nằm trên GitHub

`.gitignore` đã loại các mục sau. Mỗi máy tự có bản riêng, Pull không làm thay đổi:

`test_log.db`, `logs\`, `backup\`, `reports\`, `images\`, `termite\`, `bin\`, `obj\`

> Không chép `server\LAM007_shared.db` đè lên database đang dùng trên ổ chung. Đây là bản trống, chép đè sẽ mất log test và tài khoản.

## Cấu trúc thư mục

| Thư mục | Nội dung |
|---|---|
| `src\LamTester\` | Code của chương trình |
| `lib\` | SQLite và Termite đi kèm |
| `quy_trinh\` | Quy trình test dạng XML (dùng **Import XML** trong Edit procedure) |
| `server\` | Database trống, dùng khi lập ổ chung lần đầu |
| `docs\` | Tài liệu |

## Tài liệu

- [Hướng dẫn sử dụng đầy đủ](docs/HUONG_DAN.md): vận hành, cài đặt, thiết bị đo, database chung, xử lý lỗi
- [Danh sách việc](docs/PLAN.md)
- [Bàn giao code](docs/BAN_GIAO_CODE.md): giải thích code theo từng file
- [Kế hoạch ban đầu](docs/KE_HOACH_LAM007_Tester.md)
