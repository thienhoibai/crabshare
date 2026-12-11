# Thiết kế tinh gọn luồng tạo Lô P nuôi RAS (`/operator/batches/new`)

Ngày: 2026-12-11  
Quy mô: Thay đổi nhỏ (tinh gọn UI/luồng tạo Lô P ở frontend + cho phép `MinViableBasis` để trống ở backend; không đổi schema CSDL).

## 1. Mục tiêu và lý do

Chủ sản phẩm yêu cầu rút gọn tối đa màn hình tạo và sửa Lô P (`/operator/batches/new`, `/operator/batches/:code/edit`) để người nuôi thao tác nhanh, sạch chữ và không phải đoán các thông số không biết chính xác trước khi bắt cua:
- Không bắt chọn `Nhóm cua` khi tạo Lô.
- Không bắt nhập chính xác `g/con` cho cua đầu vào — thay bằng chọn khoảng cân thực tế tại vựa (`150 – 200g`, `200 – 250g`, `250 – 350g`, `350 – 450g`).
- Hệ thống tự tính sẵn `Thức ăn cả vụ` và `Điện, nước RAS` (cho phép bấm `Sửa` khi cần).
- Bỏ `Ghi chú căn cứ (tuỳ chọn)` / `Căn cứ vốn tối thiểu` khỏi giao diện.
- Bỏ nút `Điền nhanh giá chợ tham khảo`, badge `Phù hợp cỡ đầu vào`, dòng `Khung cân ... · Giá chợ tham khảo`, cột ước lượng `~250g/con` / `~350g/con` / `~500g/con` ở bảng giá bán sỉ.
- Bỏ toàn bộ các dòng chữ giải thích/gợi ý (`hint`, subtitle rườm rà, câu nhắc trống) bên dưới các ô nhập liệu.

### Ngoài phạm vi (Non-goals)
- Không thay đổi schema CSDL hay tạo migration mới.
- Không thay đổi mẫu hợp đồng `CT-2026-05`, quy trình Admin duyệt Lô, kiểm đầu vào QC, bộ quy tắc GradeAI (`GradeRuleSet`), phân bổ đơn hay quyết toán.
- Không thay đổi luồng Admin tạo Lô T / Lô A.

### Điều cần tránh (Anti-goals)
- Không hiển thị lại ô nhập số `g/con`, ước lượng `~250g/con`, nút/chữ giá chợ tham khảo, ô `Căn cứ vốn tối thiểu` hay chữ `hint` tĩnh dưới ô nhập trên form tạo Lô P.
- Không làm gãy việc mở sửa các bản nháp `Draft` / `NeedsRevision` cũ đã lưu trước đó (giữ nguyên `crabType` cũ ở nền, ánh xạ ngược cỡ đầu vào về khoảng gần nhất, giữ nguyên số `Feed` / `Utilities` đã sửa tay nếu khác mức tự tính).
- Không hiển thị lợi nhuận hay lợi suất kỳ vọng (BR-219).

## 2. Các phương án đã cân nhắc

1. **Phương án 1 — Gom còn 2 bước (`1. Thiết lập Lô` → `2. Hợp đồng & Gửi duyệt`) (Đã chọn):**
   - Toàn bộ form nhập nằm gọn trong Bước 1 với 4 phần tinh gọn; các điều khoản mặc định ít thay đổi được thu gọn thành 1 dòng tóm tắt có nút `Chỉnh sửa`.
   - Đánh đổi: Người muốn thay đổi % vốn tối thiểu, bán kính giao hay % chia công nuôi cần bấm mở thêm 1 nhịp `Chỉnh sửa`, đổi lại giảm hẳn 1 bước chuyển trang và cắt gần một nửa số ô nhìn thấy ngay.
2. **Phương án 2 — Giữ 3 bước, chỉ dọn sạch giao diện từng bước (Loại):**
   - Ít thay đổi cấu trúc luồng hơn, nhưng vẫn giữ nhịp 3 bước và bày sẵn nhiều ô mặc định ít khi sửa, đi ngược mục tiêu tối giản tối đa.

## 3. Thiết kế chi tiết

### 3.1. Luồng 2 bước (`OperatorBatchForm.tsx`, `rasBatchModel.ts`)
- Bước 1: `1. Thiết lập Lô` (`thiet-lap`).
- Bước 2: `2. Hợp đồng & Gửi duyệt` (`gui-duyet`) — giữ nguyên checklist kiểm tra tài khoản nhận tiền Bên A, khung xem trước hợp đồng điện tử và nút `Gửi Admin duyệt`.
- Tương thích ngược query `?buoc=`: `lo`, `chi-phi`, `ke-hoach`, `gia`, `gia-ban`, `thiet-lap` hoặc không rõ đều về `thiet-lap`; `gui-duyet` vào `gui-duyet`.
- Khóa lưu nháp `localStorage` nâng phiên bản sang `crabshare:batch-ras-v3-draft:*` để tránh nạp nhầm dữ liệu bản nháp cũ có `seedAvgWeightG` tự do.

