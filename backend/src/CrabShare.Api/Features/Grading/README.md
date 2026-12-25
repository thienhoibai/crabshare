# Grading — lượt đo và phân hạng từng con (BR v1.5, G4–G5)

Chuẩn T/SCFA 0014-2024 là chuẩn nội bộ tham chiếu, không phải chứng nhận (BR-038). Size theo khối lượng cân (bảng 3.2), mức C = khối lượng (g) ÷
chiều dài mai CL (cm)³ (bảng 3.3), dải xuyên sáng viền mai cho cua gạch (BR-227). AI chỉ đề xuất số đo; Nhân viên kiểm phẩm duyệt hạng (BR-155).

## Luồng
1. Người nuôi bắt đầu thu hoạch (`POST /api/batches/{code}/start-harvest`, lô có lưu nuôi) và mở lượt đo bằng mã cua
   (`POST /api/measurement-sessions` `{crabCode, stationCode}` hoặc `{crabCode, procedure:"Manual"}`).
2. Trạm gửi bản tin (xem `Features/Devices`) → ghi khối lượng, chạy AI trên ảnh đèn trắng và soi đỏ → đề xuất. Lượt đo tay: `POST /api/measurement-sessions/{no}/values`
   `{weightG, carapaceLengthCm, carapaceWidthCm, edgeBandMm}`; với lượt đo bằng trạm chỉ bổ sung thước kẹp khi ảnh lỗi hay AI không chắc.
   Con cua đã có đề xuất thì phải gửi kèm `{expectedDecisionNo, expectedVersionNo}` của bản đang xem (đủ cả hai hoặc bỏ trống cả hai;
   thiếu một hay sai định dạng → 422 `grading.invalid_measurement_version`). Bản hiện hành đã khác → 409 `grading.measurement_conflict`,
   đã duyệt hay loại → 409 `grading.already_decided`; cả hai trường hợp không ghi gì. Client không tự gửi lại, người nhập xem bản mới rồi đo lại.
3. Đề xuất Draft khi không có lý do giữ; Hold khi cận ngưỡng (dải % của bộ quy tắc), ảnh kém, AI dưới ngưỡng tin cậy, thiếu thước kẹp, chờ cảm quan.
4. Nhân viên kiểm phẩm được phân ngẫu nhiên cho buổi đo của Lô (không có quan hệ với Lô, BR-017):
   - `POST /api/grade-decisions/{no}/approve` `{finalGrade?, sensoryNote, reason}`: hạng cuối chỉ bằng hoặc thấp hơn đề xuất; hạ hạng phải ghi lý do.
   - `POST /hold` `{reason}`: cần Nhân viên kiểm phẩm thứ hai (phân ngẫu nhiên) `POST /confirm-hold`, rồi người thứ hai duyệt hoặc loại.
     Người thứ hai không đo, nên còn lý do `CaliperRequired` thì `hold` và `confirm-hold` trả 422 `grading.caliper_required`: đo chiều dài mai
     trước. Đã giữ lại thì số đo đứng yên. Hồ sơ cũ mang cả `QcHold` và `CaliperRequired`: người được cân Lô bổ sung đúng `carapaceLengthCm`
     (gửi thêm số khác → 422 `grading.caliper_only`); bản mới giữ người giữ và lý do, người thứ hai phải xác nhận lại.
   - `POST /reject` (multipart: LiveStatus, FoodSafety, Reason, Photo): cua chết, yếu nặng, không an toàn → tiêu huỷ (BR-156).
   - `POST /revise` (multipart: FinalGrade, Reason, Photo; tuỳ chọn WeightG, CarapaceLengthCm, RoeAssessment): tạo phiên bản quyết định mới, giữ quyết định cũ (BR-157). Khoảng cân luôn tính từ số gram theo bộ quy tắc của quyết định; muốn đổi khoảng thì gửi số cân lại. `FinalSize` chỉ còn để tương thích: khác khoảng tính lại thì 422 `grading.size_from_weight`.
5. Duyệt xong: cua Graded, được phân bổ ngay cho đợt giao sớm nhất cùng quy cách (Features/Delivery). Mọi con đã nhận có quyết định chốt thì Lô Selling (BR-152).
   Lô P có lưu nuôi: cua vẫn ở đúng hộp gốc, lượt ở hộp chỉ đóng khi con cua rời trại (xuất chuyến, bán đã giao), chết hoặc bị loại (`Features/Holding/BoxLinks.cs`). QC cân xong trả cua về hộp `boxCode`. Lô khác rời hộp ngay khi duyệt.

## Đọc
`GET /api/measurement-sessions/{no}/measurements`, `/images/white|red`, `GET /api/batches/{code}/grading`, `/grade-decisions?status=`,
`GET /api/crab-units/{code}/grade-decisions`, `GET /api/grade-decisions/{no}` và `/photo`.
`GET /api/batches/{code}/grading` trả `hasHolding`: Lô có lưu nuôi thì cua chờ cân ở hộp (Holding), không thì vừa nhận (Received).
Lô thanh lý sớm (`Liquidating`) thuộc cả hai loại nên client không suy từ trạng thái Lô.
Riêng Lô lưu nuôi đang `Liquidating` thì cân cả cua ở hộp lẫn cua vừa nhận chưa xếp hộp, cân thẳng không cần xếp hộp.

## Admin
`GET /api/grading/standards` (công khai; `?includeRetired=true` thêm bộ đã ngừng áp dụng để đọc quy tắc của Lô khoá phiên bản cũ), `GET|POST /api/admin/grade-rule-sets`, `PUT /{id}/rules`, `POST /{id}/activate` (bộ đang dùng không sửa được),
`POST /api/admin/batches/{code}/grading-qc` (phân công lại khi lúc đo pool trống).

## AI đo mai (`Grading:Ai`)
`Mode = None` (mặc định: không có mô hình → yêu cầu thước kẹp), `Http` (`Endpoint` của dịch vụ mô hình, nhận multipart meta/white/red, trả
`{modelName, modelVersion, white:{status,imageQuality,landmarks,carapaceLengthCm,carapaceWidthCm,carapaceAreaCm2,confidence,error}, red:{status,edgeBandMm,confidence,error}}`),
`Simulated` (Development: số giả lập, mọi kết quả ghi `is_simulated = 1`).
