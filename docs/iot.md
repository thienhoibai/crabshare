# Phần cứng IoT và GradeAI

Tài liệu này mô tả lớp thiết bị của CrabShare: trạm cân và đánh giá chất lượng **GradeAI**, camera chạy dàn, và dữ liệu thiết bị gửi về API. Quy tắc nghiệp vụ liên quan: BR-114, BR-116, BR-223–BR-227, BR-230 trong [business-rules-v1.5.md](reference/business-rules-v1.5.md).

> Mô hình tương tác và sơ đồ đi dây: [CrabShare Twin](https://crabshare-twin.vercel.app/?view=di-day).

## Trạm cân và đánh giá chất lượng GradeAI

**Phần cứng:** hộp kín, camera trên nóc, khay mica có ArUco đặt trên load cell + HX711, LED trắng, hai LED đỏ dưới khay, công tắc cửa, nút bấm, đèn báo và Raspberry Pi có Wi-Fi.

**Quy trình một lượt đo**

1. Operator mở lượt đo gắn mã cua và thiết bị.
2. Trạm kiểm cửa, hiệu chuẩn và độ ổn định cân.
3. Trạm cân, chụp ảnh trắng và ảnh soi đỏ, gửi bản tin kèm định danh và thời điểm.
4. AI đo chiều dài, chiều rộng, diện tích mai và dải xuyên sáng viền mai; hệ thống đề xuất size và hạng.
5. QC kiểm cảm quan và an toàn thực phẩm, rồi duyệt, giữ lại hoặc loại.

### Công thức phân hạng

Bố trí chụp và điểm mốc đo mai tham chiếu **Huang và cộng sự (2026), *Fishes* 11:388**; quy tắc phân hạng tham chiếu **T/SCFA 0014-2024** (bản sửa hiệu lực 01/08/2026) của Hiệp hội Thủy sản Trung Quốc.

```text
C = m / CL³
m  = khối lượng nguyên con, gram, từ cân đã hiệu chuẩn
CL = chiều dài mai, cm, từ chỗ lõm giữa trán tới mép sau mai
```

| Nhóm | C đặc cấp | C cấp 1 |
|---|---|---|
| Cua thịt | ≥ 0,66 | ≥ 0,62 và dưới 0,66 |
| Cua cái non | ≥ 0,50 | ≥ 0,47 và dưới 0,50 |
| Cua gạch/gạch dầu | Xếp size và cảm quan | Phân hạng phá hủy sau hấp ngoài phạm vi |

C là chỉ số hình thái; chiều rộng và diện tích là số đo bổ sung. Admin quản lý bộ quy tắc có phiên bản, mỗi Lô giữ bộ đã duyệt tới khi đóng. Nhãn bán ghi phân hạng nội bộ tham chiếu chuẩn. **QC quyết định hạng cuối**; ảnh lỗi hoặc độ tin cậy thấp chuyển sang đo đối chứng bằng thước kẹp. Độ trong toàn mai dưới đèn đỏ là chỉ số phụ, đối chiếu với C và đánh giá chuyên gia.

### Phần mềm trạm

Python trên Raspberry Pi: Picamera2, `lgpio` đọc HX711 và VL53L0X đo khoảng cách. Cấu hình trong `cau_hinh.py`, đọc cân trong `hx711_doc.py`, điều phối trong `tram_toi_thieu.py`; kèm các chương trình thử riêng camera, lấy nét, khoảng cách, cân, cửa và đèn.

Bản tối thiểu: kiểm cửa và hạn hiệu chuẩn 30 ngày; lấy 10 mẫu cân, bỏ hai cực trị, kiểm độ lệch 0,2 g của tám mẫu còn lại; đo khoảng cách rồi chụp, lưu `ket_qua.json` và ảnh.

**Lộ trình:** hai chế độ chiếu sáng, nút/đèn trạng thái, lấy bì tự động, liên kết lượt đo và hàng đợi gửi API. Sai số cần được đo trên thiết bị và cua thật.

## Camera chạy dàn

Camera tự di chuyển theo cột và tầng hộp, đưa đầu chụp tới vị trí hộp, chiếu hồng ngoại và chụp theo lịch để theo dõi quá trình lưu nuôi.

- **Cơ khí (v0.2):** ray V-slot, đai GT2 trục X, vít me trục Z, trượt Y và xi lanh điện.
- **Điện tử:** Raspberry Pi 3 B+ gần camera NoIR V2, đầu đèn hồng ngoại, cảm biến khoảng cách, A4988, L298N, MOSFET, công tắc hành trình và dừng khẩn.
- **Gói kỹ thuật:** hai mô hình FreeCAD (rút đầu dò, đang chụp), script `camera_dan_in3d.py` dựng CAD, `to_mau_chup_anh.py` tạo ảnh, danh sách chi tiết in và báo cáo hình học.

**Trạng thái:** nguyên mẫu. 15/15 kiểm tra hình học đạt ở cả hai trạng thái; chưa in và chưa lắp thử. Việc tiếp theo: đo dàn/hộp thật, kiểm khe hở, hoàn thiện treo dây theo xe, nối ray và che nguồn, kiểm chứng phần mềm điều khiển và gửi ảnh trên mẫu thực (một dàn, hoặc tool giả lập cùng API).

## Dữ liệu thiết bị

BR-114, BR-116 và BR-230 xác định bốn loại thiết bị: camera hộp, camera chạy dàn, cụm cảm biến nước và trạm đo. Admin đăng ký thiết bị và gắn phạm vi. Bản tin có mã duy nhất để gửi lại chỉ ghi một lần; mất mạng thì lưu tạm, mất kết nối thì phát cảnh báo.

| Dữ liệu | Lưu ở | Ghi chú |
|---|---|---|
| Ảnh hộp/dàn | `DeviceImage` | Chụp theo lịch hoặc ngẫu nhiên |
| Bằng chứng | `EvidenceAsset` | Nguồn, người chụp, giờ máy chủ, vị trí, mã hộp/cua, băm ảnh |
| Ảnh trạm đo | `MeasurementSession` | Gắn với lượt đo |

**Cảm biến môi trường:** cụm ESP32 đo nhiệt độ, pH và độ mặn dùng để giám sát môi trường và cảnh báo.

## Tích hợp hiện tại

Gói phần mềm trạm và camera được cung cấp ngoài repository. Chương trình trạm tối thiểu và mô hình CAD đã có; tích hợp phần cứng đầu cuối với API đang được hoàn thiện.
