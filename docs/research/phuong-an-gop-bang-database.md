# Phương án gộp bảng database

> Lập ngày 18/12/2026, theo `origin/develop` lúc đó. Đã chốt ngày 18/12/2026: **dừng ở 40 bảng**. Chưa sửa code, chưa đổi database nào.

## 1. Vấn đề

Cuối tháng 11, nhóm đã gộp database còn **39 bảng** (migration V036 đến V053). Từ đó tới nay có thêm **8 bảng**, nên `develop` hiện có **47 bảng**. Trong 8 bảng này, một bảng mới được thêm ngày 17/12 cho địa bàn của nhân viên kiểm phẩm.

Số bảng ở đây không tính `SchemaVersions`, là bảng của công cụ chạy migration.

## 2. Phương án đã chốt

| Việc | Bảng | Số bảng còn lại |
|---|---|---|
| Hiện tại | | 47 |
| Xoá bảng không còn dùng | 2 bảng | 45 |
| Gộp vào bảng có sẵn | 5 bảng | 40 |
| Giữ riêng bảng chứa ảnh | 1 bảng | **40** |

Lý do giữ riêng bảng ảnh ở mục 5.

## 3. Hai bảng nên xoá

| Bảng | Vốn dùng để | Vì sao xoá được |
|---|---|---|
| `preorder_delivery_quote_email` | Hàng đợi email báo phí giao hàng | Luồng báo phí đã bị bỏ khỏi code. Không còn chỗ nào đọc hoặc ghi bảng này |
| `incoming_gradeai_assessment` | Kết quả AI khi kiểm cua đầu vào | Từ 05/12 không còn chỗ nào ghi thêm. Code chỉ còn đọc để hiện các lượt đo cũ cho nhân viên kiểm phẩm |

Trên máy dev cả hai bảng đều trống. **Cần kiểm tra trên Azure trước khi xoá.** Nếu Azure có lượt đo cũ cần giữ thì chuyển vào `measurement_record` thay vì xoá.

Xoá bảng thứ hai phải gỡ theo khối "lượt GradeAI đã đo" ở trang nhận hàng của nhân viên kiểm phẩm và API đi kèm.

## 4. Năm bảng nên gộp

Làm giống đợt gộp trước: thêm một giá trị `record_type` và các cột còn thiếu vào bảng có sẵn.

| Bảng hiện tại | Dùng để | Gộp vào | `record_type` | Cột phải thêm |
|---|---|---|---|---|
| `shipment_agreement` | Thoả thuận với khách khi giao thiếu | `delivery_record` | `Agreement` | 9 |
| `shipment_reweigh` | Cân lại từng con khi giao | `delivery_record` | `Reweigh` | 5 |
| `station_operator_access` | Trại nào được dùng chung trạm đo | `device_record` | `StationAccess` | 1 |
| `holding_schedule_change` | Thu hoạch sớm, gia hạn, mốc đã nhắc | `batch_record` | `ScheduleChange` | 10 |
| `qc_inspector_region` | Địa bàn của nhân viên kiểm phẩm | `user_record` | `QcRegion` | 4 |

Các ràng buộc phải giữ nguyên tác dụng sau khi gộp:

- Mỗi chuyến giao chỉ có một thoả thuận cho mỗi giai đoạn (lúc xuất, lúc nhận).
- Cân lại mà gửi trùng yêu cầu thì không ghi hai lần.
- Mỗi trại chỉ được cấp quyền một lần trên một trạm.
- Mỗi Lô chỉ có một đề nghị gia hạn đang chờ, và tối đa một lần được duyệt.
- Mỗi nhân viên kiểm phẩm chỉ khai một tỉnh một lần.

**Giao diện và API không đổi.** Chỗ phải sửa trong code là lớp dữ liệu và các câu tìm theo khoá cũ: 6 chỗ tìm `shipment_agreement` và 1 chỗ tìm `station_operator_access`.

## 5. Bảng ảnh `gradeai_image_blob`: giữ riêng

Bảng này chứa nội dung file ảnh từ trạm AI, mỗi ảnh tối đa 15 MB. Nó là kho file, không phải dữ liệu nghiệp vụ.

