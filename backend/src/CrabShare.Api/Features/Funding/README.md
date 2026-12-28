# Funding — Góp vốn

**Người làm:** Thiện · **Use case:** UC10 Commit Capital to Batch · UC11 Acknowledge Investment Risk · UC12 Make Payment

## Bảng
| Bảng | Cột / trạng thái cần nhớ |
|---|---|
| `risk_disclosure` | bản công bố rủi ro đang `Active` (seed V002: `RD-2026-01`, nội dung `database/reference/`) |
| `risk_acknowledgement` | nhà đầu tư đã đọc hết (`scrolled_to_end = 1`) |
| `batch_account` | tài khoản chuyên dùng của lô ở trung gian thanh toán |
| `contribution` | `Reserved` (có `expires_at`) → `Confirmed` / `Expired` / `Refunded` |
| `capital_share` | ảnh chụp vốn đã xác nhận của từng nhà đầu tư khi chốt vốn |
| `payment_request` | `reference_code` ≤ 13 ký tự (giới hạn VietQR) · `purpose = Contribution` |

## Endpoint
| Method | Path | Ai gọi | Ghi chú |
|---|---|---|---|
| GET | `/api/risk-disclosures/active` | Investor | **Đã làm (TH-04).** Toàn văn đọc từ `database/reference/risk-disclosure-<mã>.md`, SHA-256 phải khớp `content_hash` (không khớp → 500 `funding.disclosure_unavailable`); kèm `acknowledgedAt` nếu tôi đã xác nhận |
| POST | `/api/risk-acknowledgements` | Investor | **Đã làm.** `{ riskDisclosureId, scrolledToEnd: true }`; chưa cuộn hết → 422 `funding.must_scroll_to_end`; bản đã cũ → 422 `funding.disclosure_outdated`; gọi lại không tạo trùng. Ghi audit |
| GET | `/api/funding/batches` | Investor | **Đã làm.** Lô đang mở gọi vốn: tiến độ, còn nhận trước trần |
| GET | `/api/funding/batches/{code}` | Investor | **Đã làm.** Số liệu cho màn 2 + `me.kycVerified`, `me.riskAcknowledged` + khoản tôi đang giữ chỗ. `reserveBlockedUntil`: đã giữ chỗ rồi bỏ nhiều lần thì tới giờ này mới giữ lại được (mọi Lô, cùng một hàm với lời từ chối) |
| POST | `/api/batches/{code}/contributions` | Investor | **Đã làm.** `{ amount }` → 201 `Reserved`, `expires_at` = min(now + `Funding:ReservationMinutes` (30), `funding_deadline`) (TL-17 §6.1). Lỗi 422: `funding.kyc_required`, `funding.risk_ack_required`, `funding.not_open`, `funding.below_min_contribution`, `funding.over_max_capital` (Lô mới đòi thêm số CCCD đã ghi nhận, thiếu cũng là `funding.kyc_required`); 409 `funding.reservation_exists` (mỗi người một chỗ đang giữ / lô). Luật riêng của từng loại Lô: xem "Hai loại Lô". Ghi audit |
| DELETE | `/api/contributions/{id}` | Investor | **Đã làm.** Huỷ khoản đang giữ chỗ, chưa trả tiền → `Expired` (CSDL không có trạng thái Cancelled), yêu cầu thanh toán Pending → `Cancelled`. Ghi audit |
| POST | `/api/contributions/{id}/payment-requests` | Investor | **Đã làm (TH-05).** Mã VietQR cho khoản `Reserved` còn hạn của chính mình → 201, mã đối chiếu `GV` + 11 ký tự, hết hạn cùng giữ chỗ. Còn mã `Pending` chưa hết hạn thì trả lại đúng mã đó (200), không sinh mã mới. Lỗi: 403 `contribution.not_owner`; 422 `contribution.not_payable`, `contribution.sign_first` (Lô mới: chưa ký hợp đồng thì chưa có mã), `funding.not_open`, `funding.batch_account_unavailable`. Ghi audit (`payment_request` / `create`) |
| POST | `/api/contributions/{id}/withdraw` | Investor | Lô ký trước trả sau: rút lại khoản đã chuyển tiền mà người nuôi chưa ký trong hạn (`operatorSignDueAt`, `canWithdraw`) → 204, khoản `Expired`, hợp đồng `Void`, lập lệnh hoàn đủ 100% (Admin gửi). Lỗi: 403 `contribution.not_owner`; 404 `contribution.not_found`; 422 `contribution.not_withdrawable`. Ghi audit |
| GET | `/api/me/contributions` | Investor | **Đã làm.** Các khoản góp của tôi (giữ chỗ quá hạn mà job chưa kịp chạy vẫn hiện `Expired` ngay) |
| GET | `/api/admin/funding/batches?stage=&q=&page=` | PlatformAdmin | **Đã làm (TH-07).** Vốn vào theo lô `Funding`/`Cancelled`, thêm Lô đã mở còn lệnh hoàn tiền góp chưa xong (hoàn xong thì rời bảng): đã xác nhận, đang giữ chỗ, tối thiểu/mục tiêu/trần, `stage` (`Scheduled`, `Open`, `AwaitingClose`, `CapitalClosed`, `Cancelled`), số lệnh hoàn và số lệnh hoàn chưa xong (tiền góp ở mọi Lô, cọc đặt trước chỉ ở lô `Funding`/`Cancelled`); theo trang, kèm số tổng của cả hàng đợi |
| POST | `/api/admin/funding/close-due` | PlatformAdmin | **Đã làm (TH-07).** Chạy ngay một lượt của job (để demo khỏi chờ 1 phút) → `FundingCloseResult` |

