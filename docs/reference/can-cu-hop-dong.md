# Hợp đồng góp vốn: mẫu để trình bày và căn cứ

Đọc file này khi có người hỏi hợp đồng dựa vào đâu.

## Mở file nào

| Cần | Mở |
|---|---|
| Xem hợp đồng đã điền số liệu, kèm bảng căn cứ từng điều ở 3 trang cuối | [hop-dong-hop-tac-kinh-doanh-ban-dien-mau.docx](hop-dong-hop-tac-kinh-doanh-ban-dien-mau.docx) |
| Mẫu trống | [mau-hop-dong-hop-tac-kinh-doanh.docx](mau-hop-dong-hop-tac-kinh-doanh.docx) |
| Nguyên văn mẫu mà web đang dùng (CT-2026-09) | [contract-template-CT-2026-09.md](../../database/reference/contract-template-CT-2026-09.md) |

Tên người, giấy tờ, tài khoản và số tiền trong bản điền mẫu là giả định.

## Hợp đồng nằm ở đâu trên web

Mọi chỗ dùng chung một mẫu trong CSDL. Mẫu được khoá bằng SHA-256: file bị sửa thì hệ thống không sinh hợp đồng.

| Ai | Ở đâu | Thấy gì |
|---|---|---|
| Người nuôi | Đăng ký Lô, bước Gửi duyệt | Bản nháp, tô sáng dữ liệu vừa nhập |
| Admin | Duyệt Lô | Bản nháp PDF |
| Nhà đầu tư | Trang Lô đang gọi vốn; bước Số tiền góp | Hợp đồng mẫu của Lô, trước khi giữ chỗ |
| Hai Bên | Trang Hợp đồng; bước Hợp đồng khi góp vốn | PDF và nút ký |
| Hai Bên | Trang Hợp đồng, sau khi Lô đóng gọi vốn | Phụ lục 3: tỷ lệ vốn, số con, phần lẻ hoàn |

## Căn cứ chính và mức xác thực

| Căn cứ | Dùng cho | Đã xác thực tới đâu |
|---|---|---|
| Bộ luật Dân sự 2015, Điều 504 đến 512 | Loại hợp đồng, tài sản chung, chịu trách nhiệm, chấm dứt | Đọc nguyên văn Điều 504, 505, 506, 509, 510, 512 trên hethongphapluat.com. Điều 507, 508, 511 chưa chắc nguyên văn |
| Nghị định 96/2026/NĐ-CP, Điều 77 khoản 4 | 7 nhóm nội dung bắt buộc của hợp đồng BCC | Khớp giữa nhiều nguồn thứ cấp. Chưa đối chiếu được bản Công báo |
| Luật Đầu tư 143/2025/QH15, Điều 3 khoản 14, Điều 22 | Hợp đồng BCC giữa nhà đầu tư trong nước | Đọc nguyên văn Điều 3 khoản 14. Điều 22 cần đối chiếu lại |
| Luật Giao dịch điện tử 20/2023/QH15, Điều 9, 11, 22, 23 | Ký số, dữ liệu làm chứng cứ | Đọc nguyên văn trên trang thứ cấp |
| Luật Thuế TNCN 109/2025/QH15 | Thuế 5% ở Điều 18 | Mức 5% cho thu nhập từ đầu tư vốn khớp nguồn thứ cấp. Chưa rõ lợi nhuận chia từ BCC có thuộc loại này không |
| Business Rule v1.5 của dự án (mã BR) | Công thức vốn, giải ngân, chia tiền | Quy tắc nội bộ. Có test tự động cho phần tính tiền |

## Nói thẳng khi bị hỏi

- Mẫu do nhóm soạn, chưa có luật sư rà soát. PDF trên web in khung "BẢN DEMO" ở trang đầu.
- Khoản 3 Điều 77 nói các bên lập **ban điều phối**. Mẫu chưa có điều khoản này, mới có uỷ quyền vận hành (Điều 7) và quyết định tập thể (Điều 12).
- Chữ ký số trong bản demo dùng CA kiểm thử, chưa có giá trị pháp lý.
- Số giấy tờ và số tài khoản trên web in che bớt. Bản Word in đủ số giả định để dễ nhìn.

## Tra lại nguồn

- Điều 77: [Sở Tư pháp Ninh Bình, hỏi đáp Nghị định 96/2026 (PDF)](https://sotuphap.ninhbinh.gov.vn/uploads/images/2026/t5/h%E1%BB%8Fi_%C4%91%C3%A1p_ngh%E1%BB%8B_%C4%91%E1%BB%8Bnh_96-2026-n%C4%91-cp.pdf), [Thư viện pháp luật, nội dung hợp đồng BCC](https://thuvienphapluat.vn/banan/tin-tuc/nhung-noi-dung-can-luu-y-khi-dau-tu-theo-hinh-thuc-hop-dong-bcc-tu-3132026-la-gi-20994)
- Thuế: [Luật 109/2025/QH15](https://thuvienphapluat.vn/van-ban/Thue-Phi-Le-Phi/Luat-Thue-thu-nhap-ca-nhan-2025-so-109-2025-QH15-665870.aspx)
- Các nguồn còn lại: mục 6 của bảng căn cứ trong bản điền mẫu
