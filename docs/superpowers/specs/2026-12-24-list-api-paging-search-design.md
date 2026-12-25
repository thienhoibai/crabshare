# Phân trang, tìm kiếm cho API danh sách và giảm truy vấn thừa ở BE

Ngày: 2026-12-24. Yêu cầu của chủ dự án trong chat cùng ngày: rà BE, thêm phân trang và tìm kiếm ở chỗ còn thiếu, sửa chỗ chậm, và làm giao diện tương ứng trên web.

## Mục tiêu

Mỗi danh sách có thể dài ra theo thời gian phải trả theo trang, tìm được ở máy chủ, và số truy vấn CSDL không tăng theo số dòng. Người dùng web tìm được đúng dòng cần xem mà không phải cuộn.

Không làm: đổi quy tắc nghiệp vụ, đổi công thức tiền, đổi dạng dữ liệu mà ứng dụng mobile đã cài đang đọc, thêm Redis hay công cụ tìm kiếm riêng.

## Quy tắc chung cho API danh sách

| # | Quy tắc |
|---|---|
| L1 | Phân trang bằng `page` (từ 1) và `pageSize` (1–100, mặc định 20). Trả `items`, `page`, `pageSize`, `total`. Giữ quy ước `PageQuery` / `PagedResult` đã có. |
| L2 | Ô tìm kiếm luôn là tham số `q`, tối đa 100 ký tự, bỏ khoảng trắng hai đầu; để trống là không lọc. Từ 2026-12-25: gõ nhiều từ thì dòng phải khớp mọi từ, mỗi từ ở cột nào cũng được (xem `docs/conventions.md` §2). Endpoint cũ đang dùng `search` thì giữ nguyên. |
| L3 | Lọc, sắp xếp, đếm và cắt trang chạy trong CSDL. Không tải hết rồi cắt trong bộ nhớ. |
| L4 | Thứ tự luôn có khoá chính làm tiêu chí cuối, để dòng trùng thời điểm không lặp hoặc mất giữa hai trang. |
| L5 | Không cắt âm thầm. Danh sách trước đây chỉ trả 200 hoặc 500 dòng đầu thì nay có `total` và lật trang được. |
| L6 | Số ở đầu trang (số việc chờ, tổng tiền chờ) do máy chủ tính trên toàn bộ dữ liệu, không cộng từ trang đang xem. |
| L7 | Dữ liệu đi kèm mỗi dòng được nạp theo cả trang, không nạp từng dòng. |

## Cách làm đã cân nhắc

- **A. Đổi mọi endpoint sang `PagedResult`.** Gọn nhất nhưng làm hỏng ứng dụng mobile đã cài, vì mobile đọc mười endpoint ở dạng mảng.
- **B. Giữ thân là mảng, đưa tổng số vào header (`X-Total-Count`, `Link`) như GitHub.** Không hỏng mobile, nhưng trái quy ước `PagedResult` của dự án và kiểu sinh tự động cho web không đọc được header.
- **C. Tách theo người dùng (chọn).** Endpoint `/api/admin/*` chỉ web dùng thì đổi thẳng sang `PagedResult`, web sửa trong cùng PR. Endpoint mobile đang đọc thì giữ nguyên và thêm đường dẫn `/paged` bên cạnh, theo mẫu `device-images/paged` đã có.

Dùng số trang thay vì con trỏ (keyset): các bảng ở mức nghìn dòng, người dùng cần thấy tổng số và nhảy trang. Hộp thư, nơi cuộn liên tục, đã dùng con trỏ và giữ nguyên.

## Endpoint

Đổi sang phân trang, thêm `q` (web quản trị):

| Endpoint | Lọc thêm | Số tổng kèm theo |
|---|---|---|
| `/api/admin/claims` | `status`, `group` = Waiting, Running, Answered, Closed | số chờ quyết định, số đang xử lý, số theo từng trạng thái |
| `/api/admin/payment-instructions` | `type`, `status`, `batchCode`, `settlementId` | số và tiền chờ gửi, số bị từ chối, số theo từng trạng thái |
| `/api/admin/payments/unmatched` | | |
| `/api/admin/tranches` | `status` | số và tiền chờ duyệt, số chờ giải trình |
| `/api/admin/settlements` | `group` = Settling, Selling, Closed | số chờ và đang quyết toán |
| `/api/admin/funding/batches` | `stage` | số Lô đang mở, chờ chốt, vốn đã xác nhận, lệnh hoàn chưa xong |
| `/api/admin/intake-exceptions` | `status` | |
| `/api/admin/supplier-payments` | `status` | số và tiền chờ kiểm tra |
| `/api/admin/supplier-adjustments` | `status` | số chờ duyệt |
| `/api/admin/holding-extensions` | `status` | |
| `/api/admin/devices` | `operatorId`, `type`, `status` | |
| `/api/admin/batches/{code}/contracts` | | |
| `/api/admin/harvest-incidents` | `filter` = open, today, unconfirmed, late, gps, handover, missing, urgent, overdue, lost, all; `batchCode`, `kind` | |