### Hai loại Lô
Lô cũ là Lô có `funding_policy_version` trống; Lô mới (ký trước trả sau, `signFirst`) là Lô có giá trị. Mỗi luật dưới đây chỉ chạy ở một loại, không cộng dồn.

| Luật | Lô cũ | Lô mới |
|---|---|---|
| Giữ chỗ rồi không chuyển tiền | `funding.reservation_limit`: đủ `Funding:MaxUnpaidReservations` (2) lượt trong `Funding:UnpaidReservationWindowHours` (24) giờ, tính cả lượt huỷ nhanh | `funding.too_many_abandoned_holds`: số lượt bỏ, giờ chờ và lượt huỷ sớm được bỏ qua theo hằng số trong `FundingPolicy`. Lượt giữ không quá `ShortHoldMinutes` (5) phút không tính, kể cả tự hết hạn: tham số `ContributionHoldMinutes` từ 5 trở xuống thì không lượt nào bị đếm |
| Phần còn lại dưới mức tối thiểu | `funding.remainder_below_min`: góp xong Lô phải vừa đủ vốn hoặc còn ít nhất một mức tối thiểu | `FundingPolicy.Room` tính `myMin`, `myMax`: `funding.must_take_remainder`, `funding.over_investor_limit`, `funding.waiting_for_holds` |
| Mức góp mỗi người | Từ mức tối thiểu của Lô tới phần còn lại | Tối thiểu và tối đa chốt lúc Admin duyệt (`FundingPolicy.Limits`: tối đa 10 người, mỗi người không quá 40% vốn mục tiêu và nửa vốn tối thiểu; hai số 10, 40 là tham số `MaxInvestorsPerBatch`, `MaxInvestorPct`). Không chia được thì gửi duyệt và duyệt đều trả 422 `batch.investor_limits_unreachable` |
| Thứ tự ký và trả tiền | Song song | Nhà đầu tư ký → chuyển khoản (`contribution.sign_first` nếu chưa ký) → người nuôi ký (`contract.payment_pending` nếu tiền chưa về) trong `min(tiền về + 24 giờ, hạn gọi vốn)` |

Trường trả về cho hai luồng này:
- `GET /api/funding/batches/{code}`: `signFirst`, `maxPerInvestor` (null ở Lô cũ), `myMin`, `myMax`, `amountBlock` (`WaitingForHolds`, `WaitingForSignatures`, `InvestorLimit`, `Full` hoặc null), `waitUntil`, `reserveBlockedUntil`.
  - `WaitingForHolds`: phần còn trống đang bị giữ chỗ và có khoản chưa trả tiền. `WaitingForSignatures`: như trên nhưng mọi khoản đều đã trả tiền, chỉ chờ người nuôi ký. Cả hai khi giữ chỗ đều là 422 `funding.waiting_for_holds`, lời từ chối nói đúng trường hợp.
  - `waitUntil`: mốc sớm nhất còn ở phía trước trong các mốc `expires_at` (khoản chưa trả tiền) và hạn người nuôi ký (khoản đã trả tiền); null khi không còn mốc nào. Trang và lời từ chối cùng lấy từ `FundingService.WaitFor`.
- Khoản góp (`ContributionResponse`): `paid`, `investorSigned`, `paidAt`, `operatorSignDueAt`, `canWithdraw`. Hợp đồng (`ContractResponse`) có `operatorSignDueAt`, `canWithdraw` cùng nghĩa, `canWithdraw` chỉ bật cho nhà đầu tư.

