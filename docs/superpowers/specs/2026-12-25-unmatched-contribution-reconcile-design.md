# Ghép hoặc hoàn tiền góp chuyển sai nội dung

Người dùng duyệt ngày 2026-12-25: làm cả ghép và hoàn.

## Vì sao
Nhà đầu tư chuyển tiền góp vào tài khoản của Lô nhưng ghi sai nội dung thì giao dịch nằm ở `Unmatched`. Admin chỉ ghép được vào đơn bán hàng, không ghép được vào khoản góp và không hoàn được. Điều kiện quyết toán `money_matched` đòi không còn giao dịch `Unmatched`, nên tiền kẹt và cả Lô không quyết toán được.

## Quy tắc
**Ghép vào khoản góp**
- Khoản góp được chọn phải: cùng tài khoản Lô với giao dịch; còn `Reserved` và chưa quá hạn giữ chỗ; có yêu cầu thanh toán `Contribution` còn `Pending`, chưa quá hạn, đúng bằng số tiền giao dịch.
- Admin chọn khoản góp và bắt buộc ghi căn cứ (5–300 ký tự), vì hai người có thể cùng chờ trả một số tiền.
- Sau đó đi đúng đường xử lý của webhook khi khớp: khoản thu `Paid`, phân bổ tiền, `ContributionPaymentHandler`, tin cho nhà đầu tư và người nuôi. Không viết bản thứ hai.
- Giữ chỗ chỉ 30 phút: quá hạn thì chỉ còn cách hoàn.

**Hoàn tiền**
- Dùng `RefundService.CreateRefundAsync`; Admin ghi lý do (5–300 ký tự); gửi lệnh ở tab Lệnh chi như các lệnh hoàn khác.
- Hoàn về đúng tài khoản đã chuyển, căn cứ là mã giao dịch của ngân hàng (có trong ghi chú lệnh). Webhook không có số tài khoản người gửi, nên Admin không nhập tài khoản khác.
- Giao dịch chuyển `LatePayment` ("Sẽ hoàn"). Lệnh hoàn được trừ khỏi số dư đối soát nên tiền này không bị chia cho người khác.
- Hoàn được cả khi bảng quyết toán đã duyệt, miễn tài khoản Lô còn mở: tiền đến muộn không đổi số đã chốt.

**Chung**
- Mỗi việc ghi nhật ký kiểm toán kèm căn cứ hoặc lý do. Hai Admin bấm cùng lúc: một người được, người kia nhận 409.
- Không có migration.

## Cách làm đã cân nhắc
- **Ghép và hoàn (đã chọn).** Ghép kịp thì nhà đầu tư không phải chuyển lại.
- Chỉ hoàn: đúng nguyên văn BR-065 và Điều 3.4, nhưng nhà đầu tư luôn phải chuyển lại.
- Cho Admin nhập tài khoản nhận hoàn: loại, dễ chuyển nhầm người hoặc bị lừa.

## Cần báo người dùng, không tự sửa
- BR-065 ghi chuyển sai nội dung thì Admin đối soát rồi hoàn. Cho ghép là đổi quy tắc này.
- CT-2026-10 Điều 3.4 (câu giữ nguyên từ CT-2026-08) ghi khoản đó "không được tính là vốn góp và chờ quản trị viên đối soát", chưa nói trường hợp được ghép.
- Trả về tài khoản gốc hiện là giả lập. Nối ngân hàng thật thì lệnh hoàn phải kèm mã giao dịch gốc.

## Việc để sau (TODO, chưa làm)
- [ ] Nhà đầu tư bấm "Tôi đã chuyển tiền" và gửi ảnh biên lai khi tiền chưa được ghi nhận. Admin thấy biên lai ngay trong hộp Ghép tiền để làm căn cứ.
  - Cần chốt trước khi làm: báo rồi mà hết 30 phút giữ chỗ thì có giữ thêm để Admin kiểm tra không, hay vẫn hết hạn và hoàn tiền như hiện nay.
- [ ] Nhắc Admin khi có giao dịch chưa khớp để quá lâu, ví dụ sau 24 giờ.