| | Giữ riêng (đã chọn) | Gộp vào `device_record` |
|---|---|---|
| Số bảng | 40 | 39 |
| Ưu điểm | Tách file nặng khỏi dữ liệu nghiệp vụ, dễ dọn hoặc chuyển đi nơi khác sau này | Đúng con số 39 |
| Nhược điểm | Nhiều hơn mục tiêu một bảng | Truy vấn cả bảng `device_record` có thể vô tình kéo theo nội dung ảnh |

## 6. Cách làm

Chia thành ba PR để dễ kiểm tra và dễ lùi lại:

| PR | Nội dung | Rủi ro |
|---|---|---|
| 1 | Xoá 2 bảng không còn dùng | Thấp, sau khi đã kiểm tra Azure |
| 2 | Gộp `station_operator_access`, `holding_schedule_change`, `qc_inspector_region` | Trung bình |
| 3 | Gộp `shipment_agreement`, `shipment_reweigh` | Cao nhất, vì liên quan tiền hỗ trợ và hoàn cọc khi giao thiếu |

Mỗi PR gộp gồm các bước:

1. Thêm cột và giá trị `record_type` vào bảng đích.
2. Chép dữ liệu cũ sang, lưu mã cũ vào cột `legacy_id` để tra được nhật ký kiểm toán cũ.
3. So số dòng trước và sau. Lệch thì dừng, không xoá bảng cũ.
4. Tạo lại ràng buộc và chỉ mục trên bảng đích, rồi xoá bảng cũ.
5. Sửa code, chạy toàn bộ test, thử migration trên database có dữ liệu.
6. Cập nhật số bảng trong `database/README.md`.

## 7. Điều kiện trước khi làm

1. **Đưa nhánh `feat/delivery-weight-and-dead-crab-replacement` lên `develop` trước.** Nhánh này chứa dung sai cân xuất, cảnh báo hao hụt và thay cua chết trong đơn. Nhánh đã theo `develop` mới nhất ngày 18/12, chưa push.
2. **Migration gộp bảng bắt đầu từ V091.** Nhánh trên dùng V089 và V090.
3. **Báo người làm `qc_inspector_region`** (tác giả commit: rakkiu), vì bảng mới vào `develop` ngày 17/12 và có thể đang được làm tiếp.
4. **Đếm số dòng của cả 8 bảng trên Azure và có bản sao lưu.** Bảng đã xoá chỉ lấy lại được từ bản sao lưu.
5. **Chọn lúc không ai demo để triển khai.** Migration chạy trước khi API mới lên, nên trong khoảng đó API cũ sẽ lỗi ở các chức năng liên quan.

Câu lệnh đếm trên Azure, chỉ đọc:

```sql
SELECT t.name AS bang, SUM(p.rows) AS so_dong
FROM sys.tables t
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
WHERE t.name IN ('preorder_delivery_quote_email', 'incoming_gradeai_assessment', 'gradeai_image_blob',
    'shipment_agreement', 'shipment_reweigh', 'station_operator_access', 'holding_schedule_change', 'qc_inspector_region')
GROUP BY t.name ORDER BY t.name;
```

## 8. Mô hình bán mới có cần bảng mới không

Dự kiến **không**. Dữ liệu mới nằm trong bảng có sẵn:

| Dữ liệu | Bảng |
|---|---|
| Đơn bao tiêu, đơn rao bán | `sales_order`, `sales_record` |
| Biểu quyết giảm giá hoặc chia cua | `batch_record` (đã có sẵn loại biểu quyết và phiếu bầu) |
| Giao hàng, chia cua cho nhà đầu tư | `delivery_record`, `inventory_record` |
| Tỷ lệ giảm loại 2, số ngày bán, hạn nhận hàng của từng Lô | Cột trong `batch` |
| Khoảng cho phép do Admin đặt | `platform_parameter` |

## 9. Đã chốt và còn chờ

- **Đã chốt:** dừng ở 40 bảng, giữ riêng `gradeai_image_blob`.
- **Còn chờ:** số dòng trên Azure của 2 bảng định xoá (mục 3). Nếu trống thì xoá hẳn. Nếu `incoming_gradeai_assessment` có dữ liệu cần giữ thì chuyển vào `measurement_record`, tổng số bảng vẫn là 40.
