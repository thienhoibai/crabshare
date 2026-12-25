# Giới hạn 10 người, trần 40%, chống trùng CCCD và thứ tự ký–trả tiền

Ngày: 2026-12-23. Trạng thái: chủ dự án đã chốt mục 1 và phương án A ở mục 4 (chat, 2026-12-23). Mục 3 làm theo phương án A vì chưa có nhà cung cấp eKYC. Chưa sửa code.

Chủ dự án đã chọn (chat, 2026-12-23): mỗi lô tối đa **10 người góp**, mỗi người góp tối đa **40%**.
Mục đích: không ai nắm quá nửa số phiếu, số người vừa phải, và người góp sau không bị ép góp phần còn thiếu.

## 1. Quy tắc

| # | Quy tắc | Công thức | Lô 20 triệu, ngưỡng 80% |
|---|---|---|---|
| R1 | Góp tối thiểu mỗi khoản | lớn hơn trong hai số: 1.000.000 đ, hoặc vốn mục tiêu ÷ 10 (làm tròn lên) | 2 triệu |
| R2 | Góp tối đa mỗi người, cộng mọi khoản đã xác nhận và đang giữ chỗ | nhỏ hơn trong hai số: 40% vốn mục tiêu, hoặc một nửa vốn tối thiểu để mở lô | 8 triệu |
| R3 | Phần lẻ cuối | khi vốn mục tiêu − vốn **đã xác nhận** < R1, người góp phải góp đúng phần còn lại | còn 1,5 triệu thì góp đúng 1,5 triệu |
| R4 | Mở lô | giữ như hiện tại: hết hạn đạt vốn tối thiểu (mặc định 80%) và tỷ lệ đặt trước, hoặc mở sớm khi đủ 100% | 16 triệu |
| R5 | Lô quá nhỏ | không duyệt lô nếu R2 < R1 | không xảy ra |

Hệ quả, không cần quy tắc đếm người riêng:

- Tối đa 10 người. Lô dưới 10 triệu ít hơn, vì mức sàn 1 triệu: lô 5 triệu tối đa 5 người.
- Tối thiểu 2 người để mở lô, 3 người để đủ 100%.
- Không ai giữ quá 50% số vốn đã chốt.

Vì sao R2 có vế "một nửa vốn tối thiểu": người nuôi chọn được ngưỡng mở lô 70–95%. Trần cố định 40% ở lô ngưỡng 70% cho một người
tới 57% số vốn đã chốt. Với ngưỡng từ 80% trở lên, trần luôn là 40%.

Vì sao R3 tính theo vốn đã xác nhận, không tính tiền đang giữ chỗ: nếu tính cả giữ chỗ, khoản giữ chỗ hết hạn sau khi có người đã góp
phần lẻ sẽ mở thêm chỗ và lô có thể lên 11 người. Khi còn khoản đang giữ chỗ mà phần trống nhỏ hơn R1, người mới chờ khoản đó xong.

Mô phỏng 200.000 lô ngẫu nhiên (10–400 con, ngưỡng 70–95%, dừng ở thời điểm bất kỳ): nhiều nhất 10 người, tỷ lệ vốn lớn nhất 50,0%, không lô
nào còn thiếu vốn mà người mới không góp được. Tính R3 theo cả tiền giữ chỗ: 7 lô có 11 người. Trần cố định 40%: có người giữ 57%.

## 2. Phương án đã cân nhắc

- **Trần 40% + tối thiểu 10% (chọn):** đổi ít, giữ cách góp theo số tiền hoặc %, không ai bị ép góp phần còn thiếu.
- **Chia suất đều:** không có phần lẻ nhưng bỏ cách góp số tiền tùy ý (BR-057).
- **Đếm cứng số chỗ, mức tối thiểu tăng dần:** dồn gánh nặng cho người cuối, chỉ hợp nhóm kín.

## 3. Chống trùng CCCD giữa các nhà đầu tư (làm phương án A)

Trần 40% chỉ có nghĩa khi một người chỉ có một tài khoản nhà đầu tư. Hiện nay hệ thống không kiểm tra trùng và không lưu số CCCD.

### Các hệ thống khác làm thế nào

