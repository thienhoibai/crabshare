# Mô hình bán mới: các điểm đã chốt và cần chốt

> Ghi chú nghiệp vụ, cập nhật 19/12/2026. Tài liệu để cả team đọc và quyết định. Mỗi điểm nêu vấn đề, các phương án và đề xuất.
> Nội dung quy tắc đầy đủ: [Business Rule nháp](business-rule-nhap-mo-hinh-ban-moi.md). Sửa Phiếu và TL: [bản nháp](ban-nhap-sua-phieu-br-tl-mo-hinh-ban-moi.md).
> Tình huống có ví dụ số: [Một nhà đầu tư góp 100% vốn và bao tiêu 100% sản lượng](tinh-huong-nha-dau-tu-gop-toan-bo-va-bao-tieu-toan-bo.md).

## Mô hình bán mới là gì

Luồng một Lô P theo mô hình mới:

Tạo Lô → Duyệt Lô → Gọi đầu tư → Nhà đầu tư góp vốn, **có thể đăng ký bao tiêu kèm cọc 20%** → Lô đủ điều kiện (đủ vốn hoặc đạt vốn tối thiểu) → Mua nguồn → Nhận cua → Giải ngân đợt 1 → Lưu nuôi → Giải ngân đợt 2 → Thu hoạch (xuất đầu ra) → **Hệ thống rao bán cua còn lại cho khách sỉ** → Khách đặt số lượng → Đơn sỉ hoặc đơn bao tiêu → Giao hàng → Nghiệm thu → (còn cua thì nhà đầu tư biểu quyết: giảm 20% bán thêm 7 ngày, hoặc dừng và chia cua) → Quyết toán.

Khác biệt chính so với hiện tại:

- **Trước đây:** khách (nhà hàng, thương lái) đặt trước có cọc ngay lúc Lô gọi vốn. Lô chỉ mở khi số con đặt trước đạt tỷ lệ tối thiểu.
- **Bây giờ:** cọc 20% là của **nhà đầu tư đăng ký bao tiêu**. Khách sỉ chỉ mua **sau thu hoạch**, từ những con cua thật đã cân và phân hạng, qua trang rao bán.
- **Nhà đầu tư bao tiêu bỏ cọc** (không nhận hàng): mất cọc. Phần cua đó được rao lại với giá gốc, và chỉ giảm khi cả Lô vào đợt giảm giá.

## Đã chốt

### Vốn và bao tiêu

| # | Vấn đề | Quyết định |
|---|---|---|
| 1 | "Bao tiêu" của nhà đầu tư là gì | Nhà đầu tư cam kết mua X con hoặc X kg của chính Lô đó, **giá chốt lúc góp vốn**, theo khoảng cân |
| 2 | Được bao tiêu loại cua nào | **Chỉ cua Đạt** |
| 3 | Cọc 20% tính trên gì, nằm ở đâu | Tính trên giá trị bao tiêu ước tính = số con × khối lượng quy đổi × giá/kg. Nằm trong tài khoản của Lô nhưng **tách riêng khỏi vốn nuôi** |
| 4 | Bao tiêu có là điều kiện mở Lô không | **Không.** Mở Lô chỉ xét vốn; bao tiêu là tuỳ chọn. Bỏ điều kiện tỷ lệ đặt trước tối thiểu hiện tại (BR-077, mặc định 30%) |
| 5 | Một nhà đầu tư được góp tối đa bao nhiêu % vốn | **Không có trần** (TL-17). Hệ thống công khai cơ cấu vốn và cảnh báo khi một người vượt 50% |
| 6 | Nhà đầu tư có được huỷ đăng ký bao tiêu không | **Được, trước khi Lô mở**, và hoàn đủ cọc. Lô đã mở mà huỷ thì mất cọc (sửa 19/12/2026) |
| 7 | Lô không đủ vốn bị huỷ thì cọc bao tiêu ra sao | Hoàn 100%, cùng lúc với hoàn vốn góp |
| 8 | Nhà đầu tư bao tiêu với giá thấp làm giảm doanh thu của các nhà đầu tư khác | Giá bao tiêu **bằng giá công khai trên trang Lô**, **không chiết khấu riêng** |

### Nhận hàng bao tiêu và mất cọc