Tiền góp khớp mà khoản góp còn `Reserved` hoặc vừa `Confirmed` thì chủ hộ nuôi nhận đúng một tin (web và email), ở cả hai loại Lô: `NotifyContributionPaidToOperatorAsync` (Payments), gửi ngay sau khi webhook lưu xong. Lô mới còn `Reserved` thì tin nói luôn việc còn lại: ký trước hạn nào, hoặc bản ký tay đang chờ Admin đối chiếu nên chưa cần ký. Sau đó bản ký tay bị Admin trả lại hoặc bị nhà đầu tư rút thì chủ hộ nuôi được báo ngay là giờ cần họ ký (`ContractService.WithdrawScanAsync`).

Chống vượt trần: trong một transaction, khoá chuỗi audit (`IAuditLog.LockAsync`) rồi khoá dòng lô `UPDLOCK, HOLDLOCK`, cộng Confirmed + Reserved còn hạn rồi mới thêm. Test `FundingDatabaseTests`: 5 người giữ chỗ 3 tr cùng lúc vào lô trần 10 tr → đúng 3 người được.

Job nền **(đã làm, TH-07)**: `FundingCloseJob` chạy mỗi phút, việc thật ở `FundingCloseService.RunAsync` (TL-17 §6 bước 6–8, BR-06). Tắt riêng bằng `Funding:CloseJob:Enabled = false`.
- Giữ chỗ quá `expires_at` → `Expired` (audit `contribution/expire`); mã VietQR góp vốn còn `Pending` của nó → `Expired`.
- Lô `Funding` chưa chốt, tới `funding_deadline` (hoặc chủ trại / Admin mở sớm qua `POST /api/batches/{code}/open-early` khi vốn xác nhận đạt 100% vốn mục tiêu và đủ tỷ lệ đặt trước): khoá chuỗi audit rồi khoá dòng lô, ép hết hạn mọi giữ chỗ còn lại, rồi
  - đủ `min_viable_capital` → chụp `capital_share` (gộp theo nhà đầu tư; trigger BR-09 cấm sửa về sau), ghi `total_confirmed_capital`, `capital_closed_at`; lô chuyển `Sourcing`. Audit `batch/open`. Đã chốt thì `IsOpen` = false: không nhận giữ chỗ nữa dù chưa tới hạn.
  - thiếu → lô `Cancelled` (audit `batch/cancel_underfunded`), `RefundService` lập lệnh hoàn 100% cho từng khoản `Confirmed` (`Refund`/`Created`, gắn `contribution_id`); mã VietQR góp vốn còn `Pending` của lô → `Cancelled`. Khoản góp chỉ chuyển `Refunded` khi trung gian báo lệnh hoàn thành công (TH-10). Cam kết bao tiêu và cọc của lô huỷ **không** xử lý ở đây (thuộc module Offtake, NH-14).
- Khoản đã trả tiền mà hết hiệu lực khi chưa được xác nhận (tới hạn gọi vốn, mở sớm, người nuôi huỷ Lô): sau khi lưu xong, mỗi khoản một tin cho nhà đầu tư (`NotifyContributionLapsedAsync`, web và email), ghi số tiền, Lô nào, vì sao, hoàn đủ, và ai gửi tiền hoàn: Lô huỷ thì hệ thống tự gửi, Lô mở thì Admin gửi. Không gửi khi nhà đầu tư tự rút lại, và khi Lô huỷ mà người đó đã có tin "huỷ Lô, hoàn 100% vốn góp" vì còn khoản đã xác nhận. Lô mở mà có khoản như vậy thì Admin có một cảnh báo `MilestoneDelay` "Hoàn tiền góp: …" ghi số khoản và tổng tiền; `AlertService` giữ cảnh báo này ở dòng riêng với cảnh báo khác cùng loại.
- Nhắc người nuôi ký (`OperatorSignReminderService`, chỉ Lô ký trước trả sau), mốc lưu ở `contribution.sign_notice_stage`: 0 chưa gửi gì; 2 ở giữa khoảng từ khi tiền về tới hạn ký (12 giờ khi có đủ 24 giờ, 5 giờ khi chỉ có 10 giờ) → nhắc người nuôi, trừ khi bản ký tay đang chờ Admin đối chiếu; bản ký tay bị trả lại sau giờ đó thì tin trả lại đã mời ký, nên mốc 2 được ghi luôn và không nhắc thêm; 3 sau 24 giờ → cảnh báo `MilestoneDelay` cho Admin và báo nhà đầu tư được chờ tiếp hoặc rút lại (bản ký tay còn chờ đối chiếu thì cả hai nói đúng như vậy, không nói người nuôi chưa ký). Giá trị 1 không còn dùng: tin báo tiền về không thuộc job này. Mỗi lượt chỉ gửi mốc mới nhất đã tới, mốc bị lỡ thì bỏ qua. Hạn gọi vốn tới trước 24 giờ thì khoản góp hết hạn và được hoàn, không có mốc 3.
- Mỗi Lô một transaction, cả lúc hết hạn giữ chỗ lẫn lúc chốt. Lô lỗi thì ghi log và thử lại ở lượt sau, không chặn Lô khác và việc nhắc ký. Bước tự gửi lệnh hoàn (`CancelledBatchRefundService`) cũng vậy: lệnh gặp lỗi ngoài dự kiến giữ nguyên `Created`, lượt sau gửi lại với cùng mã tham chiếu nên ngân hàng không chi hai lần.
- Job và webhook tiền về đều khoá chuỗi audit trước nên chạy lần lượt: mỗi khoản giữ chỗ đi tới đúng một trạng thái cuối. Chạy lại không chụp/hoàn trùng.
- Test `FundingCloseDatabaseTests`: hết hạn giữ chỗ; quá hạn đủ vốn → `capital_share`; quá hạn thiếu vốn → `Cancelled` + 2 lệnh hoàn; đủ trần → chốt sớm và chặn giữ chỗ mới; màn admin.
- Demo: sửa `funding_deadline` của lô seed `Funding` về quá khứ rồi bấm "Chạy chốt vốn ngay" ở AdminFinance (hoặc chờ 1 phút).