### 3.2. Bước 1 — Thiết lập Lô (`BatchTermsForm.tsx`)
Toàn bộ các `Field` trên form **bỏ `hint`** và bỏ câu nhắc rỗng dưới ô; chỉ hiện báo lỗi đỏ khi dữ liệu nhập không hợp lệ và hiện số tổng tự tính khi đã có giá trị.

1. **Kế hoạch nuôi**
   - Thanh trại nuôi + số hộp trống (`bf-site-badge`), chỉ hiện bộ chọn trại nếu hộ nuôi có từ 2 trại trở lên.
   - Bỏ bộ chọn `Nhóm cua`: Lô mới mặc định ngầm `crabType = 'FatteningMudCrab'`; Lô cũ đang sửa giữ nguyên `batch.crabType` ở nền.
   - 3 ô gọn: `Tên Lô *` (mặc định `Lô cua nuôi — đợt tháng M`, cho sửa), `Số con đưa vào nuôi *`, `Số ngày nuôi *` (mặc định `25`, khung `15–45` cho `FatteningMudCrab`, giữ khung cũ cho Lô legacy).

2. **Chi phí sản xuất trực tiếp (`CostPlanEditor.tsx`)**
   - **Cua đầu vào:**
     - 4 nút chọn khoảng cân: `150 – 200g` (mức giữa `175g`), `200 – 250g` (mức giữa `225g`, mặc định), `250 – 350g` (mức giữa `300g`), `350 – 450g` (mức giữa `400g`).
     - 1 ô `Giá mua cua đầu vào (đ/kg) *`. Bỏ hoàn toàn ô nhập `g/con`.
     - Quy đổi sổ cái `Seed`: `Quantity = round3(plannedQuantity * midpointG / 1000)`, `Unit = 'kg'`, `UnitPrice = seedPricePerKg`, `Basis = 'Khoảng <label>/con (~<midpointG>g) × <plannedQuantity> con'`.
     - Khi mở sửa bản nháp cũ có `Seed` lưu theo `kg` hoặc `con`, chọn khoảng cân có `midpointG` gần nhất với khối lượng bình quân đã lưu.
   - **Thức ăn cả vụ (tự tính mặc định):**
     - Công thức tự tính: `feedKg = max(1, round1(plannedQuantity * midpointG * 0.05 * holdingDays / 1000))`, đơn giá mặc định `35.000 đ/kg`.
     - Hiển thị 1 dòng gọn: `Thức ăn cả vụ` · `Tự tính (<feedKg> kg × 35.000 đ/kg)` · nút `Sửa` · thành tiền `đ`.
     - Khi bấm `Sửa`, mở 2 ô `Số lượng (kg)` và `Đơn giá (đ/kg)` cùng nút `Dùng tự tính` để quay về tự động.
   - **Điện, nước RAS (tự tính mặc định):**
     - Công thức tự tính: `utilitiesAmount = plannedQuantity * holdingDays * 1.000` (`1.000 đ/hộp/ngày`).
     - Hiển thị 1 dòng gọn: `Điện, nước RAS` · `Tự tính (1.000 đ/hộp/ngày)` · nút `Sửa` · thành tiền `đ`.
     - Khi bấm `Sửa`, mở 1 ô `Chi phí điện, nước cả vụ (đ)` cùng nút `Dùng tự tính`.
   - **Dải kết quả dự toán:** giữ 2 KPI `Chi phí chuẩn mỗi con`, `Tổng vốn gọi (100%)` và thanh 2 đợt giải ngân (`Đợt 1 · Nhận cua & đầu vụ`, `Đợt 2 · Giữa vụ`) gọn, không mô tả dài dòng.

