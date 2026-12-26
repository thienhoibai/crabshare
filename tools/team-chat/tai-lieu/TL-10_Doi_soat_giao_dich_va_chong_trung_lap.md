# TL-10_Doi_soat_giao_dich_va_chong_trung_lap

TL-10
Đối soát giao dịch và chống trùng lặp
Làm sao biết một thông báo giao dịch là duy nhất, khớp về đúng nghĩa vụ, và xử lý ra sao khi tiền về sai cách
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Đối soát toàn bộ dòng tiền vào và ra của mọi Batch: góp vốn, tiền cọc và phần còn lại của đơn đặt trước sỉ, thanh toán đơn có hoá đơn và đơn hàng cuối, hoàn vốn và hoàn cọc, chi trả quyết toán, hoàn tiền thừa.
Trạng thái | Đã chốt — làm căn cứ cho TL-11, TL-12, TL-14
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – chốt cách tính tiền còn lại khi giao theo quyết định của nhóm (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
CrabShare vận hành theo mô hình nền tảng không giữ tiền: mọi khoản tiền nằm trong tài khoản chuyên dùng do một tổ chức trung gian thanh toán được cấp phép quản lý, mở riêng cho từng lô. CrabShare chỉ phát lệnh và đối soát. Nhưng chính vì nền tảng không nắm giữ tiền, nền tảng cũng không có cách nào tự mình từ chối một khoản tiền đã nằm trong tài khoản, không có cách nào tự mình đảo ngược một giao dịch, và không có cách nào tự mình kiểm tra xem một thông báo chuyển khoản là thật hay giả nếu chỉ dựa vào lời khai của người dùng.
Ba sự kiện cụ thể đã buộc nhóm phải viết tài liệu này. Thứ nhất, trong quá trình thử nghiệm trên môi trường sandbox của một nhà cung cấp dịch vụ đọc biến động số dư, cùng một giao dịch chuyển khoản đã được hệ thống ghi nhận hai lần vì webhook được gửi lại do bên nhận không phản hồi kịp, và không có cơ chế nào ngăn bản ghi thứ hai lọt vào sổ doanh thu. Thứ hai, một khoản chuyển tiền mặt của Operator vào tài khoản chuyên dùng chưa được khai báo tương ứng với đơn hàng nào, khiến số dư tài khoản tăng nhưng không có cách nào biết khoản đó thuộc về lô nào. Thứ ba, khi nhà đầu tư chuyển khoản muộn sau khi cửa sổ giữ chỗ đã đóng, tiền đã nằm trong tài khoản chuyên dùng của lô và nền tảng không có quyền từ chối — chỉ có thể ghi nhận nghĩa vụ hoàn trả.
Vấn đề gốc không nằm ở chỗ thiếu webhook hay thiếu QR. Vấn đề nằm ở chỗ chưa có một cơ chế đối soát nào trả lời được đồng thời ba câu hỏi: làm sao biết một thông báo giao dịch là duy nhất, làm sao khớp được nó về đúng nghĩa vụ tiền tệ, và làm sao xử lý khi tiền về sai cách — thiếu, thừa, sai nội dung, hoặc về sau khi nghĩa vụ đã hết hiệu lực.
Câu hỏi mà tài liệu này phải trả lời được trong một câu Làm thế nào để mọi bản ghi tiền vào đều được khử trùng lặp theo mã tham chiếu giao dịch của ngân hàng, khớp được về đúng nghĩa vụ tiền tệ, và khi tiền về sai cách thì hệ thống tự sinh nghĩa vụ xử lý mà không cần nền tảng can thiệp thủ công?
2. Ràng buộc chi phối lựa chọn
Không gian lựa chọn của cơ chế đối soát bị bó lại bởi năm ràng buộc dưới đây. Chúng không phải giả định của nhóm mà là điều kiện bên ngoài, kiểm chứng được, và chính chúng loại bỏ phần lớn các phương án trước khi bàn tới kỹ thuật.
Ràng buộc | Nội dung | Hệ quả đối với thiết kế
Nền tảng không giữ tiền | Mô hình đã chốt tại TL-01: tiền nằm trong tài khoản chuyên dùng do tổ chức trung gian thanh toán được cấp phép quản lý, mở riêng cho từng lô. CrabShare chỉ phát lệnh, không cầm tiền. | Nền tảng không thể từ chối một khoản tiền đã vào tài khoản, không thể đảo ngược giao dịch, không thể tự chi. Mọi xử lý sai lệch phải diễn ra bằng cách sinh nghĩa vụ mới, không phải bằng cách hoàn tác.
Chuẩn VietQR và trường nội dung chuyển khoản | VietQR API cho phép tạo mã QR động theo từng đơn hàng với các trường bắt buộc gồm mã ngân hàng, số tài khoản nhận, số tiền, nội dung chuyển khoản (tối đa 23 ký tự, tiếng Việt không dấu, không ký tự đặc biệt), và mã đơn hàng của đối tác (orderId, tối đa 13 ký tự) (cần bổ sung nguồn). Mã QR động chứa sẵn thông tin thanh toán của đơn hàng tương ứng và hết hiệu lực sau khi nhận thanh toán thành công (cần bổ sung nguồn). | Nội dung chuyển khoản có giới hạn ký tự, nên mã đối chiếu phải ngắn, duy nhất, và không dấu. orderId được trả về khi hệ thống nhận biến động số dư, tạo cầu nối trực tiếp giữa QR và webhook (cần bổ sung nguồn).
Webhook ngân hàng và cơ chế retry | Các nhà cung cấp dịch vụ thông báo biến động số dư (BĐSD) gửi thông báo giao dịch về URL của đối tác mỗi khi tài khoản có biến động. Nội dung bản tin bao gồm số tài khoản, số tiền, nội dung, ngày giờ giao dịch và một số thông tin khác theo đặc thù của khách hàng. Sau khi gửi tin, nhà cung cấp chờ phản hồi trạng thái; nếu không có phản hồi, hệ thống sẽ retry theo tần suất thống nhất với khách hàng (cần bổ sung nguồn). | Cùng một giao dịch có thể được gửi đến nhiều lần. Hệ thống phải khử trùng lặp ở tầng ứng dụng, không thể dựa vào việc webhook chỉ gửi một lần.
Cơ chế idempotency key | Idempotency key là một định danh duy nhất cho mỗi giao dịch, giúp phân biệt yêu cầu mới với yêu cầu thử lại của cùng một thao tác. Khóa phải là duy nhất cho mỗi yêu cầu từ một client, có thời hạn hết hiệu lực, và không được tái sử dụng trong thời gian còn hiệu lực. UUID v4 hoặc tương đương được khuyến nghị làm khóa idempotency (cần bổ sung nguồn). Trong kiến trúc thanh toán, idempotency ngăn chặn việc tính phí trùng lặp và đảm bảo báo cáo tài chính đáng tin cậy (cần bổ sung nguồn). | Mọi bản ghi tiền vào phải được gắn một khóa idempotency trước khi xử lý nghiệp vụ. Cơ chế khử trùng lặp không thể dựa vào việc webhook chỉ gửi một lần, mà phải dựa vào khóa duy nhất của giao dịch.
Nguồn lực đồ án | Một kỳ triển khai, nhóm sinh viên, không có pháp nhân được cấp phép, không có vốn thật. | Mọi phương án đòi hỏi tích hợp trực tiếp với hệ thống lõi ngân hàng hoặc xây dựng hạ tầng thanh toán riêng đều nằm ngoài tầm thực hiện.
3. Các phương án đã cân nhắc
Bốn phương án dưới đây đều đã được xem xét nghiêm túc, mỗi phương án đều có tiền lệ thực tế ở Việt Nam hoặc nước ngoài. Chúng được trình bày đầy đủ kèm nhược điểm để cho thấy quyết định cuối cùng là kết quả của việc loại trừ có lý do, không phải là lựa chọn mặc định.
Phương án A — Nhà đầu tư tự khai kèm ảnh biên lai
Nhà đầu tư sau khi chuyển khoản thì tải ảnh biên lai lên nền tảng, điền số tiền và nội dung, hệ thống ghi nhận khoản đó vào nghĩa vụ góp vốn tương ứng.
Ưu: không phụ thuộc vào bất kỳ nhà cung cấp bên ngoài nào; hoạt động được ngay cả khi kết nối ngân hàng gặp sự cố.
Ưu: chi phí triển khai gần như bằng không; nhà đầu tư không cần chờ đợi.
Nhược: ảnh biên lai là dữ liệu do một bên có lợi ích trong con số đó cung cấp, không có gì bảo đảm ảnh không bị chỉnh sửa hoặc tái sử dụng cho giao dịch khác.
Nhược: không có cơ chế kiểm chứng độc lập nào để đối chiếu khoản tiền đã thực sự vào tài khoản chuyên dùng hay chưa.
Nhược: khi xảy ra tranh chấp, nền tảng không có bằng chứng khách quan để phân xử, chỉ có lời khai của một phía.
Phương án B — Xác nhận hai chiều giữa hai bên
Khi khớp tự động không thực hiện được — feed gián đoạn, nội dung chuyển khoản sai, hoặc chuyển tiền mặt — bên chuyển khai báo khoản đã chuyển kèm ảnh biên lai, bên nhận xác nhận đã nhận đủ tiền. Không bên nào một mình chuyển được trạng thái sang đã xác nhận.
Ưu: cơ chế tự cân bằng vì động cơ hai phía ngược nhau. Operator không xác nhận thì tiến độ gọi vốn của chính mình không nhích; xác nhận khống thì tự ghi nợ nghĩa vụ chia lợi nhuận cho người chưa trả tiền.
Ưu: xử lý được mọi trường hợp mà webhook không thể xử lý, bao gồm chuyển tiền mặt và chuyển khoản liên ngân hàng có độ trễ.
Nhược: cần thời gian chờ để bên nhận phản hồi; nếu bên nhận không phản hồi trong thời hạn cấu hình, giao dịch không được ghi nhận tự động.
Nhược: vẫn dựa trên sự hợp tác của hai bên; nếu một bên cố tình không phản hồi hoặc phản hồi sai, hệ thống không có cách nào phát hiện nếu không có bằng chứng độc lập.
Nhược: ảnh biên lai vẫn là dữ liệu do người dùng cung cấp, chưa được đối chiếu với dữ liệu ngân hàng.
Phương án C — Webhook ngân hàng khớp theo nội dung chuyển khoản
Tổ chức trung gian thanh toán cấp quyền đọc biến động số dư của tài khoản chuyên dùng của Lô cho một dịch vụ đọc biến động số dư. Dịch vụ này đẩy thông báo giao dịch về CrabShare mỗi khi tài khoản có biến động. Hệ thống khớp giao dịch dựa trên nội dung chuyển khoản, tức mã đối chiếu đã được nhét sẵn vào mã QR.
Ưu: dữ liệu đến trực tiếp từ ngân hàng, không qua tay người dùng, nên có giá trị chứng cứ cao.
Ưu: mã QR động đã nhét sẵn tài khoản, số tiền và mã đối chiếu vào nội dung chuyển khoản, người chuyển không phải gõ tay, giảm sai sót.
Nhược: nội dung chuyển khoản có giới hạn ký tự và có thể bị ngân hàng cắt bớt hoặc chuẩn hóa, dẫn đến khớp sai hoặc không khớp.
Nhược: nếu người chuyển gõ tay nội dung thay vì quét QR, mã đối chiếu có thể sai một ký tự và toàn bộ giao dịch không khớp được tự động.
Nhược: chưa giải quyết được vấn đề webhook gửi trùng — cùng một giao dịch có thể về nhiều lần và nội dung giống nhau, nên nếu chỉ khớp theo nội dung thì bản ghi thứ hai vẫn lọt vào.
Phương án D — Webhook khớp theo mã tham chiếu giao dịch của ngân hàng
Cùng cơ chế webhook như phương án C, nhưng thay vì khớp theo nội dung chuyển khoản, hệ thống khớp theo mã tham chiếu giao dịch duy nhất do ngân hàng sinh ra cho mỗi giao dịch (transaction reference). Mọi bản ghi tiền vào phải khử trùng lặp theo mã tham chiếu này trước khi được xử lý nghiệp vụ.
Ưu: mã tham chiếu giao dịch do ngân hàng sinh ra, duy nhất cho từng giao dịch, không phụ thuộc vào nội dung chuyển khoản do người dùng gõ. Dù người dùng gõ sai nội dung, mã tham chiếu vẫn đúng.
Ưu: giải quyết triệt để vấn đề webhook gửi trùng — cùng một mã tham chiếu xuất hiện trong nhiều thông báo, hệ thống chỉ xử lý bản ghi đầu tiên và bỏ qua tất cả bản ghi sau.
Ưu: kết hợp được với mã đối chiếu trong nội dung chuyển khoản để xác định nghĩa vụ tiền tệ, trong khi mã tham chiếu đảm bảo tính duy nhất.
Nhược: mã tham chiếu giao dịch không phải lúc nào cũng có sẵn trong mọi bản tin webhook của mọi nhà cung cấp; một số nhà cung cấp chỉ gửi số tài khoản, số tiền, nội dung và ngày giờ.
Nhược: nếu nhà cung cấp không gửi mã tham chiếu, hệ thống phải có cơ chế dự phòng sinh khóa idempotency từ tổ hợp các trường có sẵn.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí dưới đây được đặt ra trước khi chấm, áp dụng như nhau cho cả bốn phương án. Thang điểm từ 1 đến 5, điểm cao là tốt. Trọng số phản ánh thứ tự ưu tiên của dự án: một phương án không giải quyết được vấn đề trùng lặp thì không còn gì để bàn, nên tiêu chí khử trùng lặp có trọng số cao nhất.
Tiêu chí | Trọng số | A. Tự khai + biên lai | B. Xác nhận hai chiều | C. Webhook khớp nội dung | D. Webhook khớp mã tham chiếu
Khả năng khử trùng lặp | 30% | 1 | 2 | 4 | 5
Giá trị chứng cứ | 25% | 2 | 3 | 5 | 5
Khả thi trong phạm vi đồ án | 20% | 5 | 4 | 5 | 4
Xử lý ca lệch | 15% | 4 | 3 | 4 | 4
Chi phí vận hành | 10% | 5 | 5 | 3 | 3
Điểm có trọng số | 100% | 2,90 | 3,10 | 4,35 | 4,45
Phương án A thất bại ở tiêu chí có trọng số cao nhất: nó không có bất kỳ cơ chế nào để khử trùng lặp, và cũng không có giá trị chứng cứ vì dữ liệu do một bên có lợi ích trong con số đó cung cấp. Phương án B tốt hơn ở khả năng xử lý ca lệch nhưng vẫn không giải quyết được vấn đề trùng lặp ở tầng dữ liệu — nếu cùng một khoản được khai báo hai lần bởi hai kênh khác nhau, hệ thống không có cách nào biết đó là cùng một giao dịch. Phương án C có giá trị chứng cứ cao và khả thi, nhưng khớp theo nội dung chuyển khoản không đủ tin cậy vì nội dung có thể bị sai hoặc bị cắt, và nó không giải quyết được vấn đề webhook gửi trùng. Phương án D không phải là phương án tốt nhất ở bất kỳ tiêu chí đơn lẻ nào, nhưng là phương án duy nhất không có điểm liệt ở tiêu chí nào, và nó là phương án duy nhất giải quyết được vấn đề trùng lặp ở tầng dữ liệu một cách triệt để.
5. Phương án được chọn và lý do
Quyết định
Chọn phương án D. Mọi bản ghi tiền vào — từ góp vốn, tiền cọc và phần còn lại của đơn đặt trước, thanh toán đơn có hoá đơn và đơn hàng cuối, hoàn vốn và hoàn cọc, chi trả quyết toán, đến hoàn tiền thừa — đều được khử trùng lặp theo mã tham chiếu giao dịch của ngân hàng trước khi xử lý nghiệp vụ. Mã tham chiếu giao dịch được dùng làm khóa idempotency. Khi nhà cung cấp không gửi mã tham chiếu, hệ thống sinh khóa idempotency từ tổ hợp số tài khoản nhận, số tiền, nội dung chuyển khoản, và thời điểm giao dịch. Cơ chế xác nhận hai chiều (phương án B) được giữ lại như một tầng dự phòng cho các trường hợp webhook không khả dụng: feed gián đoạn, nội dung chuyển khoản sai, hoặc chuyển tiền mặt.
Lý do
Lý do chọn không phải vì phương án D tốt nhất ở mọi mặt, mà vì nó là phương án duy nhất thoả đồng thời hai điều kiện cứng: khử trùng lặp được ở tầng dữ liệu, và giữ được giá trị chứng cứ từ nguồn độc lập. Ba phương án còn lại đều hỏng ít nhất một trong hai điều kiện đó. Phương án A và B không có nguồn dữ liệu độc lập để khử trùng lặp — nếu cùng một khoản được khai báo qua hai kênh, hệ thống không có cơ sở để biết đó là cùng một giao dịch. Phương án C có nguồn dữ liệu độc lập nhưng khóa khử trùng lặp lại nằm ở nội dung chuyển khoản, thứ mà người dùng có thể gõ sai hoặc ngân hàng có thể cắt bớt.
Những đánh đổi đã chấp nhận
Chọn phương án D nghĩa là chấp nhận ba thứ, và nhóm nêu rõ ở đây thay vì giấu đi. Thứ nhất, hệ thống phụ thuộc vào việc nhà cung cấp dịch vụ đọc biến động số dư có gửi mã tham chiếu giao dịch trong bản tin webhook hay không — điều này chưa được xác nhận với mọi nhà cung cấp. Nếu nhà cung cấp không gửi, hệ thống phải dùng cơ chế sinh khóa dự phòng, và cơ chế đó có xác suất va chạm khóa thấp nhưng không bằng không. Thứ hai, việc khớp tự động theo mã tham chiếu đòi hỏi mọi nghĩa vụ tiền tệ phải có mã đối chiếu duy nhất được sinh trước khi tiền về, nghĩa là mã QR phải được sinh đúng lúc và chỉ có hiệu lực trong cửa sổ giữ chỗ. Điều này làm tăng độ phức tạp của luồng sinh QR và luồng hết hạn. Thứ ba, trong phạm vi đồ án, toàn bộ luồng chạy trên môi trường thử nghiệm của nhà cung cấp, nên kết quả chứng minh được tính đúng đắn của quy trình chứ chưa chứng minh được độ ổn định khi có tiền thật.
6. Cách làm
6.1 Luồng xử lý tổng quát
Mọi nghĩa vụ tiền tệ trong hệ thống — dù là góp vốn vào một Batch, tiền cọc hay phần còn lại của một đơn đặt trước sỉ, thanh toán một đơn có hoá đơn hoặc đơn hàng cuối, hoàn vốn cho nhà đầu tư, hoàn cọc cho khách, chi trả quyết toán, hay hoàn tiền thừa — đều được sinh ra kèm một mã đối chiếu duy nhất. Mã này có độ dài tối đa 13 ký tự, không dấu, không ký tự đặc biệt, phù hợp với giới hạn của trường orderId trong VietQR API và giới hạn 23 ký tự của trường nội dung chuyển khoản.
Hệ thống sinh mã QR động cho từng nghĩa vụ tiền tệ. Mã QR động trỏ về tài khoản chuyên dùng của Batch tương ứng và đã nhét sẵn hai thứ: SỐ TIỀN và MÃ ĐỐI CHIẾU trong nội dung chuyển khoản. Người chuyển quét mã, ứng dụng ngân hàng tự điền cả hai trường, họ chỉ việc xác nhận. Đây là điểm quan trọng nhất của cả cơ chế: khi người chuyển không phải gõ gì thì họ cũng không gõ sai được. Mã QR chỉ có hiệu lực trong đúng cửa sổ giữ chỗ của nghĩa vụ đó.
Với đơn đặt trước sỉ theo phiếu v1.4 có hai nghĩa vụ riêng, mỗi nghĩa vụ một mã đối chiếu, cùng gắn với mã đơn. Nghĩa vụ tiền cọc sinh khi khách đặt trong lúc lô gọi vốn. Nghĩa vụ phần còn lại chỉ sinh khi giao, sau khi cân: tiền hàng bằng số kg cua sống khách nhận, đã loại cua chết và cua hỏng, nhân giá mỗi kg đã chốt; số kg hao hụt khi vận chuyển chỉ được ghi lại, không trừ thêm lần nữa. Phần còn lại bằng tiền hàng trừ tiền cọc; nếu kết quả âm thì hệ thống sinh nghĩa vụ hoàn phần chênh cho khách. Ví dụ 23 con cân được 15 kg, giá 420.000 đ/kg thì tiền hàng là 6.300.000 đ, và mã QR của phần còn lại mang số tiền 6.300.000 đ trừ tiền cọc đã nhận.
Ba đường rò còn lại, và thiết kế phải bịt chúng chứ không được coi như không có. Thứ nhất, người dùng có thể không quét mà tự gõ số tài khoản rồi chuyển tay — khi đó mọi lỗi gõ sai đều quay lại. Thứ hai, chưa kiểm chứng được rằng mọi ứng dụng ngân hàng đều khoá không cho sửa số tiền sau khi quét; tiêu chuẩn VietQR quy định trường số tiền, nhưng hành vi khoá hay không khoá là do từng ứng dụng quyết định. Thứ ba, quét hai lần thì tạo ra hai giao dịch hợp lệ khác nhau, mã QR không ngăn được.
Quy tắc bịt đường rò thứ nhất Với nghĩa vụ góp vốn, tiền cọc và phần còn lại của đơn đặt trước, đơn có hoá đơn và đơn hàng cuối, giao diện CHỈ hiển thị mã QR, không hiển thị số tài khoản dưới dạng chữ sao chép được. Người dùng cần chuyển tay thì phải bấm thêm một bước để mở thông tin, và ở bước đó hệ thống cảnh báo rõ rằng chuyển tay sai nội dung sẽ khiến khoản tiền không tự khớp được.
Khi một giao dịch tiền vào phát sinh, dịch vụ đọc biến động số dư đẩy thông báo về CrabShare. Bản tin bao gồm số tài khoản, số tiền, nội dung, ngày giờ giao dịch, và mã tham chiếu giao dịch nếu nhà cung cấp hỗ trợ. Hệ thống thực hiện ba bước theo thứ tự:
Khử trùng lặp. Hệ thống sinh khóa idempotency từ mã tham chiếu giao dịch. Nếu nhà cung cấp không gửi mã tham chiếu, hệ thống sinh khóa từ tổ hợp số tài khoản nhận, số tiền, nội dung chuyển khoản, và thời điểm giao dịch. Khóa này được so sánh với tập khóa đã xử lý. Nếu khóa đã tồn tại, thông báo bị bỏ qua hoàn toàn — không ghi sổ, không cập nhật trạng thái. Nếu khóa chưa tồn tại, khóa được ghi vào tập đã xử lý trước khi bắt đầu xử lý nghiệp vụ, để ngăn hai tiến trình chạy song song cùng xử lý một thông báo.
Khớp nghĩa vụ. Hệ thống trích mã đối chiếu từ nội dung chuyển khoản và so khớp với nghĩa vụ tiền tệ đang chờ. Nếu khớp, hệ thống cập nhật trạng thái nghĩa vụ sang Đã nhận và ghi nhận số tiền vào sổ doanh thu hoặc sổ công nợ tương ứng. Nếu không khớp mã đối chiếu nhưng số tài khoản nhận và số tiền khớp với một nghĩa vụ đang chờ, hệ thống ghi nhận giao dịch ở trạng thái Cần xác nhận thủ công và chuyển sang luồng dự phòng.
Ghi sổ. Mọi bản ghi tiền vào chỉ được ghi vào sổ doanh thu hoặc sổ công nợ sau khi đã qua bước khử trùng lặp và khớp nghĩa vụ thành công.
6.2 Bảng dữ liệu
Trường dữ liệu | Nguồn | Kiểu | Ghi chú
Mã tham chiếu giao dịch | Webhook | String | Mã do ngân hàng sinh, dùng làm khóa idempotency chính. Có thể rỗng nếu nhà cung cấp không hỗ trợ.
Khóa idempotency | Hệ thống sinh | String | UUID v4 từ mã tham chiếu, hoặc hash của tổ hợp (số tài khoản nhận + số tiền + nội dung + thời điểm) khi không có mã tham chiếu.
Mã đối chiếu | Nội dung chuyển khoản | String | Mã duy nhất của nghĩa vụ tiền tệ, tối đa 13 ký tự, không dấu.
Số tài khoản nhận | Webhook | String | Xác định tài khoản chuyên dùng của Batch nào.
Số tiền | Webhook | Long | Số tiền giao dịch thực tế.
Hướng giao dịch | Webhook | String | Ghi có (C) hoặc ghi nợ (D).
Thời điểm giao dịch | Webhook | Timestamp | Thời điểm ngân hàng ghi nhận giao dịch.
Trạng thái xử lý | Hệ thống sinh | Enum | Đã khử trùng lặp, Đã khớp nghĩa vụ, Cần xác nhận thủ công, Đã ghi sổ.
6.3 Điều kiện khử trùng lặp
Một thông báo giao dịch được coi là trùng lặp và bị bỏ qua khi khóa idempotency của nó đã tồn tại trong tập khóa đã xử lý. Khóa idempotency được sinh theo thứ tự ưu tiên sau:
Mã tham chiếu giao dịch của ngân hàng. Đây là khóa chính, được ưu tiên tuyệt đối vì nó duy nhất cho từng giao dịch và do ngân hàng sinh ra, không phụ thuộc vào dữ liệu do người dùng nhập.
Tổ hợp hash của (số tài khoản nhận + số tiền + nội dung chuyển khoản + thời điểm giao dịch). Đây là khóa dự phòng khi nhà cung cấp không gửi mã tham chiếu. Tổ hợp này có xác suất va chạm thấp nhưng không bằng không — hai giao dịch khác nhau có thể có cùng số tài khoản, cùng số tiền, cùng nội dung, và cùng thời điểm nếu chúng được thực hiện trong cùng một giây. Để giảm xác suất này, hệ thống lưu thêm số thứ tự giao dịch trong ngày của tài khoản đó.
Tập khóa idempotency được lưu trong bộ nhớ đệm có thời hạn. Thời hạn được cấu hình dài hơn khoảng thời gian retry tối đa của nhà cung cấp dịch vụ đọc biến động số dư, để đảm bảo mọi thông báo retry đều bị bắt. Nếu nhà cung cấp retry trong vòng 24 giờ, tập khóa được giữ ít nhất 72 giờ. Sau thời hạn này, khóa được xóa khỏi bộ nhớ đệm và ghi vào kho lưu trữ dài hạn để phục vụ tra cứu sau này.
6.4 Các ca lệch còn lại sau khi có mã QR động
Cơ chế mã QR động xoá phần lớn các ca lệch ngay từ gốc, nên phần này ngắn hơn nhiều so với một hệ thống đối soát thông thường. Bảng dưới đây phân biệt rõ ca nào đã hết và ca nào vẫn phải xử lý, vì nhầm lẫn ở đây dẫn tới việc xây thừa hoặc xây thiếu.
Ca lệch | Còn xảy ra không | Xử lý
Chuyển thiếu hoặc chuyển thừa | Không, nếu quét mã QR. Chỉ còn khi người dùng chuyển tay. | Khớp được mã đối chiếu nhưng số tiền lệch. Thiếu thì ghi nhận phần đã nhận và sinh nghĩa vụ bổ sung cho phần còn lại. Thừa thì ghi nhận đúng số nghĩa vụ và tự sinh nghĩa vụ hoàn trả phần thừa, không trừ vào Revenue Pool.
Sai hoặc thiếu mã đối chiếu | Không, nếu quét mã QR. Chỉ còn khi người dùng chuyển tay. | Ghi nhận ở trạng thái Cần xác nhận thủ công và đi vào luồng ở mục 6.5.
Chuyển trùng hai lần | CÓ. Quét lại lần hai tạo ra một giao dịch hợp lệ khác, mã QR không ngăn được. | Hai giao dịch có mã tham chiếu khác nhau nên không bị khử trùng lặp ở tầng idempotency. Hệ thống kiểm tra trạng thái nghĩa vụ: nghĩa vụ đã đủ tiền thì khoản thứ hai tự sinh nghĩa vụ hoàn trả toàn bộ.
Webhook gửi lại cùng một giao dịch | CÓ. Không liên quan gì tới mã QR, đây là hành vi của nhà cung cấp. | Cùng mã tham chiếu giao dịch nên khoá idempotency trùng. Hệ thống bỏ qua hoàn toàn và trả phản hồi thành công để nhà cung cấp dừng retry.
Tiền về sau khi nghĩa vụ hết hiệu lực | CÓ. Mã QR hết hạn nhưng người dùng đã quét trước đó vẫn chuyển được. | Hệ thống không từ chối được khoản đã vào tài khoản. Tự sinh nghĩa vụ hoàn trả toàn bộ, đối soát bằng giao dịch chiều ra như mọi khoản hoàn vốn khác.
6.5 Quy trình cho trạng thái Cần xác nhận thủ công
Trạng thái này chỉ phát sinh ở luồng chuyển tay, nên số lượng rất nhỏ, nhưng phải có quy trình vì đây là tiền thật đang nằm trong tài khoản mà chưa thuộc về nghĩa vụ nào.
Hệ thống hiển thị khoản tiền chưa khớp trên trang quản trị của lô, công khai với mọi nhà đầu tư của lô, kèm số tiền, thời điểm và bốn số cuối tài khoản chuyển.
Người chuyển tự nhận khoản tiền của mình bằng cách chọn nghĩa vụ đang chờ của chính họ; hệ thống chỉ cho chọn nghĩa vụ có cùng số tiền và đang trong hạn.
Người nuôi xác nhận. Không bên nào một mình chuyển được trạng thái sang đã khớp — cơ chế xác nhận hai chiều này tự cân bằng vì động cơ hai phía ngược nhau.
Quá thời hạn cấu hình, đề xuất bảy ngày, mà không ai nhận thì khoản tiền chuyển sang nghĩa vụ hoàn trả về đúng tài khoản đã chuyển đến, và vẫn hiển thị công khai là khoản chưa khớp cho tới khi hoàn xong.
7. Đo lường
Cơ chế đối soát chỉ có giá trị nếu nó thật sự khớp được phần lớn giao dịch mà không cần người can thiệp. Sáu chỉ số dưới đây cho biết nó đang làm được việc đó hay đang âm thầm đẩy việc sang cho quản trị viên.
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Tỷ lệ khớp tự động | Số giao dịch khớp được mã đối chiếu ngay từ bản tin webhook chia tổng số giao dịch tiền vào | Trên 95% | Thấp nghĩa là mã đối chiếu đang bị cắt hoặc bị chuẩn hoá ở đâu đó trên đường đi, hoặc người dùng đang chuyển tay thay vì quét mã
Số bản ghi doanh thu bị ghi trùng | Đếm số lần cùng một mã tham chiếu giao dịch được ghi vào sổ doanh thu hơn một lần | 0 tuyệt đối | Khác 0 nghĩa là khoá idempotency đang không chặn được, và con số quyết toán của lô không còn tin được
Tỷ lệ giao dịch phải xác nhận thủ công | Số giao dịch rơi vào trạng thái Cần xác nhận thủ công chia tổng số giao dịch tiền vào | Dưới 5% | Cao nghĩa là chi phí vận hành tăng theo số lô, tức cơ chế không co giãn được khi nền tảng lớn lên
Thời gian từ khi tiền về tới khi trạng thái cập nhật | Trung bình khoảng cách giữa thời điểm ngân hàng ghi nhận và thời điểm hệ thống đổi trạng thái nghĩa vụ | Dưới 60 giây | Dài nghĩa là người dùng phải chờ không biết tiền đã tới chưa, và họ sẽ chuyển lại lần nữa
Tỷ lệ chuyển khoản sai nội dung | Số giao dịch có nội dung không chứa mã đối chiếu hợp lệ chia tổng số giao dịch tiền vào | Dưới 3% | Cao nghĩa là luồng chỉ hiển thị mã QR ở mục 6.1 chưa đủ mạnh, người dùng vẫn đang gõ tay
Số khiếu nại liên quan đến sai số tiền | Số khiếu nại của nhà đầu tư và khách mua sỉ về số tiền đã ghi nhận chia tổng số giao dịch | Dưới 1% | Cao nghĩa là có lỗi trong khớp số tiền hoặc trong cơ chế xử lý chuyển thiếu, chuyển thừa.
8. Điều không được làm
Cơ chế đối soát chỉ có tác dụng nếu nó được giữ cả khi bất tiện. Năm điều dưới đây là những chỗ mà sức ép thực tế sẽ đẩy nhóm vượt ranh giới, và tài liệu này nêu trước để có căn cứ từ chối.
Không ghi sổ doanh thu hoặc công nợ trước khi qua bước khử trùng lặp. Một bản ghi chưa qua khử trùng lặp là một bản ghi có thể bị nhân đôi, và một khi đã nhân đôi thì việc sửa chữa đòi hỏi can thiệp thủ công vào sổ sách — điều mà mô hình nền tảng không giữ tiền phải tránh bằng mọi giá.
Không dùng nội dung chuyển khoản làm khóa khử trùng lặp duy nhất. Nội dung chuyển khoản do người dùng gõ và có thể bị ngân hàng cắt bớt; nếu dùng nó làm khóa duy nhất, hai giao dịch khác nhau có thể bị coi là một, hoặc cùng một giao dịch có thể bị coi là hai.
Không tự động hoàn tiền khi chưa có lệnh chi từ bên giữ tiền. Nền tảng không giữ tiền, nên mọi khoản hoàn trả phải được thực hiện bằng lệnh chi từ tài khoản chuyên dùng. Hệ thống chỉ sinh nghĩa vụ hoàn trả, không tự chuyển tiền.
Không chấp nhận xác nhận một chiều từ một bên. Cơ chế xác nhận hai chiều tồn tại vì động cơ hai phía ngược nhau. Nếu chỉ một bên xác nhận, bên đó có thể xác nhận khống mà không gánh hậu quả, và cơ chế mất tính tự cân bằng.
Không bỏ qua bản ghi trùng lặp mà không ghi log. Mọi bản ghi bị khử trùng lặp phải được ghi log kèm khóa idempotency và thời điểm. Log này là bằng chứng cho thấy cơ chế đang hoạt động, và là căn cứ để phát hiện nếu có bản ghi trùng lặp lọt qua.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Chưa xác nhận được rằng mọi nhà cung cấp dịch vụ giữ tiền mà CrabShare dự kiến tích hợp đều gửi mã tham chiếu giao dịch trong bản tin webhook. Thiếu mã tham chiếu thì việc khử trùng lặp phải dựa vào khoá dự phòng, vốn có xác suất va chạm thấp nhưng không bằng không.
Chưa kiểm chứng được hành vi thực tế của từng ngân hàng với nội dung chuyển khoản. Trường nội dung trong VietQR có giới hạn ký tự, và một số ngân hàng có thể cắt bớt hoặc chuẩn hoá nội dung ở khâu hiển thị hoặc khâu truyền, nên phải thử với từng ngân hàng mục tiêu.
Chưa kiểm chứng được ứng dụng ngân hàng nào khoá và ứng dụng nào cho sửa số tiền sau khi quét mã QR động. Nếu có ứng dụng cho sửa thì ca chuyển thiếu và chuyển thừa vẫn xảy ra ngay cả trên luồng quét.
Cơ chế khoá idempotency chưa được thử với tải thực tế; trong môi trường thử nghiệm số giao dịch quá nhỏ để đánh giá xác suất va chạm hoặc hiệu năng.
Chưa có thoả thuận bằng văn bản về thời gian retry tối đa của nhà cung cấp. Nếu họ retry lâu hơn thời hạn lưu khoá idempotency thì một bản ghi trùng có thể lọt qua.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Quy trình cho trạng thái Cần xác nhận thủ công nay đã chốt ở mục 6.5. Thứ tự rút tiền khỏi tài khoản của lô, gồm cả vị trí của khoản hoàn trả, nằm ở mục 6.4 của TL-02. Việc rà soát và viết lại BR-54 và BR-59 trong PRD đã được ghi vào sổ theo dõi chung của nhóm nên không nhắc lại ở đây.
Liên hệ ít nhất hai nhà cung cấp để xác nhận danh sách trường trong bản tin webhook, đặc biệt là mã tham chiếu giao dịch và thời gian retry tối đa.
Thử truyền mã đối chiếu qua ít nhất ba ngân hàng khác nhau để xác nhận nội dung chuyển khoản không bị cắt bớt hay chuẩn hoá ở bất kỳ khâu nào.
Thử quét mã QR động trên ứng dụng của ít nhất năm ngân hàng phổ biến để xem ứng dụng nào khoá số tiền và ứng dụng nào cho sửa; kết quả quyết định luồng chuyển thiếu và chuyển thừa có cần giữ hay không.
Đo xác suất va chạm của khoá dự phòng trên tập dữ liệu giả lập, và thử cơ chế khoá idempotency với tải mô phỏng.
Chạy kịch bản kiểm thử cho cả năm ca ở mục 6.4 trên môi trường thử nghiệm của nhà cung cấp.