## Quy tắc phải giữ
- Phải `Verified` (Accounts) **và** đã xác nhận rủi ro bản đang Active trước khi giữ chỗ (TL-09).
- `amount` ≥ `batch.min_contribution`; tổng giữ chỗ + đã xác nhận ≤ `max_capital` (TL-17). Kiểm tra trong **transaction** để 2 người giữ chỗ cùng lúc không vượt trần.
- Luồng góp vốn trên web **≤ 5 màn hình** (Phiếu, Usability).
- Tiền xác nhận chỉ dựa trên thông báo giao dịch của trung gian (webhook — module Payments), không dựa vào người dùng bấm "đã chuyển".

## View có sẵn trong CSDL
| View | Dùng cho |
|---|---|
| `v_batch_funding_progress` | tiến độ gọi vốn từng lô (dùng cho danh sách lô và job chốt vốn) |

Đã có entity tương ứng trong `Infrastructure/Persistence/Entities` (chỉ đọc).

## Màn hình
- Web: luồng góp vốn trong `investor/` (Xác nhận rủi ro → Số tiền & giữ chỗ → Ký hợp đồng → VietQR → Hoàn tất).
  **Đã làm màn 1–2 (TH-04):** trang `/nha-dau-tu/gop-von/:code` (`web/src/features/investor/funding/ContributePage.tsx`); nút Xác nhận chỉ bật khi cuộn hết bản công bố; màn 2 hiện mức tối thiểu, phần còn lại trước trần, đồng hồ giữ chỗ. Danh sách lô đang mở gọi vốn (số liệu thật) ở đầu mục Khám phá lô (`OpenBatches.tsx`). Màn 3 chờ TH-08.
  **Đã làm màn 4–5 (TH-05):** màn 4 lấy mã ngay khi vào và hiện bằng `<VietQrBox>` (`web/src/shared/payments/`); màn 5 "đang chờ tiền về" hỏi lại `GET /api/payment-requests/{id}` 3 giây một lần và chuyển sang "Đã nhận tiền" khi webhook (TH-06) đổi yêu cầu sang `Paid`. Nút "Tôi đã chuyển khoản" chỉ chuyển màn, không xác nhận gì. **Đã làm (TH-06):** `ContributionPaymentHandler` nhận tin từ webhook → khoản góp `Reserved` → `Confirmed` (+ `confirmed_at`, audit `contribution/confirm`); khi chạy dev có nút "Giả lập đã chuyển khoản" ở màn 4 và 5.
- Mobile: nút "Góp vốn" ở chi tiết lô (`investor/batches/batch_detail_page.dart`) mở trang web trên bằng `url_launcher` (`--dart-define=WEB_URL=...`, mặc định `http://localhost:5173`).

## Tài liệu
TL-02 Mô hình giữ tiền · TL-09 Xác nhận rủi ro · TL-16 Đơn vị góp vốn · TL-17 Hạn mức góp, giữ chỗ và dải vốn khả thi · TL-05 Cơ sở pháp lý huy động vốn.
