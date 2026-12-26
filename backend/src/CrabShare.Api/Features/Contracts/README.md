# Contracts — Hợp đồng góp vốn

**Người làm:** Thiện · **Use case:** UC14 Sign Investment Contract · UC15 Upload Offline-Signed Contract

## Bảng
| Bảng | Cột / trạng thái cần nhớ |
|---|---|
| `contract_record` (`record_type = Template`, V048) | mẫu đang `Active`: từ V124 là `CT-2026-10` (24 điều, 4 phụ lục, nội dung `database/reference/contract-template-CT-2026-10.md`); các mẫu trước chuyển `Retired`, hợp đồng cũ vẫn đọc được mẫu của mình |
| `investment_contract` | một hợp đồng cho một `contribution` (unique) · `status`: `Draft` → `OperatorSigned` hoặc `InvestorSigned` (V075) → `FullySigned`; `Void` · `signing_method`: `DigitalSignature`, `OfflineUpload` · `draft_hash`, `final_hash`, `final_file_uri` |
| `contract_signature` | Lô cũ: bên nào ký trước cũng được; Lô mới (có `funding_policy_version`): nhà đầu tư ký trước, người nuôi ký khi tiền đã về. `signing_order` là ô ký (`Operator` = 1, `Investor` = 2), thứ tự ký thật xem `signed_at` · `signed_hash` = mã băm file sau chữ ký đó, file hiện hành là chữ ký mới nhất |

## Đã làm (TH-08)
| Method | Path | Ai gọi | Ghi chú |
|---|---|---|---|
| POST | `/api/contributions/{id}/contract` | Investor (chủ khoản góp) | Lập hợp đồng từ mẫu `Active` mới nhất: điền `{{placeholder}}`, dựng PDF, lưu file, `draft_hash` = SHA-256 → 201 `Draft`. Đã có thì trả đúng hợp đồng đó (200). Khoản góp phải `Reserved` còn hạn hoặc `Confirmed` (422 `contract.contribution_inactive`), lô `Funding` (422 `contract.batch_not_funding`). Người khác → 403 `contribution.not_owner`. Audit `investment_contract/create` |
| GET | `/api/contracts/{id}` | Nhà đầu tư của khoản góp, thành viên hộ nuôi của lô, admin | Thông tin + chữ ký + `currentHash`, `nextSigner`, `canSign`, `operatorSignDueAt`, `canWithdraw` (nhà đầu tư rút lại được khoản đã trả tiền), `legalNotice`. Người ngoài → 404 |
| GET | `/api/contracts/{id}/file` | như trên | PDF hiện hành (bản cuối khi đã đủ chữ ký); **băm lại trước khi trả**, lệch → 500 `contract.file_tampered` |
| POST | `/api/contracts/{id}/sign` | Chủ hộ nuôi (Owner) và nhà đầu tư (thứ tự theo loại Lô) | Ký trên đúng file hiện hành qua `IDigitalSigningService` (bản giả Viettel nối chữ ký vào cuối file → mã băm mới, phần đã ký trước giữ nguyên byte). Một bên ký → `OperatorSigned` hoặc `InvestorSigned`, bên kia ký tiếp trên file đó; sau khi commit email báo bên kia (`NotifyContractSignedAsync`). Nhân viên (Staff) → 403 `contract.owner_only`; ký lại → 409 `contract.already_signed`; hợp đồng `Void` → 422 `contract.void`; Lô mới, người nuôi ký khi tiền chưa về → 422 `contract.payment_pending`. Đủ hai chữ ký → `FullySigned` + `final_hash`, `final_file_uri`, `fully_signed_at`. Audit `investment_contract/sign` |
| GET | `/api/operator/contracts` | OperatorMember | Hợp đồng các lô của hộ nuôi tôi, việc của tôi đứng trước: chờ tôi ký (nhà đầu tư đã ký, rồi chưa ai ký), chờ bên kia, đủ chữ ký, đã huỷ; cùng bậc thì mới nhất trước. Lô cũ: bản chưa ai ký là việc của tôi. Lô mới: chỉ bản nhà đầu tư đã ký và tiền đã về là việc của tôi; bản còn chờ nhà đầu tư ký hoặc chuyển tiền đứng ở bậc chờ bên kia |
| GET | `/api/operator/contracts/paged`, `/api/me/contracts/paged` | OperatorMember · Investor | Bản phân trang cho web: `group` (`AwaitingMe`, `AwaitingOther`, `Done`), `q`, `page`, `pageSize`; kèm số đếm `awaitingMe`, `awaitingOther` và theo trạng thái trên cả danh sách. Thứ tự như dòng trên, tính theo người xem |

