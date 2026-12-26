# Màn và thành phần còn kiểu cũ

Đo ngày 21/12/2026 trên commit `4e4d4f2f` (chưa ghép `develop` mới). Máy mở 564 kịch bản test, ghi được 139 trạng thái màn hình trong 5 cổng, rồi xem ảnh thu nhỏ của khoảng 85 trạng thái. Đây là danh sách khởi điểm, không phải danh sách đầy đủ.

Đường dẫn tệp tính từ `web/src/`.

## A. Dùng chung, hiện ở hầu hết các màn

| Chỗ | Còn sót | Tệp |
|---|---|---|
| Thông báo góc màn hình `.op-toast` | bo 16px, bóng đậm, nền đen | tìm theo tên lớp trong `shared/ui` |
| Nút và menu tài khoản `.cs-acct__trigger`, `.cs-acct__menu`, `.cs-acct__badge` | hình viên thuốc, bóng lớn | tìm theo tên lớp trong `shared` |
| Trang Hồ sơ của mọi vai: `.pf-hero`, `.pf-nav`, `.pf-nav__label`, `.pf-aside-title` | nền đổ màu chuyển, nhãn in hoa, mục chọn viên thuốc | `features/accounts/profile.css` |
| Nhãn trên mã QR `.vq-code__tag` | viên thuốc | `shared/payments/vietqr.css` |
| Nhãn khu khách hàng | dòng 8–15 còn khai báo in hoa, giãn chữ | `features/customer/customer-shopping.css` |
| Nút nền đen (`Ghi số cân`, `Lập chuyến`, `Duyệt ngoại lệ`, bộ lọc đang chọn) | tranh sự chú ý với nút chính màu xanh; xem lại có cần kiểu thứ ba không | `shared/ui/kit/kit.css`, ghi đè ở `console-flat.css` |

**Nghi là lỗi do lớp kiểu mới gây ra, kiểm tra và sửa trước:** ở `/operator/batches/:code/devices`, khung "Chỉ số nước", ba tab 24 giờ, 7 ngày, 30 ngày bị xếp thành cột dọc và ép tiêu đề xuống hai dòng. Có thể do `.op-tabs { width: 100% }` trong `console-flat.css`. Kiểm tra cả tab Thiết bị ở `/investor/portfolio/:code`.

## B. Người nuôi

| Màn | Còn sót | Tệp |
|---|---|---|
| **Trạm đo GradeAI** `/operator/devices` (sót nhiều nhất) | bóng ở các thẻ, nền kem và viền cam ghi cứng, nhãn in hoa, nút và nhãn viên thuốc | `features/operator/devices/devices.css` |
| **Tạo và sửa Lô** `/operator/batches/new`, `/operator/batches/:code/edit` | `--bf-tint: #fff3eb`, thẻ vốn nền kem, khung bo 12px, thẻ trong thẻ. `develop` vừa đổi màn này, xem lại sau khi ghép | `features/operator/operatorBatchForm.css`, `features/operator/BatchDisbursementPlanStep.tsx`, `shared/batch/batchCapitalPlan.css` |
| **Xem trước hợp đồng** (tab Hợp đồng điện tử khi tạo Lô) | bóng, nhãn viên thuốc, nút và ô điền nền kem | `features/operator/batchContractPreview.css` |
| **Hộp nuôi** `/operator/boxes` | bảng bên bo 24px có bóng; nút chuyển dạng xem, dãy, kệ hình viên thuốc | `features/operator/boxes/boxes.css` |
| Chọn hộp trong tab Lưu nuôi | nhãn viên thuốc | `features/operator/batch/tabs/boxGridPicker.css` |
| Lịch giao hàng `/operator/deliveries` và tab giao hàng của Lô | nhãn thời hạn `.os-timing` viên thuốc | `features/operator/sales/sales.css` |
| Hồ sơ hộ nuôi `/operator/register` | nhãn viên thuốc | `features/operator/operatorRegistration.css` |
| Biểu đồ chỉ số nước | hộp chú thích bo 14px ghi thẳng trong mã | `features/operator/TrendChart.tsx` |
| Tab Nguồn cua | khung lồng trong khung, bo ghi thẳng trong mã | `features/operator/batch/tabs/SourcingTab.tsx` |

## C. Quản trị

| Màn | Còn sót | Tệp |
|---|---|---|
| Chi tiết hộ nuôi, chi tiết đối tác | ghi chú riêng tư bo 12px, bản đồ bo 14px, ảnh bo 16px | `shared/ui/console/admin-design.css`, `console-v15.css` |
| Nhật ký kiểm toán, hộp thoại chi tiết | khung mã bo 16px ghi thẳng trong mã | `features/admin/AdminAuditLog.tsx` |
| Bảng tính quyết toán | dòng nhóm in hoa, giãn chữ | `features/admin/quality/partB.css` |
| Thẩm định bằng chứng, tab Tất cả | số đếm viên thuốc (có thể giữ) | `shared/ui/console/console-v15.css` |

## D. Kiểm phẩm, nhà đầu tư, khách hàng

| Màn | Còn sót | Tệp |
|---|---|---|
| Phân hạng `/qc/grading/:code` | nút xem nguồn số đo nền kem `.grading-source__trigger` | tìm theo tên lớp |
| Kiểm đầu vào, thăm trại | khung hạng bo 14px, thanh dưới ảnh bo 12px | `features/qc/qc.css`, `shared/ui/console/console-v15.css` |
| Thiết bị trong Lô đã góp | hộp chú thích biểu đồ bo 12px | `features/investor/portfolio/DevicesTab.tsx` |
| Chi tiết đơn, phần ghi nhận hàng thực nhận | khung lồng trong khung | `features/customer/OrderShipments.tsx` |
| Ô tìm địa chỉ | bo 14–16px | `shared/party/vnAddressPicker.css` |

## E. Màn chưa có kịch bản nào dừng lại ở đó, phải tự mở xem

`/admin/parties` (danh sách), `/admin/qc`, `/admin/batches/new`, `/admin/parameters`, `/admin/capital-policies`, `/admin/grading`, `/admin/grading/:id`, `/admin/claims`, `/admin/claims/:claimNo`, `/admin/holding-extensions`, `/admin/supplier-payments`, `/operator/partners`, `/operator/members`, `/operator/claims`, `/operator/disbursements`, `/operator/settlement`, `/investor/offtake`, `/investor/offtake/orders/:orderNo`, `/investor/deliveries`, `/investor/sites`.

## F. Không phải lỗi

Màu chú giải trạng thái hộp nuôi, sọc cột kệ, chú thích trên dàn 3D, màu đường biểu đồ, nền cảnh báo thật, số đếm trong menu.
