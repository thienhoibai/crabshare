## 📌 Tổng quan thay đổi
PR này triển khai hoàn thiện 2 bản kế hoạch đã được phê duyệt và kiểm thử trực quan:
1. **Plan 1 - Hồ sơ Kiểm toán & Rà soát Niêm yết Khả nghi (Listing Audit Trail & Risk Metrics):**
   - Phân tích biên độ lệch giá cực đại/cực tiểu so với giá thị trường (`TL-27`).
   - Cung cấp dòng thời gian (timeline) chi tiết các lần thay đổi giá kèm lý do và ghi chú kiểm toán.
   - Bảng đối soát đơn hàng: Xem danh sách các đơn hàng đã đặt trong hệ thống và phát hiện đơn đặt vào thời điểm giá bị gắn cờ đỏ.
2. **Plan 2 - Cơ chế Xử lý khi Niêm yết bị Ẩn (Cart & Existing Orders Handling):**
   - Đảm bảo tính bất biến hệ thống: Giỏ hàng phía khách không giữ tồn kho (`TL-28 §1.1`).
   - Khi Admin ẩn niêm yết (`ProductListing.HiddenAt != null`), sản phẩm lập tức ẩn khỏi cửa hàng. Nếu khách hàng đã lưu trong giỏ từ trước và bấm thanh toán, `OrderService` sẽ chặn giao dịch và trả về thông báo lỗi rõ ràng.
   - Các đơn hàng đã đặt trước thời điểm ẩn vẫn giữ nguyên trạng thái hợp lệ, không bị hủy tự động (tách biệt kiểm duyệt sản phẩm với xử lý tài chính theo `TL-31`).
3. **Cải tiến UX Quản lý Niêm yết Operator:**
   - Chuyển giao diện quản lý niêm yết thành mô hình **Phân cấp Lô 3 cấp** (Lô $\to$ Hạng cua $\to$ Chi tiết).
   - Bổ sung **Nút `<` lớn** và Breadcrumb điều hướng mượt mà giữa các cấp.
   - Bổ sung **Smart Currency Input**: Tự động format tiền tệ VND, đọc số thành chữ và hiển thị chip cờ đỏ khi lệch giá thị trường (~520.000 đ/kg).

---

## 🛠️ Danh sách file thay đổi
### Backend (.NET 10 API):
- `backend/src/CrabShare.Api/Features/Catalog/AdminListingsController.cs`: Thêm REST endpoint `GET /api/admin/listings/{id}/audit`.
- `backend/src/CrabShare.Api/Features/Catalog/CatalogDtos.cs`: Bổ sung DTOs `ListingAuditRiskMetrics`, `ListingAuditOrderLineResponse`, `ListingAuditDetailResponse`.
- `backend/src/CrabShare.Api/Features/Catalog/ListingModerationService.cs`: Logic tính toán biên độ giá, đếm cờ đỏ, doanh thu và đối soát `order_lines` với `.AsSplitQuery()`.
- `backend/src/CrabShare.Api/Features/Orders/OrderService.cs`: Tinh chỉnh thông báo lỗi chặn thanh toán khi niêm yết bị ẩn.

### Frontend (React + Vite + TypeScript):
- `web/src/features/operator/OperatorListings.tsx`: Giao diện phân cấp lô 3 cấp, nút quay lại `<` lớn, smart currency input.
- `web/src/shared/ui/Breadcrumbs.tsx` & `web/src/shared/ui/breadcrumbs.css`: Component breadcrumb điều hướng đa cấp.
- `web/src/shared/lib/format.ts`: Hàm formatVndInput, parseVnd, formatNumberWords và kiểm tra lệch giá.
- `web/src/features/admin/AdminStorefront.tsx`: Nút "Rà soát", tích hợp `ListingAuditModal`.
- `web/src/features/admin/adminListingsApi.ts`: Types và hook `useListingAudit`.
- `web/src/features/admin/ListingAuditModal.tsx`: Modal hồ sơ kiểm toán rủi ro và đối soát đơn hàng.
- `web/src/features/orders/CheckoutPage.tsx`: Banner cảnh báo lỗi màu đỏ kèm AlertTriangle khi checkout mặt hàng bị ẩn.

---

## 🧪 Kết quả kiểm thử
- `dotnet build CrabShare.sln`: **0 Error, Build Succeeded**.
- `npm run build`: **0 Error, Build Succeeded** (tsc & vite build thành công).
- **Browser Subagent**: Đã chạy thực nghiệm tự động cả 4 test case trực quan trên trình duyệt (bao gồm luồng thêm giỏ hàng $\to$ ẩn niêm yết $\to$ checkout bị chặn với banner lỗi đỏ và bảo toàn 8 đơn hàng cũ).
