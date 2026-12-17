# PLAN – LAM Tester

Cập nhật: 17/12/2026. File này là danh sách việc chính thức của dự án.

**Quy tắc khi có ý tưởng mới**

1. Tìm ý đó trong bảng A. Có rồi thì làm theo dòng đó, không thêm trùng.
2. Chưa có thì thêm 1 dòng vào bảng A, rồi xếp việc vào đúng giai đoạn ở bảng B.
3. Làm lần lượt theo bảng B. Giai đoạn trước xong và kiểm tra đạt mới sang giai đoạn sau.

Trạng thái: ✅ xong và đã kiểm tra · 🔧 đã viết code, chưa kiểm tra · ⬜ chưa làm

## A. Yêu cầu

| # | Yêu cầu | Làm ở | Trạng thái |
|---|---|---|---|
| 1 | Chương trình test từng bước theo TPI, module kéo thả, chỉ Admin sửa | bản đầu | ✅ |
| 2 | Tự quét nguồn OWON SP6101 trước khi quét S/N | bản đầu | ✅ (giả lập; chưa thử máy thật) |
| 3 | Admin sửa quy trình thì các máy khác tự cập nhật qua ổ mạng | bản đầu | ✅ (giả lập; chưa thử mạng thật) |
| 4 | Chỉ test các bước dùng Termite, từ bước 34 đến 148 | bản đầu | ✅ |
| 5 | Một database chung duy nhất trên ổ mạng, chứa tài khoản, quy trình, cài đặt và log test | B1, B4 | ✅ (giả lập; chưa thử mạng thật) |
| 6 | Tạm thời lưu vào database trên máy này, sau này chép lên ổ mạng và chọn lại trong Settings | B1, B6 | ✅ |
| 7 | Tạo sẵn file `LAM007_shared.db` để chép lên ổ mạng | B6 | ✅ `server\LAM007_shared.db` |
| 8 | Tài khoản `1895` / `1895` có sẵn, luôn là Admin, máy mới không phải tạo lại | B1 | ✅ |
| 9 | Mở chương trình có phần đăng nhập và tạo tài khoản; tài khoản tự tạo luôn là Operator | B2 | ✅ |
| 10 | Settings có bật/tắt nhập S/N và WO | B2 | ✅ |
| 11 | Lưu log vào thư mục mang tên WO, ví dụ `WO0029289` | B2 | ✅ |
| 12 | Bỏ chữ xám gợi ý ở các bước lựa chọn, Operator tự quan sát và chọn | B2 | ✅ |
| 13 | Chương trình test và log test bằng tiếng Anh | B3 | ✅ |
| 14 | Có plan rõ ràng, làm theo trình tự, ý mới thì đối chiếu với plan | file này | ✅ |
| 15 | Máy này không vào được ổ mạng: chuyển chương trình và database sang bằng USB | C3 | ⬜ đã có hướng dẫn (`HUONG_DAN.md` mục 5.1), chờ làm trên máy thật |
| 16 | Bước gửi lệnh dùng Termite thật: chương trình nhường cổng COM của UUT, tự mở Termite trên màn hình, nhập lệnh rồi lấy kết quả; bỏ phần tự gửi lệnh trong chương trình | B8 | ✅ (cửa sổ Termite giả; chưa thử Termite và board thật, xem C2) |
| 17 | Làm xong thì nén toàn bộ dự án và gửi vào khung chat cá nhân trên Teams | B9 | ⬜ đã nén `C:\Spartronics\LAM 9.zip` (bản mới nhất), chờ bạn thả vào chat |
| 18 | Bước gửi lệnh: gửi với CR; đọc phản hồi từ file log của Termite thay vì chỉ đọc cửa sổ; phân biệt lệnh gửi và dữ liệu nhận; xem các plug-in của Termite có cái nào dùng được | B10 | ✅ dùng plug-in Log File (cửa sổ Termite giả; chưa chạy plug-in thật, xem C2) |
| 19 | Sửa code ở nhà rồi mang lên công ty: tự đọc lại `LAM007_shared.db` đang có trên ổ chung, không tạo database mới, giữ nguyên log và tài khoản đã lưu | B11 | ✅ (giả lập; chưa thử ổ chung thật, xem C3). Đã thử nối vào database của bản cũ. Ngày 16/12 bạn quyết định thay database công ty bằng bản mới, vì chưa test board thật lần nào |
| 20 | Sau khi bật nguồn, chờ điện áp lên đủ 24 V rồi mới ghi vào log test (trước đây đo quá sớm, chỉ được 18–19 V) | B12 | ✅ (nguồn giả lập lên chậm; chưa thử máy OWON thật, xem C1) |
| 21 | Dừng test thì ghi kết quả là `STOPPED` thay cho `ABORTED` | B13 | ✅ |
| 22 | Ô WO chỉ cần gõ số, log tự có chữ `WO`; S/N nhận cả chữ, dấu `-` và khoảng trắng | B14 | ✅ |
| 23 | Dùng lâu dài cho nhiều mã board: tự tạo quy trình cho mã khác bằng kéo thả module, công nhân chọn board trước khi test | B15 | ✅ |
| 24 | Dùng được DMM, electronic load và nguồn lập trình của Keithley, OWON, BK Precision…: có sẵn lệnh trong thư viện module để kéo thả, kiểu LabVIEW và NI-VISA. Chỉ làm phần cần cho việc test | B16, B17, B18 | ✅ (thiết bị giả qua LAN và VISA giả; chưa thử máy đo thật, xem C4) |

