# Prompt cho cuộc trò chuyện mới (chép từ dòng dưới)

Xoá triệt để ba phần sau khỏi code CrabShare: vai trò **Evidence reviewer**, chức năng **đánh giá đơn (rating)** và vai trò **Farm staff** (nhân viên trại). Trả lời bằng tiếng Việt, ngắn gọn.

## Bối cảnh
- Repo: `D:\crabshare` (GitHub `thienhoibai/crabshare`), .NET 10 + EF Core + DbUp + SQL Server, React 19 (`web/`), Flutter (`mobile/`).
- Đọc trước: `D:\crabshare\CLAUDE.md`, skill `ai-memory`, `.ai-memory/MEMORY.md`, `handoff.md`, `decisions.md`.
- Tài liệu (Report 1–7) đã sửa xong ở một cuộc trò chuyện khác, theo hướng ba phần này không còn. Code phải khớp với tài liệu, xem mục "Kết quả tài liệu đang ghi".
- Số dòng dưới đây lấy từ `origin/develop` commit `4852fde3` (26/12/2026). Kiểm lại trước khi dựa vào.

## Cách làm việc
1. `git fetch`, tạo worktree mới `D:\crabshare-remove-roles`, nhánh `refactor/remove-reviewer-rating-staff` từ `origin/develop` mới nhất. Không sửa trong `D:\crabshare` hay worktree khác.
2. Rà lại toàn bộ (cả tiếng Việt: "Thẩm định bằng chứng", "Kiểm định viên", "nhân viên trại", "nhân viên hộ nuôi", "đánh giá", "sao"), rồi gửi tôi danh sách tệp và cách xử lý từng nhóm **trước khi sửa**.
3. Không commit, push hay mở PR khi tôi chưa yêu cầu. Không ghi tên công cụ AI trong commit. Không đụng database `CrabShareDev`; test dùng database riêng.
4. Không sửa migration cũ. Thêm **một** migration mới. V125 (`D:\crabshare-overweight`) và V126 (`D:\crabshare-delivery`) đã có nhánh khác dùng, nên dự kiến là V127; kiểm lại số trước khi tạo. Không tạo bảng mới.

## 1. Evidence reviewer → Platform administrator làm thay
Quyền xét ảnh bị gắn cờ (UC47, BR-139, BR-140) chuyển sang `PlatformAdmin`. Trang `/admin/evidence` và API `/api/review/evidence` vẫn giữ, chỉ đổi người được dùng.
- Backend: `Common/Auth/Roles.cs`, `Common/Auth/AuthSetup.cs:75` (policy `Reviewer`), `Features/Accounts/AdminAccountDtos.cs:8`, `Features/Auth/AuthService.cs:150-172` và `AuthDtos.cs` (`ReviewerProfileSummary`; chuyển số liệu xét ảnh vào hồ sơ Admin nếu trang hồ sơ còn dùng), `Features/Evidence/EvidenceReviewController.cs`, `EvidenceReviewService.cs:115-120`, `Infrastructure/Persistence/Entities/AppUserRole.cs`, hai seeder `DevDataSeeder.cs:93`, `DemoAccountsSeeder.cs` (reviewer@, reviewer2@).
- **Chú ý kiểm cua từ xa:** `Features/Sourcing/SourcingService.RemoteIntake.cs:940-975` đang cho Reviewer duyệt thay QC. Tài liệu (BR-245) ghi chỉ QC được phân công duyệt. Bỏ đường của Reviewer, **không** tự trao quyền này cho Admin. Nếu bỏ xong mà phiếu quá hạn bị kẹt khi QC không trả lời, báo tôi.
- Giữ luật chặn xung đột: người đã góp vốn vào Lô không được xét ảnh của Lô đó (403 `evidence.reviewer_conflict`). Đổi câu chữ lỗi còn nhắc "kiểm định viên"; nếu đổi mã lỗi thì liệt kê.
- Tài liệu ghi "tài khoản Platform administrator không được góp vốn". Kiểm code có chặn thật không; nếu không thì báo, đừng tự thêm.
- Giữ dữ liệu lịch sử: cột `reviewer_id` và các kết luận cũ là "ai đã xét", không phải vai trò, nên không xoá.
- Web: `shared/auth/authStore.ts:5,269,295`, `shared/ui/console/nav.ts:50,120,130`, `shared/ui/AccountAvatarMenu.tsx`, `features/admin/routesB.tsx:32-33`, `AdminProfilePage.tsx`, `adminPartA.tsx:89,98`, `accounts/ProfileShared.tsx`, `auth/demoAccounts.ts:18`, `features/admin/quality/Evidence*.tsx`. Mobile: `core/auth/session.dart:12`. Khác: `tools/acceptance/server_acceptance.py:101-122`.

## 2. Rating → xoá hết
- Backend: `ClaimService.RateAsync` (314-335), `DeliveryControllers.cs:197`, `DeliveryDtos.cs:171-177`, `AppDbContext.Delivery.cs:14,25`, `DeliveryEntities.Custom.cs:184`, `PublicFarmProfileService.cs` (`PublishRatings`, `RatingAverage`, `RatingCount`), `DemoFarmsSeeder.cs:110`.
- Web: `customer/OrderClaims.tsx` (khối `OrderRating`), `customer/customerData.ts:181-185`, và **trang chủ công khai**: `landing/LandingBatches.tsx`, `LandingFarmProfiles.tsx`, `WholesaleBoard.tsx`, `farm-profiles.css`. Kiểm bố cục thẻ trại sau khi bỏ sao.
- Mobile: `customer/orders/order_rating.dart`, `order_page.dart:209`, `customer_repository.dart`, `customer_providers.dart:128`, `delivery_models.dart:301`, `claim_memory.dart`.
- Database: `sales_record` có `record_type = 'Rating'`, cột `stars`, `ck_sales_record_record_type`, `ck_sales_record_rating_required`, `ck_order_rating_stars`, `ux_order_rating_key`. Trước khi bỏ cột `comment`, kiểm loại bản ghi khác có dùng không.

