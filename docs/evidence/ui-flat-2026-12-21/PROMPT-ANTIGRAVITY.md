# Việc: hoàn thiện giao diện phẳng cho mọi màn còn sót trong 5 cổng CrabShare

Thầy nhận xét giao diện web "còn quá AI" (nút đổ màu chuyển, bóng phát sáng, góc bo to, nhãn viên thuốc khắp nơi, chữ in hoa giãn cách, thẻ chồng thẻ). Phong cách mới đã được thiết kế trên nhánh `style/operator-console-flat-ui` cho người nuôi và 12 màn tiêu biểu của 4 vai còn lại. Hãy đọc kỹ phong cách đó, rồi sửa **tất cả màn còn sót** cho đồng bộ, kèm ảnh trước và sau. Không thiết kế lại từ đầu, không xoá hay làm lại phần đã có.

Trả lời tôi bằng tiếng Việt, ngắn gọn.

## 1. Đọc trước

| Tài liệu | Vị trí |
|---|---|
| Phong cách mới, tệp quan trọng nhất (có chú thích từng phần) | `web/src/shared/ui/console/console-flat.css` |
| Danh sách chỗ còn kiểu cũ, đo trên màn thật | `D:\crabshare\docs\evidence\ui-flat-2026-12-21\DANH-SACH-CON-SOT.md` |
| Ảnh trước/sau của các màn mẫu đã sửa | `D:\crabshare\docs\evidence\ui-flat-2026-12-21\mau-da-duyet\` |
| Cách dùng bộ thành phần, quy tắc ít chữ và quy tắc nội dung | `web/src/shared/ui/console/README.md` |
| Biến màu gốc và bộ nút | `web/src/shared/ui/tokens.css`, `web/src/shared/ui/kit/kit.css` |
| Kiểu gốc của các cổng | `web/src/shared/ui/console/console.css`, `console-v15.css`, `admin-design.css` |
| Ghi chú rà soát UX cũ (chỉ tham khảo, không làm các đề xuất đổi luồng trong đó) | `docs/ui-ux-audit-notes.md` |
| Hướng dẫn thiết kế chung | `C:\Users\ACER\.claude\skills\frontend-design\SKILL.md` |
| Quy ước dự án và trạng thái | `D:\crabshare\agent.md`, `D:\crabshare\.ai-memory\MEMORY.md` |
| Ví dụ cách sửa | `git show df2fd605` (người nuôi), `git show 7a5d2d90` (4 vai còn lại) |

## 2. Chuẩn bị, giữ đường khôi phục

Mốc trước khi bạn làm: commit `4e4d4f2f`, tag trên máy `ui-before-antigravity`, cũng là đầu nhánh `origin/style/operator-console-flat-ui`.

Làm trong thư mục riêng, trên nhánh mới:

```powershell
git -C D:\crabshare fetch origin
git -C D:\crabshare worktree add -b style/flat-ui-remaining-screens D:\crabshare-ui ui-before-antigravity
git -C D:\crabshare-ui merge origin/develop
npm --prefix D:\crabshare-ui\web ci
```

(`develop` vừa đổi phần tạo Lô và giải ngân nên phải ghép trước khi sửa. Đã thử ghép lúc 10 giờ ngày 21/12, không xung đột. Nếu có xung đột thì dừng và hỏi tôi.)

Không được:
- Sửa, xoá, `checkout`, `stash`, `reset` hay `clean` trong `D:\crabshare`. Ở đó có tệp chưa commit của tôi.
- Ghi vào nhánh `style/operator-console-flat-ui`, xoá hay dời tag `ui-before-antigravity`.
- Force push, rebase, sửa commit đã có. Không push, không mở PR khi tôi chưa bảo.

## 3. Phong cách phải theo

- **Màu:** nền xám xanh nhạt, màu chính xanh rừng ngập mặn `#1f6b4f`. Cam và đỏ chỉ dành cho việc cần chú ý. Luôn dùng biến (`--accent`, `--surface`, `--line`, `--muted`, `--input`, `--cs-*`), không ghi cứng mã màu mới.
- **Góc bo:** khung 8px, ô nhập và nút 6px. Hình tròn chỉ cho ảnh đại diện và chấm trạng thái.
- **Không có:** nền đổ màu chuyển để trang trí, bóng phát sáng, thẻ nổi lên khi rê chuột, chữ in hoa giãn cách.
- **Khung:** không đặt thẻ trong thẻ. Số liệu nằm trên một dải ngăn bằng đường kẻ; danh sách là các hàng kẻ dòng.
- **Trạng thái bình thường:** chữ kèm chấm màu. Chỉ cảnh báo và lỗi mới có nền màu.
- **Tab** gạch chân, không phải viên thuốc.
- **Nút:** mỗi màn một nút chính. Nút nguy hiểm trên trang chỉ viền đỏ, trong hộp thoại xác nhận mới tô đỏ.
- **Mỗi vai có trọng tâm riêng:** đừng biến mọi màn thành cùng một khuôn. Màn làm việc hằng ngày (cân cua, hộp nuôi) ưu tiên số to, dễ bấm.

Cách sửa: kiểu dùng chung sửa ở `console-flat.css`; kiểu riêng của một màn sửa ngay trong tệp CSS của màn đó, thay giá trị ghi cứng bằng biến, đừng chồng thêm `!important`.

**Giữ nguyên:** màu mang nghĩa (chú giải hộp nuôi, hạng cua, biểu đồ, cảnh báo thật), dàn hộp 3D, khung video camera, nền trắng của mã QR, nghiệp vụ, câu chữ, API, đường dẫn, tên nhãn cho trình đọc màn hình. Không thêm thư viện, phông chữ hay dữ liệu giả. Không sửa backend, mobile, database.