| Hệ thống | Dấu hiệu trùng | Xử lý |
|---|---|---|
| Sumsub | Mã số thuế trùng tuyệt đối, và mã cũ đã đối chiếu với cơ sở dữ liệu | Tự từ chối |
| Sumsub | Cùng khuôn mặt, khác tên hoặc ngày sinh | Chuyển người duyệt |
| SEON | Số giấy tờ trùng tuyệt đối, khuôn mặt giống, email trùng. Tên và ngày sinh không đủ để kết luận | Chỉ cảnh báo, khách hàng tự đặt luật |
| iDenfy | Tìm khuôn mặt trong toàn bộ người đã xác minh | "Đạt, nghi trùng", người quyết định |
| Aadhaar (Ấn Độ) | Số định danh để trong kho mã hóa riêng, nơi khác dùng mã thay thế; không cho dùng mã băm của số làm mã thay thế | |

Bài học: **số giấy tờ trùng tuyệt đối thì máy chặn, khuôn mặt giống thì người duyệt, tên và ngày sinh không dùng để kết luận.**

### Phương án

| | Cách làm | Chặn được | Không chặn được |
|---|---|---|---|
| A (làm ngay) | So số CCCD 12 số | Một người mở nhiều tài khoản bằng thẻ của mình | Thẻ giả, thẻ mượn |
| B (khi có nhà cung cấp eKYC thật) | A + đọc chip NFC + so mặt với ảnh trong chip | Thẻ giả, mượn thẻ | Người thân đứng tên hộ thật sự |
| C (tùy chọn) | B + tìm khuôn mặt trong toàn bộ nhà đầu tư | Một người có hai số định danh | Người thân đứng tên hộ thật sự |

Đề xuất: **A ngay, B là điều kiện trước khi nhận tiền thật, C chỉ mua kèm nhà cung cấp**, không tự lưu khuôn mặt.
Loại: lưu số CCCD dạng chữ thường (rủi ro lộ); băm thường không có khóa (xem dưới); so tên và ngày sinh (trùng ngẫu nhiên).

### Cách làm phương án A

- Số định danh có 12 chữ số và không lặp lại ở người khác (Luật Căn cước 2023, Điều 12), nên dùng làm khóa nhận người. Không nhận CMND 9 số.
- Lưu **mã băm có khóa bí mật** (HMAC-SHA256) và 4 số cuối. Không lưu số đầy đủ. Khóa nằm ngoài CSDL.
- Không dùng SHA-256 thường: chỉ có khoảng 38 tỷ số CCCD hợp lệ. Đo trên một nhân CPU của máy phát triển: thử hết trong khoảng 24 giờ; máy băm 1 tỷ lần/giây mất 38 giây.
- Dùng lại `PayoutAccountProtection` (đã là HMAC, khóa ngẫu nhiên 32 byte, triển khai để ở `/home/data/keys`) và đúng hàm `PartyDirectory.RelatedIdDigest`.
  Nhờ dùng chung, hệ thống nhận ra nhà đầu tư là bên liên quan người nuôi đã khai, việc hiện chưa làm được với cá nhân không khai mã số thuế.
- Ràng buộc duy nhất đặt ở CSDL, không chỉ kiểm tra trong code, để hai tài khoản nộp cùng lúc thì chỉ một được.
- Chỉ ghi mã băm khi xác minh **đạt**. Xác minh trượt mà cũng ghi thì người lạ khóa được CCCD của người khác.
- Bổ sung `EkycResult.IdNumber`. Số này chỉ sống trong bộ nhớ lúc xử lý, không vào log hay audit.

### Trường hợp phải xử lý