| # | Vấn đề | Quyết định |
|---|---|---|
| 9 | Thu hoạch không đủ cua cho phần bao tiêu (cua chết, nhiều con Chưa đạt) | Nhà đầu tư nhận hết phần thực có. **Cọc của phần thiếu trừ luôn vào số tiền còn phải trả**, không hoàn riêng. Chỉ khi cọc lớn hơn tiền hàng thì hệ thống mới hoàn phần chênh. Được thay bằng khoảng cân gần nhất nếu nhà đầu tư đồng ý. Cua được gán cho đơn bao tiêu **trước** khi rao bán |
| 10 | Sau khi báo hàng sẵn sàng, nhà đầu tư có bao lâu để nhận hàng và trả nốt 80% | **Mặc định 3 ngày.** Người nuôi nhập khi tạo Lô, **tối thiểu 1, tối đa 7 ngày**; Admin duyệt cùng Lô; **khoá khi Lô mở gọi vốn**. Quá hạn thì mất cọc |
| 11 | Nhà đầu tư muốn nhận ít hơn phần đã bao tiêu (ví dụ bao tiêu 50 con, chỉ muốn nhận 20 con) | **Không được nhận một phần.** Nhận hết, hoặc mất cọc. Cua chết, hỏng khi giao hoặc khiếu nại được chấp nhận thì không tính tiền và không coi là từ chối nhận |
| 12 | Cua và tiền cọc của người bỏ cọc xử lý thế nào | **Tạm theo:** cọc vào doanh thu của Lô. Cua rao lại với **giá gốc**, chỉ giảm 20% khi cả Lô vào đợt giảm giá, mỗi con chỉ giảm một lần. Lô thu từ 100% đến 120% giá gốc nếu bán được |
| 13 | Người bỏ cọc có được chia lại phần cọc đã vào doanh thu không | **Có**, theo tỷ lệ vốn như mọi nhà đầu tư. Phần họ nhận lại nhỏ, nên bỏ cọc vẫn là thiệt |

### Rao bán cho khách sỉ

| # | Vấn đề | Quyết định |
|---|---|---|
| 14 | Giá rao bán cua Đạt | Bằng **giá người nuôi nhập lúc tạo Lô**, không đổi |
| 15 | Giá cua Chưa đạt (loại 2) | Giá cua Đạt × (100% − tỷ lệ giảm). **Admin đặt khoảng cho phép** trong trang Tham số (10% đến 20%, mặc định 15%), **người nuôi chọn một số trong khoảng đó** khi tạo Lô, khoá khi Lô mở gọi vốn. Admin đổi khoảng thì chỉ áp cho Lô mở gọi vốn sau ngày hiệu lực (BR-218) |
| 16 | Ai lên đơn | **Khách sỉ tự đặt trên web**, người nuôi xác nhận |
| 17 | Đối tượng khách | **Chỉ bán sỉ**, không bán lẻ |
| 18 | Thanh toán đơn rao bán | Khách **đặt cọc khi đặt đơn, trả phần còn lại khi nghiệm thu** (giống luồng hiện tại) |
| 19 | Khách đặt rồi chưa trả cọc thì giữ hàng bao lâu | **2 giờ.** Quá 2 giờ chưa trả cọc thì đơn tự huỷ và cua quay lại trang rao bán |
| 20 | Bộ kiểm tra (validate) chỉ bán sỉ | Chỉ tài khoản khách B2B đã hoàn tất hồ sơ · mỗi đơn tối thiểu 10 con · không đặt quá số con đang rao · mỗi khách tối đa 1 đơn chưa trả cọc · phần lẻ cuối Lô dưới 10 con thì cho mua hết |
| 21 | Khiếu nại đơn bao tiêu | **Dùng chung luồng với khách sỉ**: khiếu nại được chấp nhận thì tiền bồi hoàn trừ vào phần còn lại phải trả |

### Sau thu hoạch