3. **Bảng giá bán sỉ theo cỡ cua (`BatchOffersEditor.tsx`)**
   - Bỏ nút `Điền nhanh giá chợ tham khảo`, bỏ thanh toolbar thừa, bỏ badge `Phù hợp cỡ đầu vào` / `Nhỏ hơn cua đầu vào`, bỏ dòng `Khung cân ... · Giá chợ tham khảo`, bỏ cột `~250g/con` / `~350g/con` / `~500g/con`, bỏ khung ghi chú giỏ chung dưới bảng.
   - Mỗi cỡ thương phẩm (`M`, `L`, `XL`; chỉ hiện `OUT` nếu bản nháp cũ đã chọn) hiển thị đúng 1 hàng 2 cột sạch:
     - Trái: `[Checkbox] Tên cỡ` (`Cỡ ~250g (4 con/kg)`, `Cỡ 300 – 400g/con`, `Cỡ 450 – 650g+/con`).
     - Phải: `[MoneyInput: Nhập giá đ/kg]`.
   - Gõ giá tự tích chọn dòng; vẫn kiểm tra lỗi cứng (giá `50.000 – 5.000.000 đ/kg`, cỡ lớn không rẻ hơn cỡ nhỏ — BR-043) và cảnh báo khi doanh thu ước tính mỗi con thấp hơn `Chi phí chuẩn mỗi con`.
   - Backend vẫn tự snapshot `RefMinPricePerKg` / `RefMaxPricePerKg` từ `ProductSpecification` vào `Offer` khi lưu (BR-041).

4. **Điều khoản mặc định (thu gọn)**
   - Mặc định hiển thị 1 dòng tóm tắt giá trị đang áp dụng:  
     `Vốn tối thiểu 80% · Giao 100 km · Sống 85% · Công nuôi 20% · Chuẩn bị 3 ngày · Bán 14 ngày` + nút `Chỉnh sửa`.
   - Khi bấm `Chỉnh sửa`, bung các ô chỉnh gọn (không chữ `hint` dưới ô): `Tỷ lệ vốn tối thiểu (%)` (`70/80/90/100%`), `Bán kính giao sỉ (km)` (`50/100/150/200 km`), `Tỷ lệ cua sống cam kết (%)` (`80/85/90%`), `Phần chia công nuôi (%)` (`15/20/25%`), `Chuẩn bị bắt cua (ngày)`, `Ngày bán sau thu hoạch (ngày)` và lưới 3 bậc chia công nuôi.
   - Bỏ hoàn toàn `Ghi chú căn cứ (tuỳ chọn)` và `Căn cứ vốn tối thiểu` khỏi giao diện.

5. **Cột phải Tóm tắt lô (`OpAside`)**
   - Bỏ nhãn phụ `Cua thịt` thừa ở tiêu đề phụ nếu đã ẩn Nhóm cua (giữ `Nuôi hộp RAS` gọn); giữ các số liệu chính đồng bộ tức thì (`Số con`, `Thời gian nuôi`, `Chi phí chuẩn/con`, `Vốn tối thiểu`, `Tổng vốn gọi`, `Cỡ cua chào bán`, `Giá sàn bảo vệ (85%)`).

### 3.3. Backend (`BatchService.cs`)
- Tại `BatchService.ApplyTermsAsync` (chế độ `P`): chỉ bắt buộc `req.MinViableCapital is not null`. Bỏ yêu cầu bắt buộc `MinViableBasis`; khi trống hoặc chỉ có khoảng trắng thì lưu `null` (cột `min_viable_basis` đã cho phép `NULL` ở `V019`, màn Admin và Overview tự ẩn khi `null`, hợp đồng không dùng trường này).
- Không đổi validation của `Seed` (`unit = "kg"` hợp lệ với 4 khoảng `175g / 225g / 300g / 400g`), `Feed`, `Utilities`, `Offers`, `RemunerationTiers`, hay `DefaultMilestones`.

### 3.4. Tài liệu nghiệp vụ và kiểm thử
- Cập nhật [docs/business-context.md](../../business-context.md) và [docs/business-open-questions.md](../../business-open-questions.md) ghi nhận quyết định ngày 2026-12-11 (ẩn Nhóm cua trên UI tạo Lô P mặc định `FatteningMudCrab`, khoảng cân đầu vào thay `g/con`, tự tính thức ăn/điện nước có nút sửa, bỏ `Căn cứ vốn tối thiểu` và cho phép `MinViableBasis = null`, tinh gọn còn 2 bước).
- Cập nhật unit test frontend (`rasBatchModel.test.ts`), kiểm thử build web (`npm run build`), thêm/chạy test backend (`dotnet test backend/CrabShare.sln`) xác nhận Mode P tạo Lô không gửi `minViableBasis` vẫn hợp lệ và lưu `null`.

## 4. Phần giao cho bước triển khai
- Tinh chỉnh CSS chi tiết trong `operatorBatchForm.css` cho bố cục 2 bước, dòng chi phí tự tính có nút `Sửa`, bảng giá 2 cột và khối `Điều khoản mặc định` thu gọn trên desktop lẫn mobile.
- Đảm bảo không còn bất kỳ `hint` hay chữ giải thích thừa dưới các ô nhập trên toàn bộ form.