## 4. Phạm vi

Mọi màn của 5 cổng: `/operator`, `/qc`, `/admin`, `/investor`, `/customer`, gồm cả tab, hộp thoại, menu tài khoản, thông báo góc màn hình, trạng thái trống và lỗi. Tập trung bản web máy tính 1440px.

**Để sau, không sửa:** trang chủ, đăng nhập, đăng ký, các trang công khai và ứng dụng điện thoại. Lưu ý các tệp dùng chung như `kit.css`, `tokens.css`, `profile.css` cũng ảnh hưởng những trang này: nếu buộc phải sửa thì giới hạn trong `html:has(.o2)`.

Làm mục "Nghi là lỗi do lớp kiểu mới gây ra" trong danh sách trước tiên. Danh sách còn sót đo bằng máy nên có thể có mục không cần sửa (màu mang nghĩa), và có thể thiếu màn chưa có kịch bản test. Hãy đối chiếu với đường dẫn trong các tệp `web/src/features/*/routes*.tsx` và tự xem những màn còn thiếu.

Thứ tự làm: phần dùng chung → người nuôi → quản trị → kiểm phẩm → nhà đầu tư → khách hàng.

## 5. Ảnh trước và sau

Công cụ có sẵn ở `D:\crabshare\docs\evidence\ui-flat-2026-12-21\cong-cu\`. Nó chạy các bài test với dữ liệu mẫu, cuối mỗi bài chụp màn đang mở và ghi các chỗ còn kiểu cũ vào `log.jsonl`.

Bật công cụ (không commit các thay đổi này):

```powershell
Copy-Item D:\crabshare\docs\evidence\ui-flat-2026-12-21\cong-cu\audit.ts D:\crabshare-ui\web\tests\support\audit.ts
git -C D:\crabshare-ui apply D:\crabshare\docs\evidence\ui-flat-2026-12-21\cong-cu\bat-cong-cu.patch
```

Chụp, chạy trong `D:\crabshare-ui\web`. **Lần đầu phải chạy trước khi sửa dòng nào**, với `AUDIT_OUT` là `truoc`; sửa xong thì chạy lại y hệt với `sau`:

```powershell
$env:AUDIT_OUT = "D:/crabshare/docs/evidence/ui-flat-2026-12-21/antigravity/truoc"
$env:PW_PORT = "5191"; $env:VITE_API_URL = "http://127.0.0.1:5191"; $env:VITE_DEMO_TOOLS = "true"
New-Item -ItemType Directory -Force $env:AUDIT_OUT
npx vite build
$specs = Get-ChildItem tests/*.spec.ts | Where-Object Name -notmatch 'landing|session-security|no-return' | ForEach-Object { "tests/" + $_.Name }
npx playwright test $specs --workers=3 --fully-parallel --trace=off --reporter=line
```

Một lượt chụp khoảng 10 phút. Mỗi lần chụp phải build lại, và thư mục ảnh phải trống vì công cụ không chụp đè. Ghép cặp (cần Python và Pillow):

```powershell
cd D:\crabshare\docs\evidence\ui-flat-2026-12-21
python cong-cu\ghep.py antigravity\truoc antigravity\sau antigravity\so-sanh
```

Màn nào công cụ không chụp được thì chụp tay cả trước và sau, cùng dữ liệu và cùng kích thước. Không dùng ảnh dựng hay ảnh từ nguồn khác làm minh chứng. Phải tự mở ảnh ra xem, không chỉ tin số đo.

## 6. Kiểm tra và commit

Sau mỗi vai, chạy trong `D:\crabshare-ui\web`: `npx tsc -b --noEmit`, `npx vite build`, và các bài test của vai đó.

- Không sửa bài test để cho qua. Hai bài đã rớt sẵn trước khi bạn sửa, để nguyên: `investor-contribute.spec.ts:492` (ghi cứng hạn 20/12/2026) và `supplier-payables.spec.ts:511` (có vẻ cũng do ghi cứng ngày 21/12/2026). Bài nào khác rớt thì so với lượt chụp `truoc` trước khi kết luận.
- Sửa cùng một lỗi hai lần vẫn hỏng thì dừng và hỏi tôi.

Mỗi vai một commit trên nhánh `style/flat-ui-remaining-screens`, để có thể bỏ riêng từng phần. Tiêu đề tiếng Anh dạng `style: ...`, phần thân tiếng Việt nói màn nào đổi gì, không có mã Jira, không có dòng Co-Authored-By hay tên công cụ AI. Chỉ `git add` đúng từng tệp đã sửa, không `git add .`; không commit `audit.ts`, `app.ts`, `playwright.config.ts` hay ảnh.

## 7. Báo cáo khi xong

1. Bảng theo từng vai: màn, đã đổi gì, tên ảnh so sánh.
2. Màn chưa sửa được hoặc cố ý giữ nguyên, kèm lý do.
3. Kết quả kiểm tra kiểu, build, test (ghi đúng số đạt và số rớt).
4. Danh sách commit và lệnh khôi phục từng phần.

Sau đó dừng lại chờ tôi xem ảnh. Không push.

## Khôi phục (dành cho tôi)

Phần cũ nằm nguyên ở nhánh `style/operator-console-flat-ui`, nên không cần làm gì để giữ nó.

- Bỏ riêng một vai: `git -C D:\crabshare-ui revert <mã commit của vai đó>`
- Xem lại bản cũ: `git -C D:\crabshare-ui switch --detach ui-before-antigravity`
- Quay lại bản của Antigravity: `git -C D:\crabshare-ui switch style/flat-ui-remaining-screens`