| # | Vấn đề | Quyết định |
|---|---|---|
| 22 | Cua chết khi đã được gán vào đơn | Tự gỡ khỏi đơn và tìm con thay cùng khoảng cân. Không có con thay thì đơn thành giao thiếu. Số con đang rao giảm ngay. Quy tắc này **đã có trong BR-160**, code đã sửa trên nhánh mới, chưa lên `develop` |
| 23 | Một người góp 100% vốn và bao tiêu 100% cua | **Cho phép**: trả tiền cua bằng tiền mới, giá bằng giá công khai, người nuôi và bên liên quan không được làm việc này |
| 24 | Một người góp một phần vốn nhưng bao tiêu toàn bộ cua | **Không giới hạn**, chỉ công khai lượng bao tiêu trên trang Lô |
| 25 | Số ngày bán và chi phí | **Mọi Lô bán 14 ngày**, đếm từ khi mọi con đã phân hạng xong; người nuôi không chọn. **Nhà đầu tư trả thức ăn, điện nước của 7 ngày đầu. Từ ngày 8 người nuôi tự chịu** (sửa 19/12/2026). Lý do: cho chọn 7 hoặc 14 thì người nuôi luôn chọn 7 để khỏi tự trả |
| 26 | Hết số ngày bán mà còn cua | Nhà đầu tư **biểu quyết trong 2 ngày cuối của hạn bán**, báo qua email: giảm 20% và bán thêm, hoặc dừng bán và chia cua. Phiếu tính **theo tỷ lệ vốn góp**; vốn đúng 50-50 thì xét số người |
| 27 | Đợt giảm giá | Giảm **20%**, bán thêm **7 ngày** kể từ khi biểu quyết xong. Trang Lô hiện nổi bật mức giảm và số ngày còn lại |
| 28 | Hết đợt giảm giá mà vẫn còn cua | **Chia cua cho các nhà đầu tư**, lên đơn gửi về, rồi quyết toán. Nhà đầu tư phải nhận, sau đó tự bán hoặc tự dùng |
| 29 | Bên thu mua cuối Lô | **Bỏ.** Ai muốn mua cua còn lại thì mua trong đợt giảm giá như mọi khách sỉ |
| 30 | Chi phí 7 ngày giảm giá (ngày 15 đến 21) | **Người nuôi tự chịu**, để có động lực bán hết sớm. Bỏ khoản dự phòng của nhà đầu tư (sửa 19/12/2026) |
| 31 | Nhà đầu tư mua cua của Lô mình trong đợt giảm giá | **Không được** |
| 32 | Chia cua cho nhà đầu tư | **Tạm theo:** chia theo giá trị, không cắt con cua, phần lệch bù bằng tiền. Đến trại lấy thì miễn phí, giao tận nơi thì người nhận trả phí. Không ai nhận thì trại bán trong 2 ngày, tiền sau khi trừ phí thuộc về người đó |

### Chốt thêm ngày 19/12/2026

| # | Vấn đề | Quyết định |
|---|---|---|
| 33 | Hạn nhận hàng bao tiêu và hạn bán có thể đụng nhau | Hạn nhận hàng phải **kết thúc trước khi mở biểu quyết**, tối đa 7 ngày |
| 34 | Thu hoạch thiếu mà nhà đầu tư vẫn bỏ cọc | Mất **toàn bộ cọc** (chốt lại 20/12). Bao tiêu 50 con, cọc 4 triệu, thu hoạch 40 con: mất cả 4 triệu |
| 35 | Không ai bỏ phiếu, hoặc hoà cả vốn lẫn số người | Mặc định **giảm giá 20%** và bán thêm 7 ngày |
| 36 | Khách cố ý chờ giảm giá | Trang Lô không báo trước. Mua trong đợt giảm giá phải **trả trước 100%**, từ **20 con** mỗi đơn. Khách đã để 2 đơn quá hạn cọc ở Lô này thì không được mua |
| 37 | Phần cua lẻ cuối Lô | Khách **phải mua luôn phần lẻ**: không được để lại ít hơn một đơn tối thiểu. Cách tính **tạm theo**: còn 47 con trong đợt giảm giá thì mua từ 20 đến 27 con, hoặc mua hết 47 con |
| 38 | Nhà đầu tư có phải nhập địa chỉ nhà không | **Không bắt nhập lúc đăng ký hoặc góp vốn.** Chỉ bắt buộc địa chỉ đã ghim bản đồ và SĐT khi chọn giao tận nơi (hàng bao tiêu hoặc cua được chia). Ngoài bán kính giao của Lô thì đến trại lấy hoặc uỷ quyền người khác nhận |
| 39 | Hết hạn bán thì giao cua được chia lúc nào | Trại chia trong **1 ngày**, đề xuất ngày giờ giao trong **2 ngày tiếp theo**. Nhà đầu tư xác nhận hoặc xin đổi giờ một lần trong **24 giờ**; không trả lời thì giao theo lịch của trại |
| 40 | QC được phân công cân phân hạng không đến trại được thì đổi thế nào | Tận dụng cơ chế bốc thăm đổi QC sẵn có: QC báo bận kèm lý do để hệ thống tự bốc ngẫu nhiên QC khác (loại trừ QC cũ). Quá hạn chưa điểm danh hoặc hết pool thì Admin đổi thủ công/khẩn cấp, có ghi nhật ký kiểm toán |

