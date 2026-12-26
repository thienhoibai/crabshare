# Quality: lịch QC thăm trại giữa vụ (WF3, BR-017, BR-233)

Lô áp dụng: `BatchMode = P`, có lưu nuôi, `CreditA1`, `InProduction`, mốc giải ngân giữa vụ chưa chi và chưa có biên bản đạt.

- **E** = mốc muộn hơn giữa "đủ nửa chu kỳ kể từ lần thả chính thức" và "mốc nhận cua đã giải ngân". Chưa giải ngân mốc nhận cua thì không mời QC.
- `MidCycleVisitJob` quét 5 phút một lần. Từ E − 48 giờ, `MidCycleVisitScheduler` chọn ngẫu nhiên một QC trống lịch, không xung đột lợi ích, cho khung sớm nhất nằm trọn trong [E, E + 48 giờ].
- Mỗi vòng thăm có một dòng `qc_visit_dispatch` (có cả khi chưa tìm được ai). Lịch và biên bản thật vẫn ở `qc_record`. Sự cố cần Admin xem ở `qc_visit_alert`: cảnh báo sớm từ E − 24 giờ, khẩn từ E.
- Thông báo trên web vào chuông chung (`user_record`), email vào hàng chờ `qc_notice`. Cả hai ghi cùng giao dịch với nghiệp vụ; email gửi sau commit và được thử lại riêng từng thư.

## Ai chọn QC

- Bình thường QC luôn do hệ thống bốc ngẫu nhiên, kể cả khi Admin đổi lịch.
- Khi việc đã chuyển cho Admin (vòng thăm ở `NeedsAdmin`: hết QC phù hợp, quá hạn tự tìm, QC đã nhận mà không nộp biên bản, đang tắt tự phân…), Admin vẫn để hệ thống bốc được hoặc mời đích danh một người bằng `qcUserId`, kể cả người ngoài địa bàn. Bắt buộc có lý do; lịch sử ghi "Chọn đích danh: …".
- Người được mời đích danh vẫn phải nhận lịch. Người có quan hệ với Lô, người đã có việc cùng khung và người vừa lỡ buổi thăm trước vẫn bị chặn.
- Lịch do Admin bố trí không bị thu hồi vì khác địa bàn; mất quyền QC hoặc phát sinh quan hệ với Lô thì vẫn bị thu hồi.

## Bật và tắt

`MidCycleVisitAutoAssignEnabled` (tham số nền tảng) mặc định **0**: hệ thống vẫn theo dõi, cảnh báo và cho Admin bố trí, nhưng không tự mời QC. Chỉ đặt 1 khi app QC đang dùng đã có nút nhận lịch.
Dừng cả job: `Quality:MidCycleVisitJob:Enabled = false`.

## Endpoint

| Ai | Endpoint | Việc |
|---|---|---|
| Admin | `GET /api/admin/qc-schedule`, `GET /api/admin/qc-schedule/{assignmentId}` | Lịch mọi việc QC, khối cần xử lý, lịch sử từng việc |
| Admin | `GET /api/admin/batches/{code}/mid-cycle-visit`, `.../slots?date=` | Tình trạng vòng thăm của Lô, khung chọn được và lý do bị khoá, người mời đích danh được ở từng khung |
| Admin | `POST /api/admin/batches/{code}/mid-cycle-visit/actions` | `Retry`, `Arrange`, `Reschedule`, `Revoke`, `Recheck`; kèm `version` đang xem, `qcUserId` nếu mời đích danh |
| QC | `POST /api/qc/site-visits/{assignmentId}/response` | `Accept`, `Decline`; kèm `scheduleVersion`. Không hỗ trợ `Withdraw` (lịch đã nhận liên hệ Admin để điều phối). `Decline` chỉ hợp lệ khi lời mời là tự động và QC có từ 2 lô trực tiếp khác nhau cùng ngày (`canDecline`). |
| QC | `POST /api/qc/site-visits/{assignmentId}/report` | Biên bản; gửi sau khung hẹn phải có `LateReason` |
| Chủ hộ | `GET /api/batches/{code}/mid-cycle-visit` | Chỉ lịch đã có QC nhận |

Việc thăm trại giao tay trước khi có lịch hẹn không có khung giờ; QC vẫn lập biên bản như cũ.