| Tình huống | Xử lý |
|---|---|
| CCCD đã thuộc tài khoản khác | Chặn. Báo "Giấy tờ này đã được dùng cho một tài khoản nhà đầu tư", kèm nút đăng nhập tài khoản khác và lời nhắn liên hệ hỗ trợ. Không hiện email hay tên của tài khoản kia |
| Quên tài khoản cũ | Lấy lại tài khoản cũ, không mở tài khoản mới |
| Bị người khác dùng CCCD mở trước | Liên hệ hỗ trợ; Admin tìm theo số CCCD, đối chiếu rồi gỡ CCCD khỏi tài khoản kia, có ghi lý do (BR-011). Tài khoản bị gỡ phải xác minh lại mới góp tiếp được |
| Admin duyệt ngoại lệ eKYC | Bắt buộc nhập số CCCD và kiểm tra trùng. Hiện nay không cần, nên lách được |
| Tài khoản cũ đang bị khóa | Vẫn giữ CCCD, không cho mở tài khoản mới để lách |
| CCCD trùng mã số thuế 12 số của một hộ nuôi | Chặn, vì người nuôi không được góp vốn (quyết định 2026-12-06) |
| Đổi thẻ, cùng số | Không ảnh hưởng, vì so theo số chứ không theo thẻ |
| Số định danh bị hủy và cấp lại (hiếm) | Admin gỡ số cũ sau khi xem giấy tờ, người dùng xác minh lại bằng thẻ mới |
| Nhà đầu tư đã xác minh trước khi có tính năng | Khoản đã góp giữ nguyên; phải xác minh lại trước khi góp vào lô mới, vì hệ thống chưa từng lưu số của họ. Xác minh lại bị trượt thì vẫn giữ trạng thái cũ |
| Mất khóa bí mật | Không so được nữa, mọi người phải xác minh lại. Phải sao lưu khóa |

### Dữ liệu cá nhân

Nghị định 356/2025: số định danh là dữ liệu cá nhân cơ bản (Điều 3), còn ảnh thẻ căn cước và sinh trắc học là dữ liệu nhạy cảm (Điều 4). Vì vậy giữ nguyên việc không lưu ảnh.
Câu đồng ý ở màn xác minh phải nói thêm: số CCCD được dùng để phát hiện tài khoản trùng. (Đọc từ bản sao trên trang thứ ba, luật sư cần đối chiếu.)

## 4. Đã trả tiền mà chưa ký (đã chốt phương án A)

### Vấn đề có ba đường, không chỉ một

Lô 20 triệu, cần 16 triệu để mở:

1. **Nhà đầu tư trả tiền rồi không ký.** A và B mỗi người 8 triệu, giữ 80% lô tới hết hạn. Người khác chỉ góp được 4 triệu, lô bị hủy.
2. **Người nuôi không ký.** Hợp đồng cần hai chữ ký. Nhà đầu tư làm đúng hết mà người nuôi quên ký thì kết quả y như trên.
3. **Giữ chỗ rồi bỏ, lặp lại.** Hết 30 phút giữ chỗ lại được ngay, không giới hạn số lần. A và B giữ được 80% lô mà không tốn đồng nào.

### Phương án

| | Cách làm | Ưu | Nhược |
|---|---|---|---|
| A (đã chốt) | Nhà đầu tư ký trước, ký xong mới hiện mã chuyển khoản; tiền về thì người nuôi ký trong 24 giờ | Đường 1 không thể xảy ra; không phải hoàn tiền vì quên ký | Đổi BR-071 và cách ký "thứ tự nào cũng được" làm ngày 2026-12-06 |
| B | Giữ như cũ, thêm hạn ký 24 giờ, quá hạn hoàn tiền | Ít sửa | Vẫn khóa 80% lô trong 24 giờ, có thể lặp lại; Admin phải gửi từng lệnh hoàn |
| C | Người nuôi ủy quyền ký tự động một lần khi mở lô | Hết cả đường 2, xác nhận ngay | Cần luật sư và nhà cung cấp chữ ký số xác nhận |

Đề xuất **A**, C để sau. Mỗi lô nhiều nhất 10 người nên người nuôi ký tay từng hợp đồng vẫn kham được (một người góp nhiều khoản thì nhiều hợp đồng hơn).

Tham khảo: DealMaker và Equifund đều để ký hợp đồng trước, trả tiền sau. Equifund để bên gọi vốn ký sau khi tiền về và danh tính đạt.
Bộ luật Dân sự 2015, Điều 400: hợp đồng bằng văn bản được giao kết khi bên sau cùng ký. Vậy trước khi người nuôi ký, chưa có hợp đồng, và trả lại tiền cho nhà đầu tư là hợp lý.

### Quy tắc

