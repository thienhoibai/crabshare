# Project Memory

Last updated: 2026-12-25 (by Claude)

Đọc theo thứ tự: file này → `handoff.md` (việc đang dở) → `decisions.md` (nghiệp vụ đã chốt). Ghi chú có thể cũ: kiểm lại git và code trước khi dựa vào.

## Overview
- **Project:** CrabShare, repo `thienhoibai/crabshare`, thư mục `D:\crabshare`, nhánh chính `develop`.
- **Goal:** Nền tảng góp vốn nuôi vỗ béo cua hộp theo Lô. Nhà đầu tư góp vốn, người nuôi chăm sóc, nhân viên kiểm phẩm (QC) cân và phân hạng, khách sỉ mua cua sau thu hoạch, cuối cùng quyết toán cho nhà đầu tư.
- **Tech Stack:** .NET 10 + EF Core + DbUp + SQL Server/LocalDB (`backend/`), React 19 + Vite + TypeScript + Playwright (`web/`), Flutter 3 (`mobile/`), SQL thuần (`database/migrations/`).

## Từ vựng
- **Lô P / lô gọi vốn:** Lô theo mô hình bán mới (gọi vốn từ nhà đầu tư). **Lô T, A:** giữ luật cũ v1.5.
- **Bao tiêu:** nhà đầu tư của Lô đặt mua trước cua của chính Lô đó, cọc 20%. Trong code là `Preorder` / `offtake`.
- **Mua trực tiếp:** khách sỉ mua cua đã thu hoạch, trang `/customer/direct-sales`.
- **Đạt / Chưa đạt:** hai hạng sau phân loại; Chưa đạt là cua loại 2.

## Commands
- Build backend: `dotnet build backend/CrabShare.sln`
- Test backend: `dotnet test backend/CrabShare.sln --filter "FullyQualifiedName~<ClassName>"`. Nhóm `Category=Database` cần LocalDB và tự tạo database riêng. Chạy toàn bộ mất 11–17 phút.
- Web (chạy trong `web/`): typecheck `npx tsc -b`; test `npx playwright test <spec> --reporter=line`
- Mobile (chạy trong `mobile/`): `flutter analyze`, `flutter test`
- Dev: backend `http://localhost:5233` (đặt `Email__Enabled=false`), web `npm run dev` cổng 5173. Database dev: `CrabShareDev` trên `(localdb)\MSSQLLocalDB`.
- CI: PR chỉ chạy bộ test web rút gọn (`@smoke`); push vào `develop` mới chạy đủ. CI bỏ qua test backend cần database.

## Conventions (người dùng yêu cầu)
- Trả lời tiếng Việt, báo cáo ngắn. Nhắc lại vấn đề bằng lời, không chỉ ghi mã quy tắc, vì cả team đọc.
- Bàn trước khi thêm phần người dùng không yêu cầu.
- Commit, push, mở PR chỉ khi được yêu cầu. **Không tự merge.**
- Commit và PR không ghi tên, logo hay dòng "Co-Authored-By" của công cụ AI.
- Tên nhánh bằng tiếng Anh (quy định này thay cho mẫu `mo-ta-ngan` trong `agent.md`).
- Không tạo bảng DB mới khi chưa hỏi; ưu tiên cột, `record_type` hoặc `platform_parameter` có sẵn.
- Không xoá mật khẩu tài khoản. Không chạy migration với `--reset`. Test không được đụng `CrabShareDev`.
- Không chụp hay quay màn hình khi chưa được yêu cầu. Chỉ chạy test của phần bị ảnh hưởng.
- Giao diện không hiện mã quy tắc (BR-xxx), "ROI", "lợi suất", "lợi nhuận kỳ vọng"; test web tự soát các chữ này. Tiền là số nguyên đồng.
- Không sửa tài liệu gốc trong `D:\Crabshare_TaiLieu`.
- File chưa commit là cố ý (danh sách ở `handoff.md`); không gộp vào commit, không xoá.

