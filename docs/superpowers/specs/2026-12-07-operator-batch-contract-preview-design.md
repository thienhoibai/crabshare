# Thiết kế: Xem trước Hợp đồng điện tử khi tạo Lô P (Operator Desktop)

Ngày: 2026-12-07  
Phạm vi: Bước 4 (`Gửi duyệt`) trong trang soạn Lô P (`/operator/batches/:code/edit?buoc=gui-duyet`) và endpoint nội dung xem trước hợp đồng.

## 1. Mục tiêu và bối cảnh

Khi Operator hoàn tất nhập thông tin Lô P (thông tin lô, giá bán & bên thu mua, kế hoạch chi phí & mốc giải ngân), ở Bước 4 (`Gửi duyệt`), Operator cần xem trước bản hợp đồng hợp tác kinh doanh sẽ được tự động sinh từ dữ liệu Lô P để nhà đầu tư xem và ký sau này.

- **Quy tắc nghiệp vụ:** Hợp đồng không qua duyệt riêng bởi Admin; nó tự sinh từ mẫu hợp đồng hiệu lực (`CT-2026-03`) và dữ liệu Lô P. Nút `Gửi Admin duyệt` ở Bước 4 là gửi **Lô P** cho Admin thẩm định (BR-051).
- **Cảm hứng và chuẩn UX:** Kết hợp tinh thần đọc văn bản sạch sẽ từ 3 ảnh mẫu TPBank (tờ A4 trắng trên nền xám dịu, badge số trang `1/N`, phóng to toàn màn hình đọc liên tục, khối xác nhận cam kết rõ ràng) với chuẩn desktop web của DocuSign / Deel / PandaDoc (chia 2 cột trên màn hình rộng, mục lục nhảy nhanh Điều/Phụ lục, tô sáng dữ liệu vừa nhập, thanh công cụ gọn, giữ nguyên nút tải PDF gốc).
- **Không nằm trong phạm vi:** Không sửa nội dung/hash của file mẫu `contract-template-CT-2026-03.md` (giữ nguyên SHA-256 trong CSDL), không thay đổi quy trình ký số giữa Operator và Investor, không thêm thư viện PDF nặng (`pdfjs-dist`).

## 2. Các hướng tiếp cận đã cân nhắc

1. **Hướng 1 (Đã chọn) — Backend trả JSON nội dung đã điền + Frontend render tờ A4 HTML/CSS + giữ nút tải PDF gốc:**
   - Tái sử dụng `ContractService.PlaceholdersAsync` và `ContractTemplateDocuments` để trả thêm endpoint `GET /api/batches/{code}/contract-preview/content` (template markdown đã phân tách hoặc markdown + map `values` đã điền).
   - Frontend dựng khung đọc tờ A4 trắng xếp trang dọc trên nền xám dịu, tô sáng nhẹ các giá trị Operator vừa nhập, nhảy nhanh theo mục lục Điều/Phụ lục, phóng to toàn màn hình (modal XL) và giữ nút `Tải PDF` gọi thẳng `GET /api/batches/{code}/contract-preview`.
   - *Lý do chọn:* Sắc nét ở mọi độ phân giải, đồng nhất mọi trình duyệt, cho phép tô sáng dữ liệu đã điền để kiểm lỗi nhanh, tải tức thì và không kéo thêm thư viện nặng.
2. **Hướng 2 — Cài `pdfjs-dist` vẽ trang PDF lên `<canvas>`:** Khớp 100% số trang với PDF nhưng nặng (~1MB+ worker), chậm hơn, không tô sáng được trường đã điền và không có mục lục nhảy nhanh.
3. **Hướng 3 — Nhúng `<iframe src={blobUrl}>`:** Ít code nhất nhưng thanh công cụ PDF mặc định của trình duyệt thô và không đồng nhất, không đạt trải nghiệm sạch sẽ như mẫu TPBank/DocuSign.

## 3. Thiết kế chi tiết

### 3.1. Backend (`CrabShare.Api/Features/Contracts`)
- Thêm DTO `ContractPreviewContentResponse` trong `ContractDtos.cs`:
  - `BatchCode`, `TemplateVersion`, `ContractNo` (`"BẢN NHÁP"`), `GeneratedAt`
  - `TemplateMarkdown` (nguyên văn mẫu `CT-2026-03` chưa thay placeholder)
  - `Values` (`IReadOnlyDictionary<string, string>` từ `PlaceholdersAsync`)
  - `InvestorPendingKeys` (danh sách khoá sẽ điền khi nhà đầu tư giữ chỗ: `investor.full_name`, `investor.id_or_tax_code`, `investor.payout_account`, `contribution.amount`, `contribution.amount_words`)
  - Lý do trả `TemplateMarkdown` + `Values` thay vì chuỗi đã ghép sẵn: frontend nhận biết chính xác từng vị trí `{{key}}` để tô sáng dữ liệu Operator vừa nhập (`filled`) khác với ô chờ nhà đầu tư (`pending`), đồng thời giữ đúng 100% logic điền từ `ContractService.PlaceholdersAsync` (không nhân đôi logic tính toán ở frontend).
- Thêm method `PreviewContentForBatchAsync(string batchCode, CancellationToken ct)` trong `ContractService.cs` (dùng chung kiểm tra quyền và `PlaceholdersAsync` với `PreviewForBatchAsync`).
- Thêm endpoint `GET /api/batches/{code}/contract-preview/content` trong `ContractsController.cs`.

