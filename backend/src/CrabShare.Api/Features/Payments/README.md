# Payments — Webhook thanh toán, giải ngân theo mốc, đối soát

**Người làm:** Thiện · **Use case:** UC18 Request Milestone Disbursement · UC40 Monitor Payout Reconciliation (+ webhook dùng chung cho Funding, Orders, Offtake)

## Bảng
| Bảng | Cột / trạng thái cần nhớ |
|---|---|
| `provider_transaction` | mỗi giao dịch ngân hàng **một dòng** (`provider_txn_id` duy nhất) · `direction` `In`/`Out` · `match_status`: `Matched`, `Unmatched`, `LatePayment` |
| `payment_request` | yêu cầu thu tiền (góp vốn, đơn hàng, cọc...) — đổi `Pending` → `Paid` khi khớp |
| `payment_instruction` | lệnh chi: `Disbursement`, `Payout`, `Refund`, `TaxPayment` · `Created` → `Sent` → `Succeeded` / `Failed` / `Disputed` |
| `disbursement_tranche` | `Planned` → `Requested` → `Released`; `NeedsExplanation`, `Blocked` |

## Đã có (TH-05)
`PaymentRequestService.CreateAsync(purpose, amount, batchAccountId, batchAccountNo, expiresAt, target, referenceCode, ct)` — dùng chung cho mọi khoản thu:
- Thêm `payment_request` (`Pending`) vào DbContext, **không** SaveChanges: module gọi lưu trong transaction của mình, nên yêu cầu thu tiền không tồn tại tách rời khỏi nghĩa vụ. Trả `CreatedPaymentRequest(Request, Qr)`.
- `target` = `PaymentTarget.ForContribution(id)` · `ForOrder(order)` (đơn chưa lưu cũng được) · `ForOfftake(id)` — luôn đúng một nghĩa vụ (`ck_payment_request_target`).
- `referenceCode = null` → sinh mã 13 ký tự = tiền tố theo `PaymentPurposes` + 11 ký tự Crockford, kiểm tra không trùng: `GV` góp vốn · `OD` đơn hàng · `DC`/`DT` cọc và phần còn lại của đơn đặt trước · `BT`/`BH` cọc và tiền hàng bao tiêu. Truyền mã sẵn (đơn hàng dùng `order_no`) thì chỉ kiểm tra ≤ 13 ký tự `A–Z`, `0–9`.
- `expiresAt` = hạn giữ chỗ của nghĩa vụ (mã QR không sống lâu hơn, TL-10 §6.1). Module gọi tự kiểm tra tài khoản lô `Open`.
- `CreateForOrderAsync` của CS-36 giữ nguyên chữ ký, giờ gọi qua `CreateAsync`.
- `Describe` / `DescribeAsync` → `PaymentRequestResponse` cho web/app; `Pending` đã quá hạn trả `Expired` ngay (job TH-07 sẽ đổi hẳn), `qrContent` chỉ có khi còn chờ.

Ví dụ (Funding, `FundingService.RequestPaymentAsync`):
```csharp
var created = await payments.CreateAsync(PaymentPurposes.Contribution, contribution.Amount, account.BatchAccountId,
    account.ProviderAccountNo, contribution.ExpiresAt, PaymentTarget.ForContribution(contribution.ContributionId), null, ct);
await db.SaveChangesAsync(ct);
await audit.WriteAsync("payment_request", created.Request.PaymentRequestId, "create", null, new { created.Request.ReferenceCode }, ct);
return payments.Describe(created, account, batch.BatchCode);
```
Web: `<VietQrBox>` + `usePaymentRequest` ở `web/src/shared/payments/` (xem `web/README.md`). Trang xác nhận đơn hàng (NH-06) thay `PaymentBox` tạm bằng `<VietQrBox payment={{ ...order.payment, batchCode: order.batchCode }} />`.

## Đã có (TH-06)
`PaymentWebhookService.ProcessAsync(ProviderPaymentNotification, ct)` → `WebhookResult` — nhận một giao dịch tiền VÀO do trung gian thanh toán báo về, chạy trong **một transaction** có khoá chuỗi audit (hai webhook cùng lúc chạy lần lượt).