Cách làm:
- `ContractGroups` là quy tắc duy nhất cho nhóm, số đếm và thứ tự của danh sách. Mỗi dòng của mọi danh sách (phân trang hay không) có `group` tính cho người đang xem; danh sách của Admin là `null`. Web và mobile đọc `group`, không tự suy lại từ trạng thái. Lô cũ: bản chưa ai ký chờ cả hai Bên, một Bên đã ký thì chờ Bên kia. Lô mới: nhà đầu tư có việc cho tới khi ký **và** trả xong; người nuôi chỉ có việc khi nhà đầu tư đã ký và tiền đã về, trước đó là `AwaitingOther`; hết giờ giữ chỗ mà job chưa huỷ hợp đồng thì là `AwaitingOther` với cả hai Bên. Bản ký tay đang chờ Admin đối chiếu: Lô mới là `AwaitingOther` với cả hai Bên, Lô cũ chỉ Bên đã ký số thấy ở `AwaitingOther`, Bên còn lại không thuộc nhóm nào; `awaitingPayment` luôn là `false`.
- `ContractTemplateDocuments` đọc mẫu từ `Reference/` và so SHA-256 với `content_hash` (mẫu bị sửa → 500 `contract.template_unavailable`).
- `ContractPdfRenderer` dựng PDF bằng **SkiaSharp có sẵn** (không thêm thư viện), font Plus Jakarta Sans (OFL, đủ dấu tiếng Việt) lấy từ `web/public/assets/fonts`, copy vào `Reference/Fonts`. Trang đầu có khung **"BẢN DEMO — MẪU HỢP ĐỒNG CHƯA ĐƯỢC RÀ SOÁT PHÁP LÝ"**; chân trang có số hợp đồng, mẫu, số trang. Văn bản hợp đồng không in mã băm (mã băm chỉ dùng bên trong để kiểm file).
- Mẫu được chọn theo ngày lập hợp đồng, nên Lô cũ còn gọi vốn cũng dùng CT-2026-10. Điều khoản khác nhau theo loại Lô là chỗ điền: `batch.signing_order`, `batch.signing_sequence`, `batch.max_contribution`, `batch.remainder_rule`. Bản nháp của Lô chưa duyệt (`Draft`, `PendingApproval`, `NeedsRevision`, `Rejected`) in điều khoản Lô mới, mức góp tính bằng `FundingPolicy.Limits`; chưa tính được thì để chấm.
- Cú pháp mẫu (CT-2026-03): `^^` / `^` / `^>` căn giữa đậm / căn giữa / căn phải, `#` tiêu đề, `##` điều, `###` mục, `1.` và `a)` danh sách (dòng tiếp theo thụt 3 dấu cách), `**đậm**`, `>>` công thức trong khung xám, `>` ghi chú nhỏ, bảng Markdown (độ rộng cột theo số dấu `-`, `:` ở cuối là căn phải), `---` sang trang, `[[chu_ky]]` hai ô chữ ký. Mẫu có `[[chu_ky]]` thì bỏ dòng số hợp đồng cũ ở đầu.
- `ContractFileStore` lưu từng phiên bản tại `contracts/{số hợp đồng}/{sha256}.pdf` dưới `Storage:RootPath` (Azure: `/home/data/storage`). Tên file là mã băm nên không cần cột mới. Hợp đồng dùng kho riêng do ContractFileStore quản lý.
- Số hợp đồng `HD{yyyyMMdd}-{contribution_id:6}`. Trường điền thêm cho CT-2026-03: điều khoản Lô (`batch.*`: Chi phí chuẩn mỗi con, vốn mục tiêu, giá sàn, bên cam kết thu mua…), tham số nền tảng lúc mở gọi vốn (`param.*`), số tiền bằng chữ (`contribution.amount_words`, `VndWords`), tài khoản nhận tiền che số (`operator.payout_account`, `investor.payout_account`) và bốn bảng phụ lục (`annex.cost_rows`, `milestone_rows`, `tier_rows`, `offer_rows`). Trường thiếu dữ liệu in "—", không in số 0.
- V072 bổ sung điều khoản BR v1.5 cho hai Lô mẫu đang gọi vốn CS-2610-02, CS-2610-03 và xoá các đợt giải ngân Planned tạo sẵn (đóng gọi vốn tạo lại theo mốc, tránh trùng `ux_tranche_no`). Seed chạy lại đúng file đó qua `DemoFundingTerms`.
- `ContractVoiding.VoidUnsignedAsync`: hợp đồng chưa đủ chữ ký → `Void` khi giữ chỗ hết hạn (job TH-07), nhà đầu tư huỷ giữ chỗ, hoặc lô huỷ vì thiếu vốn. Bản `FullySigned` giữ nguyên làm hồ sơ.
- Thả giống cần mọi khoản `Confirmed` có hợp đồng `FullySigned` (`Batches/FundingReadiness`).
- Hợp đồng do seeder tạo (lô demo) chỉ có dòng trong CSDL, không có file PDF: mở file của chúng báo `contract.file_missing`.
- Test `ContractDatabaseTests`: ký đúng/sai thứ tự, Staff không ký được, mã băm từng phiên bản, file cuối = file nháp + các chữ ký nối sau, người ngoài 404, giữ chỗ hết hạn → `Void`, font đủ dấu.

