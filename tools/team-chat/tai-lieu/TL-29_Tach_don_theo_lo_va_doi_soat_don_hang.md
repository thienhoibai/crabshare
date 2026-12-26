# TL-29_Tach_don_theo_lo_va_doi_soat_don_hang

TL-29
Tách đơn theo lô và đối soát đơn hàng
Vì sao mỗi đơn chỉ thuộc một Lô, và tiền cọc, phần còn lại, đơn có hoá đơn (InvoicedSale), cọc bị mất và đơn hàng cuối được khớp về đúng Lô bằng cách nào
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Đơn đặt trước sỉ theo Lô và các đơn có hoá đơn InvoicedSale sau thu hoạch; đối soát tiền cọc, phần còn lại, đơn có hoá đơn, tiền cọc bị mất và đơn hàng cuối. Liên quan trực tiếp đến TL-10 (đối soát giao dịch), TL-14 (quy trình quyết toán), TL-28 (giữ chỗ đặt trước), TL-30 (đơn hàng cuối) và TL-31 (giao hàng).
Trạng thái | Đã chốt — làm căn cứ cho thiết kế module Orders (đặt trước sỉ) và Settlement engine
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4 05/11/2026 – áp các quyết định chốt 05/11 (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Theo Phiếu v1.4, CrabShare bán trước cua của từng Lô cho khách sỉ (nhà hàng, tiểu thương) bằng đơn đặt trước có cọc khi Lô đang gọi vốn; sau thu hoạch có thêm các đơn có hoá đơn InvoicedSale (lý do LowGrade cho cua kém chất lượng, ForfeitResale cho cua của khách bỏ cọc) và một đơn hàng cuối cho bên cam kết thu mua. Vấn đề kỹ thuật nảy sinh từ một ràng buộc vật lý đơn giản: mỗi Batch có một tài khoản chuyên dùng riêng, và một khoản tiền chỉ vào được một tài khoản. Nếu một đơn chứa cua của hai Lô thì khoản tiền đó không thể tách về hai tài khoản; doanh thu không quy về đúng Lô bằng cấu trúc dữ liệu mà phải phân bổ bằng suy đoán — và mọi suy đoán đều có thể bị thách thức khi quyết toán. Bản trước gặp vấn đề này ở giỏ hàng nhiều Lô; Phiếu v1.4 bỏ giỏ hàng nên mỗi đơn được tạo từ đúng một Lô ngay từ đầu.
Vấn đề thứ hai là ghi nhận doanh thu. Nếu nền tảng tin vào trạng thái giao hàng do Operator tự khai, thì con số doanh thu trong Revenue Pool hoàn toàn phụ thuộc vào lời khai của bên có lợi ích trực tiếp trong con số đó. Điều này mâu thuẫn với nguyên tắc cốt lõi của CrabShare: mọi con số quyết toán phải kiểm chứng được từ dữ liệu giao dịch ngân hàng. Với đặt trước, mỗi đơn còn có hai lần thu (cọc lúc đặt, phần còn lại lúc giao theo kg cân thực tế), và cọc chỉ thành doanh thu khi đơn hoàn tất hoặc khi khách mất cọc.
Vấn đề thứ ba là trường hợp thu tiền mặt. Khách nhận hàng và trả tiền mặt cho Operator. Tiền chưa vào tài khoản chuyên dùng. Nếu hệ thống ghi nhận doanh thu ngay khi Operator khai đã thu tiền, thì con số doanh thu có thể bị thổi phồng. Nếu hệ thống không ghi nhận gì, thì khoản tiền mặt tồn đọng không được hiển thị và nhà đầu tư không biết Operator đang giữ bao nhiêu tiền chưa nộp.
Câu hỏi mà tài liệu này phải trả lời được trong một câu
Điểm mấu chốt Làm thế nào để mỗi khoản thu bán hàng (cọc, phần còn lại, đơn InvoicedSale, cọc bị mất, đơn hàng cuối) quy về đúng một Batch và chỉ được ghi nhận là doanh thu khi tiền đã thực sự vào tài khoản chuyên dùng của Batch đó và đơn đã ở trạng thái cuối?
2. Ràng buộc chi phối lựa chọn
Năm ràng buộc dưới đây là điều kiện bên ngoài, không phải giả định của nhóm. Chúng loại bỏ phần lớn phương án trước khi bàn tới kỹ thuật.
Ràng buộc | Nội dung | Hệ quả đối với thiết kế
Một tài khoản cho mỗi Batch | Mỗi Batch có một tài khoản chuyên dùng riêng do tổ chức trung gian thanh toán được cấp phép quản lý. Một khoản tiền chỉ vào được một tài khoản. | Một đơn hàng chỉ được chứa sản phẩm của duy nhất một Batch. Nếu đơn gộp nhiều lô, không có cách nào tách doanh thu về đúng từng lô một cách kiểm chứng được.
Chuẩn VietQR động | VietQR động được tạo theo từng đơn hàng, chứa sẵn thông tin tài khoản nhận tiền, số tiền và nội dung chuyển khoản, và hết hiệu lực sau khi nhận thanh toán thành công. API VietQR hỗ trợ trường orderId tối đa 13 ký tự (cần bổ sung nguồn), được trả về khi hệ thống nhận biến động số dư. | Hệ thống sinh mã QR động cho mỗi lần thu của mỗi đơn (cọc, phần còn lại, tiền đơn InvoicedSale), nhét sẵn số tiền và mã đối chiếu vào nội dung chuyển khoản. Mã QR trỏ về tài khoản chuyên dùng của đúng Batch của đơn.
Webhook biến động số dư | Dịch vụ thông báo biến động số dư qua webhook gửi thông báo giao dịch trong vòng vài giây sau khi tiền về, gồm hướng vào ra, số tiền, nội dung chuyển khoản, mã tham chiếu và thời điểm (cần bổ sung nguồn). | Hệ thống khớp mã đối chiếu trong nội dung chuyển khoản và tự chuyển đơn sang trạng thái tương ứng (đã cọc, đã trả phần còn lại, đã thu tiền hoá đơn). Không cần Operator xác nhận thủ công cho thanh toán chuyển khoản.
Ghi nhận doanh thu theo tiền thực thu | BR-04 đã chốt: một khoản bán hàng chỉ được cộng vào doanh thu thực thu của Lô (Actual Revenue) khi tiền đã thực nhận và được xác nhận qua dữ liệu giao dịch ngân hàng hoặc qua xác nhận hai chiều. | Mọi trạng thái giao hàng do Operator tự khai không có giá trị ghi nhận doanh thu. Doanh thu bằng không cho đến khi tiền vào tài khoản. Theo Phiếu v1.4, đơn đặt trước chỉ vào doanh thu khi đã giao và qua hạn đổi trả; cọc bị mất vào doanh thu đúng một lần.
Tách đơn là thực tiễn phổ biến | Các sàn thương mại điện tử lớn đã triển khai tính năng tách đơn khi sản phẩm nằm ở nhiều kho khác nhau; mỗi kiện hàng sau khi tách có mã vận đơn riêng (cần bổ sung nguồn). | Phiếu v1.4 bỏ giỏ hàng: khách chọn Lô trên bản đồ trại rồi đặt, mỗi đơn thuộc đúng một Lô, nên không cần tách tự động. Tiền lệ tách đơn của các sàn chỉ còn là lý do khách đã quen với việc mỗi đơn gắn với đúng một nguồn hàng.
3. Các phương án đã cân nhắc
Bốn phương án dưới đây đều đã được xem xét. Chúng được trình bày đầy đủ kèm nhược điểm để cho thấy quyết định cuối cùng là kết quả của việc loại trừ có lý do.
Phương án A — Một đơn gộp nhiều lô, phân bổ doanh thu theo tỷ lệ
Khách đặt cua của nhiều Batch trong một đơn, thanh toán một lần vào một tài khoản trung gian. Sau đó hệ thống phân bổ số tiền về từng Batch theo tỷ lệ giá trị hàng hóa của mỗi lô trong đơn.
Ưu: Trải nghiệm mua hàng liền mạch, khách chỉ thanh toán một lần.
Ưu: Ít đơn hàng hơn, giảm số lượng giao dịch trên hệ thống.
Nhược: Tiền vào một tài khoản, sau đó phải chuyển nội bộ sang tài khoản của các Batch khác. Việc chuyển tiền giữa các tài khoản chuyên dùng đòi hỏi một tài khoản trung gian — tức là nền tảng hoặc bên giữ tiền phải tạm giữ tiền, đúng vào điều mà mô hình CrabShare tránh.
Nhược: Nếu không có tài khoản trung gian, tiền vào tài khoản của một Batch và phải sinh lệnh chuyển sang Batch khác. Bên giữ tiền sẽ thực hiện lệnh chuyển đó, nhưng việc phân bổ doanh thu giữa các Batch trở thành một bút toán nội bộ không có chứng từ ngân hàng trực tiếp — đúng loại dữ liệu mà BR-04 từ chối.
Nhược: Tỷ lệ phân bổ có thể bị thách thức: tại sao lô A nhận 60% và lô B nhận 40%? Nếu giá trị hàng hóa thay đổi sau khi đặt hàng, tỷ lệ phải tính lại. Mọi tranh chấp về tỷ lệ đều không có câu trả lời kiểm chứng được từ dữ liệu ngân hàng.
Phương án B — Một đơn chỉ thuộc một Lô (Phiếu v1.4 bỏ giỏ hàng nên mỗi đơn thuộc đúng một Lô)
Mỗi đơn đặt trước được tạo từ trang của một Lô; khách muốn mua của nhiều Lô thì đặt nhiều đơn. Mỗi đơn có mã đơn riêng và mã VietQR riêng cho từng lần thu (cọc, phần còn lại), trỏ về tài khoản chuyên dùng của đúng Lô đó. Đơn có hoá đơn và đơn hàng cuối cũng thuộc đúng một Lô.
Ưu: Doanh thu quy về đúng Batch bằng chính cấu trúc dữ liệu, không cần phân bổ suy đoán.
Ưu: Mỗi khoản tiền vào một tài khoản và được đối soát độc lập. Chứng từ ngân hàng là bằng chứng trực tiếp cho doanh thu của từng Batch.
Ưu: Mỗi đơn gắn với đúng một Lô là cách khách sỉ vẫn quen làm với từng trại; với Phiếu v1.4 không còn giỏ hàng nên cũng không còn bước tách đơn.
Ưu: Mã VietQR động đã nhét sẵn số tiền và mã đơn vào nội dung chuyển khoản, nên người chuyển không phải gõ tay, giảm sai sót.
Nhược: Khách mua của nhiều Lô phải đặt và thanh toán nhiều lần; mỗi đơn đặt trước còn có hai lần thu (cọc và phần còn lại).
Nhược: Số lượng đơn hàng và giao dịch tăng lên, làm tăng phí giao dịch nếu bên giữ tiền thu phí theo lệnh.
Nhược: Hệ thống phải xử lý tình huống khách trả cọc một đơn nhưng không trả cọc đơn khác — giữ chỗ của đơn chưa cọc phải tự hết hạn và số con được trả về hạn mức đặt trước của Lô tương ứng (TL-28).
Phương án C — Gộp tồn kho nhiều lô thành một mặt hàng chung
Hệ thống tạo một mặt hàng chung trên storefront, gộp cua từ nhiều Batch cùng loại. Khách mua mặt hàng chung, thanh toán vào một tài khoản, và hệ thống phân bổ doanh thu về các Batch theo một quy tắc nào đó.
Ưu: Đơn giản cho khách hàng: một mặt hàng, một lần mua, một lần thanh toán.
Ưu: Tồn kho được gộp, dễ bán hết hơn khi một lô có ít hàng.
Nhược: Doanh thu không thể quy về đúng Batch bằng cấu trúc dữ liệu. Nếu lô A có 100 con và lô B có 50 con, việc bán 30 con từ mặt hàng chung không cho biết 30 con đó thuộc lô nào. Mọi quy tắc phân bổ đều là suy đoán.
Nhược: Bảng quyết toán không thể hiển thị tỷ lệ bán hết của từng lô một cách chính xác. Lô bị bỏ bê sẽ không lộ ra vì doanh thu của nó bị trộn với lô khác.
Nhược: Vi phạm BR-63: mỗi mặt hàng đăng bán phải thuộc đúng một Batch.
Phương án D — Đơn gộp nhưng thanh toán tách theo lô
Khách hàng đặt một đơn gộp nhiều lô, nhưng khi thanh toán, hệ thống yêu cầu khách chuyển khoản riêng cho từng lô theo mã VietQR riêng. Đơn hàng hiển thị là một đơn nhưng có nhiều mã thanh toán.
Ưu: Doanh thu vẫn quy về đúng Batch qua từng mã VietQR, vì mỗi mã trỏ về tài khoản của một Batch và chứa mã đơn riêng.
Ưu: Trải nghiệm đặt hàng liền mạch hơn phương án B: khách thấy một đơn duy nhất trong lịch sử mua hàng.
Nhược: Khách vẫn phải thực hiện nhiều giao dịch chuyển khoản, chỉ khác là chúng nằm trong cùng một đơn. Trải nghiệm thanh toán không tốt hơn phương án B về bản chất.
Nhược: Trạng thái đơn hàng trở nên phức tạp: đơn có thể ở trạng thái “đã thanh toán một phần” khi khách đã trả cho lô A nhưng chưa trả cho lô B. Việc giao hàng chỉ có thể thực hiện khi tất cả các phần đã thanh toán, nhưng hàng của lô A đã sẵn sàng trong khi lô B chưa.
Nhược: Hệ thống phải quản lý nhiều mã thanh toán cho một đơn, làm tăng độ phức tạp của module đối soát mà không giải quyết được vấn đề cốt lõi.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí dưới đây được đặt ra trước khi chấm, áp dụng như nhau cho cả bốn phương án. Thang điểm từ 1 đến 5, điểm cao là tốt. Trọng số phản ánh thứ tự ưu tiên của dự án: khả năng kiểm chứng doanh thu là quan trọng nhất vì nó quyết định tính đáng tin của toàn bộ bảng quyết toán.
Tiêu chí | Trọng số | A. Gộp đơn, phân bổ tỷ lệ | B. Tách đơn theo lô | C. Gộp tồn kho chung | D. Đơn gộp, thanh toán tách
Khả năng kiểm chứng doanh thu | 30% | 1 | 2 | 2 | 3
Quy về đúng Batch | 20% | 1 | 5 | 4 | 2
Trải nghiệm khách hàng | 15% | 4 | 2 | 5 | 3
Độ phức tạp triển khai | 20% | 3 | 3 | 5 | 3
Tính tương thích với mô hình không giữ tiền | 15% | 3 | 5 | 1 | 1
Điểm có trọng số | 100% | 2,15 | 3,25 | 3,30 | 2,50
Tổng điểm tính lại từ đúng các điểm thành phần trong bảng (chấm lại 05/11/2026): A 2,15; B 3,25; C 3,30; D 2,50. Phương án C có tổng cao nhất nhưng bị loại vì trái Phiếu v1.4: nó dựa trên một mặt hàng chung đăng trên gian hàng, trong khi Phiếu v1.4 bỏ gian hàng, niêm yết và bán lẻ, và mỗi khoản doanh thu phải quy về đúng một Lô (BR-63); C cũng chỉ được 1 điểm ở tiêu chí tương thích với mô hình không giữ tiền vì tiền phải vào một tài khoản rồi mới phân bổ. Phương án A và D gộp nhiều Lô trong một đơn, trái với cách Phiếu v1.4 cho khách đặt trước từ trang của từng Lô; A còn thất bại ở khả năng kiểm chứng doanh thu vì mọi phân bổ đều dựa trên suy đoán. Phương án B là phương án duy nhất không trái Phiếu v1.4, và đạt điểm cao nhất ở hai tiêu chí quy về đúng Batch và tương thích với mô hình không giữ tiền. Vì vậy lý do chọn B là ràng buộc bắt buộc của Phiếu v1.4, không phải tổng điểm; điểm thành phần giữ nguyên, không chỉnh cho khớp quyết định.
5. Phương án được chọn và lý do
Quyết định
Chọn phương án B (cập nhật 04/11/2026 theo Phiếu v1.4). Mỗi đơn chỉ thuộc duy nhất một Batch: đơn đặt trước sỉ (BulkPreOrder) tạo từ trang của Lô; đơn có hoá đơn InvoicedSale (lý do LowGrade cho cua kém, ForfeitResale cho cua của khách bỏ cọc) và đơn hàng cuối (FinalOrder) cũng gắn đúng một Lô. Mỗi lần thu có mã đối chiếu và mã VietQR riêng trỏ về tài khoản chuyên dùng của Lô: cọc lúc đặt, phần còn lại lúc giao (weighed_kg × giá mỗi kg − cọc; âm thì hoàn phần chênh), tiền đơn InvoicedSale và tiền đơn hàng cuối. Thanh toán được đối soát tự động qua webhook ngân hàng khớp theo mã đối chiếu. Doanh thu chỉ được ghi nhận khi tiền đã thực nhận và đơn ở trạng thái cuối: đơn đặt trước đã giao và qua hạn đổi trả, đơn InvoicedSale đã thu, cọc bị mất (một lần) và đơn hàng cuối đã thu.
Lý do
Phương án B là phương án duy nhất không trái Phiếu v1.4, và là phương án có điểm cao nhất ở hai tiêu chí gắn với điều kiện cứng. Thứ nhất, doanh thu quy về đúng Batch bằng chính cấu trúc dữ liệu, không cần suy đoán (B được 5 điểm ở tiêu chí quy về đúng Batch). Thứ hai, mô hình không giữ tiền được giữ nguyên: tiền chuyển thẳng từ khách vào tài khoản chuyên dùng của Batch, không qua tài khoản trung gian của nền tảng (B được 5 điểm ở tiêu chí tương thích với mô hình không giữ tiền). Ở tiêu chí khả năng kiểm chứng doanh thu, B chỉ được 2 điểm; điểm này giữ nguyên như lúc chấm và không phải lý do chọn B. Yêu cầu doanh thu kiểm chứng được theo BR-04 áp cho mọi phương án và được đáp ứng bằng cách đối soát ở mục 6: mỗi khoản tiền vào đúng một tài khoản và có chứng từ ngân hàng, tiền mặt chỉ được ghi nhận sau khi đã nộp vào tài khoản.
Những đánh đổi đã chấp nhận
Chọn phương án B có nghĩa là chấp nhận trải nghiệm khách hàng kém hơn ở tình huống mua của nhiều Lô. Đây là đánh đổi có chủ đích. Thứ nhất, khách phải đặt và thanh toán riêng cho từng Lô, và mỗi đơn đặt trước có hai lần thu. CrabShare chấp nhận điều này vì ràng buộc vật lý — một khoản tiền chỉ vào được một tài khoản — không cho phép giải pháp nào vừa gộp thanh toán vừa tách doanh thu kiểm chứng được. Thứ hai, số lượng giao dịch tăng lên, kéo theo phí giao dịch tăng nếu bên giữ tiền thu phí theo lệnh. Chi phí này do nền tảng hoặc Operator chịu, không trừ vào Revenue Pool. Thứ ba, hệ thống phải xử lý tình huống khách trả cọc một đơn nhưng bỏ đơn khác: giữ chỗ của đơn chưa cọc tự hết hạn và số con được trả về hạn mức của Lô tương ứng. Đây là độ phức tạp kỹ thuật có thật, nhưng nó nằm trong tầm kiểm soát vì mỗi đơn độc lập với nhau.
6. Cách làm
6.1 Luồng xử lý khi khách đặt trước
Khách chọn trên bản đồ một trại giao được tới địa chỉ của mình (trong bán kính do trại đặt), mở trang Lô đang gọi vốn và đặt trước theo số con (hoặc theo kg) từ số lượng tối thiểu mỗi đơn (Phiếu v1.4). Hệ thống giữ số con trên hạn mức đặt trước của Lô (TL-28) và tạo một đơn với mã đơn duy nhất, không quá 13 ký tự để tương thích với trường orderId của API VietQR.
Hệ thống gọi API VietQR để sinh mã QR động cho lần thu cọc. Mã QR chứa sẵn thông tin tài khoản nhận tiền của Lô, số tiền cọc và nội dung chuyển khoản đã nhét mã đối chiếu; mã hết hiệu lực cùng giữ chỗ. Khi giao, sau khi cân, hệ thống sinh mã thứ hai cho phần còn lại. Đơn có hoá đơn và đơn hàng cuối có một mã cho toàn bộ số tiền của hoá đơn.
6.2 Bảng dữ liệu chính
Trường | Kiểu | Mô tả
order_id | String(13) | Mã đơn duy nhất; mỗi lần thu có mã đối chiếu riêng (payment_request) dùng làm orderId trong API VietQR
batch_id | String | Lô của đơn; mỗi đơn đúng một Lô
order_type | Enum | BulkPreOrder, InvoicedSale (sale_reason: LowGrade, ForfeitResale), FinalOrder «planned» (chốt 05/11/2026, đã được trưởng nhóm xác nhận)
account_id | String | Tài khoản chuyên dùng của Batch
deposit_vnd / balance_vnd | Long | Tiền cọc; phần còn lại = weighed_kg × giá mỗi kg − cọc (số nguyên VND; âm thì hoàn phần chênh cho khách)
crab_count / estimated_kg | Int / Decimal | Số con khách đặt (hoặc kg) từ số lượng tối thiểu; kg ước tính để tính cọc «planned»
weighed_kg / transit_loss_kg | Decimal | Kg cua sống khách nhận, đã loại cua chết và hỏng (weighed_kg); kg cua chết hoặc hỏng khi vận chuyển chỉ ghi lại, không trừ thêm lần nữa (transit_loss_kg) «planned» (chốt 05/11/2026, đã được trưởng nhóm xác nhận)
qr_payload | Text | Chuỗi QR động của từng lần thu
status | Enum | BulkPreOrder theo State Machine Figure 4.17: PendingPayment, DepositPaid, Confirmed «planned», Packed, Shipping, Delivered, Completed; kết thúc khác: Cancelled, Refunded «planned», Forfeited «planned», Returned. InvoicedSale và FinalOrder theo Figure 4.18: PendingPayment → Completed (chưa có đường huỷ hay hết hạn, điểm mở). Code còn trạng thái Paid của đơn bán lẻ; v1.4 không dùng
paid_at | Timestamp | Thời điểm ghi nhận thanh toán từ webhook
txn_ref | String | Mã tham chiếu giao dịch ngân hàng, dùng để khử trùng lặp
invoice_id | String | Mỗi đơn đã giao (BulkPreOrder, InvoicedSale, FinalOrder) có một hoá đơn «planned»
6.3 Đối soát thanh toán chuyển khoản
Khi webhook biến động số dư từ ngân hàng về, hệ thống thực hiện ba bước. Bước một, khử trùng lặp theo mã tham chiếu giao dịch của ngân hàng (BR-14). Bước hai, trích xuất mã đối chiếu từ nội dung chuyển khoản, tìm lần thu tương ứng và kiểm tra số tiền khớp. Bước ba, nếu khớp, chuyển đơn sang trạng thái của lần thu đó: cọc → DepositPaid (cọc giữ riêng, chưa là doanh thu); phần còn lại → Delivered (bắt đầu hạn đổi trả); tiền đơn InvoicedSale hoặc đơn hàng cuối → Completed (Figure 4.18: PendingPayment → Completed khi số tiền bằng hoá đơn).
Thông báo giao dịch từ ngân hàng về trong khoảng vài giây sau khi tiền vào tài khoản. Hệ thống không cần Operator xác nhận cho thanh toán chuyển khoản.
Ghi nhận doanh thu thực thu của Lô theo bốn khoản (Phiếu v1.4): (1) DeliveredOrder: đơn đặt trước đã giao và qua hạn đổi trả, gồm cọc cộng phần còn lại, trừ phần trả hàng; (2) InvoicedSale: đơn có hoá đơn đã thu; (3) ForfeitedDeposit: cọc bị mất, ghi đúng một lần khi đơn chuyển Forfeited; (4) FinalOrder: đơn hàng cuối đã thu, không dưới giá sàn. Cọc của đơn chưa hoàn tất không bao giờ là doanh thu; cọc hoàn khi Lô không mở được trả trước khi tính Pool.
6.4 Xử lý thanh toán tiền mặt
Khi khách nhận hàng và trả tiền mặt, Operator ghi nhận đã thu tiền nhưng đơn chưa được đổi trạng thái; đơn chỉ được gắn cờ “tiền mặt chưa đối soát” (planned). Khoản tiền mặt chưa nộp được hiển thị công khai trên trang Batch là doanh thu chưa đối soát. Operator có nghĩa vụ nộp tiền vào tài khoản chuyên dùng của Batch và khai báo đơn tương ứng. Khi webhook xác nhận tiền đã vào tài khoản, hệ thống khớp mã đơn, bỏ cờ và chuyển đơn sang trạng thái của lần thu đó (Delivered với phần còn lại của đơn đặt trước, Completed với đơn InvoicedSale hoặc đơn hàng cuối). Chỉ lúc đó doanh thu mới được ghi nhận.
6.5 Các ca lệch
Khách không trả cọc trong hạn giữ chỗ: giữ suất hết hạn theo TL-28 (mặc định 15 phút như giữ tồn đơn hàng trong code, Admin cấu hình qua UC41; giữ chỗ góp vốn là việc khác, mặc định 30 phút; thay cho mốc 6 giờ của bản trước), đơn chuyển sang huỷ và số con trả về hạn mức của Lô. Không ảnh hưởng đến các đơn khác. Khách tự huỷ khi chưa trả cọc (trạng thái PendingPayment trong code) cũng vậy: không mất gì (chốt 05/11/2026, đã được trưởng nhóm xác nhận).
Khách chuyển khoản sai nội dung: Hệ thống không tìm thấy mã đơn trong nội dung chuyển khoản. Giao dịch được ghi nhận vào hàng đợi “chờ khớp thủ công”. Operator có thể khai báo đơn tương ứng với giao dịch đó, nhưng việc khớp phải được xác nhận qua BR-41.
Khách chuyển khoản thừa tiền: Hệ thống chuyển đơn sang trạng thái của lần thu đó (Delivered hoặc Completed) với số tiền thực nhận, và sinh nghĩa vụ hoàn trả phần thừa cho khách. Khoản hoàn trả được xử lý như một giao dịch chiều ra và đối soát theo cùng cơ chế.
Webhook gửi lại cùng một giao dịch: Hệ thống khử trùng lặp theo mã tham chiếu giao dịch ngân hàng. Giao dịch đã xử lý sẽ bị bỏ qua, không ảnh hưởng đến trạng thái đơn.
Khách huỷ đơn sau khi đã cọc: nếu sau đó Lô mở thì đơn chuyển Forfeited và cọc thành doanh thu của Lô đúng một lần (ForfeitedDeposit); nếu Lô không mở thì cọc được hoàn như ca Lô không mở dưới đây (chốt 05/11/2026, đã được trưởng nhóm xác nhận).
Khách từ chối nhận hàng hoặc không trả phần còn lại khi giao: đơn chuyển Forfeited, cọc thành doanh thu đúng một lần (ForfeitedDeposit); cua được bán tiếp qua một đơn InvoicedSale mới của cùng Lô, lý do ForfeitResale, không sửa đơn cũ.
Lô không mở (chưa đạt vốn tối thiểu khả thi hoặc chưa đạt tỷ lệ đặt trước tối thiểu): mọi khoản cọc được hoàn 100% qua trung gian trước khi đóng Lô, kể cả cọc của đơn khách đã huỷ; các đơn đã cọc chuyển Refunded.
Trả hàng trong hạn đổi trả: phần trả được hoàn qua tài khoản của Lô và trừ khỏi doanh thu; đơn chỉ vào doanh thu khi qua hạn đổi trả hoặc khi tranh chấp đã chốt.
Cua chết hoặc hỏng khi vận chuyển: ghi transit_loss_kg trong biên bản giao; số kg này đã nằm ngoài weighed_kg nên không trừ thêm lần nữa khi tính phần còn lại (TL-31).
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Tỷ lệ đối soát tự động | Số lần thu chuyển khoản khớp tự động qua webhook chia tổng số lần thu chuyển khoản | Trên 90% | Thấp nghĩa là mã đơn trong nội dung chuyển khoản không được khách giữ đúng, hoặc trường orderId vượt quá giới hạn ký tự khiến webhook không khớp được
Số lần can thiệp thủ công vào đối soát | Số giao dịch phải khớp thủ công chia tổng số giao dịch | Dưới 5% | Cao nghĩa là hệ thống sinh mã QR hoặc khớp mã đơn có lỗi, hoặc khách thường xuyên chuyển khoản sai nội dung
Cọc mất bị tính trùng | Số khoản cọc mất được cộng vào doanh thu hơn một lần | 0 | Khác 0 là vi phạm bất biến “mỗi khoản cọc mất chỉ tính một lần” của phần nghiên cứu
Thời gian từ khi tiền về đến khi đơn đổi trạng thái | Thời điểm đơn đổi trạng thái trừ thời điểm webhook nhận giao dịch | Dưới 10 giây | Thời gian dài nghĩa là webhook bị trễ hoặc hệ thống xử lý chậm, làm nhà đầu tư không thấy doanh thu kịp thời
Số khoản tiền mặt chưa nộp | Số đơn đang gắn cờ “tiền mặt chưa đối soát” | Theo dõi xu hướng | Tăng liên tục nghĩa là Operator đang giữ tiền mặt quá lâu, làm tăng rủi ro thất thoát và làm chậm ghi nhận doanh thu
Phần còn lại sai công thức | Số đơn có phần còn lại khác weighed_kg × giá mỗi kg − cọc (không trừ transit_loss_kg thêm lần nữa) | 0 | Khác 0 là lỗi tính tiền ở bước giao; phải chặn trước khi sinh mã thu
8. Điều không được làm
Không gộp cua hay hạn mức của nhiều Batch vào một đơn hoặc một mặt hàng chung. Dù việc gộp giúp bán hàng dễ hơn, nó phá vỡ ràng buộc cốt lõi: doanh thu phải quy về đúng Batch bằng cấu trúc dữ liệu. Một mặt hàng chung khiến mọi phân bổ doanh thu trở thành suy đoán, và bảng quyết toán không còn kiểm chứng được.
Không ghi nhận doanh thu dựa trên trạng thái giao hàng do Operator tự khai. Trạng thái giao hàng không phải bằng chứng tiền đã về. Doanh thu chỉ được ghi nhận khi webhook ngân hàng xác nhận tiền đã vào tài khoản chuyên dùng, hoặc khi BR-41 xác nhận hai chiều cho trường hợp tiền mặt.
Không cho giao cua của Lô này cho đơn của Lô khác. Mỗi đơn chỉ nhận cua từ các hộp của đúng Lô ghi trên đơn, kiểm qua danh sách hộp gắn với mã QR của đơn (TL-24); bảng quyết toán hiển thị sản lượng giao của từng Lô để lô bị bỏ bê lộ ra.
Không xác nhận đơn tiền mặt là đã thanh toán trước khi tiền vào tài khoản. Khoản tiền mặt chưa nộp phải được hiển thị công khai là doanh thu chưa đối soát. Xác nhận sớm tạo ra doanh thu không có chứng từ, đúng loại dữ liệu mà BR-04 từ chối.
Không tính cọc vào doanh thu trước khi đơn hoàn tất hoặc khách mất cọc, và không tính một khoản cọc mất hai lần.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Chưa có nhà cung cấp dịch vụ thông báo biến động số dư nào xác nhận bằng văn bản rằng webhook có thể khớp trường orderId với nội dung chuyển khoản trong mọi trường hợp. Cơ chế hiện tại dựa trên giả định rằng mã đơn được nhét vào nội dung chuyển khoản và webhook trả về thông tin giao dịch có thể được parse để trích xuất mã đơn.
Giới hạn 13 ký tự của trường orderId trong API VietQR là ràng buộc kỹ thuật theo tài liệu tích hợp (cần bổ sung nguồn). Code hiện dùng mã “OD” + 11 ký tự cho đơn hàng và không ghép mã Lô (mã Lô có thể dài tới 20 ký tự), nên định dạng ORD-{MãBatch}-{SốThứTự} của bản trước được bỏ.
Chưa có dữ liệu thực tế về tỷ lệ khách sỉ bỏ ngang khi phải trả hai lần (cọc và phần còn lại) cho mỗi đơn. Đây là rủi ro trải nghiệm chưa định lượng được.
Hạn trả phần còn lại sau khi giao (trước khi coi là không nhận hàng và mất cọc) chưa được Phiếu v1.4 quy định; cần trưởng nhóm chốt.
Code hiện chưa có order_type BulkPreOrder/InvoicedSale/FinalOrder, hoá đơn hay hạn mức số con; sales_order còn các loại Retail, PreOrder (theo kg trên niêm yết) và Offtake; view v_batch_actual_revenue lấy cọc mất từ offtake_commitment chứ chưa từ đơn đặt trước của khách. Các phần theo Phiếu v1.4 là planned.
9.2 Việc cần làm tiếp
Liên hệ ít nhất hai nhà cung cấp dịch vụ webhook biến động số dư để xác nhận khả năng khớp orderId với nội dung chuyển khoản và thời gian gửi thông báo thực tế.
Xây dựng bộ kiểm thử cho các ca lệch: chuyển thiếu, chuyển thừa, sai nội dung, webhook gửi lại, khách trả cọc một đơn rồi bỏ đơn khác, khách bỏ cọc, Lô không mở, trả hàng trong hạn đổi trả.
Thiết kế màn hình đặt trước theo Lô từ bản đồ trại: hiển thị giá mỗi kg, số lượng tối thiểu, tỷ lệ cọc, bán kính giao và hạn gọi vốn; nói rõ khách mất cọc khi bỏ ngang hoặc không nhận hàng.
Soạn thảo điều khoản trong mẫu hợp đồng mua bán quy định rằng doanh thu chỉ được ghi nhận khi tiền vào tài khoản chuyên dùng, và trạng thái giao hàng không có giá trị ghi nhận doanh thu; thêm điều khoản mất cọc, hạn đổi trả và cua chết khi vận chuyển không tính tiền.
Rà soát toàn bộ quy tắc nghiệp vụ liên quan đến bán hàng trong PRD để đánh dấu quy tắc nào mâu thuẫn với BR-63, BR-66, BR-67 và với Phiếu v1.4, rồi điều chỉnh cho nhất quán.