## 3. Farm staff → chỉ còn chủ trại
- `operator_member.member_role` đang nhận `Owner` hoặc `Staff`, mặc định là `Staff`. Sau khi sửa, trại chỉ còn chủ trại. Đổi mặc định và ràng buộc; đề xuất với tôi nên giữ cột `member_role` hay bỏ hẳn, kèm lý do.
- Backend có chữ Staff: `BoxService.cs:90`, `ContractService.cs:116,271,576-593` (`StaffOnly`), `EvidenceAccess.cs:15`, `OperatorService.cs:228`, `ProductionLogService.cs:198`, `TimelineService.cs:33`, `AppDbContext.cs:1446`, hai seeder (staff@, staff2@, staff3@). Khoảng 20 chỗ khác so `MemberRole == "Owner"`, rà theo từ khoá.
- Bảo đảm người không phải chủ trại vẫn bị từ chối ở ký hợp đồng, tải bản ký tay, rút tiền và thiết bị. Không được nới quyền khi gỡ nhánh Staff.
- Web, mobile: `ConsoleLayout.tsx`, `operator/sales/common.ts`, `OperatorBatchForm.tsx`, `OperatorRegistration.tsx`, `SuspendedOperatorBanner.tsx`, `operator_extended_models.dart:116` (mặc định `'Staff'`), `operator_batches_page.dart:81`, `operator_profile_page.dart`. Khác: `backend/scripts/Validate-VI01-06Local.ps1`, `database/seed/CS44__production_evidence_demo.sql`, `database/README.md:120`, các `README.md` trong `Features/`.
- "Nhân viên kiểm phẩm" (QC inspector) là vai trò khác, **giữ nguyên**.

## 4. Dữ liệu cũ (hỏi tôi trước khi chạy trên database thật)
Migration sẽ xoá dữ liệu không lấy lại được: dòng rating, quyền `EvidenceReviewer`, thành viên `Staff`. Hãy:
- Viết câu lệnh **chỉ đếm** số dòng bị ảnh hưởng để tôi chạy trước.
- Không xoá tài khoản người dùng. Nêu rõ tài khoản reviewer@ và staff@ còn vai trò gì sau migration và đăng nhập thì thấy gì.
- Không xoá dữ liệu do các tài khoản đó đã tạo (nhật ký, ảnh, kết luận), không sửa `audit_log`.
- Token cũ còn quyền đã gỡ phải bị từ chối.

## 5. Kiểm tra
- Sinh lại `web/src/shared/api/api.gen.ts` và `endpoints.gen.md`.
- Sửa test theo luật mới, không xoá test chỉ để cho qua. Test chỉ dành cho rating thì xoá. Test phân quyền của reviewer đổi thành: Admin được, các vai trò khác bị 403. Thêm test: người góp vốn vẫn bị chặn; tài khoản staff cũ không vào được trại; migration chạy trên database trống và database có dữ liệu cũ.
- Chạy: build, test backend liên quan rồi toàn bộ (kể cả nhóm Database), `npx tsc -b` và Playwright, `flutter analyze`, `flutter test`.
- Cuối cùng tìm lại toàn repo: chỉ migration cũ và tài liệu lịch sử được phép còn các từ này. Liệt kê những chỗ còn lại.

## 6. Va chạm với nhánh đang làm dở
Các worktree sau cũng sửa một số tệp trên và chưa merge: `D:\crabshare-delivery` (Delivery*, WorkflowNotices, api.gen), `D:\crabshare-overweight` (BatchService, BoxService, ProfileShared, adminPartA, OrderClaims, Operator*, authStore, api.gen), `D:\crabshare-ci`. Chỉ đọc, không sửa ở đó. Báo tôi nên merge nhánh nào trước.

## 7. Kết quả tài liệu đang ghi (code phải khớp, hoặc báo lại)
- 70 use case còn hiệu lực, 69 đã làm (UC34 đã bỏ). 257 luật đã làm, 7 luật đã bỏ (thêm BR-176).
- BR-007: trại chỉ có tài khoản chủ trại. BR-140: chỉ Platform administrator xét ảnh, người đã góp vốn vào Lô bị chặn.
- `sales_record` gồm Line, Claim, Revenue, DeliveryQuote. API xét ảnh thuộc Platform administrator.
- Tài khoản demo: không còn reviewer và staff.

## 8. Báo cáo bắt buộc, cho cả code và tài liệu
Ngay khi thấy phần liên quan ngoài danh sách, luật nghiệp vụ bị đổi hoặc điều trái với mục 7, dừng phần đó và hỏi tôi. Khi xong, ghi vào `D:\crabshare\docs\report7-local\DOI_CHIEU_CODE_TAI_LIEU.md` (tệp có sẵn, điền mục "Code báo lại"):
- Tệp đã sửa, API và mã lỗi đã đổi hoặc bỏ, thay đổi database, số migration.
- Phần liên quan phát hiện thêm và cách xử lý.
- Số liệu mới cho tài liệu: số test từng nhóm (backend có và không có database, web, mobile, Python), mutation score nếu chạy lại, số endpoint, số bảng, migration mới nhất, mã commit.
- Report nào, mục nào phải sửa thêm.

Sau đó tóm tắt cho tôi trong khung chat: đã xoá gì, còn sót gì, cần tôi quyết gì.