| # | Quy tắc |
|---|---|
| K1 | Chỉ cấp mã VietQR hoặc link VNPay khi nhà đầu tư đã ký. Máy chủ chặn, không chỉ ẩn nút |
| K2 | Đồng hồ 30 phút tính cho cả ký và trả tiền. Hết giờ thì nhả chỗ, hủy hợp đồng |
| K3 | Người nuôi ký sau khi tiền về. Nhờ vậy không có hợp đồng đủ hai chữ ký mà không có tiền (hiện nay hợp đồng loại này không bị hủy khi hết giữ chỗ) |
| K4 | Tiền về: báo người nuôi ngay, nhắc lại ở giữa khoảng từ khi tiền về tới hạn ký (12 giờ khi có đủ 24 giờ). Sau 24 giờ: báo Admin, và nhà đầu tư có nút "Rút lại, hoàn đủ 100%". Nhà đầu tư không rút thì vẫn giữ chỗ |
| K5 | Tới hạn gọi vốn mà người nuôi chưa ký: hoàn đủ (BR-073, như hiện nay). Màn chuyển khoản báo trước giờ này khi lô còn dưới 24 giờ |
| K6 | Quá 2 lần giữ chỗ rồi bỏ trong một lô: chờ 24 giờ mới giữ chỗ lại ở lô đó. Hủy trong 5 phút đầu không tính, để sửa được số tiền |
| K7 | Chỉ áp cho lô được duyệt sau khi có tính năng. Lô cũ giữ cách cũ, kể cả trần 40% và yêu cầu có số CCCD |

K4 không tự hoàn tiền sau 24 giờ, vì lỗi ở người nuôi: tự hoàn sẽ đuổi một nhà đầu tư đã làm đúng và dễ làm lô thiếu vốn.

## 5. Luồng khi mọi việc suôn sẻ

Ví dụ lô 20 triệu, 40 con, ngưỡng 80%:

1. Admin duyệt lô. Hệ thống khóa vốn mục tiêu, R1, R2 và hạn gọi vốn (7–14 ngày).
2. Nhà đầu tư xác minh danh tính (CCCD chưa thuộc tài khoản nào khác), đọc và xác nhận bản công bố rủi ro.
3. Nhập số tiền hoặc %, giữ chỗ 30 phút.
4. Ký hợp đồng, rồi mới thấy mã chuyển khoản. Tiền về thì người nuôi ký trong 24 giờ. Người nuôi ký xong thì khoản góp được xác nhận.
5. A 8 triệu, B 5 triệu, C 3 triệu: đạt 16 triệu, tức 80%. D góp 2,5 triệu. Còn 1,5 triệu, E góp đúng 1,5 triệu. Đủ 100% với 5 người.
6. Người nuôi hoặc Admin bấm mở sớm. Tỷ lệ vốn chốt là 40 / 25 / 15 / 12,5 / 7,5%.
7. Tiền được giải ngân theo mốc, mỗi mốc cần bằng chứng và Admin duyệt.
8. Bán cua, quyết toán, trả vốn cộng phần chia theo tỷ lệ vốn.

Biến thể: hết hạn mới có 16,2 triệu. Lô vẫn mở, nuôi 32 con, 200 nghìn lẻ hoàn cho các nhà đầu tư theo tỷ lệ vốn.

## 6. Các trường hợp không suôn sẻ

"Mới" là phần phải làm thêm; còn lại đã có trong code.