### Chốt thêm ngày 20/12/2026

Xem mục K của `business-rule-nhap-mo-hinh-ban-moi.md` (BR-N41 đến BR-N51). Giá cua loại 2 giữ theo mục 15 ở trên, đã có trong code.

## Cần chốt

### 1. Bản nháp sửa hồ sơ
Mô hình mới khác Phiếu v1.7, BR v1.5, TL-23 và TL-30. Đã có [Business Rule nháp](business-rule-nhap-mo-hinh-ban-moi.md) và [Phiếu, TL nháp](ban-nhap-sua-phieu-br-tl-mo-hinh-ban-moi.md).
Cần lưu ý: Phiếu đang ghi "đơn hàng cuối không dưới giá sàn" trong danh sách kiểm thử của **câu hỏi nghiên cứu RQ1**. Bỏ bên thu mua là phải sửa cả chỗ này.
**Cần quyết:** đưa bản nháp cho người hướng dẫn xem trước khi sửa code.

### 2. Cua có sống khoẻ được 14 ngày bán cộng 7 ngày giảm giá không?
TL-23 ghi cua sống chỉ lưu ở bể thu hoạch vài ngày, và nói rõ chưa có số liệu thực tế về hạn bán hợp lý. Mô hình mới giữ cua trong hộp và vẫn cho ăn nên có thể lâu hơn, nhưng cua vẫn chết hoặc lột thêm.
**Cần làm:** hỏi trại đã phỏng vấn cua giữ được 21 ngày không (hiện tạm dùng hạn bán 14 ngày cộng 7 ngày giảm giá).

## Ví dụ chia cua

Ví dụ còn 7 con, mỗi con trị giá 160.000 đ, tổng 1.120.000 đ:

| Nhà đầu tư | Vốn | Giá trị đúng phần | Nhận | Giá trị nhận | Bù trừ khi quyết toán |
|---|---|---|---|---|---|
| A | 40% | 448.000 đ | 3 con | 480.000 đ | trừ 32.000 đ |
| B | 30% | 336.000 đ | 2 con | 320.000 đ | thêm 16.000 đ |
| C | 20% | 224.000 đ | 1 con | 160.000 đ | thêm 64.000 đ |
| D | 10% | 112.000 đ | 1 con | 160.000 đ | trừ 48.000 đ |

Tổng bù trừ bằng 0, nên không cần ai bỏ thêm tiền ngoài phần quyết toán của mình.

## Hiện trạng trong code

| Phần | Đã có | Còn thiếu |
|---|---|---|
| Bao tiêu của nhà đầu tư | Luồng đặt trước hiện tại đã cho nhà đầu tư đặt và cọc 20%, giá khoá, tiền riêng, chặn người nuôi và bên liên quan | Chỉ cho nhà đầu tư của Lô đặt, chỉ khi đang gọi vốn; chặn huỷ; hiện lượng bao tiêu trên trang Lô |
| Chặn bên liên quan | Có. Nhận ra theo mã đối tác, hoặc theo số CCCD trùng mã số thuế 12 số của hộ kinh doanh | Người thân là nhà đầu tư cá nhân thì người nuôi phải khai mã đối tác mới chặn được |
| Mở Lô chỉ xét vốn | Lô P mới có tỷ lệ đặt trước tối thiểu mặc định 0% | Bỏ hẳn trường này |
| Biểu quyết | Tính theo vốn, loại người nuôi và bên liên quan, tự đóng khi hết hạn | Loại biểu quyết mới, gửi email, hệ quả giảm giá hoặc chia cua |
| Bên thu mua | Lô P không bắt buộc khai | Ẩn khỏi form, bỏ đơn hàng cuối ở lô P |
| Số ngày bán | Có cho Lô T | Lô P đang để trống; đặt cố định 14 ngày, cộng 7 ngày đầu vào chi phí |
| Trang rao bán, giá loại 2, đợt giảm giá, chia cua | Chưa có | Làm mới |
| Cua chết đã gán vào đơn | Tự gỡ khỏi đơn và tìm con thay (BR-160) | Không |

## Để sau

- **Lô T** (Lô không gọi vốn từ nhà đầu tư; hiện chỉ bán qua đặt trước của khách): bỏ hẳn hay giữ và bán theo kiểu rao bán. Chờ team bàn.
- **Giải ngân** các đợt: đã có thành viên khác phụ trách.