## Current Status
- **Completed:** đã merge vào `origin/develop` (mới nhất `@ ba2e45a8`, tới PR #400; các PR #378–#400 liệt kê ở `handoff.md`):
  - PR #372: QC được phân công vừa cân vừa duyệt khi phân loại (web, mobile, API); bao tiêu chuyển hẳn sang cổng Nhà đầu tư, tối đa 50% số con của Lô, chỉ nhận khi Lô đang gọi vốn.
  - PR #373: sửa 6 ca `batches.spec.ts` và bỏ từ cấm trên giao diện.
  - PR #375 (`feat/feed-price-per-kg`, `@ a03f4694`): người nuôi chỉ nhập giá 1 kg thức ăn tươi, máy tính số kg và tiền; tham số Admin `FeedPctDefaultPerDay`, `FeedUnitPriceHardMaxVnd`, `SaleDays`, `InvestorSaleDays` (`V092`).
  - PR #376 (`fix/wf-agreed-business-rules`, `@ f820df0d`): áp dụng các luật nghiệp vụ WF01–WF04 đã chốt ngày 20/12 (từ chối từng phần hồ sơ trại, chặn giữ trùng hộp, bỏ quỹ dự phòng lô mới, giá cua loại 2 giảm 10–20%, tự hoàn tiền lô không mở & góp sai tiền, xử lý cua chết hàng loạt, gia hạn biểu quyết thanh lý 24h, bỏ hỗ trợ 10% khi giao thiếu, bán cua dư từ giá sàn và khoá kg/giá theo cân phân hạng; `V093`, `V094`).
- **In Progress (25/12):** Claude làm bỏ bán ngoài web, giảm giá và chia cua còn lại ở nhánh `feat/web-only-surplus-sales`, chưa commit; xem đầu `handoff.md`. Hai agent làm song song ở hai thư mục riêng:
  - Claude: `D:\crabshare`. Antigravity: `D:\crabshare-agy` (nhánh `work/antigravity`, tạo từ `origin/develop @ ba2e45a8`).
  - Bộ nhớ chung chỉ có một bản, ở `D:\crabshare\.ai-memory`. Từ thư mục khác phải dùng đường dẫn đầy đủ, không tạo bản sao.
- **Next Steps:** xem `handoff.md`.

## Key Files
- `backend/src/CrabShare.Api/Features/Sales/PreorderService.cs` — luật bao tiêu, trần 50%
- `backend/src/CrabShare.Api/Features/Delivery/SalesLedger.cs` — trừ cọc, hoàn cọc khi giao thiếu
- `backend/src/CrabShare.Api/Features/Grading/GradingWeigherAccess.cs` — ai được cân khi phân loại
- `backend/src/CrabShare.Api/Common/Parameters/PlatformParameters.cs` — tham số Admin chỉnh được
- `database/migrations/V091__max_offtake_pct.sql` — tham số `MaxOfftakePct`
- `database/migrations/V092__feed_price_and_sale_days.sql` — tham số `FeedPctDefaultPerDay`, `FeedUnitPriceHardMaxVnd`, `SaleDays`, `InvestorSaleDays`
- `database/migrations/V093__liquidation_vote_extension.sql` — cột gia hạn biểu quyết thanh lý sớm
- `database/migrations/V094__grade2_discount.sql` — tỷ lệ giảm giá cua loại 2
- `docs/validation/ra-soat-wf01-wf04-2026-12-20.md` — báo cáo rà soát WF-01..04 và chia việc
- `web/src/features/qc/WeighTab.tsx`, `mobile/lib/features/qc/grading/weigh_tab.dart` — màn cân của QC
- `web/src/features/investor/OfftakePage.tsx`, `OfftakeOrderPage.tsx`, `mobile/lib/features/investor/offtake/` — bao tiêu
- `docs/research/business-rule-nhap-mo-hinh-ban-moi.md` — Business Rule nháp, nguồn đúng nhất cho phần bán hàng lô P (chưa commit)
- `docs/research/mo-hinh-ban-moi-cac-diem-can-chot.md` — bản giải thích cho team (chưa commit)
- `D:\Crabshare_TaiLieu\CrabShare_Business_Rule_v1.5.docx` — Business Rule gốc cho mọi phần còn lại
- Business Rule v2.0 theo code (Claude Doc, 25/12/2026): https://claude.ai/artifact/Tw5Vb8jxecKAiRQbAizjtD — đọc bản này trước, phần 14 là điểm chờ chốt