| Tình huống | Xử lý | |
|---|---|---|
| Chưa xác minh danh tính hoặc chưa xác nhận rủi ro | Không giữ chỗ được | Có sẵn |
| Góp dưới 2 triệu | Từ chối, trừ phần lẻ cuối | Mới (R1, R3) |
| Tổng các khoản của một người vượt 8 triệu | Từ chối, báo số còn được góp | Mới (R2) |
| Phần còn lại dưới 2 triệu mà nhập số khác | Yêu cầu góp đúng phần còn lại | Mới (R3) |
| Phần trống dưới 2 triệu do có khoản đang giữ chỗ | Báo chờ, kèm giờ hết giữ chỗ gần nhất | Mới (R3) |
| Hai người cùng giành phần cuối | Người vào trước được, người sau nhận số còn lại mới | Có sẵn |
| Một người dùng nhiều tài khoản để vượt trần | Một CCCD chỉ xác minh được một tài khoản nhà đầu tư | Mới (mục 3) |
| Chưa ký mà muốn trả tiền | Chưa có mã chuyển khoản, đưa về bước ký | Mới (K1) |
| Quá 30 phút chưa ký hoặc chưa chuyển tiền, hoặc tự hủy | Nhả chỗ cho người khác | Có sẵn |
| Giữ chỗ rồi bỏ quá 2 lần | Chờ 24 giờ mới giữ chỗ lại ở lô đó | Mới (K6) |
| Chuyển sai số tiền | Lập lệnh hoàn đủ số đã nhận, chuyển lại được khi còn giữ chỗ | Có sẵn |
| Tiền về sau khi hết giữ chỗ | Lập lệnh hoàn đủ | Có sẵn |
| Sai nội dung chuyển khoản | Giữ lại, Admin đối soát | Có sẵn |
| Đã ký và trả tiền, người nuôi chưa ký sau 24 giờ | Báo Admin; nhà đầu tư chọn chờ tiếp hoặc rút lại, hoàn đủ | Mới (K4) |
| Tới hạn gọi vốn người nuôi vẫn chưa ký | Hoàn đủ, không tính vào vốn | Có sẵn |
| Đã xác nhận rồi muốn rút | Không rút được | Có sẵn |
| Hết hạn dưới 80% | Hủy lô, tự hoàn 100% vốn và cọc | Có sẵn |
| Đủ vốn nhưng thiếu tỷ lệ đặt trước | Hủy lô, tự hoàn 100% (lô mới mặc định 0%) | Có sẵn |
| Người nuôi muốn hủy lô | Chỉ khi chưa có khoản nào được xác nhận; ai đã trả được hoàn đủ | Có sẵn |
| Lệnh hoàn gửi không được | Ghi là thất bại kèm lý do, Admin gửi lại | Có sẵn |
| Cua chết nhiều sau khi mở lô | Biểu quyết thanh lý sớm theo vốn, tạm dừng các mốc chưa chi | Có sẵn |
| Quyết toán lỗ | Mỗi người lỗ theo tỷ lệ vốn, tối đa bằng số vốn đã góp, không bị gọi thêm vốn | Có sẵn |

## 7. Phần phải sửa

- **CSDL:** hai tham số nền tảng mới (số người tối đa = 10, trần mỗi người = 40%), cột mức góp tối đa trên lô, cột mã băm CCCD ở hồ sơ nhà đầu tư
  (duy nhất). Cột mức góp tối đa để trống ở lô cũ, nghĩa là không áp trần (BR-218).
- **Backend:** tính và khóa R1, R2 lúc duyệt lô (`BatchReviewService`), chặn R5; kiểm tra R1–R3 trong cùng transaction giữ chỗ (`FundingService`);
  trả thêm số còn được góp của người đang đăng nhập; chặn trùng CCCD khi xác minh (`AccountService`), Admin tìm và gỡ CCCD (`AdminAccountService`);
  chặn cấp mã thanh toán khi chưa ký (`FundingService.RequestPaymentAsync`), người nuôi chỉ ký khi tiền đã về (`ContractService`), nhắc ký 12 và 24 giờ, rút lại sau 24 giờ.
- **eKYC giả lập:** bản `Fake` trả số CCCD giả ngẫu nhiên. Bản `QrCccd` đã đọc được số thật từ mã QR. Cả hai không đủ để nhận tiền thật.
- **Web, mobile:** đổi thứ tự bước thành Hợp đồng rồi Chuyển khoản, bỏ câu "có thể thực hiện song song"; màn báo CCCD trùng; ô nhập tiền hiện mức từ–đến theo từng người; tự điền phần lẻ cuối; trang tham số Admin có hai tham số mới.
- **Hợp đồng:** bản mẫu mới CT-2026-08 thêm mức góp tối đa mỗi người và ngoại lệ phần lẻ cuối; thay câu "Việc ký và chuyển tiền làm song song" bằng K1–K5; sửa câu "Lô mở ngay khi đủ 100%" thành người nuôi hoặc Admin
  mở sớm được khi đủ 100%, cho khớp cách hệ thống chạy.