**Endpoint `POST /api/webhooks/payment-provider`** (`[AllowAnonymous]`, controller `PaymentWebhookController`):
- Header `X-Signature` = HMAC-SHA256(`Payments:WebhookSecret`, thân request thô) hex chữ thường (`WebhookSignature.Compute/Verify`, so sánh thời gian cố định). Sai/thiếu → 401 `webhook.bad_signature`. Secret dev cố định trong `appsettings.Development.json`; môi trường thật đặt qua biến môi trường `Payments__WebhookSecret`.
- Thân JSON camelCase: `{ "providerTxnId": "BANK-...", "accountNo": "SBX...", "amount": 3000000, "content": "GV0123456789A gop von", "occurredAt": "2026-10-13T10:00:00+07:00" }`. Thiếu trường → 400 `webhook.bad_payload`. `accountNo` không phải tài khoản lô nào → 422 `payment.unknown_account`.
- Luôn trả 200 kèm `WebhookResult(outcome, transactionId, referenceCode, paymentRequestId, purpose, refundInstructionId)`, kể cả khi đã xử lý trước đó, để trung gian không gửi lại mãi.

Luồng xử lý (TL-10 §5), mỗi giao dịch ghi đúng **một** dòng `provider_transaction` (`Direction = In`, `ReferenceCode` = nội dung chuyển khoản cắt 60 ký tự) + audit `provider_transaction/receive` ghi lý do:
| Outcome | Khi nào | Ghi gì |
|---|---|---|
| `Duplicate` | đã có `provider_transaction` cùng `provider_txn_id` (kiểm tra trước, và bắt cả lỗi unique `uq_provider_transaction_provider_txn_id` khi hai webhook chạy sát nhau) | **không ghi gì**, trả lại dòng cũ |
| `Matched` | tách nội dung thành các cụm `[A-Z0-9]+` ≤ 13 ký tự, tìm `payment_request` có `reference_code` trùng (ưu tiên Pending), đúng tài khoản lô, còn `Pending`, chưa quá `expires_at`, đúng số tiền | `match_status = Matched`, `payment_request.status = Paid` + audit `payment_request/paid`, rồi gọi `IPaymentPurposeHandler` theo `purpose` |
| `LatePayment` | tìm được mã nhưng khoản thu đã `Expired`/`Cancelled`/`Paid`, hoặc `expires_at` đã qua (so với giờ máy chủ **và** `occurredAt`) | `Pending` → `Expired` (audit `payment_request/expire`); `RefundService.CreateRefundAsync` tạo `payment_instruction` Refund/Created đúng số tiền nhận, gắn `contribution_id`/`order_id` của khoản thu |
| `Unmatched` | không có mã trong nội dung, mã thuộc tài khoản lô khác, hoặc đúng mã còn hạn nhưng **sai số tiền** (vẫn gắn `payment_request_id` để admin đối soát) | khoản thu giữ nguyên `Pending`; admin xử lý tay ở `GET /api/admin/payments/unmatched` (TH-10) |

**`IPaymentPurposeHandler`** — module chủ của khoản thu cài để nhận tin "đã Paid":
```csharp
public sealed class OrderPaymentHandler(AppDbContext db, IAuditLog audit) : IPaymentPurposeHandler   // ví dụ cho NH-06
{
    public string Purpose => PaymentPurposes.OrderPayment;
    public async Task OnPaidAsync(PaymentRequest request, DateTimeOffset paidAt, CancellationToken ct)
    {
        var order = await db.SalesOrders.SingleAsync(o => o.OrderId == request.OrderId, ct);
        order.Status = "Paid"; order.PaidAt = paidAt; order.UpdatedAt = paidAt;
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("sales_order", order.OrderId, "paid", new { status = "PendingPayment" }, new { status = "Paid" }, paidAt, ct);
    }
}
// FeatureRegistry (nhóm Nhân): services.AddScoped<IPaymentPurposeHandler, OrderPaymentHandler>();
```
Handler chạy **bên trong** transaction của webhook, sau khi `payment_request` đã Paid: không mở transaction riêng, SaveChanges + audit của mình là đủ; ném exception thì rollback cả webhook (trung gian sẽ gửi lại). Chưa có handler cho một `purpose` thì khoản thu vẫn Paid và ghi `LogWarning`. Đã cài: `Features/Funding/ContributionPaymentHandler` (Reserved → Confirmed + `confirmed_at`, audit `contribution/confirm`; không còn Reserved thì chỉ audit `payment_after_close`).

