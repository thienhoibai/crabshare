# Ghi chú Audit UX/UI (Hallmark) — 2026-12-03

Ghi lại các điểm đã phát hiện khi rà soát giao diện & cấu trúc điều hướng (IA) để xử lý sau; **chưa triển khai** trong đợt chỉnh cổng Người nuôi (`/operator`).

---

## 1. Các cổng / trang lớn khác cần dọn (ngoài phạm vi hiện tại)

### 1.1. Cổng Quản trị (`/admin`) — Ưu tiên cao
- **File:** `web/src/shared/ui/console/nav.ts` (mục `AREAS.admin`, hiện 17 mục / 6 nhóm).
- **Vấn đề:** Quá nhiều mục phẳng trên sidebar (trùng mô hình cũ của `/operator`), gây loãng điều hướng.
- **Đề xuất:** Dùng lại pattern `matches` + thanh tab Hub (như `OperatorHub.tsx`) để rút xuống còn **7 mục**:
  1. `Bảng điều khiển` (`/admin`)
  2. `Đối tác & Tài khoản` (tab: Đối tác · Hộ nuôi · Người dùng & eKYC · Nhân viên kiểm phẩm)
  3. `Lô & Gọi vốn` (tab: Duyệt và tạo Lô · Gọi vốn)
  4. `Chất lượng & Thiết bị` (tab: Bộ quy tắc phân hạng · Thiết bị)
  5. `Hàng đợi xử lý` (tab: Thẩm định bằng chứng · Cảnh báo · Khiếu nại chờ quyết định)
  6. `Tiền & Quyết toán` (tab: Duyệt giải ngân · Lệnh chi và đối soát · Quyết toán)
  7. `Hệ thống` (tab: Tham số nền tảng · Nhật ký kiểm toán)

### 1.2. Đặt trước khách hàng (`PreorderBuilderPage.tsx`) — Ưu tiên thấp
- **File:** `web/src/features/customer/PreorderBuilderPage.tsx` (458 dòng).
- **Vấn đề:** Form đặt theo quy cách + chia đợt giao hơi dài; cần kiểm tra lại phân cấp hành động chính/phụ khi có thời gian.

---

## 2. Các mục tồn đọng riêng cho cổng Người nuôi (`/operator`)

1. **Trang làm việc 1 Lô (`web/src/features/operator/batch/BatchWorkspace.tsx`):**
   - Khi Lô tới cuối vụ hiện tới 10 tab ngang (`Tổng quan`, `Chi phí`, `Nguồn cua`, `Lưu nuôi`, `Nhật ký`, `Thiết bị`, `Thu hoạch và phân hạng`, `Đặt trước và giao hàng`, `Bán có hoá đơn`, `Giải ngân và quyết toán`).
   - Đề xuất gom còn **6–7 tab theo giai đoạn** (gộp `Lưu nuôi + Nhật ký + Thiết bị`; gộp `Đặt trước & giao hàng + Bán có hoá đơn`).
2. **Hồ sơ hộ nuôi (`web/src/features/operator/OperatorRegistration.tsx`, 856 dòng):**
   - File lớn nhất repo, dồn toàn bộ thông tin pháp lý + bản đồ + ĐKKD + 1–5 ảnh trại vào 1 form cuộn dài.
   - Đề xuất tách thành stepper 3 bước đồng bộ UX `ProfileSetup` (1. Pháp lý → 2. Vị trí trại → 3. Giấy tờ & Ảnh trại).
3. **Trạm đo GradeAI (`web/src/features/operator/OperatorDevices.tsx`, 511 dòng):**
   - Đang trộn 3 ngữ cảnh trong 1 trang: vận hành cân cua live + cấu hình Wi-Fi/hiệu chuẩn + danh sách camera/cảm biến khác + mục kiểm thử LAN (`192.168.137.2:8088`).
   - Đề xuất tách 2 tab: `Vận hành trạm cân` và `Cài đặt & Thiết bị khác`.

---

## 3. Lỗi Hallmark Floor & Polish cần xử lý (từ `sloplint.mjs --scope app --genre modern-minimal`)

Đối chiếu với `.hallmark/design.md`:
- **Floor `48` (Hardcode màu ngoài `:root`):** `web/src/features/operator/devices/devices.css` viết tay nhiều mã màu (`#fff`, `#15130f`, `#6b655a`, `#ec5a1f`, `#f7f5f0`, `#281e0a47`…) → cần chuyển về token CSS chung của hệ thống.
- **Floor `67` (Label/Eyebrow viết HOA tracking `0.12em` ở `11px`):** `.o2-farm small`, `.o2-nav__label` trong `web/src/shared/ui/console/console.css` và `eyebrow="OPERATOR / TRẠM ĐO GRADEAI"` trong `OperatorDevices.tsx` → chuyển sang sentence-case, bỏ letter-spacing.
- **Floor `39a` (Disabled chỉ dùng `opacity`):** `.ga-connection-actions button:disabled` (`devices.css:89`) và `StepNav` (`OperatorBatchForm.tsx:31`) → bổ sung đủ 3 kênh (nền, màu chữ, `cursor: not-allowed`).
- **Floor `63` (Mũi tên `→` dính chữ nút):** các nút `"Chọn lô & vào trạm cân →"`, `"Mở phiếu nhận (Đo đầu vào) →"` trong `OperatorDevices.tsx`.
- **Reflex `24b` & `26b`:** spacing lệch thang `4px` trong `console.css` và thiếu trạng thái `:active` cho button/link.
- **Warn `29`:** `.op-modal__scrim` (`console.css:270`) dùng `backdrop-filter: blur(...)` trên nền đen mờ → bỏ blur.