Thêm `/paged` bên cạnh endpoint cũ (mobile vẫn đọc endpoint cũ), đều có `q`:

| Endpoint | Lọc thêm | Số tổng kèm theo |
|---|---|---|
| `/api/operators/me/alerts/paged` | `group` = Open, Acknowledged, Resolved | số theo từng trạng thái |
| `/api/operators/me/claims/paged` | `status`, `group` | như `/api/admin/claims` |
| `/api/operator/contracts/paged`, `/api/me/contracts/paged` | `group` = AwaitingMe, AwaitingOther, Done | `awaitingMe`, số theo từng trạng thái; hợp đồng chờ tôi ký xếp đầu |
| `/api/operator/settlements/paged`, `/api/me/settlements/paged` | `batchCode` | |

Đã phân trang, thêm `q`: `/api/batches`, `/api/admin/batches`, `/api/operators/me/batches`, `/api/admin/operators`, `/api/admin/kyc-checks`, `/api/preorders`, `/api/operators/me/preorders`.

- `/api/batches` nhận thêm `scope=funding`: chỉ Lô còn gọi vốn. Trước đây web lọc trên trang đã cắt nên sót Lô.
- `/api/preorders` nhận thêm `state` = Open, Closed và `batchCode`, trả kèm `open` và `closed`, vì trang đơn mua đang lọc trên từng trang nên đếm sai.
- `/api/operators/me/preorders` trả kèm `summary` (số đơn, số đơn và số con đang giữ, giá trị) tính trên mọi đơn.

Thêm lọc `batchCode`, vẫn trả mảng: `/api/operator/tranches`, `/api/admin/surplus-cases`. Một Lô chỉ có vài dòng nên không cần phân trang.

Tìm theo tên không phân biệt dấu: gõ `dam doi` ra `Đầm Dơi`. Mã và số tìm theo chuỗi con.

Giữ nguyên dạng mảng vì số dòng bị chặn bởi nghiệp vụ: danh sách nhân viên kiểm phẩm, thiết bị của một trại, tin bán lại của một khách, địa chỉ, giấy tờ, thành viên trại, việc của một QC, hồ sơ mua nguồn của một Lô.

## Sửa truy vấn nặng

| Chỗ | Hiện tại | Sửa |
|---|---|---|
| Lô công khai `/api/batches` | tải mọi Lô, khoảng 10 truy vấn mỗi Lô, rồi cắt trang | lọc và cắt trang trước, chỉ dựng Lô của trang |
| Nhật ký kiểm toán | mỗi lần lật trang băm lại cả chuỗi, trong giao dịch Serializable nên chặn mọi thao tác ghi | băm ngoài giao dịch; lật trang trong cùng mốc thì web gửi `verifyChain=false` |
| Danh sách thiết bị | 2 truy vấn mỗi thiết bị | nạp phạm vi theo cả danh sách, đọc tham số một lần |
| Phiếu nhận, cua của Lô, đơn bán ngoài, hồ sơ mua nguồn, phần dư, công nợ vựa | 1–6 truy vấn mỗi dòng | nạp theo cả danh sách |
| Job thiết bị mất kết nối | quét lại mọi thiết bị cho từng Lô | tính một lần cho mọi Lô |
| Sự cố buổi thu hoạch | khoảng 9 truy vấn mỗi Lô, web tải lại mỗi 20 giây | nạp theo cả trang |
| Số cảnh báo trên menu người nuôi | tải mọi cảnh báo mỗi phút chỉ để đếm | hỏi `alerts/paged?group=Open&pageSize=1` rồi đọc `total` |
| Chỉ mục | hàng đợi quản trị và job quét theo trạng thái không có chỉ mục phù hợp | 15 chỉ mục trong `V110__list_query_indexes.sql` |

## Web

- Một ô tìm kiếm (`SearchBox`), một thanh phân trang (`Pager`) và một hook đọc ghi bộ lọc trên đường dẫn (`useUrlFilters`) dùng chung, đặt trong `shared/ui/console/paging.tsx`. Các bản thanh phân trang cũ gộp lại.
- Gõ xong 300 ms thì tìm, bấm Enter thì tìm ngay. Đổi từ khoá hoặc bộ lọc thì về trang 1.
- Từ khoá, bộ lọc và số trang nằm trên đường dẫn, nên tải lại hoặc gửi liên kết vẫn đúng chỗ.
- Lật trang giữ bảng cũ trên màn hình cho tới khi có dữ liệu mới, không nháy.

## Cần để ý khi rà lại

- Trang ngoại lệ cua chết và chứng từ trả vựa: bấm "Tất cả" đang không gửi trạng thái, nên máy chủ hiểu là "chờ duyệt". Web phải gửi `All`.
- Người nuôi và nhà đầu tư chỉ tìm được trong dữ liệu của mình.
- Bộ lọc giai đoạn (`phase`) đang bị bỏ qua ở `/api/admin/batches`.