- **Tài liệu:** cập nhật `business-context.md`, `business-open-questions.md` (BR-010, BR-071) và README của Funding, Contracts.
- **Test:** mỗi dòng "Mới" ở mục 6 và mỗi dòng bảng trường hợp ở mục 3 một test; thêm test nhiều người giữ chỗ cùng lúc, hai tài khoản nộp cùng một CCCD cùng lúc và test lô cũ giữ quy tắc cũ. Chỉ chạy test liên quan ở máy, để CI chạy toàn bộ.

## 8. Phần tôi tự quyết, cần chủ dự án xem lại

1. Trần giảm dưới 40% khi lô có ngưỡng mở dưới 80%. Ví dụ ngưỡng 50% thì trần là 25%. Ngưỡng dưới 20% thì lô không được duyệt (R5).
2. Lưu mã băm có khóa và 4 số cuối của CCCD, trong khi BR-010 hiện chỉ cho lưu kết quả, thời điểm và mã tham chiếu.
3. Người nuôi ký sau khi tiền về, đảo lại một phần thay đổi ngày 2026-12-06 (hai bên ký thứ tự nào cũng được).
4. Các con số: 24 giờ cho người nuôi ký, 2 lần giữ chỗ bỏ dở, chờ 24 giờ, 5 phút đầu hủy không tính.
5. Sửa câu chữ hợp đồng theo code, không đổi code sang tự mở lô khi đủ 100%.
6. Nhà đầu tư đã xác minh từ trước phải xác minh lại một lần để góp vào lô mới. Admin muốn duyệt ngoại lệ phải nhập số CCCD.

## 9. Rủi ro còn lại, chưa đưa vào phạm vi

- Chưa có nhà cung cấp eKYC thật. Mã QR trên CCCD có thể làm giả, nên trước khi có phương án B, chống trùng chỉ chặn được người dùng thẻ thật của mình.
- Người nuôi vẫn có thể không ký tới hết hạn làm lô bị hủy. Nhà đầu tư được hoàn đủ; muốn hết hẳn cần phương án C ở mục 4.
- Hai người thân góp chung vẫn có thể cùng nắm quá nửa số phiếu; trần chỉ tính theo từng người.
- Vốn của người có liên quan với người nuôi không được biểu quyết, nên khi có họ trong lô, một người góp 40% có thể chiếm quá nửa số phiếu còn lại.
- Mô hình gọi vốn cần luật sư xem trước khi chạy thật.

## 10. Nguồn

- Trùng danh tính: [Sumsub 7/2026](https://docs.sumsub.com/changelog/july-2026), [SEON](https://docs.seon.io/knowledge-base/idv/duplicate-detection), [iDenfy](https://documentation.idenfy.com/guides/dashboard/kyc/duplicate-check), [UIDAI Data Vault](https://www.uidai.gov.in/images/FAQs_Aadhaar_Data_Vault_03112025_v10.pdf) (chỉ đọc được trích đoạn)
- Băm có khóa: [CipherSweet](https://ciphersweet.paragonie.com/internals/blind-index)
- Luật (bản sao trên trang thứ ba): [Luật Căn cước 2023](https://ketoananpha.vn/luat-can-cuoc-2023), [Nghị định 356/2025](https://ketoananpha.vn/nghi-dinh-356-2025-nd-cp), [Bộ luật Dân sự, Điều 400](https://hethongphapluat.com/bo-luat-dan-su-2015/dieu-400), [Luật Giao dịch điện tử 2023](https://ketoananpha.vn/luat-giao-dich-dien-tu-2023)
- Ký trước, trả sau: [DealMaker](https://support.dealmaker.tech/en/articles/12034364-what-to-expect-as-an-investor), [Equifund](https://help.equifund.com/support/solutions/articles/103000244255-how-the-investment-process-works)
- Đọc chip CCCD: [Nam A Bank](https://vtcnews.vn/nam-a-bank-tien-phong-trien-khai-giai-phap-doc-va-xac-thuc-du-lieu-cccd-gan-chip-ar855421.html), [PVcomBank](https://vnbusiness.vn/pvcombank-la-ngan-hang-dau-tien-ung-dung-thanh-cong-cccd-gan-chip-vao-mo-tai-khoan-bang-ekyc.html) (chỉ đọc qua kết quả tìm kiếm)