## Đã làm (TH-09)
| Method | Path | Ai gọi | Ghi chú |
|---|---|---|---|
| POST | `/api/contracts/{id}/offline-upload` | PlatformAdmin | UC15 (TL-19 §3.3, đường dự phòng): multipart `file` (PDF bắt đầu bằng `%PDF-`, ≤ 10 MB) + `confirmedBothSigned=true` (admin xác nhận đã đối chiếu đủ chữ ký hai bên — hệ thống không kiểm tra chữ ký tay). Lưu nguyên byte, băm SHA-256 ngay → `FullySigned`, `signing_method = OfflineUpload`, `final_hash`, `final_file_uri`. Lỗi: 422 `contract.confirm_signatures`, `contract.file_type`, `contract.file_size`, `contract.void`, `contract.contribution_inactive`; 409 `contract.already_signed` (đã đủ chữ ký thì phải lập phiên bản mới). Audit `investment_contract/offline_upload` (mã băm, kích thước, người tải, mã băm bản trước) |
| GET | `/api/me/contracts` | Investor | Tab Hợp đồng: **chỉ** hợp đồng của các khoản góp của tôi |
| GET | `/api/admin/batches/{code}/contracts` | PlatformAdmin | Kho hợp đồng của một lô |

Test `ContractDatabaseTests.Admin_uploads_offline_signed_scan_and_investor_sees_only_own_contracts`.

## CT-2026-09 (V122)
- Bên B in thêm địa chỉ liên hệ (địa điểm mặc định trong sổ địa chỉ của nhà đầu tư), điện thoại, 4 số cuối giấy tờ trong hồ sơ đối tác. Chưa khai địa chỉ thì bước Số tiền góp nhắc trước khi giữ chỗ.
- Phụ lục 3 trong PDF để trống vì lúc ký chưa đóng gọi vốn. Lô mở rồi thì `ContractResponse.capitalConfirmation` trả số liệu và `ContractViewer` hiện bảng; file đã ký không đổi.
- Căn cứ pháp lý và bản Word để trình bày: `docs/reference/can-cu-hop-dong.md`.

## Quy tắc phải giữ
- Lô cũ: bên nào ký trước cũng được. Lô mới: nhà đầu tư ký số trước (hoặc bản giấy đủ chữ ký đã được Admin nhận) rồi mới lấy được mã thanh toán; tiền về rồi người nuôi mới ký số, hạn `min(tiền về + 24 giờ, hạn gọi vốn)`, quá 24 giờ thì nhà đầu tư rút lại được (xem README Funding). Một bên không ký hai lần (409 `contract.already_signed`, index `ux_signature_role`).
- `FullySigned` bắt buộc có `final_hash` và `fully_signed_at` (CHECK).
- File mẫu trong `database/reference/` phải giữ **xuống dòng LF** (đã cấu hình `.gitattributes`) để hash không đổi.
- Mẫu hợp đồng **chưa được rà soát pháp lý** — ghi rõ trên PDF và giao diện bản demo (`legalNotice`).

## Màn hình
- Web: `operator/OperatorContract.tsx` (danh sách + xem PDF + ký, menu "Hợp đồng góp vốn"), màn 3 "Ký hợp đồng" trong `investor/funding/ContributePage.tsx`; dùng chung `shared/contracts/` (`ContractViewer`, `contractsApi`). Lô cũ: màn 3 không chặn chuyển tiền. Lô mới: phải ký ở màn 3 rồi mới sang chuyển khoản.
- TH-09: tab **Hợp đồng** trong cổng nhà đầu tư (`/nha-dau-tu/hop-dong`, `investor/contracts/InvestorContracts.tsx`: danh sách + xem + ký tiếp); admin xem / tải / tải bản ký tay ở tab **Hợp đồng** của AdminFinance (`admin/AdminBatchContracts.tsx`, chọn mã lô).

## Tài liệu
TL-19 Hiệu lực hợp đồng · TL-16 Đơn vị góp vốn và cách ghi quyền lợi · TL-18 Sở hữu đàn cua và uỷ quyền nuôi giữ.