## B. Thứ tự làm

| Giai đoạn | Nội dung | Xong khi | Trạng thái |
|---|---|---|---|
| B1. Database | Bảng có thêm WO và file log; tài khoản 1895; tự đăng ký Operator; gộp tài khoản và log lên database chung | Build được, kiểm tra ở B5 đạt | ✅ |
| B2. Màn hình | Đăng nhập / tạo tài khoản; ô WO và S/N bật tắt được; chạy test; kết quả; lịch sử; Settings | Build được, chạy được từ đăng nhập đến kết quả | ✅ |
| B3. Tiếng Anh | Toàn bộ màn hình, 138 bước test, thông báo, log, CSV | Quét code không còn chữ Việt hiện ra cho người dùng | ✅ |
| B4. Một database | Khi đã chọn ổ mạng, lịch sử và sao lưu dùng thẳng database chung | Kiểm tra ở B5 đạt | ✅ |
| B5. Kiểm tra | Cập nhật bài tự kiểm tra, chạy hết, xem ảnh chụp các màn hình | 0 lỗi | ✅ 171/171 mục đạt |
| B6. Tạo database | Tạo `server\LAM007_shared.db` có sẵn tài khoản 1895 và quy trình tiếng Anh; thử chép sang thư mục khác rồi nối vào | Mở được, đăng nhập 1895 được, không mất hoặc trùng dữ liệu | ✅ thử với bản sao database máy này và máy mới |
| B7. Tài liệu | Cập nhật `HUONG_DAN.md`, xuất lại quy trình tiếng Anh, ghi chú `BAN_GIAO_CODE.md` đã cũ | Khớp với chương trình | ✅ |
| B8. Termite | Mở Termite, nhập lệnh, đọc kết quả từ cửa sổ Termite; sửa Settings, trang kiểm tra thiết bị, bước 37–38; cập nhật database mẫu và `HUONG_DAN.md` | Build được, bài tự kiểm tra đạt | ✅ 191/191 mục đạt |
| B9. Gửi dự án | Nén dự án, gửi Teams. Nén lại sau mỗi giai đoạn mới | File zip giải nén và build được, đã gửi | ⬜ đã nén lại sau B18 và thử build, chưa gửi |
| B10. Log của Termite | Kèm plug-in Log File; mặc định CR; tách lệnh gửi đi khỏi phản hồi; log không dùng được thì đọc cửa sổ | Build được, bài tự kiểm tra đạt | ✅ |
| B11. Nhà ↔ công ty | Nhớ đường dẫn ổ chung ngoài thư mục dự án; `shared_folder.txt` đi theo code; cất database mang từ máy khác vào `backup\` | Bài tự kiểm tra đạt | ✅ 213/213 mục đạt |
| B12. Chờ điện áp | Sau khi bật nguồn: đo lại đến khi điện áp tới mức đặt và đứng yên, tối đa 10 giây; không tới thì ghi số đo thật kèm ghi chú. Áp dụng cho cả quy trình đã lưu | Bài tự kiểm tra tái hiện được lỗi cũ và đạt với code mới | ✅ 227/227 mục đạt |
| B13. STOPPED | Đổi ở trang kết quả, Test history, tên file log, CSV và các hộp hỏi; lần test cũ ghi `ABORTED` được đổi theo khi mở chương trình | Bài tự kiểm tra đạt | ✅ 103/103 mục đạt (bài kiểm tra nhanh) |
| B14. Nhập WO, S/N | Tự thêm chữ `WO` khi chỉ gõ số; mẫu S/N mặc định cho phép khoảng trắng, áp dụng cả khi database còn lưu mẫu cũ | Bài tự kiểm tra đạt | ✅ 241/241 mục đạt |
| B15. Nhiều mã board | Trang chọn board; nút **New procedure** (trống hoặc chép từ quy trình có sẵn); ẩn/hiện quy trình; chỉ kiểm tra thiết bị mà board đó cần; log ghi đúng mã board | Bài tự kiểm tra chạy 2 mã board đạt | ✅ 241/241 mục đạt |
| B16. Kết nối thiết bị | Danh sách thiết bị của trạm (`DMM1`, `LOAD1`, `PSU1`…); kết nối qua VISA, cổng COM, LAN; thư viện lệnh theo từng hãng, Admin sửa được; cửa sổ dò tìm và gửi thử lệnh | Nói chuyện được với thiết bị giả lập qua LAN | ✅ 17 loại máy |
| B17. Module thiết bị | Kéo thả: đo bằng DMM, electronic load, nguồn lập trình, gửi lệnh SCPI tự do; tự chấm PASS/FAIL theo Min–Max; kiểm tra thiết bị trước khi test; tắt hết output và input khi dừng, lỗi hoặc POWER OFF | Bài tự kiểm tra đạt | ✅ 291/291 mục đạt |
| B18. Tài liệu thiết bị | Hướng dẫn nối thiết bị, bảng lệnh đã đối chiếu với tài liệu của hãng, ghi rõ lệnh nào chưa đối chiếu được | Khớp với chương trình | ✅ `HUONG_DAN.md` mục 4.5 |

## C. Cần thiết bị thật, chưa kiểm tra được ở đây

| # | Việc | Cách làm | Trạng thái |
|---|---|---|---|
| C1 | Lệnh SCPI với nguồn OWON SP6101 thật | Settings → Try a command: `*IDN?`, `MEAS:VOLT?`, Supply output OFF. Chạy bước 36 (bật nguồn): log phải ghi khoảng 24 V | ⬜ |
| C2 | Gửi lệnh tới board bằng Termite thật | Settings → Try a command: nhập `GET_BOARD_VERSION`, `RQ_VERSION`, `GET_FAN_RPM` rồi bấm **Send to UUT (Termite)**. Dưới phản hồi phải có dòng *read from the Termite log file*. Không có phản hồi thì đổi **Termite: append to command** | ⬜ |
| C3 | Nhiều máy cùng dùng database trên ổ mạng thật | Database đã được bạn chép lên ổ chung công ty. Còn lại: trên từng máy chọn **Shared folder** (`HUONG_DAN.md` mục 5.9), test thử 1 board, xem **Test history** ở máy khác có thấy không | 🔧 |
| C4 | DMM, tải điện tử, nguồn lập trình thật | Settings → Instruments: **Test connection**, rồi chạy thử module với một điện áp đã biết (`HUONG_DAN.md` mục 4.5). Với tải và nguồn, kiểm tra cả lệnh tắt. Làm với từng loại máy công ty có | ⬜ |

## D. Để sau

| # | Việc | Ghi chú |
|---|---|---|
| D1 | Viết lại `BAN_GIAO_CODE.md` theo code mới | Bản hiện tại mô tả code trước 15/12/2026, đã ghi chú ở đầu file. Nên làm sau phần C, để không phải viết lại nhiều lần |
| D2 | Đặt tốc độ cổng COM của UUT riêng cho từng quy trình | Hiện dùng chung 19200 cho mọi mã board. Làm khi có mã board dùng tốc độ khác |
| D3 | Tải BK Precision 8500 đời cũ (không có chữ B) | Không dùng lệnh SCPI nên phải viết phần giao tiếp riêng. Làm khi công ty có máy này |
