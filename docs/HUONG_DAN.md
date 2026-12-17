# LAM Tester – Hướng dẫn

Chương trình test board theo từng bước. Mỗi mã board là một **quy trình** (procedure) do Admin tạo bằng cách kéo thả module.
Quy trình có sẵn: **LAM007**, board **810-231016-007**, theo **TPI 510-231016-007 rev B (Draft V5)**, từ **bước 34 đến bước 148**. Thêm mã board khác: mục 4.4. Dùng nguồn, DMM, tải điện tử: mục 4.5.

Công nhân làm từng bước và bấm **NEXT**. Giao diện, quy trình và log test bằng tiếng Anh; trong tài liệu này, chữ **in đậm tiếng Anh** là tên nút hoặc tên mục đúng như trên màn hình.

Danh sách việc và yêu cầu của dự án: [PLAN.md](PLAN.md).

| Dữ liệu | Nằm ở đâu |
|---|---|
| Database của máy này | `C:\Spartronics\LAM\test_log.db` (SQLite; Windows có thể ẩn đuôi và chỉ hiện `test_log`) |
| Database chung tạo sẵn để chép lên ổ mạng | `C:\Spartronics\LAM\server\LAM007_shared.db` |
| File log từng lần test | `C:\Spartronics\LAM\logs\<WO>\`, ví dụ `logs\WO0029289\` |
| Bản sao lưu tự động | `C:\Spartronics\LAM\backup\` |
| Quy trình dạng XML | `C:\Spartronics\LAM\quy_trinh\` |
| Termite và cài đặt `Termite.ini` mà chương trình dùng | `C:\Spartronics\LAM\termite\` (tự tạo) |
| Dữ liệu thô Termite gửi và nhận | `C:\Spartronics\LAM\termite\termite.log` |
| Cài đặt riêng của máy, nhớ ngoài thư mục dự án (mục 5.9) | `C:\ProgramData\LamTester\station.txt` |

---

## 1. Chạy chương trình

| Cách | Làm gì |
|---|---|
| Từ Visual Studio | Mở `C:\Spartronics\LAM\LamTester.sln` → F5. Lấy code về máy: xem [README](../README.md) |
| Không cần VS | Chép cả thư mục `src\LamTester\bin\Release\` (gồm `x86\`, `x64\`, `termite\`) sang máy test, chạy `LamTester.exe` |

Máy test cần **.NET Framework 4.8** (Windows 10 bản 1903 trở lên và Windows 11 có sẵn). Không cần cài SQLite và Termite: cả hai đi kèm chương trình.

Chưa có database thì chương trình tự tạo, kèm sẵn:
- tài khoản **`1895`**, mật khẩu **`1895`**, quyền **Admin**;
- quy trình **LAM007** tiếng Anh, 138 bước (TPI 34–148).

Nếu máy đang có database của bản cũ, lần mở đầu tiên chương trình tự nâng cấp:
- thêm quy trình tiếng Anh thành **phiên bản mới** (bản cũ vẫn còn trong **Version history**). Nếu Admin đã tự sửa quy trình thì chương trình không đụng vào;
- mật khẩu của `1895` được đặt lại thành `1895` **một lần duy nhất**. Đổi mật khẩu sau đó thì giữ nguyên mật khẩu mới.

## 2. Công nhân test 1 board

1. **Đăng nhập** bằng **Operation ID** (mã số nhân viên) và mật khẩu ở phần bên trái. Chưa có tài khoản thì tạo ở phần **Create account** bên phải: nhập **Operation ID**, **Full name** (họ tên, bắt buộc), mật khẩu 2 lần rồi bấm **CREATE ACCOUNT**. Tài khoản tự tạo luôn là Operator.
2. **Select the board to test:** bấm vào mã board cần test. Trang này chỉ hiện khi có từ 2 quy trình trở lên. Board đã chọn được giữ cho các lần test sau, tới khi bấm **Change board** ở trang nhập WO hoặc đăng xuất.
3. **Test equipment check** (tự chạy): tìm nguồn OWON SP6101 trên các cổng COM bằng lệnh `*IDN?` và kiểm tra cổng COM tới UUT. Thiết bị mà quy trình đã chọn không dùng thì ghi *Not needed for this board* và không bắt buộc phải cắm.
   Khi tìm thấy nguồn, chương trình **tắt output** ngay (phòng khi nguồn đang bật sẵn).
   Quy trình có dùng DMM, tải hoặc nguồn khác thì trang này hiện thêm mỗi thiết bị 1 dòng, ghi theo tên model (mục 4.5).
   Đủ thiết bị thì tự sang trang tiếp theo. Thiếu thì cắm lại cáp rồi bấm **Scan again**.
4. **Nhập WO và S/N**, rồi bấm **START TEST**. Ô nào bị tắt trong Settings thì không hiện.
   - **WO chỉ cần gõ số**, chương trình tự thêm chữ `WO`: gõ `0029289` thì log ghi `WO0029289`. Gõ đủ cả số 0 ở đầu, vì `29289` và `0029289` là 2 WO khác nhau. Gõ hoặc quét cả chữ `WO` cũng được.
   - **S/N** nhận chữ, số, dấu `-`, khoảng trắng và các ký tự khác, dài 4–40 ký tự. Nhiều khoảng trắng liền nhau được gộp thành 1. Ký tự Windows không cho dùng trong tên file (như `/`) được thay bằng `_` ở tên file log; nội dung log vẫn ghi đúng.
   - WO được nhớ cho board tiếp theo, không phải nhập lại. Đăng xuất thì xóa.
   - Quét nhầm WO vào ô S/N thì chương trình báo lỗi.
   - Serial đã PASS quy trình này trước đó thì chương trình hỏi lại trước khi test.
5. **Làm từng bước.** Màn hình hiện số bước, nội dung TPI, ghi chú nền xanh, rồi các ô kiểm tra:
   - tick checklist, chọn trạng thái LED, chọn **OPEN/SHORT**, nhập số đo…
   - ở các ô **lựa chọn**, chương trình **không** gợi ý đáp án và không báo đúng/sai khi vừa chọn. Công nhân tự quan sát rồi chọn; kết quả được chấm khi bấm **NEXT**;
   - các ô nguồn OWON và lệnh COM tự chạy khi tới lượt. Với lệnh COM, chương trình mở **Termite** để gửi (xem mục 2.1). Các ô bên dưới bị khóa cho tới khi nguồn bật xong;
   - sau khi **bật nguồn**, chương trình đo lại liên tục đến khi điện áp lên tới mức đặt (24 V) và đứng yên, rồi mới ghi vào log. Màn hình hiện *Waiting for 24 V...*. Sau 10 giây vẫn không tới thì ghi số đo thật kèm *24 V not reached*: kiểm tra board bị chập hoặc giới hạn dòng;
   - nút **NEXT** chỉ sáng khi làm xong mọi ô (phím tắt F5).
6. Bước có **FAIL** thì chọn: **Repeat step** (làm lại), **Record FAIL and continue** (ghi FAIL và đi tiếp), hoặc **Stop test** (dừng).
   Bước được đặt *Stop the test on FAIL* thì không được đi tiếp.
7. Hết quy trình thì hiện **PASS / FAIL** thật to. File log đã tự lưu; bấm **Open / print test log** để mở và in (hoặc lưu PDF), bấm dòng **Log saved** để mở thư mục.

Nút **POWER OFF** (góc trên, màu đỏ) dừng module đang chạy và tắt ngay output nguồn, tải điện tử và các nguồn khác. Nếu máy không trả lời sau lệnh tắt (tuột cáp, mất kết nối), chương trình báo *No answer to the OFF command from...*: tắt máy đó bằng tay trước khi chạm vào board.
Chương trình cũng tự tắt nguồn khi kết thúc test, dừng test, thoát chương trình, có lỗi bất ngờ, hoặc dòng vượt **Overcurrent trip** (nếu đã cài).

### 2.1 Bước gửi lệnh bằng Termite (39–42, 139–145)

> **SIMULATION mode đang bật thì Termite không được mở**, phản hồi là câu trả lời mẫu có sẵn trong quy trình. Góc trên màn hình hiện chữ vàng **SIMULATION MODE**. Để gửi lệnh thật: **Settings → SIMULATION mode = False**, chọn **UUT COM port**, bấm **Save**.

Chương trình không giữ cổng COM của UUT. Cổng này để cho Termite dùng.

1. Vào bước, chương trình mở Termite ở góc dưới bên phải, đúng cổng và tốc độ đã chọn trong Settings.
2. Chương trình xóa khung nhận của Termite, nhập lệnh, bấm Enter. Termite thêm ký tự **CR** vào cuối lệnh.
3. Termite ghi phản hồi vào `termite.log`. Chương trình đọc phần vừa ghi thêm, chấm **CORRECT / WRONG** và ghi vào log test. Quá thời gian chờ (mặc định 3 giây) mà board không trả lời thì tính FAIL.
4. Bước kế tiếp cũng gửi lệnh thì dùng tiếp cửa sổ đó. Sang bước không gửi lệnh thì Termite tự đóng.

`termite.log` do plug-in **Log File** của Termite ghi. Termite ghi cả lệnh gửi đi vào file này mà không đánh dấu; chương trình tự bỏ phần lệnh ở đầu, chỉ chấm phần board trả lời. Log không dùng được thì chương trình đọc chữ trong cửa sổ Termite.

Trong lúc chương trình đang nhập lệnh, đừng gõ vào Termite. Có 2 nút để làm lại:
- **Send again:** chương trình nhập lại lệnh;
- **Read from Termite:** khi tự gõ lệnh trong cửa sổ Termite, bấm nút này để lấy phản hồi. Log ghi thêm *typed by the operator in Termite*.

Nếu Termite đang mở sẵn đúng cổng và đúng tốc độ, chương trình dùng luôn cửa sổ đó và không đóng nó. Cửa sổ đó giữ cài đặt của riêng nó, nên phải tự đặt **Append CR** trong Settings của Termite.

| Chương trình báo | Nguyên nhân và cách xử lý |
|---|---|
| **No reply** | Termite đã gửi lệnh nhưng board không trả lời. Kiểm tra cáp RS232 (P12 pin 48/49/50), S24 ON, SW1/SW2, đúng cổng COM, rồi đến ký tự kết thúc lệnh (**Termite: append to command** ở mục 4.2) |
| **WRONG** kèm phản hồi | Board trả lời khác giá trị mong đợi. Nội dung phản hồi nằm trong ô bên dưới và trong log |
| **COMx is used by another program** | Một chương trình khác đang giữ cổng. Đóng chương trình đó |
| **Termite is open on COMx with … bps** | Termite mở sẵn nhưng sai tốc độ. Sửa trong Termite, hoặc đóng Termite rồi bấm **Send again** |
| **Termite cannot open COMx** | Cáp USB lỏng hoặc sai cổng |
| **Cannot control Termite** | Termite đang chạy bằng quyền Administrator. Đóng lại rồi bấm **Send again** |

> Nội dung bước lấy nguyên văn từ TPI nên có câu tự nêu trạng thái đúng, ví dụ *Check LED DS27 turns ON Yellow*. Các ô đo vẫn hiện giới hạn (ví dụ *20 – 24 V*), và ô lệnh COM tự động vẫn hiện phản hồi mong đợi. Muốn đổi câu chữ thì Admin sửa trong **Edit procedure**.

## 3. File log theo WO

- Mỗi lần test tạo 1 file HTML tiếng Anh: `logs\<WO>\<serial>_<ngày>_<giờ>_<kết quả>.html`,
  ví dụ `logs\WO0029289\SN123_20261215_101500_PASS.html`. Thư mục WO tự tạo.
- Log ghi họ tên người test ở dòng **Name of the Test Operator** và mã số nhân viên ở dòng **Operation ID**. Tài khoản chưa có tên thì ghi *(not set)*.
- Tắt nhập WO thì log vào thư mục `logs\NO-WO`. Tắt nhập S/N thì serial ghi là `NO-SN`, tên file có thêm tên trạm.
- Dừng giữa chừng cũng có log (STOPPED). Mất điện giữa chừng thì log được ghi ở lần mở chương trình sau (INCOMPLETE).
- Khi dùng ổ mạng chung, mỗi file log được chép thêm 1 bản vào `<thư mục chung>\logs\<WO>\`.

## 4. Admin

Chỉ tài khoản **Admin** thấy các nút **Edit procedure**, **Accounts** và **Settings**.

### 4.1 Accounts
Thêm tài khoản, sửa tên và quyền, đặt lại mật khẩu, khóa hoặc mở tài khoản. Muốn cho một người làm Admin: chọn người đó, bấm **Edit name / role**.
Chương trình không cho khóa hay hạ quyền **Admin cuối cùng**.

Danh sách có cột **Operation ID** và **Full name**, nên biết được mỗi mã số là của ai. Tài khoản tạo trước ngày 17/12/2026 có thể chưa có tên: chọn người đó, bấm **Edit name / role** rồi điền. Operation ID không sửa được sau khi tạo, vì log test ghi theo mã này.

> `1895` / `1895` là mật khẩu dễ đoán và ai biết cũng có quyền Admin. Nên đổi bằng **Reset password** khi chương trình bắt đầu dùng thật. Mật khẩu mới áp dụng cho mọi máy dùng chung database.

### 4.2 Settings

| Mục | Ý nghĩa |
|---|---|
| **Station name** | Tên trạm, ghi vào log. Mỗi máy đặt một tên khác nhau |
| **Enter S/N before test** | Bật/tắt ô nhập S/N |
| **Enter WO before test** | Bật/tắt ô nhập WO |
| **S/N format (regex)**, **WO format (regex)** | Mẫu kiểm tra. WO mặc định `^WO\d{4,12}$`: 4–12 chữ số, chữ WO được tự thêm trước khi kiểm tra. Muốn bắt buộc đúng 7 số thì đặt `^WO\d{7}$`. S/N mặc định `^.{4,40}$`: 4–40 ký tự bất kỳ |
| **SIMULATION mode** | Chạy thử hoặc đào tạo không cần thiết bị. Log được đánh dấu SIMULATED |
| **Power supply COM port** | `AUTO` (tự quét) hoặc cố định COMx |
| **Baud rate** (nguồn) | 115200 (xem menu Utility trên máy OWON) |
| **Overcurrent trip (A)** | 0 = tắt. Ví dụ 1.0 để tự tắt nguồn khi chập |
| **UUT COM port** | Cổng của cáp RS232-USB nối P12 pin 48/49/50 |
| **Baud rate** (UUT) | 19200 |
| **Termite: append to command** | Ký tự Termite thêm vào cuối lệnh. Mặc định `CR`. Board không trả lời thì thử `LF` hoặc `CRLF` |
| **Shared folder** | Thư mục ổ mạng chứa `LAM007_shared.db`. Để trống = máy chạy độc lập |
| **Update the program automatically** | Khi mở chương trình, tự chuyển sang bản Admin đã phát hành trên ổ mạng |

Các mục chỉ áp dụng cho **máy đang sửa**: Station name, Enter S/N, Enter WO, SIMULATION mode, hai cổng COM, danh sách thiết bị trong Instruments, Shared folder, Update the program automatically.
Các mục còn lại dùng chung: sửa ở một máy thì mọi máy nhận theo.

Khung **Try a command** bên phải dùng để gửi `*IDN?`, `MEAS:VOLT?`… tới nguồn, hoặc `GET_BOARD_VERSION` tới UUT. Nút **Send to UUT (Termite)** cũng gửi qua Termite như khi test, và ghi rõ phản hồi được đọc từ đâu: *read from the Termite log file* hay *read from the Termite window*.

> **Cần kiểm tra trên máy thật:** chưa tìm được tài liệu SCPI chính thức của OWON SP6101.
> Các lệnh mặc định (`VOLT {0}`, `CURR {0}`, `OUTP ON/OFF`, `MEAS:VOLT?`, `MEAS:CURR?`, `SYST:REM`) là lệnh SCPI phổ biến.
> Nếu máy không nhận lệnh nào, sửa chuỗi lệnh trong nhóm **3. Power supply SCPI commands** mà không cần sửa code.

### 4.3 Edit procedure (kéo thả)
- **Procedure:** chọn quy trình cần sửa. **New procedure** tạo quy trình cho mã board khác (mục 4.4). **Procedure info** sửa mã board, tài liệu tham chiếu và **Available for testing**.
- **Trái – Steps:** danh sách bước. Kéo để đổi thứ tự. Nút **+ Add step**, **Duplicate**, **Delete**, ▲, ▼.
- **Giữa trên – Selected step:** số bước, nội dung TPI, ghi chú cho công nhân, ảnh minh họa (bấm `...`; `.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`), và *Stop the test on FAIL*.
  Ảnh được chép vào `C:\Spartronics\LAM\images` và không bao giờ bị ghi đè: trùng tên mà khác nội dung thì ảnh mới được thêm ngày giờ vào tên.
- **Giữa dưới – Modules:** các module của bước. Kéo để đổi thứ tự, hoặc kéo sang bước khác ở danh sách bên trái.
- **Phải – Toolbox:** kéo module vào bước, hoặc double-click để thêm. Có 13 module, chia 3 nhóm: *Power supply, DMM, electronic load*, *Done by the operator* và *Commands and waiting*. Rê chuột lên module để đọc mô tả đầy đủ. Bên dưới là thuộc tính của module đang chọn.
- **Preview step:** xem bước như công nhân sẽ thấy, luôn chạy giả lập và không đụng tới nguồn thật.
- **Save new version:** mỗi lần lưu tạo một phiên bản mới, bản cũ vẫn giữ. Log test ghi rõ phiên bản đã dùng.
  Muốn quay lại bản cũ: vào **Version history**, mở bản đó, rồi lưu.
- **Import XML / Export XML:** chép quy trình ra file hoặc nhập từ file, kèm cả hình ảnh.

| Module | Dùng cho |
|---|---|
| **Power supply** | Nguồn: bật, tắt, tắt-bật lại, đặt V/A, kiểm tra điện áp và dòng (mục 4.5) |
| **DMM** | Đồng hồ đo: chương trình tự đọc số đo, PASS khi nằm trong Min–Max (mục 4.5) |
| **Electronic load** | Tải điện tử: kéo tải rồi kiểm tra điện áp và dòng (mục 4.5) |
| Instruction | Chữ/ảnh. Kiểu Warning có nền đỏ. Chữ in đậm, tô màu được (xem bên dưới) |
| Picture | Hiện một hình ảnh, có thể kèm chú thích. Chọn ảnh một lần, mọi máy đều có (xem bên dưới) |
| Checklist | Việc cần làm (gạt switch, cắm jumper…). Phải tick hết |
| Yes/No confirmation | Câu hỏi, PASS khi chọn đúng câu trả lời đã đặt |
| State check | LED ON/OFF/màu, OPEN/SHORT, OUT1/OUT2. Mỗi dòng có dạng `DS27 (board)=YELLOW`. Có điều kiện thì viết `SA OFF · SB P3 >> OUT1=OFF, OUT2=OFF` |
| Measurement | Công nhân tự đo rồi gõ số, PASS khi nằm trong Min–Max |
| Text input | Checksum, mã… So sánh nếu có giá trị đã đặt |
| COM command to the UUT | Mở Termite, nhập lệnh rồi so phản hồi với regex. Ví dụ `VERSION\s*[:=]?\s*7\b` |
| Wait / countdown | Chờ một khoảng thời gian |
| SCPI command | Dành cho người rành lệnh: tự viết lệnh gửi tới một thiết bị (mục 4.5) |

**In đậm, tô màu chữ hướng dẫn**

Bấm `...` ở ô **Step text (TPI)**, **Note for the operator**, hoặc ở các ô chữ hướng dẫn của module (**Content**, **Caption**, **How to measure**, **Hint**). Kéo module **Instruction** vào bước thì hộp soạn chữ tự mở.

| Nút | Tác dụng | Phím tắt |
|---|---|---|
| **B**, *I*, U | Đậm, nghiêng, gạch chân | Ctrl+B, Ctrl+I, Ctrl+U |
| **Big** | Chữ to hơn | |
| **Red**, **Green**, **Blue**, **Orange** | Màu chữ | |
| **Highlight** | Tô nền vàng | |
| **• List** | Thêm hoặc bỏ dấu đầu dòng | |
| **Symbol** | Chèn ký hiệu khó gõ (Ω, µ, °, ±, ≤, →…) | |
| **Clear format** | Bỏ hết định dạng của phần đang chọn | |

Bôi đen phần chữ cần đổi rồi bấm nút; bấm lần nữa để bỏ. Log test và CSV chỉ ghi phần chữ, không có màu.

**Module Picture (hình ảnh)**

1. Kéo **Picture** vào bước. Hộp chọn ảnh tự mở, chọn file ảnh ở bất kỳ thư mục nào trên máy. Muốn đổi ảnh thì bấm `...` ở ô **Picture**, hoặc dán đường dẫn vào ô đó.
2. Điền **Caption** nếu cần chú thích. **Maximum height** là chiều cao lớn nhất khi hiện (mặc định 420).
3. Bấm **Save new version**.

Chương trình chép ảnh vào thư mục `C:\Spartronics\LAM\images` của mình, rồi gửi lên ổ chung khi lưu quy trình. Các máy khác tự nhận ảnh cùng lúc với quy trình mới. File gốc trên máy có thể đổi chỗ hoặc xóa. Máy không nối ổ chung: dùng **Export XML** rồi **Import XML**, ảnh nằm luôn trong file XML.

Nhận ảnh `.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`. Ảnh chụp bằng điện thoại được tự xoay đúng chiều. Công nhân chỉ xem, không phải bấm gì, và ảnh không ghi vào log.

> Cập nhật chương trình trên **mọi máy** trước khi lưu quy trình có module mới hoặc có chữ định dạng. Bản cũ không đọc được module Picture, và hiện chữ định dạng kèm ký hiệu như `[b]`.

File trong `quy_trinh\`:
- `LAM007_buoc_34-148.xml`: quy trình tiếng Anh đang dùng;
- `LAM007_day_du_TPI_buoc_P1-157.xml`: bản đầy đủ trước đây (có lập trình PSoC/FPGA và test cao áp, ghi chú tiếng Việt). Cần lại bước nào thì nhập bằng **Import XML**.

### 4.4 Thêm chương trình test cho mã board khác

Không cần sửa code. Làm trên một máy bất kỳ, đăng nhập Admin:

1. **Edit procedure → New procedure**.
2. Nhập tên quy trình (công nhân sẽ thấy tên này), mã board (ghi vào log test) và số tài liệu TPI.
3. Ở ô **Start from**, chọn:
   - **Empty procedure**: bắt đầu từ 1 bước trống;
   - **Copy of LAM007**: chép toàn bộ bước rồi sửa lại, nhanh hơn khi 2 board gần giống nhau. Quy trình gốc không bị ảnh hưởng.
4. Thêm bước bằng **+ Add step**, kéo module từ **Toolbox** vào bước.
5. Bấm **Preview step** để xem thử, rồi bấm **Save new version**.

Quy trình mới tự xuất hiện trên mọi máy dùng chung database, trong vòng 30 giây. Từ lúc đó công nhân phải chọn board trước khi test.

- **Tạm ẩn một quy trình** (đang viết dở, hoặc mã board không sản xuất nữa): **Procedure info → Available for testing = False**, rồi lưu. Log test cũ của mã đó vẫn còn nguyên.
- Mỗi quy trình có lịch sử phiên bản riêng. Log ghi đúng tên quy trình, phiên bản và mã board đã test.
- Tốc độ cổng COM của UUT đang dùng chung cho mọi quy trình (19200). Board khác dùng tốc độ khác thì chưa đặt riêng được.

### 4.5 Nguồn, DMM, tải điện tử

Mỗi loại thiết bị là **một module**: **Power supply**, **DMM**, **Electronic load**. Model máy chọn ngay trong module. Quy trình LAM007 có sẵn chỉ dùng **Power supply** với model **OWON SP6101**.

> **Cập nhật chương trình trên mọi máy trước**, rồi mới lưu quy trình từ bản này. Bản cũ không đọc được hoặc hiểu sai các module thiết bị mới.

**Thêm thiết bị vào bước test**

1. **Edit procedure**: kéo **Power supply**, **DMM** hoặc **Electronic load** vào bước.
2. **Model**: chọn đúng model máy đang dùng.
3. **Connected to (this PC)**: chọn cổng cắm máy đó. Với OWON SP6101 có thể để `AUTO`, chương trình tự tìm.
4. Bấm **Test connection** (dưới bảng thuộc tính). Hiện *Connected:* kèm tên máy là được.
5. Đặt việc cần làm và giới hạn PASS/FAIL theo bảng dưới, rồi **Save new version**.

| Module | Làm gì | Cần đặt |
|---|---|---|
| Power supply | Bật, tắt, tắt-bật lại, đặt V/A. Sau khi bật, chương trình chờ điện áp lên đủ rồi mới đo | **Action**, **Voltage**, **Current limit** (với OWON SP6101, để 0 là lấy mức trong Settings: 24 V, 5 A). Cần chấm PASS/FAIL thì bật **Check the voltage** hoặc **Check the current** rồi nhập Min–Max. Máy nhiều kênh: **Channel** |
| DMM | Đo điện áp, dòng, điện trở, thông mạch, diode, tần số, tụ, nhiệt độ. Công nhân đặt que đo rồi bấm **MEASURE**; que gắn cố định trên jig thì đặt **Run automatically** = True | **Function**, **Min**, **Max**, **Unit** (mV, V, kΩ…). Điểm phải hở mạch thì đặt **Open circuit (OL) is PASS** = True |
| Electronic load | Kéo tải CC, CV, CR hoặc CP, đo điện áp và dòng, rồi tắt tải | **Mode**, **Level**, giới hạn điện áp hoặc dòng. **Switch OFF after measuring** = False để giữ tải cho module sau |
| SCPI command (nhóm *Commands and waiting*) | Gửi lệnh tự viết, mỗi dòng 1 lệnh. Lệnh có dấu `?` thì chờ câu trả lời | **Check the reply**: không kiểm tra, so số với Min–Max, hoặc so chữ với mẫu |

Thời gian chờ của Power supply: **Settling time (ms)** là chờ ngắn nhất trước khi đo (800). **Max wait for voltage (ms)** là chờ dài nhất để điện áp lên đủ (10000; đặt 0 thì không chờ).

**Chọn cổng trên từng máy test**

Model lưu trong quy trình nên mọi máy giống nhau. Cổng thì mỗi máy một khác, nên chọn **một lần trên từng máy**:
- trang **Test equipment check** báo thiếu thiết bị nào thì Admin bấm **Set up...** ở dòng đó, chọn cổng, bấm **Test connection**, rồi **OK**;
- hoặc vào **Settings → Instruments (DMM, load, supply)...** để xem và sửa tất cả thiết bị của máy.

| Cách nối | Chọn hoặc ghi ở ô cổng | Cần gì thêm |
|---|---|---|
| RS232, hoặc USB hiện thành cổng COM | `COM5` | Baud rate giống trong menu của máy đo. Máy phải để 8 data bits, no parity, 1 stop bit |
| Mạng LAN | `192.168.1.50` hoặc `192.168.1.50:5025` | Không cần cài gì |
| USB (USBTMC) hoặc GPIB | `USB0::0x05E6::...::INSTR`, `GPIB0::16::INSTR` | Cài **NI-VISA**. Trong cửa sổ **Instruments** bấm **Search VISA**, địa chỉ tìm được hiện trong danh sách chọn cổng |

Trong cửa sổ **Instruments** còn có:
- **\*IDN? must contain**: ghi số serial của máy. Cắm nhầm máy thì chương trình báo *wrong instrument* và không cho test;
- **Own name**: chỉ cần khi một trạm có 2 máy cùng model. Đặt tên cho một máy, ví dụ `DMM left`, rồi chọn tên đó ở ô **Model** của module. Các máy test khác phải đặt **cùng tên**. Quy trình cần 2 máy mà trạm mới nối 1 máy thì trang kiểm tra thiết bị báo thiếu.

**Khi test**

- Trang **Test equipment check** có 1 dòng cho mỗi thiết bị mà quy trình cần. Thiếu thiết bị nào thì chưa cho test.
- Thiết bị không trả lời hoặc từ chối lệnh thì module báo **ERROR**, có nút **Try again**, và không được tính PASS.
- Tải và mọi đầu ra nguồn được tắt khi hết test, dừng test, bấm **POWER OFF**, hoặc thoát chương trình. Loại máy *Other SCPI instrument* không có lệnh tắt: cần tắt thì tự thêm module gửi lệnh tắt.

**Model chưa có trong danh sách** (**Settings → Instruments → Command library**)

Mỗi model là một bảng lệnh, dùng chung cho mọi máy test, sửa được mà không cần sửa code:
- chọn model gần giống nhất (DMM thì nên bắt đầu từ *HP / Agilent / Keysight 34401A*), bấm **Copy as new type...**, rồi sửa lệnh theo tài liệu của máy;
- **Reset to the default** trả lại lệnh gốc.

**Chưa loại máy nào được thử trên máy thật.** Bộ lệnh lấy từ:

| Lấy từ | Model |
|---|---|
| Tài liệu của hãng | DMM: 34401A, Keithley 2000, BK 2831E / 5491B. Tải: Keithley 2380, Siglent SDL1000X. Nguồn: Keithley 2260B, BK 9120 series, BK 9130, BK MPS |
| Driver mã nguồn mở hoặc danh sách lệnh do người dùng thử | DMM: Keithley DMM6500, OWON XDM1041 / 1241 / 2041. Tải: OWON OEL15 / OEL30. Nguồn: Keithley 2230G (riêng lệnh bật/tắt output chưa đối chiếu được) |
| Giống lệnh OWON SP6101 trong Settings | Nguồn: OWON SP series (máy khác SP6101) |
| **Chưa đối chiếu được** (không tìm được tài liệu) | Tải: BK 8600. Nguồn: BK 9115 / 9200 |

Lần đầu dùng một máy: bấm **Test connection**, rồi chạy thử từng module bằng một điện áp đã biết trước khi test board thật. Với tải và nguồn, kiểm tra cả lệnh **tắt**.

Không dùng được: tải BK 8500 đời cũ (không có chữ B), vì không dùng lệnh SCPI. Keithley DMM6500 phải để chế độ lệnh SCPI trong menu.

## 5. Database chung trên ổ mạng

Khi chọn thư mục chung, mọi máy dùng **một database duy nhất** là `LAM007_shared.db`: tài khoản, quy trình, cài đặt chung và log test của mọi trạm. Lịch sử test và sao lưu cũng lấy thẳng từ đó.

Mỗi máy vẫn giữ `test_log.db` làm **bản làm việc**, để mất mạng vẫn đăng nhập và test được; có mạng lại thì tự gửi lên.

### 5.1 Đưa database lên ổ mạng (làm 1 lần)

1. Tạo thư mục trên máy chủ, ví dụ `\\SERVER\LAM007`. Tài khoản Windows của mọi máy test phải có quyền **đọc + ghi**.
2. Đưa file `LAM007_shared.db` vào thư mục đó bằng 1 trong 3 cách:

   | Cách | Khi nào dùng | Làm gì |
   |---|---|---|
   | A | Luôn dùng được, dễ nhất | Để thư mục **trống** và sang bước 3. Chương trình tự tạo file từ dữ liệu của máy này |
   | B | Chưa sửa quy trình, cài đặt hay tài khoản có sẵn trên máy này | Chép `C:\Spartronics\LAM\server\LAM007_shared.db` lên thư mục |
   | C | Muốn tự chép database của máy này | Đóng chương trình, chép `test_log.db` lên thư mục rồi **đổi tên** thành `LAM007_shared.db` |

3. Trên máy này: đăng nhập `1895`, vào **Settings → 5. Shared database on the network drive → Shared folder**, bấm `...` chọn thư mục, bấm **Save**.
   Với cách C, chương trình hỏi *Use this file as the shared database for all PCs?*: chọn **Yes**.
4. Ở mỗi máy còn lại: đăng nhập `1895` / `1895`, làm như bước 3 với cùng thư mục, rồi đặt **Station name** khác nhau.

Chỉ tên file `LAM007_shared.db` được nhận; `test_log.db` để nguyên tên trên ổ mạng thì chương trình bỏ qua.
Nên dùng đường dẫn `\\SERVER\...`. Chọn ổ đã map (ví dụ `Z:`) thì chương trình tự đổi sang dạng này.

**Khi một máy nối vào database chung đã có sẵn:**
- kết quả test, file log và tài khoản Operator chỉ có ở máy đó được **gửi lên**, không mất và không trùng;
- quy trình, cài đặt chung và tài khoản trùng tên thì **dùng bản trên ổ mạng**. Vì vậy nếu đã sửa quy trình trên máy này thì đừng dùng cách B;
- dữ liệu cũ của máy được sao lưu vào `C:\Spartronics\LAM\backup` trước khi nối.

**Máy chứa code không vào được ổ mạng: chuyển bằng USB**

Máy đó không cần nối ổ mạng. Để trống **Shared folder** thì nó chạy độc lập bình thường.

1. Chép vào USB:
   - cả thư mục `C:\Spartronics\LAM\src\LamTester\bin\Release` (gồm `x86\`, `x64\`, `termite\`);
   - file `C:\Spartronics\LAM\server\LAM007_shared.db`, **chỉ khi ổ chung chưa có file này**.
2. Trên một máy **vào được ổ mạng**: chép `LAM007_shared.db` vào thư mục chung. Đã có file này trên ổ chung thì **không chép đè**, sẽ mất log và tài khoản đã lưu.
3. Trên **từng máy test**: chép thư mục `Release` vào ổ cứng (ví dụ `C:\LamTester`), chạy `LamTester.exe`, đăng nhập `1895` / `1895`, chọn **Shared folder**, bấm **Save**. Thư mục `C:\Spartronics\LAM` tự được tạo.

Cách gọn hơn cho **máy mới**: chép nguyên thư mục `C:\Spartronics\LAM` sang đúng đường dẫn đó, rồi chạy `src\LamTester\bin\Release\LamTester.exe`.
- Đóng chương trình trước khi chép.
- `test_log.db` được chép theo. Nếu nối được vào database chung thì chương trình không dùng file này mà cất vào `backup\` (mục 5.9). Vào **Settings** kiểm tra **Station name**, hai cổng COM và **SIMULATION mode**.
- Máy đang dùng thì nên chỉ thay thư mục `src`: chép đè cả thư mục làm mất kết quả test **chưa gửi** của máy đó.

Về sau:
- **Sửa quy trình:** sửa thẳng trên một máy test đã nối ổ mạng, các máy khác tự nhận. Nếu sửa trên máy không nối mạng thì **Export XML**, mang file sang, **Import XML** rồi **Save new version**.
- **Nhận quy trình mới do chương trình có sẵn** (ví dụ chữ mới ở bước 37–38): máy đã nối ổ mạng không tự thay quy trình. Admin mở **Edit procedure**, **Import XML** file `quy_trinh\LAM007_buoc_34-148.xml`, rồi **Save new version**.
- **Sửa code:** lấy code mới bằng **Git → Pull** (mục 5.9) rồi build lại. Hoặc mang thư mục `Release` mới sang một máy đã nối ổ mạng, chạy `LamTester.exe --noupdate` từ thư mục đó, đăng nhập Admin, bấm **Publish program...** (mục 5.5).
- Kết quả test và tài khoản tạo trên máy không nối mạng chỉ nằm ở máy đó.

### 5.2 Những gì được đồng bộ

| Dữ liệu | Cách đồng bộ |
|---|---|
| Quy trình | Admin lưu thì ghi lên ổ mạng. Máy khác nhận trong vòng 30 giây, và luôn kiểm tra lại ngay trước khi bắt đầu test |
| Tài khoản | Như trên. Người bị khóa hoặc bị đổi mật khẩu sẽ bị đăng xuất, nhưng chỉ khi không đang test |
| Cài đặt chung | Như trên. Nếu cài đặt nguồn/UUT đổi, máy quay về trang **Test equipment check** trước board tiếp theo |
| Kết quả test + file log | Ghi vào máy trước, gửi lên ổ mạng ngay khi test xong. Chưa gửi được thì thử lại mỗi 30 giây |
| Ảnh minh họa | Chỉ thêm cho nhau, không ghi đè, không xóa |

Dòng trạng thái ở góc trên màn hình:

| Trạng thái | Nghĩa |
|---|---|
| **Shared drive: OK hh:mm** | Đồng bộ tốt |
| **Shared drive: OFFLINE** | Không kết nối được, kèm số lần test đang chờ gửi |
| **Shared drive: database not ready** | Có file `LAM007_shared.db` nhưng chưa được nhận làm dữ liệu chung. Admin vào Settings, bấm **Sync now** rồi trả lời câu hỏi |
| **Database error on this PC** | Lỗi ở `test_log.db` của máy này (đĩa đầy, file bị khóa hoặc hỏng) |

Bấm vào dòng trạng thái để xem chi tiết hoặc đồng bộ ngay.

### 5.3 Khi mất mạng
- Công nhân vẫn đăng nhập, tự tạo tài khoản và test bình thường. Kết quả và tài khoản mới tự gửi lên khi có mạng lại.
- Trang test hiện cảnh báo, ví dụ *Serial number not checked at the other stations*, và ghi vào phần Remark của lần test.
- Admin **không** lưu được quy trình, tài khoản hay cài đặt chung, để tránh mỗi máy dùng một bản khác nhau. Cài đặt riêng của máy vẫn lưu được.
- **Test history** hiện dữ liệu của máy này, kèm ghi chú *SHARED DRIVE OFFLINE*.

### 5.4 Khi có nhiều Admin
- Quyền Admin được kiểm tra trên database chung **lúc lưu**. Admin bị khóa, bị hạ quyền hoặc bị đổi mật khẩu ở máy khác thì không lưu được nữa.
- Hai Admin sửa cùng quy trình: người lưu sau được báo ai đã lưu, lúc nào, và được hỏi lại trước khi lưu.
- Nút **Save** trong Settings chỉ ghi những mục vừa sửa.

### 5.5 Cập nhật chương trình cho mọi máy (không bắt buộc)
1. Chạy bản mới ở 1 máy, đăng nhập Admin, vào Settings, bấm **Publish program...**. Chương trình chép vào `<thư mục chung>\app\<mã bản>` và giữ 3 bản gần nhất.
2. Các máy khác khi mở chương trình sẽ báo có bản mới, kiểm tra mã SHA-256 từng file, sao lưu bản đang dùng, chép đè rồi tự mở lại. Chép hỏng thì tự trả lại bản cũ. Nhật ký: `%TEMP%\LamTester_update.log`.

- Muốn quay về bản cũ: chạy bản cũ ở 1 máy (mở với `--noupdate`) rồi phát hành lại.
- Cập nhật lỗi thì máy chạy tiếp bản hiện tại và thử lại sau 24 giờ.
- Thư mục chứa `LamTester.exe` phải ghi được, nên đừng đặt trong `C:\Program Files`.
- Không cần phát hành lại khi chỉ sửa quy trình, tài khoản hay cài đặt.

### 5.6 Quyền thư mục và sao lưu
- Ai ghi được vào thư mục chung thì cũng sửa được database và thư mục `app`. Chỉ cấp quyền ghi cho tài khoản Windows của các máy test và IT.
- **Back up database...** trong Settings sao lưu database chung hoặc bản làm việc của máy này, kể cả khi chương trình đang chạy. Nên nhờ IT sao lưu thư mục chung hằng ngày.
- Dùng thư mục chia sẻ trên **máy chủ Windows** (SMB2/3). Tránh NAS rẻ tiền và thư mục đồng bộ đám mây (OneDrive, Google Drive…), vì SQLite phụ thuộc vào cơ chế khóa file. Thiết kế này phù hợp cho vài máy đến khoảng 10 máy.

### 5.7 Khôi phục khi database chung bị hỏng hoặc mất
Làm lúc các máy không test, chọn 1 trong 2 cách.

*Cách 1: dùng bản sao lưu.*
1. Đổi tên file `LAM007_shared.db` bị hỏng (ví dụ thêm đuôi `.hong`).
2. Chép bản sao lưu vào thư mục chung, đặt tên `LAM007_shared.db`.
3. Các máy tự nhận ra phần bị thiếu (quy trình, tài khoản, cài đặt, kết quả test) và gửi lại.

*Cách 2: tạo lại từ 1 máy.*
1. Đổi tên file bị hỏng.
2. Trên máy có dữ liệu đầy đủ nhất: đăng nhập Admin, vào Settings, bấm **Sync now**, đồng ý tạo database chung mới.
3. Các máy khác tự nhận ra trong vòng 30 giây, sao lưu dữ liệu của mình và gửi lại kết quả test.

Nếu hai máy có phiên bản quy trình **trùng số** nhưng khác nội dung, bản trên database chung được giữ.
Bản còn lại được lưu thành XML trong `C:\Spartronics\LAM\backup\procedures_conflict_<ngày giờ>\`; lấy lại bằng **Import XML**.

### 5.8 Các file trong thư mục chung
- `LAM007_shared.db`: database chung;
- `LAM007_shared.db-journal`: file tạm khi đang ghi. **Đừng xóa** khi các máy đang chạy;
- `LAM007_shared.db-journal.old_<ngày giờ>`: file tạm cũ, có thể xóa;
- `logs\<WO>\`: file log của mọi trạm;
- `images\`: ảnh minh họa;
- `app\`: chương trình đã phát hành (nếu có dùng).

### 5.9 Sửa code ở nhà, mang lên công ty

Chương trình tự nối lại `LAM007_shared.db` đang có trên ổ chung và không bao giờ tự tạo database chung mới. Log test và tài khoản trên ổ chung giữ nguyên.

**Lần đầu trên mỗi máy công ty**, làm 1 trong 2 cách:
- **Settings → Shared folder**: chọn thư mục trên ổ chung, bấm **Save**. Chương trình nhớ đường dẫn trong `C:\ProgramData\LamTester\station.txt`, nằm ngoài thư mục `LAM`;
- hoặc ghi đường dẫn vào `src\LamTester\shared_folder.txt` rồi build (hiện đang ghi `Z:\DUC\LAM db`). File này đi theo code, nên mọi máy chạy bản đó tự nối, không phải chọn. Máy nào đã có log test riêng thì chương trình hỏi trước khi nối.

**Các lần sau:**
1. Ở máy công ty, đóng chương trình. Góc trên phải là **Shared drive: OK** và không còn *waiting to send*.
2. Mở `LamTester.sln` bằng Visual Studio, chọn **Git → Pull**. Chọn **Release** trên thanh công cụ, rồi **Build → Rebuild Solution**. Từng bước chi tiết, cách làm lần đầu và cách xử lý lỗi: xem [README](../README.md).
   Không vào được GitHub thì chép thư mục `src` mới đè lên `C:\Spartronics\LAM\src` rồi build.
3. Mở chương trình. Góc trên hiện **Shared drive: OK** là đã nối lại.

| Tình huống | Chương trình làm gì |
|---|---|
| Chép đè cả thư mục `LAM`, gồm `test_log.db` ở nhà | Cất `test_log.db` ở nhà vào `backup\test_log_from_<tên máy>_<ngày giờ>.db`, lấy lại dữ liệu từ ổ chung. Test thử ở nhà không bị gửi lên công ty |
| Thư mục `LAM` mới, không có `test_log.db` | Tạo bản làm việc mới cho máy này rồi nối vào database chung. Tên trạm, cổng COM và các cài đặt riêng được lấy lại |
| Đang mất mạng | Vẫn test được, tự nối lại khi có mạng. Không tạo database chung mới |
| Chạy ở nhà | Không vào được ổ chung nên chạy độc lập. Đã điền `shared_folder.txt` thì mỗi lần mở chờ thêm tối đa 5 giây |
| Admin xóa trống **Shared folder** trong Settings | Máy đó chạy độc lập và không tự nối lại nữa, cho tới khi chọn lại |

> Đã có log test thật trên ổ chung thì đừng chép `server\LAM007_shared.db` đè lên. File trong `server\` là bản trống, chép đè sẽ mất log.

**Database trên ổ chung là của bản chương trình cũ:** không cần thay, chương trình mới dùng tiếp được.

**Muốn thay bằng database mới (chỉ khi chưa test board thật):**
1. Đóng chương trình trên **mọi** máy công ty.
2. Trên ổ chung, đổi tên file cũ thành `LAM007_shared_cu.db`, rồi chép `server\LAM007_shared.db` mới vào.
3. Trên từng máy công ty, thay **cả thư mục** `C:\Spartronics\LAM` bằng thư mục mới. Nếu giữ lại `test_log.db` cũ thì log và tài khoản tạo thử ở máy đó được gửi lại lên database mới.
4. Mở chương trình, đăng nhập `1895` / `1895`, vào **Settings** chọn **Shared folder**, đặt **Station name** và hai cổng COM, rồi bấm **Save**.

## 6. Test history
Lọc theo serial hoặc WO, ngày, kết quả. Cột **Operation ID** và **Operator name** cho biết ai test. Chọn 1 lần test để xem chi tiết từng bước và từng lần làm lại.
Từ đây có thể **Export list (CSV)**, **Export details (CSV)** (mở bằng Excel) hoặc **Print test report**.
Khi dùng ổ mạng chung, danh sách gồm mọi trạm.

Kết quả của mỗi bước được ghi **ngay khi bấm NEXT**.

Các bảng trong database: `users`, `procedures` (XML theo phiên bản), `test_runs`, `step_results`, `settings`, `audit` (đăng nhập, lưu quy trình, đồng bộ, lỗi…), `meta`.

## 7. Lập trình viên

**Thêm module mới**
1. Trong Visual Studio, chép `src\LamTester\Modules\ConfirmModule.cs` thành file mới (đây là module đơn giản nhất).
2. Đổi tên class, sửa `[ModuleInfo("Name", "Description", Order = 7, Group = ModuleGroups.Operator)]` (`Group` là nhóm trong Toolbox; `Order` phải nằm cùng khoảng số với các module cùng nhóm) và các property (có `get; set;`, đặt giá trị mặc định trong constructor).
3. Viết giao diện trong class `...View : ModuleView`:
   - thêm control vào `Body`;
   - gọi `NotifyChanged()` khi trạng thái đổi;
   - override `IsComplete` và `GetResults()`;
   - module tự chạy thì override thêm `IsAuto` và `RunAutoAsync()` (xem `PowerSupplyModule.cs`).
4. Thêm file vào project (Add > Existing Item) rồi build.

Module mới tự hiện trong Toolbox và tự lưu/đọc XML. Không cần sửa chỗ nào khác.

Chương trình viết bằng **C# 5** (để cả VS 2012 và VS 2022 đều build được): không dùng `$"..."`, `?.`, `nameof`, `=>` cho property.

**Tự kiểm tra (không cần thiết bị)**
```
LamTester.exe --base "D:\ThuNghiem" --selftest "D:\ThuNghiem\out"
```
Lệnh này tạo database riêng trong `D:\ThuNghiem`, chạy hết quy trình LAM007 ở chế độ giả lập, rồi giả lập nhiều máy dùng chung một thư mục:
gửi lệnh qua một cửa sổ Termite giả, nối DMM, tải và nguồn giả qua mạng LAN nội bộ, soạn chữ và hình ảnh, mang code từ nhà lên công ty, đăng nhập và tự tạo tài khoản, WO và S/N, log theo WO, nối và khôi phục database chung, mất mạng, hai Admin lưu cùng lúc, phát hành chương trình.
Kết quả ghi ở `out\selftest.txt` (mã thoát 0 = đạt hết), ảnh chụp các màn hình nằm cùng thư mục. Thời gian chạy khoảng 10 phút hoặc hơn.

Tham số `--base` cũng dùng được để đào tạo mà không ghi vào database thật.

## 8. Điểm cần xác nhận trong quy trình LAM007

| Bước | Vấn đề | Chương trình đang làm |
|---|---|---|
| 34 | Quy trình bắt đầu ở bước 34 | Coi như board đã nạp xong PSoC và FPGA (bước 1–33). Bước 34 có thêm checklist đấu nguồn và cáp |
| 39–42, 139–145 | Định dạng phản hồi UUT lấy theo hình trong TPI. TPI không ghi ký tự kết thúc lệnh của Termite | Gửi bằng Termite với CR. Cần thử với board thật lần đầu (khung **Try a command** trong Settings) |
| 45→46 | TPI không ghi cắm lại plug | Thêm bước 45A (cắm lại P10/P12/P17 và cáp nguồn J7) |
| 57 | TPI chỉ ghi DS3–DS12 | Ghi nhận thêm DS13, DS14 (theo tài liệu bàn giao) |
| 74 | SW-Dn = Sn trên P17 | Chờ khách xác nhận |
| 75 | Phiếu kết quả ghi ngược MAPPER A/B so với bảng bước 75 | Làm theo bảng bước 75 |
| 87/96/109/118 | Nối tắt khi plug đang cắm | Dùng dây chờ INTLK / VAC |
| 115, 120, 121 | Phiếu ghi 23–24 V | Giới hạn 23–24 V. Nguồn ra hơi trên 24 V sẽ FAIL: Admin có thể nới Max |
| 134 | TPI không ghi bật nguồn | Bật nguồn sau khi nối LED |
| 149–157 | Test cao áp (9.9) | Không có trong chương trình, theo yêu cầu chỉ test bước 34–148 |
