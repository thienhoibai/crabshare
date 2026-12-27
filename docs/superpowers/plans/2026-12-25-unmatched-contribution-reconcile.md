# Kế hoạch: ghép hoặc hoàn tiền góp chuyển sai nội dung

**Spec:** `docs/superpowers/specs/2026-12-25-unmatched-contribution-reconcile-design.md`
**Cách chạy:** hai việc song song trong cùng worktree, mỗi việc chỉ sửa thư mục của mình. Không commit, không push.

## Ràng buộc chung
- Giao diện và tin nhắn không hiện mã Lô dài hay mã nội bộ: dùng tên, số tiền, ngày. Tiền là số nguyên đồng.
- Không tạo migration. Không sửa mẫu hợp đồng.
- Không chạy cả bộ Playwright; chỉ spec liên quan.

## API (hai việc cùng theo, không đổi tên)
Gốc: `/api/admin/payments/unmatched/{id}`, quyền Admin như các endpoint cạnh nó.

| Method | Path | Body | Trả về |
|---|---|---|---|
| GET | `/contributions` | | `MatchContributionOption[]` |
| POST | `/match-contribution` | `MatchContributionRequest { contributionId, note }` | `MatchedContributionResponse` |
| POST | `/refund` | `RefundTransactionRequest { note }` | `RefundedTransactionResponse` |

```csharp
public sealed record MatchContributionOption(long ContributionId, string InvestorName, long Amount, DateTimeOffset ReservedAt, DateTimeOffset ExpiresAt);
public sealed record MatchedContributionResponse(string InvestorName, long Amount, bool Confirmed); // Confirmed: khoản góp đã đủ tiền và đủ chữ ký
public sealed record RefundedTransactionResponse(long InstructionId, long Amount);
```
`note`: bắt buộc, 5–300 ký tự, cắt khoảng trắng hai đầu.

| Mã lỗi | HTTP | Khi nào |
|---|---|---|
| `payment.transaction_not_matchable` | 409 | giao dịch không còn `Unmatched` hoặc đã phân bổ |
| `payment.contribution_not_matchable` | 422 | khoản góp không có, thuộc Lô khác, đã trả, chưa có yêu cầu thanh toán |
| `payment.contribution_expired` | 422 | hết giữ chỗ hoặc yêu cầu thanh toán hết hạn |
| `payment.contribution_wrong_amount` | 422 | số tiền khác yêu cầu thanh toán |

## Việc 1: backend
**Sửa:** `Features/Payments/PaymentWebhookService.cs`, `IncomingReconciliationService.cs`, `AdminPaymentsController.cs`, `README.md`.
**Test mới:** `backend/tests/CrabShare.Api.Tests/UnmatchedContributionDatabaseTests.cs`, dùng `SignFirstFixture`; thêm phần quyết toán vào `Br15/SettlementV15Tests.cs`.

- [ ] Tách nhánh `Matched` của `ProcessInsideTransactionAsync` thành hàm `internal` trong chính `PaymentWebhookService` (test hiện có tạo lớp này bằng `ActivatorUtilities` kèm notifier, nên không chuyển notifier sang lớp khác), và tách phần gửi tin sau khi lưu thành hàm `internal` thứ hai. Webhook và việc ghép tay cùng gọi hai hàm này; hành vi webhook không đổi.
- [ ] Ghép: khoá audit, nạp giao dịch, kiểm khoản góp theo bảng lỗi, gọi hàm chung, ghi audit `provider_transaction/match_to_contribution` kèm căn cứ. Gửi tin sau khi transaction đã lưu, không theo `ct` của người gọi ở tin cho người nuôi (như webhook).
- [ ] Hoàn: khoá audit, `CreateRefundAsync` với `ContributionId`/`OrderId` của khoản thu đã gắn (nếu có), `match_status = LatePayment`, một `PaymentApplication` loại `Refund` trỏ tới lệnh hoàn, audit `provider_transaction/refund` kèm lý do. Tài khoản Lô phải `Open`; không xét bảng quyết toán đã duyệt.
- [ ] Test: ghép đúng ở Lô mới (khoản thu `Paid`, `PaidAt`, người nuôi có đúng một tin chờ ký, nhà đầu tư có tin, người nuôi ký xong thì `Confirmed`); ghép ở Lô cũ đã đủ chữ ký thì `Confirmed` ngay; sai số tiền; hết hạn; khoản của Lô khác; hai người cùng số tiền thì chỉ người được chọn đổi; hoàn rồi gửi lệnh về tài khoản gốc, không đổi khoản góp nào; hai Admin cùng ghép, cùng hoàn, và một ghép một hoàn; người không phải Admin nhận 403; Lô bị chặn vì `money_matched` thì hoàn xong quyết toán duyệt được.

## Việc 2: web
**Sửa:** `web/src/features/admin/finance/UnmatchedTab.tsx`, `InstructionsTab.tsx` (chỉ khi lệnh hoàn không có người nhận hiện trống), kiểu trong `web/src/shared/api/api.gen.ts` (sẽ sinh lại sau), `web/tests/admin-settlements.spec.ts`.

- [ ] Mỗi dòng `Unmatched` có hai nút: **Ghép tiền** và **Hoàn tiền**. Dòng `LatePayment` không có nút.
- [ ] Hộp Ghép gộp khoản góp và đơn bán trong một ô chọn. Khoản góp hiện tên, số tiền, giờ giữ chỗ tới khi nào, kèm ô bắt buộc "Căn cứ ghép". Không có gì để ghép thì nói rõ và chỉ sang Hoàn tiền.
- [ ] Hộp Hoàn nói rõ tiền về đúng tài khoản đã chuyển, theo mã giao dịch ngân hàng; ô bắt buộc "Lý do hoàn".
- [ ] Test Playwright: ghép khoản góp, hoàn tiền, và luồng ghép đơn cũ vẫn chạy.

## Dễ sai
1. Khoản góp hết hạn giữa lúc mở hộp và lúc bấm: báo hết hạn, giao dịch vẫn `Unmatched` để hoàn.
2. Nhà đầu tư chuyển lại đúng mã trong lúc Admin ghép khoản cũ: một khoản được ghi, khoản kia hoàn, không ghi trả hai lần.
3. Giao dịch đã gắn khoản thu của đơn hàng (sai số tiền) khi hoàn thì lệnh hoàn vẫn mang đơn đó.
4. Căn cứ dài và mã giao dịch dài: ghi chú lệnh cắt ở 200 ký tự vẫn phải còn mã giao dịch.
5. Tiền về Lô đã đóng quyết toán vẫn hoàn được.
