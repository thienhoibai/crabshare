# Handoff

Last updated: 2026-12-25 (by Claude; các mục cũ bên dưới từ 21–23/12)
- `origin/develop` @ `ba2e45a8` (đã merge tới PR #400, không có PR nào đang mở).
- `D:\crabshare` (Claude): code giống hệt `origin/develop @ ba2e45a8`, không có tệp code sửa dở. Vẫn đứng trên nhánh cũ `fix/wf-agreed-business-rules` (PR #376 đã merge), nên việc mới phải tạo nhánh mới từ `origin/develop`, không commit hay push lên nhánh này.
- `D:\crabshare-agy` (Antigravity): nhánh `work/antigravity`, cũng ở `ba2e45a8`; chỉ thêm `agent.md` chưa commit (cố ý).

## Mô phỏng Monte Carlo (28/12/2026, Claude, bản thử)
- `D:\crabshare-montecarlo`, nhánh `feat/monte-carlo-simulation`, chưa commit. Chỉ thêm `backend/tools/CrabShare.MonteCarlo` (đọc README trong đó); chạy `dotnet run -c Release`, ra `out/monte-carlo.html`.
- Kết luận phụ thuộc mạnh vào chi phí thức ăn, điện nước và tỷ lệ chết lúc chờ bán: cần số của trại thật. Chỉ dùng nội bộ (BR-219).

## Dữ liệu demo WF-04 ở máy (26/12/2026, Claude)
- `CrabShareDev` chỉ còn ba Lô: `CS-2611-DM1` (118 con: 110 Đạt, bao tiêu 40, bán sỉ 70) và `CS-2611-DM2` (118 con, vừa đủ 40 con cho đơn bao tiêu) và `CS-2611-DM3` (118 con, đã giao hết, đủ điều kiện quyết toán). Mọi Lô cũ đã xoá; bản sao lưu: `C:\Users\ACER\CrabShareDev_before_wf04_demo_20261226.bak`.
- Dựng lại từ đầu: chạy `database/seed/WF04__two_demo_lots.sql` (chưa commit). Giờ hẹn giao: chạy trước 16 giờ thì tối cùng ngày, sau 16 giờ thì tối hôm sau.
- Thấy khi thử, chưa sửa: khách từ chối bớt cua mà không ghi lý do thì API vẫn nhận, nhưng trại bấm Đồng ý bị chặn; một con chết ở Lô DM1 đã báo "chết hàng loạt" vì Lô nhỏ.

## Mới nhất (25/12/2026, Claude): bỏ bán ngoài web, giảm giá và chia cua còn lại
- Thư mục `D:\crabshare`, nhánh `feat/web-only-surplus-sales`, HEAD `e4fa70cb` (commit bán lại giá gốc, chưa push) + phần sửa **chưa commit**. Lên chung một PR vào `develop`; hỏi người dùng trước khi commit và push.
- Máy chủ: `SurplusRound.cs` (đợt giảm giá), `SurplusDistribution.cs` (chia cua, cách nhận, trả thêm, đã nhận/chưa nhận), `SettlementService.cs` (bù lệch bằng tiền), migration `V113__web_only_surplus_round.sql` (không thêm bảng). `develop` đang tới V112.
- Web: `web/src/shared/distribution/DistributionPanel.tsx` cho trại, nhà đầu tư, Admin; test `web/tests/distribution.spec.ts`.
- App: bỏ màn Bán trực tiếp; biểu quyết ghi rõ hai lựa chọn giảm giá hoặc chia cua. App **chưa có** màn chia cua, chỉ làm trên web.
- Gộp với `origin/develop` (4728c1b1) chỉ xung đột `web/src/features/customer/ResalePage.tsx`. Sau khi gộp phải sinh lại `api.gen.ts` và chạy lại test.
- Chạy test backend với thư mục build ngoài repo thì phải có bản sao `database/migrations` và `web/public` ở thư mục cha, nếu không khoảng 90 test hỏng vì không tìm thấy migration.
- Chưa chốt: người nhận dư không trả thêm; Admin thấy đúng là chưa nhận; phí giao tận nơi (hiện chưa thu); hạn xa nhất khi đổi giờ; chọn cách nhận trước hay sau khi chia; cua chết trước khi giao.
- Phần chỉ để ở máy (nút demo): `DemoTimeSkipController.cs`, `DemoTimeSkipTests.cs`, đoạn demo trong `SourcingService*.cs`, `SettlementActions.tsx`, `SettlementsPage.tsx`, `TaskRows.tsx`, `vite.config.ts`.
- Sơ đồ: `docs/diagrams-surplus-2026-12-25/` (chưa commit).

## Bàn giao cho Antigravity (21/12/2026)
- Làm việc trong `D:\crabshare-agy`, nhánh `work/antigravity`. Chưa cài `node_modules`, chưa build, chưa chạy test ở đây.
- Không sửa code trong `D:\crabshare` (Claude dùng) hay các thư mục worktree khác. Riêng `D:\crabshare\.ai-memory` thì cả hai cùng ghi.
- **Chưa có việc code nào được giao.** Chờ người dùng giao việc, rồi đổi tên nhánh theo việc đó bằng tiếng Anh: `git branch -m feat/<short-name>`.
- Mỗi việc ghi rõ ai làm, thư mục nào. Hai agent không sửa cùng tệp. Trước khi thêm migration phải hỏi người dùng để chỉ một bên thêm; số kế tiếp là `V098`.
- Commit, push, mở PR chỉ khi người dùng yêu cầu.

## Quy tắc để hai thư mục không xung đột
1. Trước việc mới: `git fetch origin`, rồi tạo nhánh từ `origin/develop` mới nhất.
2. Một việc một nhánh, làm nhỏ và merge sớm. Nhánh của agent này không lấy code từ thư mục của agent kia; code chỉ gặp nhau qua `develop`.
3. Khi PR của bên kia vừa merge, và trước khi mở PR: commit phần đang làm (khi người dùng cho phép), rồi `git fetch origin` và `git merge origin/develop`. Có xung đột thì xử lý trên nhánh của mình, giữ ý của cả hai bên, chạy lại test phần bị ảnh hưởng.
4. Ghi việc đang làm và các tệp dự định sửa vào mục "Đang làm" trước khi bắt đầu. Tệp đã có bên kia nhận thì hỏi người dùng.
5. Không bỏ thay đổi chưa commit của người khác. Tài liệu chưa commit trong `docs/` chỉ có ở `D:\crabshare`, đọc bằng đường dẫn đầy đủ.

## Đang làm
- Claude: **thông báo web + email cho các bên** tại `D:\crabshare`, nhánh `fix/delivery-schedule-and-shipment-amounts`, chưa commit. Thêm `V102__user_notifications.sql` (dùng lại bảng `user_record`; số migration kế tiếp là `V103`), `Features/Notifications/{Inbox,WorkflowNotices}.cs`, `EmailQueue.cs`, chuông `web/src/shared/ui/console/inbox.tsx` trong `ConsoleLayout.tsx`. Dữ liệu thử: `database/seed/WS02__unsold_forfeit_disbursement_demo.sql` đã chạy trên CrabShareDev.
- Claude: **đồng hồ demo** (tua ngày cả hệ thống để diễn trọn vòng đời Lô) đã làm xong backend + web tại `D:\crabshare-demo-clock`, nhánh `feat/demo-clock` từ `origin/develop @ c3fd6c76`, chưa commit. Không có migration. Cách dùng và giới hạn: `docs/demo-clock.md` trong nhánh đó. Chưa làm mobile, chưa tập trọn kịch bản. Database `CrabShareDemo` (có sẵn từ trước) bị Claude chạy nhầm ngày 22/12, **đã phục hồi** về trạng thái 19/12 theo ý người dùng; bản bị đổi giữ ở `CrabShareDemo_BeforeRecovery`, chỉ xoá khi người dùng yêu cầu. Demo dùng `CrabShareDemoClock`.
- Antigravity: **đã xong & đã kiểm tra lại 3 vòng đa thiết bị (13 thiết bị), chờ người dùng sáng review** tại `D:\crabshare-responsive` (nhánh `feat/web-responsive`, từ `origin/develop @ 5f4a2a15`) — đã audit & hoàn thiện responsive toàn bộ 6 cổng web (102 route) cho iPad (768–1279px) và Điện thoại (<= 767px, gồm cả xoay ngang 844×390), giữ nguyên 100% Desktop (>= 1280px). Chỉ thêm `web/src/shared/ui/responsive.css` (100% nằm trong `@media max-width: 1279px`) và 6 dòng import (chưa commit, chưa push). Xác minh: CSS Guard PASS, Desktop >= 1280 proof 64/64 PASS, 13 thiết bị × 32 trang = 416 checks đạt 0/32 lỗi ở Vòng 3, 102/102 trang 0px tràn ngang, build production sạch, 62/62 Playwright regression đạt (2 skip sẵn có của 3D). Bộ 102 ảnh ghép 2 cột (Desktop | Mobile) + `index.html` review đã cập nhật khớp bản CSS cuối cùng tại `D:\crabshare-responsive\docs\evidence\responsive-review\`. Không đụng `D:\crabshare`, `backend/`, `database/`, `mobile/`.

## Đã vào develop sau PR #376 (theo tiêu đề PR, chưa rà lại nội dung)
- Bán sỉ: #381 khách sỉ đặt cua dư trên web (`V096__wholesale_orders.sql`), #383, #384, #387 đặt hàng hai bước, #396 dữ liệu mẫu.
- Mua nguồn (WF-02): #388 hạn chót, vụ việc, đối soát, hạn chế (`V097__procurement_deadlines.sql`); #390, #392 sửa test và câu chữ.
- Tạo Lô: #378, #382, #385, #400; thêm cỡ 250–300 g (`V095__fattening_m_size_250_300.sql`).
- Giao diện phẳng: #391, #395. Khác: #380, #389 (CI web nhanh hơn), #394, #398 (bổ sung ảnh thả cua).

## Vừa xong (19–21/12/2026)
- **PR #375 (`feat/feed-price-per-kg`, đã merge `@ a03f4694`):** người nuôi chỉ nhập giá 1 kg thức ăn tươi khi tạo Lô, máy tự tính số kg và tiền, cố định 14 ngày bán (7 ngày đầu vốn góp trả). Tham số Admin ở `database/migrations/V092__feed_price_and_sale_days.sql`. Luật chi tiết ở `decisions.md`, mục "Tiền thức ăn khi tạo Lô".
- **PR #376 (`fix/wf-agreed-business-rules`, đã merge `@ f820df0d`):**
  - Commit `5e99236b`: áp dụng loạt luật nghiệp vụ WF01–WF04 chốt ngày 20/12 (chi tiết từng luật ở `decisions.md`), thêm `V093__liquidation_vote_extension.sql` và `V094__grade2_discount.sql`.
  - Commit `e778f34c`: tách 11 tệp giao diện cổng người nuôi ra khỏi nhánh nghiệp vụ.
- **Nhánh giao diện phẳng `style/operator-console-flat-ui` (`@ 4e4d4f2f`):** đã nằm trong `origin/develop`.
- **Rà soát WF-01..04:** báo cáo và chia việc tại `docs/validation/ra-soat-wf01-wf04-2026-12-20.md`.
- **Trước đó (PR #372, PR #373):** QC cân khi phân loại và bao tiêu chuyển sang Nhà đầu tư (trần 50%); sửa 6 ca `batches.spec.ts` và bỏ từ cấm; chốt các điểm nghiệp vụ BR-N32, BR-N33, BR-N37.

## 17 tệp giao diện sửa dở trước đây: đã xong
Không còn trong `D:\crabshare` từ lúc thư mục được cập nhật lên `ba2e45a8` (21/12 21:51, chưa rõ ai chạy). Nội dung không mất: trước đó đã so, cả 17 tệp giống hệt commit `4e4d4f2f`, có trong lịch sử `develop`.

## Việc cần lưu ý khi pull / chạy dev
- Chạy migrator trên `CrabShareDev` (không dùng `--reset`): `dotnet run --project backend/tools/CrabShare.DbMigrator` để áp các migration mới (`V091__max_offtake_pct.sql`, `V092__feed_price_and_sale_days.sql`, `V093__liquidation_vote_extension.sql`, `V094__grade2_discount.sql`, `V095__fattening_m_size_250_300.sql`, `V096__wholesale_orders.sql`, `V097__procurement_deadlines.sql`). Chưa chạy `V092` thì form tạo Lô vẫn dùng mức cũ 5% và 120.000 đ/kg.
- Khi máy chủ khởi động lại sau PR #376, các lệnh hoàn tiền đang chờ của các Lô đã huỷ trước đây sẽ tự được gửi.

## Việc tiếp theo
**Chưa có việc code nào được giao.** Hỏi người dùng chọn, đừng tự bắt đầu:
1. Code đổi QC khi cân phân hạng (BR-N37, đã chốt nghiệp vụ trong `decisions.md`). Hiện trạng và bẫy `RespondedAt` ở mục Vấn đề đã biết.
2. Sửa CI đang hỏng trên `develop @ ba2e45a8`: chỉ hỏng 1 ca `web/tests/investor-offtake.spec.ts:171` (shard 3/6): tìm mục "Hồ sơ cá nhân & bảo mật" ra hai kết quả vì có hai menu tài khoản. Chưa rõ là lỗi thật hay chập chờn. https://github.com/thienhoibai/crabshare/actions/runs/50824126037. Lần chạy trước (`29f32c86`) đạt.
3. Xử lý các phần còn thiếu của PR #375: mobile nhà đầu tư hiển thị số kg & giá 1 kg thức ăn; bỏ hoặc giữ ô giá/% thức ăn trùng tại `web/src/features/admin/AdminCapitalPolicies.tsx`; ghi giá mua thức ăn thật trong nhật ký (để sau).
4. Tạo lại bản Word Business Rule nháp từ bản Markdown (`docs/research/business-rule-nhap-mo-hinh-ban-moi.md`) và tiếp tục phần bán sau thu hoạch (danh sách trong `decisions.md`).

## Trạng thái kiểm thử
- PR #375 (`feat/feed-price-per-kg`): backend 224 đạt, 4 hỏng có sẵn (`Wf04AutoPoAndQcReassignmentTests`); web `batches.spec.ts` và mobile `ras_batch_model_test.dart` đạt.
- PR #372 (sau gộp PR 371): web 112 đạt, 6 lỗi ở `batches.spec.ts` (PR #373 đã sửa); mobile `f27cd6d` analyze sạch, 274 đạt.
- `develop @ ba2e45a8`: CI hỏng 1 ca web (xem Việc tiếp theo). Chưa chạy test nào tại máy trên bản này.

## Vấn đề đã biết
- **Đổi QC khi cân phân hạng chưa dùng được.** `QcAssignmentService.ReassignAsync` (`backend/src/CrabShare.Api/Features/Quality/QcAssignmentService.cs`) có sẵn nhưng chỉ được gọi cho phiếu nhận cua. Nút từ chối lịch cũng chỉ có ở lịch nhận cua. Buổi cân phân hạng chưa có nút báo bận, chưa có chức năng Admin đổi, chưa có hạn điểm danh.
  - Bẫy: `ReassignAsync` chép `RespondedAt` sang QC mới. Buổi cân phân hạng dùng chính cột này làm giờ điểm danh, nên phải xoá giá trị khi đổi, nếu không QC mới bị coi là đã có mặt.
- 4 ca `Wf04AutoPoAndQcReassignmentTests.cs` từng lỗi `batch.milestone_plan_mismatch`: `develop` đã bỏ phần `milestones` tự đặt trong test. Chưa chạy lại để xác nhận đạt.
- Hai migration trùng số `V091` (`V091__max_offtake_pct.sql`, `V091__batch_capital_plan_and_disbursement_rules.sql`). Trình chạy phân biệt theo tên file nên vẫn chạy. Migration mới dùng tiếp từ `V098`.
- Trang Admin "Chính sách giải ngân" (`web/src/features/admin/AdminCapitalPolicies.tsx`) vẫn có ô giá và % thức ăn trùng (hiện 120.000 đ/kg nhưng không có tác dụng).
- App mobile của nhà đầu tư chưa hiện số kg và giá 1 kg thức ăn (PR #375).
- Màn đặt bao tiêu chỉ mới kiểm bằng test, chưa xem trực tiếp với một Lô đang nhận bao tiêu.

## Câu hỏi đang chờ người dùng
- Trại giữ cua trong hộp sau thu hoạch được tối đa bao nhiêu ngày (trường hợp dài nhất 14 ngày bán + 7 ngày giảm giá = 21 ngày) — chờ xác nhận thực tế từ trại.
- Có bỏ ô giá và % thức ăn trùng (hiện 120.000 đ/kg, không có tác dụng) trên trang Admin "Chính sách giải ngân" (`AdminCapitalPolicies.tsx`) hay không.
- 5 câu hỏi ở mục 4 của báo cáo `docs/validation/ra-soat-wf01-wf04-2026-12-20.md`.

## File chưa commit (cố ý, hỏi trước khi commit hoặc xoá)
- `.ai-memory/`, `.ai-memory.toml`, `.antigravity/`, `.claude/`, `.tmp_docx_extract/`, `agent.md`, `pr_description_cs43.md`, `mobile/windows/`.
- Các tài liệu trong `docs/`: `docs/CrabShare - 4 WF - F-Caps Demo Declaration - EN (v2).docx`, `docs/Trinh-bay-use-case-CrabShare.docx`, `docs/trinh-bay-use-case.md`, `docs/research/`, `docs/validation/`, `docs/diagrams-v4/`, `docs/evidence/`.