**`RefundService.CreateRefundAsync(batchAccountId, amount, contributionId?, orderId?, note, now, ct)`** — tạo `payment_instruction` loại `Refund`, trạng thái `Created`, tự SaveChanges + audit `payment_instruction/create`; gọi bên trong transaction của module (dùng cho TH-06 trả trễ, NH-07 huỷ đơn đã trả, NH-11 khiếu nại, TH-07 lô huỷ). Admin gửi lệnh đi ở TH-10.

**Giả lập `POST /api/dev/payments/simulate`** (`[Authorize]`, chỉ `Development`, ngoài dev trả 404): body `{ "referenceCode": "GV...", "amount": null }` → tìm khoản thu theo mã, dựng `ProviderPaymentNotification` với `providerTxnId = SIM-yyyyMMddHHmmss-<guid>` và gọi `ProcessAsync` — đi đúng luồng webhook, không đi tắt. Web: nút "Giả lập đã chuyển khoản" (`<SimulatePaymentButton>`, chỉ render khi `import.meta.env.DEV`) ở màn 4 và 5 luồng góp vốn; `usePaymentRequest` hỏi lại 3 giây/lần khi còn Pending.

## Thu tiền vào Lô qua Cổng thanh toán VNPAY (sandbox)
Tiền VÀO tài khoản của Lô (góp vốn, cọc, tiền hàng) đi qua Cổng VNPAY như thật: người trả bấm "Thanh toán qua VNPay", sang trang VNPAY trả bằng thẻ ATM, tài khoản ngân hàng hoặc VNPAY-QR, rồi được đưa về web. Bật khi máy chủ có `Payments:VnPay:TmnCode` và `Payments:VnPay:HashSecret` (đăng ký sandbox tại https://pay.vnpaytest.vn/dev-registration, VNPAY gửi hai giá trị qua email). Chưa cấu hình thì web hiện mã QR thử nghiệm như trước.

| Method | Path | Ai gọi | Ghi chú |
|---|---|---|---|
| GET | `/api/payments/methods` | Web, không cần đăng nhập | `{ vnPay: true }` khi đã cấu hình; `VietQrBox` dựa vào đó để hiện nút VNPay thay mã QR |
| POST | `/api/payments/vnpay/url` | Chủ của yêu cầu thanh toán | `{ referenceCode }` của yêu cầu đang `Pending` → `{ paymentUrl }`. Người khác 403 `payment.not_owner`; đã trả hoặc hết hạn 422 `payment.not_pending`; chưa cấu hình 422 `payment.vnpay_unavailable` |
| GET | `/api/webhooks/vnpay-ipn` | Máy chủ VNPAY | IPN: kiểm chữ ký, ghi nhận, trả `{ "RspCode", "Message" }` đúng chuẩn VNPAY (00 đã ghi, 02 đã ghi từ trước, 01 không thấy đơn, 04 sai số tiền, 97 sai chữ ký, 99 lỗi khác) |
| GET | `/api/payments/vnpay/return` | Trang `/thanh-toan/vnpay` của web | Web gửi nguyên các tham số `vnp_*` VNPAY gắn khi đưa khách về; máy chủ kiểm chữ ký, ghi nhận nếu chưa ghi (`ConfirmOnReturn`), trả kết quả để hiển thị |

- Chữ ký HMAC-SHA512 theo tài liệu PAY 2.1.0 (`VnPay/VnPaySignature`): tham số `vnp_*` sắp theo tên, mã hoá kiểu `urlencode` của PHP. Có test đối chiếu với kết quả tính độc lập.
- `vnp_Amount` là số tiền nguyên đồng nhân 100; `vnp_TxnRef` = mã đối chiếu + 6 chữ số giờ phút giây (VNPAY không cho trùng trong ngày, nên mỗi lần bấm là một mã mới); `vnp_ReturnUrl` = web đang gọi nếu nằm trong danh sách CORS, không thì `Payments:VnPay:ReturnUrl`.
- Kết quả thành công được đưa vào đúng luồng báo có sẵn có (`PaymentWebhookService.ProcessAsync`) với `provider_txn_id` = `VNP` + mã giao dịch của VNPAY: chống ghi trùng, khớp mã đối chiếu, trả trễ thì lập lệnh hoàn. Khách huỷ hoặc thanh toán lỗi thì không ghi gì, khách bấm trả lại được.
- IPN URL phải khai với VNPAY (trang quản trị merchant sandbox): `https://<máy chủ API>/api/webhooks/vnpay-ipn`. Máy dev không nhận được IPN nên dựa vào trang trả về (`ConfirmOnReturn = true`); dữ liệu trả về cũng có chữ ký của VNPAY.
- Đặt khoá ở máy dev bằng user-secrets, không ghi vào repo: `dotnet user-secrets set "Payments:VnPay:TmnCode" "<mã>" --project backend/src/CrabShare.Api` và tương tự với `Payments:VnPay:HashSecret`.
- Test: `VnPaySignatureTests`, `VnPayDatabaseTests`, `Br15/VnPayWithBankTests`.

## Ngân hàng giả lập bên ngoài (tuỳ chọn)
Mặc định cổng thanh toán là `FakePaymentGateway` nằm trong API: mở tài khoản Lô và gửi lệnh chi đều được xác nhận ngay. Đặt `Payments:Provider = MockBank` và `Payments:MockBank:BaseUrl` thì API dùng `Infrastructure/Payments/MockBankPaymentGateway`, nối với dịch vụ chạy riêng `backend/tools/CrabShare.MockBank` (cách chạy: README của project đó). Khi đó:
- Duyệt Lô: tài khoản của Lô do ngân hàng mở (`POST /api/v1/accounts`), không còn là `SBX` + mã lô.
- Ngân hàng giả chỉ lo tiền RA (lệnh chi, hoàn tiền, giải ngân). Tiền VÀO đi qua VNPAY (mục trên); mỗi khoản VNPAY thu được, API báo cho ngân hàng ghi có vào tài khoản của Lô (`POST /api/v1/credits`, không báo ngược lại) để sổ ngân hàng đủ tiền cho các lệnh chi.
- Chỉ khi đặt `Payments:MockBank:RegisterPaymentIntents = true` (mặc định tắt) thì mỗi mã thu tiền mới được đăng ký với ngân hàng để nó tự chuyển khoản rồi báo có về `POST /api/webhooks/payment-provider`; dùng khi cần diễn mà không có VNPAY. Nút "Giả lập đã chuyển khoản" (`/api/dev/payments/simulate`) luôn nhờ ngân hàng chuyển, để sổ hai bên khớp nhau.
- Gửi lệnh chi: lệnh dừng ở `Sent`. Ngân hàng chi xong thì báo về `POST /api/webhooks/payout-result`; `PayoutSendService.ConfirmFromBankAsync` đưa lệnh sang `Succeeded` và ghi một dòng `provider_transaction` chiều `Out`, rồi làm các việc theo sau y như khi sandbox xác nhận ngay (khoản góp `Refunded`, đóng quyết toán và Lô, email). Ngân hàng từ chối thì lệnh về `Failed` và gửi lại được với cùng mã tham chiếu (BR-208).
- Mọi lệnh gửi sang ngân hàng đều ký HMAC bằng `Payments:WebhookSecret`; số tiền là số nguyên đồng.
- `MockBankAccountSyncJob` mỗi phút báo cho ngân hàng các Lô đã có từ trước kèm số dư theo đối soát (tắt bằng `Payments:MockBank:SyncAccounts = false`).

**Endpoint `POST /api/webhooks/payout-result`** (`[AllowAnonymous]`, chữ ký `X-Signature` như webhook báo có). Chỉ có khi `Payments:Provider = MockBank`; với cổng mặc định trong API endpoint trả 404, vì không có bên nào báo kết quả về. Thân JSON: `{ "providerTxnId": "MBO-...", "reference": "CHI00000012", "accountNo": "MB...", "amount": 3000000, "status": "Succeeded" | "Failed", "error": null, "occurredAt": "...", "attempt": 1764558000123 }`. Luôn trả 200 kèm `PayoutWebhookResult(outcome, instructionId, instructionStatus, transactionId)`:
| Outcome | Khi nào | Ghi gì |
|---|---|---|
| `Confirmed` | `Succeeded` cho lệnh đang `Sent` (hoặc `Failed`/`Created` do lần gửi bị đứt giữa chừng) | lệnh `Succeeded`, một giao dịch `Out`, audit `payment_instruction/provider_confirm` |
| `Rejected` | `Failed` cho lệnh đang `Sent`, đúng lần gửi hiện tại (`attempt` = `sent_at` dạng mili giây) | lệnh `Failed`, audit `payment_instruction/provider_reject` kèm lý do |
| `Duplicate` | đã có `provider_transaction` cùng `provider_txn_id` | không ghi gì |
| `Ignored` | lệnh không còn chờ kết quả này (đã chi xong, hoặc kết quả từ chối của lần gửi cũ) | không ghi gì |

Sai chữ ký → 401 `webhook.bad_signature`; thiếu trường hoặc số tiền không nguyên → 400 `webhook.bad_payload`; mã tham chiếu lạ → 422 `payout.unknown_reference`; sai tài khoản hoặc sai số tiền → 422 `payout.mismatch`. Test: `PayoutWebhookDatabaseTests`, `MockBankPaymentGatewayTests`, `Br15/MockBankEndToEndTests`.

## Endpoint
| Method | Path | Ai gọi | Ghi chú |
|---|---|---|---|
| GET | `/api/payment-requests/{id}` | Chủ nghĩa vụ (người góp, người mua, người bao tiêu) | **Đã làm (TH-05).** Trạng thái + mã QR khi còn chờ; web hỏi lại 3 giây/lần để biết tiền đã về. Người khác → 403 `payment.not_owner` |
| POST | `/api/contributions/{id}/payment-requests` | Investor | **Đã làm (TH-05)**, ở `Features/Funding` |
| POST | `/api/webhooks/payment-provider` | Trung gian thanh toán | **Đã làm (TH-06).** Chữ ký HMAC `X-Signature`; **idempotent** theo `provider_txn_id`; khớp `reference_code` → `payment_request.Paid` → `IPaymentPurposeHandler` (contribution `Confirmed`; đơn `Paid` và cọc `Held` do NH-06/NH-14 cài); trả trễ → `LatePayment` + lệnh hoàn |
| POST | `/api/webhooks/payout-result` | Trung gian thanh toán | Kết quả một lệnh chi đã gửi; chữ ký HMAC `X-Signature`; **idempotent** theo `provider_txn_id`. Chỉ có khi nối ngân hàng giả lập bên ngoài (mục trên), còn lại trả 404 |
| POST | `/api/dev/payments/simulate` | Chỉ môi trường Development | **Đã làm (TH-06).** Giả lập "khách đã chuyển khoản" để demo (gọi lại đúng luồng webhook) |
| GET | `/api/operator/tranches` | OperatorMember | **Đã làm (TH-10).** Các đợt của lô thuộc hộ nuôi tôi + `canRequest`, `blockedReason` (vì sao chưa xin được), trạng thái lệnh chi |
| POST | `/api/batches/{code}/tranches/{no}/request` | Operator Owner | **Đã làm (TH-10).** UC18: xin giải ngân đợt `no` (`Planned`/`NeedsExplanation` → `Requested`). Điều kiện mốc (TL-03 §6.2, `DisbursementService.GateAsync`): đợt trước đã `Released`; đã tới `planned_date`; **đợt 1** lô đã chốt đủ vốn + mọi hợp đồng đủ chữ ký (`FundingReadiness`); **đợt 2+** đã thả giống, có bằng chứng `Accepted`/`Watch` kể từ đợt trước, không còn bằng chứng `Flagged`; **đợt 3+** thêm `expected_harvest_date`. Chưa đạt → 422 `tranche.not_eligible` kèm lý do; Staff → 403 `tranche.owner_only`. Audit `disbursement_tranche/request` |
| GET | `/api/admin/tranches?status=&q=&page=` | PlatformAdmin | **Đã làm (TH-10).** Mặc định các đợt `Requested`, `NeedsExplanation` và mốc giữa vụ chờ kết luận; theo trang, kèm số và tiền chờ duyệt |
| POST | `/api/admin/tranches/{id}/release` | PlatformAdmin | **Đã làm (TH-10).** Kiểm tra lại điều kiện mốc → `Released` + `payment_instruction` `Disbursement`/`Created` tới tài khoản nhận tiền `Active` của hộ nuôi (không có → 422 `payment.no_payout_account`) |
| POST | `/api/admin/tranches/{id}/need-explanation` · `/block` | PlatformAdmin | **Đã làm (TH-10).** Body `{ reason }` (5–300 ký tự). Giải trình: `Requested` → `NeedsExplanation`, hạn 72 giờ, người nuôi xin lại sau khi bổ sung (TL-03 §6.4). Dừng chi: `Requested`/`NeedsExplanation` → `Blocked`. Audit kèm lý do |
| POST | `/api/admin/tranches/{id}/conclude` | PlatformAdmin | Kết luận mốc giữa vụ bị vướng (form `Accepted`, `Reason`, `File`): đủ căn cứ → `Requested`, không đạt → `Stopped`. Xem mục cuối trang |
| GET | `/api/admin/tranches/{id}/conclusions/{auditId}/file` | PlatformAdmin | Tệp chứng cứ của một lần kết luận; không thành bằng chứng của Lô |
| GET | `/api/admin/payments/unmatched?q=&matchStatus=&from=&to=&page=` | PlatformAdmin | **Đã làm (TH-10).** Giao dịch tiền vào `Unmatched` / `LatePayment` theo trang, kèm khoản thu gần khớp |
| GET | `/api/admin/payment-instructions?type=&status=&batchCode=&settlementId=&from=&to=&q=&page=` | PlatformAdmin | **Đã làm (TH-07).** UC40 đối soát chi trả: lệnh chi mới nhất trước, theo trang, kèm lô, người nhận (nhà đầu tư / người nhận đơn / hộ nuôi), số đợt giải ngân, ghi chú (`PaymentInstructionQueryService`) |
| POST | `/api/admin/payment-instructions/{id}/send` | PlatformAdmin | **Đã làm (TH-10).** Lệnh `Created`/`Failed` → `IPaymentGateway.SendPayoutAsync` (mã tham chiếu `CHI{id:8}`). Sandbox chấp nhận → `Succeeded` + một dòng `provider_transaction` chiều `Out` (`Matched`, gắn `instruction_id`); từ chối → `Failed`, gửi lại được; đã gửi → 409. Người nhận: tài khoản trên lệnh; hoàn vốn góp → tài khoản nhận tiền của nhà đầu tư, chưa có thì trả về tài khoản đã chuyển. Hoàn 100% vốn của lô `Cancelled` thành công → khoản góp `Refunded` + `refunded_at`. Lệnh hoàn của đơn hàng chỉ đổi trạng thái lệnh, không sửa đơn (module Orders). Audit `payment_instruction/send` |

## Quy tắc phải giữ
- Webhook gửi lặp lại **không** được ghi trùng (NFR Integrity) — kiểm tra `provider_txn_id` trước khi ghi, và dựa vào unique `uq_provider_transaction_provider_txn_id` cho trường hợp hai webhook chạy sát nhau: bắt lỗi unique coi như đã xử lý, trả `Duplicate`.
- Tiền đến sau khi yêu cầu đã hết hạn → `LatePayment` → tạo lệnh hoàn tiền (`RefundService`).
- Mọi lệnh chi ghi `audit_log`.

## Màn hình
- Web: `admin/AdminFinance.tsx` — tab Gọi vốn (`AdminFundingPanel`, TH-07), Giải ngân (`AdminTranchesPanel`, TH-10), Lệnh chi (`AdminInstructionsPanel` + nút Gửi lệnh), Đối soát (`AdminUnmatchedPanel`), Hợp đồng (TH-09); tab Quyết toán còn dữ liệu mẫu.
- Người nuôi xin giải ngân ở trang riêng `operator/OperatorDisbursements.tsx` (`/operator/disbursements`, menu "Xin giải ngân"), không sửa trang chi tiết lô của module Batches.
- Test `DisbursementDatabaseTests`: xin → duyệt → gửi → `Succeeded` + giao dịch Out; Staff không xin được; đợt 2 cần thả giống + bằng chứng; giải trình rồi dừng chi; danh sách không khớp; hoàn vốn lô huỷ → `Refunded`.

## Tài liệu
TL-02 Mô hình giữ tiền · TL-03 Cơ chế giải ngân theo mốc · TL-10 Đối soát giao dịch và chống trùng lặp · TL-07 Nghĩa vụ thuế.

## Mốc giữa vụ của Lô P có lưu nuôi (V112)
- **Mốc thời gian:** T0 = lượt thả hợp lệ đầu; Tmid = T0 + `CycleDays` × 12 giờ. Nhật ký `Manual` phải đủ từ ngày của T0 tới **trước** ngày của Tmid (giờ Việt Nam).
- **Ảnh hộp:** trong 168 giờ trước lần gửi hợp lệ đầu tiên, sau lúc cua vào hộp. Ảnh có giờ chụp sau lúc gửi không tính.
- **Hồ sơ:** mỗi lần gửi hoặc gửi lại ghi một phiên bản vào `tranche_dossier` (ID nhật ký theo ngày, hộp – cua – ảnh, biên bản thăm trại). Gửi lại giữ `first_submitted_at`. Duyệt đọc đúng bộ này (`DisbursementService.MidCycle.cs`); ảnh bị bác sau khi gửi vẫn chặn, chỉ ảnh gửi thay đúng ảnh đó (`ParentEvidenceId`) và chụp khi con cua còn trong hộp mới bù được. Công nợ quá hạn, chết hàng loạt, ảnh gắn cờ, biên bản bất thường và biểu quyết vẫn xét theo lúc duyệt.
- **Yêu cầu gửi trước V112:** dựng lại theo giờ `request` trong audit, ghi `source = Reconstructed`. Cua đã rời hết hộp mà chưa có hồ sơ → `tranche.dossier_reconciliation`, Admin đối soát.
- **Kết luận của Admin** (`DisbursementService.Conclusion.cs`): chỉ cho mốc không còn ai khác gỡ được — bị `Blocked`, quá hạn giải trình, hồ sơ vướng (ảnh bị bác, thiếu nhật ký, không dựng được), chưa gửi mà Lô đã thu hoạch, lệnh bị giữ vì ảnh mốc 1 bị bác, lệnh thất bại sau khi Lô dừng nuôi. Trường `conclusion` của đợt cho biết đang vướng gì.
  - Đủ căn cứ: ghi vào hồ sơ (`Conclusion`) đúng những mục đã xét rồi trả về `Requested`; vẫn phải duyệt chi như thường. Còn chỗ vướng thì bắt buộc kèm tệp. Công nợ, ảnh gắn cờ, biên bản thăm trại, chết hàng loạt và biểu quyết không được miễn. Mốc chưa từng gửi được xét tại lúc bắt đầu thu hoạch.
  - Không đạt: `Stopped`, lệnh chưa đi hoặc đã thất bại bị huỷ. Không mở lại được.
  - Không có nhánh nào tự duyệt hay tự dừng khi hết hạn.
- **Quyết toán:** `MidCycleObligation.CheckAsync` là chỗ duy nhất trả lời mốc đã xong chưa (chi thành công đúng số, hoặc đã `Stopped`, và không còn lệnh chưa rõ kết quả). Lô bị loại hoặc mất hết cua ở đầu ra vẫn phải có kết luận mốc này; chỉ thanh lý sớm và chết hết mới tự dừng mốc. Phần chưa chi của mốc `Stopped` ở lại Lô, không về hộ nuôi qua `UndisbursedCost`; bảng tính trước đó phải tính lại (`settlement.midcycle_changed`).
- **Ngân hàng báo thành công muộn** cho lệnh đã huỷ: ghi `Succeeded` đúng một lần, mốc vẫn `Stopped`, quyết toán tính là đã chi.