### 3.2. Frontend (`web/src/features/operator/`)
- **Bố cục Bước 4 (`SubmitStep` trong `OperatorBatchForm.tsx`):**
  - Mở rộng grid riêng cho Bước 4 (`bf-submit-layout`, desktop `minmax(320px, 380px) minmax(0, 1fr)`, tối đa ~1280px; mobile/tablet < 1040px xếp 1 cột).
  - **Cột trái (sticky trên desktop):**
    1. Panel `Kiểm tra trước khi gửi` (`OpFlow` 4 mục sẵn có).
    2. Thẻ `Tóm tắt lô` (Chi phí chuẩn/con, Vốn mục tiêu, Thù lao người nuôi).
    3. Khối `Xác nhận trước khi gửi Lô` (lấy cảm hứng ảnh 3 TPBank): danh sách gạch đầu dòng ngắn gọn (đã kiểm tra số liệu Lô, đã rà soát bản xem trước hợp đồng tự sinh cho nhà đầu tư, hiểu rằng điều khoản thương mại sẽ khoá sau khi Admin duyệt Lô) + 1 checkbox bắt buộc (`Tôi xác nhận thông tin Lô và bản xem trước hợp đồng là chính xác`).
    4. Nút `Gửi Admin duyệt` (chỉ bật khi `ready && confirmed`) và nút `Huỷ Lô`.
  - **Cột phải (`BatchContractPreview`):**
    1. **Thanh công cụ dính đầu khung:** Tiêu đề `Bản xem trước hợp đồng điện tử` + mã mẫu `CT-2026-03`, nút `Mục lục` (dropdown nhảy nhanh tới Phần mở đầu, Bên A/B, Điều 1–24, Phụ lục 1 Chi phí, Phụ lục 2 Mốc & Giá, Chữ ký), bộ đếm trang nổi `1 / N`, nút Zoom (`90%` / `100%` / `115%`), nút bật/tắt tô sáng dữ liệu đã điền, nút `Xem toàn màn hình` (mở modal như ảnh 1–2 TPBank), nút `Tải PDF`.
    2. **Khung giấy A4 nền xám dịu (`#e9ecee` / token dịu theo hệ thống):** Các tờ A4 trắng có viền mảnh + bóng nhẹ, ngắt trang tự nhiên theo dấu `---` của mẫu `CT-2026-03` (tương ứng phần hợp đồng chính và các Phụ lục), mỗi tờ có chân trang `BẢN NHÁP · Mẫu CT-2026-03 · Trang X/N`.
    3. **Parser Markdown hợp đồng (`contractMarkdown.tsx`):** Hỗ trợ đầy đủ cú pháp riêng của `ContractPdfRenderer.cs` (`^^`, `^`, `^>`, `#`, `##`, `###`, `>`, `>>`, `-`, `1.`, `a)`, bảng `| ... |`, `---`, `[[chu_ky]]`, `**đậm**`).
    4. **Tô sáng dữ liệu thông minh:**
       - Giá trị từ dữ liệu Lô/Operator: nền vàng-cam rất nhạt (`highlight`), có tooltip nhỏ ghi nguồn (ví dụ: dữ liệu từ hồ sơ / Lô P).
       - Giá trị của Nhà đầu tư (`investor.*`, `contribution.*`): hiển thị kiểu chữ nghiêng mờ trong khung nét đứt nhẹ `(điền khi nhà đầu tư giữ chỗ)`.
    5. **Modal toàn màn hình (`BatchContractModal`):** Nền tối mờ, header sạch kiểu TPBank (`Hợp đồng điện tử · Lô {code}`, badge `Trang X/N`, nút tải PDF, nút đóng `×` / phím `Esc`), thanh mục lục cố định bên trái (trên màn hình lớn >= 1100px) + chuỗi tờ A4 rộng 794px ở giữa.
    6. **Trạng thái chưa lưu chi phí (`!plan`):** Hiển thị trạng thái trống rõ ràng hướng dẫn quay lại Bước 3 lưu kế hoạch chi phí để sinh bản xem trước hợp đồng.

### 3.3. Ngôn ngữ thị giác (anti-slop)
- Dùng đúng design tokens sẵn có của CrabShare (`--surface`, `--fg`, `--muted`, `--line`, `--accent`), chữ tiếng Việt sắc nét (`Be Vietnam Pro` / font chuẩn của web), tỷ lệ chữ văn bản pháp lý chuẩn dễ đọc (`13.5px–14px`, line-height `1.65`, bảng có căn lề số phải với `tabular-nums`).
- Không dùng gradient lòe loẹt hay card thừa; ưu tiên tương phản sạch giữa nền khay xám dịu và mặt giấy trắng, hiệu ứng chuyển mượt nhẹ khi nhấn nút hoặc mở modal.

## 4. Kiểm thử và xác minh
- **Backend unit/integration test:** Kiểm tra `PreviewContentForBatchAsync` trả về đúng `TemplateVersion`, `TemplateMarkdown`, các `Values` đã điền cho Lô P nháp, và từ chối truy cập nếu không phải chủ hộ nuôi/Admin hoặc không phải Lô P.
- **Frontend build & typecheck:** `npm run lint` (`tsc -b --noEmit`) và `npm run build` trong `web/`.
- **Kiểm tra trình duyệt thực tế:** Mở Bước 4 tạo/sửa Lô P, kiểm tra hiển thị 2 cột desktop, nhảy mục lục, bật/tắt tô sáng dữ liệu, mở/đóng modal toàn màn hình, checkbox xác nhận mở khoá nút `Gửi Admin duyệt`, tải PDF gốc.
