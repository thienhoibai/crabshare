# Quality: lịch QC thăm trại giữa vụ (WF3, BR-017, BR-233)

Lô áp dụng: `BatchMode = P`, có lưu nuôi, `CreditA1`, `InProduction`, mốc giải ngân giữa vụ chưa chi và chưa có biên bản đạt.

- **E** = mốc muộn hơn giữa "đủ nửa chu kỳ kể từ lần thả chính thức" và "mốc nhận cua đã giải ngân". Chưa giải ngân mốc nhận cua thì không mời QC.
- `MidCycleVisitJob` quét 5 phút một lần. Từ E − 48 giờ, `MidCycleVisitScheduler` chọn ngẫu nhiên một QC trống lịch, không xung đột lợi ích, cho khung sớm nhất nằm trọn trong [E, E + 48 giờ].
- Mỗi vòng thăm có một dòng `qc_visit_dispatch` (có cả khi chưa tìm được ai). Lịch và biên bản thật vẫn ở `qc_record`. Sự cố cần Admin xem ở `qc_visit_alert`: cảnh báo sớm từ E − 24 giờ, khẩn từ E.
- Thông báo trên web vào chuông chung (`user_record`), email vào hàng chờ `qc_notice`. Cả hai ghi cùng giao dịch với nghiệp vụ; email gửi sau commit và được thử lại riêng từng thư.

## Bật và tắt

`MidCycleVisitAutoAssignEnabled` (tham số nền tảng) mặc định **0**: hệ thống vẫn theo dõi, cảnh báo và cho Admin bố trí, nhưng không tự mời QC. Chỉ đặt 1 khi app QC đang dùng đã có nút nhận lịch.
Dừng cả job: `Quality:MidCycleVisitJob:Enabled = false`.

## Endpoint

| Ai | Endpoint | Việc |
|---|---|---|
| Admin | `GET /api/admin/qc-schedule`, `GET /api/admin/qc-schedule/{assignmentId}` | Lịch mọi việc QC, khối cần xử lý, lịch sử từng việc |
| Admin | `GET /api/admin/batches/{code}/mid-cycle-visit`, `.../slots?date=` | Tình trạng vòng thăm của Lô, khung chọn được và lý do bị khoá |
| Admin | `POST /api/admin/batches/{code}/mid-cycle-visit/actions` | `Retry`, `Arrange`, `Reschedule`, `Revoke`, `Recheck`; kèm `version` đang xem |
| QC | `POST /api/qc/site-visits/{assignmentId}/response` | `Accept`, `Decline`, `Withdraw`; kèm `scheduleVersion` |
| QC | `POST /api/qc/site-visits/{assignmentId}/report` | Biên bản; gửi sau khung hẹn phải có `LateReason` |
| Chủ hộ | `GET /api/batches/{code}/mid-cycle-visit` | Chỉ lịch đã có QC nhận |

Việc thăm trại giao tay trước khi có lịch hẹn không có khung giờ; QC vẫn lập biên bản như cũ.
