# TL-08_Nhat_ky_kiem_toan_va_goi_bang_chung

TL-08
Nhật ký kiểm toán và gói bằng chứng
Làm sao bộ dữ liệu do nền tảng lưu có giá trị khi đưa ra ngoài, kể cả khi chính nền tảng bị nghi ngờ
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Cách ghi nhật ký, cách đóng gói bằng chứng và nghĩa vụ bảo vệ dữ liệu cá nhân. Không bao gồm cách xác lập danh tính (xem TL-06).
Căn cứ | TL-01 mục 6.2 — nền tảng cung cấp chứng cứ, không ra phán quyết
Trạng thái | Đã chốt hướng, phần bảo vệ dữ liệu cần rà soát theo Luật số 91/2025/QH15 (cần rà soát lại theo Phiếu v1.4); người rà soát đề xuất: TP4 – Khôi (rà bảo mật theo phiếu v1.4 mục 3.2 g); hạn: chờ trưởng nhóm chốt
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – ghi người rà soát đề xuất cho phần bảo vệ dữ liệu (chờ trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Theo ranh giới đã chốt, CrabShare không phân xử tranh chấp. Thay vào đó nó cung cấp dữ liệu để hai bên tự thương lượng, và cung cấp cùng bộ dữ liệu đó cho cơ quan có thẩm quyền nếu được yêu cầu. Toàn bộ giá trị của cách làm này nằm ở một giả định: bộ dữ liệu đó đáng tin. Nếu nó không đáng tin thì nền tảng đã từ chối phân xử mà cũng không giúp được gì.
Vấn đề là dữ liệu nằm trên hạ tầng của chính nền tảng. Trong một tranh chấp, một bên hoàn toàn có thể nói rằng dữ liệu đã bị sửa, và họ không cần chứng minh điều đó — chỉ cần gieo đủ nghi ngờ là bộ bằng chứng mất giá trị. Tình huống xấu nhất là chính nền tảng bị nghi ngờ đã can thiệp.
Có một ràng buộc thứ hai kéo theo. Dữ liệu mà hệ thống lưu gồm thông tin giấy tờ tuỳ thân, tên chủ tài khoản, lịch sử giao dịch ngân hàng và hình ảnh có toạ độ. Luật Bảo vệ dữ liệu cá nhân 2025 mở rộng phạm vi dữ liệu nhạy cảm, trong đó có thông tin tài khoản và lịch sử giao dịch, với mức phạt có thể tới 5% doanh thu năm. Nên thiết kế phải đồng thời làm hai việc trái chiều nhau: giữ đủ lâu và đủ đầy để có giá trị chứng cứ, mà vẫn tôn trọng quyền của chủ thể dữ liệu, kể cả quyền yêu cầu xoá.
Câu hỏi mà tài liệu này phải trả lời Bộ dữ liệu do nền tảng lưu phải được tạo ra và bảo quản thế nào để vẫn có giá trị khi chính nền tảng bị nghi ngờ, mà không vi phạm nghĩa vụ bảo vệ dữ liệu cá nhân?
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Giá trị chứng cứ của thông điệp dữ liệu | Luật Giao dịch điện tử 2023 số 20/2023/QH15, hiệu lực 01/7/2024. Điều 11 xác định giá trị dùng làm chứng cứ căn cứ vào độ tin cậy của cách thức khởi tạo, gửi, nhận và lưu trữ. Điều 10 đặt điều kiện để một thông điệp dữ liệu được coi là bản gốc: thông tin toàn vẹn từ khi khởi tạo và truy cập, sử dụng được dưới dạng hoàn chỉnh. | Pháp luật không đòi hỏi dữ liệu nằm ở đâu, mà đòi hỏi chứng minh được cách tạo và lưu là đáng tin và nội dung chưa bị thay đổi. Đây chính là thứ phải thiết kế.
Nghĩa vụ bảo vệ dữ liệu cá nhân | Luật số 91/2025/QH15 hiệu lực 01/01/2026, hướng dẫn bởi Nghị định 356/2025/NĐ-CP thay Nghị định 13/2023. Dữ liệu nhạy cảm mở rộng gồm thông tin tài khoản và lịch sử giao dịch. Thời hạn đáp ứng yêu cầu của chủ thể: rút đồng ý 2 ngày làm việc, truy cập và sửa 10 ngày, xoá 20 ngày. Mức phạt tới 5% doanh thu năm. | Không thể thiết kế một kho dữ liệu chỉ biết thêm mà không có cơ chế đáp ứng quyền của chủ thể.
Nghĩa vụ báo cáo sự cố | Tổ chức trong lĩnh vực tài chính phải thông báo cho cơ quan quản lý và chủ thể dữ liệu trong 72 giờ kể từ khi phát hiện sự cố với dữ liệu nhạy cảm. | Phải có quy trình phát hiện và báo cáo sự cố, không chỉ có biện pháp phòng ngừa.
Nền tảng là bên có thể bị nghi ngờ | Trong tranh chấp, nền tảng không phải bên trung lập tuyệt đối trong mắt các bên. | Mọi cơ chế bảo đảm toàn vẹn chỉ dựa vào chính nền tảng đều có thể bị bác bỏ về mặt lập luận.
Nguồn lực đồ án | Không có ngân sách cho dịch vụ lưu trữ chuyên dụng hoặc chứng thực của tổ chức được cấp phép. | Giải pháp phải dùng được bằng hạ tầng thông thường.
3. Các phương án đã cân nhắc
Phương án A — Nhật ký thông thường, ghi đè được
Ghi nhật ký vào bảng dữ liệu bình thường, quản trị viên có quyền sửa và xoá khi cần.
Ưu: đơn giản, dễ sửa dữ liệu sai, dễ đáp ứng yêu cầu xoá của chủ thể dữ liệu.
Nhược: không chứng minh được tính toàn vẹn theo Điều 10 Luật Giao dịch điện tử 2023, nên giá trị chứng cứ gần như bằng không.
Nhược: một bên chỉ cần nói rằng quản trị viên đã sửa là bộ bằng chứng mất tác dụng.
Phương án B — Nhật ký chỉ thêm trong cơ sở dữ liệu
Bảng nhật ký không cho phép cập nhật hay xoá, mọi thay đổi ghi thành bản ghi mới, quyền sửa bị khoá ở tầng cơ sở dữ liệu.
Ưu: chặn được thao tác sửa vô ý và phần lớn thao tác sửa cố ý ở tầng ứng dụng.
Ưu: không tốn thêm hạ tầng.
Nhược: người có quyền quản trị cơ sở dữ liệu vẫn sửa được, nên lập luận vẫn đứng trên niềm tin vào chính nền tảng.
Nhược: mâu thuẫn với quyền yêu cầu xoá dữ liệu của chủ thể theo Luật Bảo vệ dữ liệu cá nhân 2025.
Phương án C — Nhật ký chỉ thêm có chuỗi băm liên kết
Mỗi bản ghi nhật ký chứa mã băm của bản ghi liền trước, tạo thành một chuỗi. Sửa một bản ghi ở giữa làm gãy toàn bộ chuỗi từ đó trở đi, và việc gãy phát hiện được bằng một phép tính đơn giản.
Ưu: biến việc sửa dữ liệu từ chỗ không phát hiện được thành chỗ phát hiện được ngay.
Ưu: bất kỳ ai cầm bản sao chuỗi đều tự kiểm chứng được, không phải tin lời nền tảng.
Ưu: không tốn thêm hạ tầng, chỉ tốn một trường dữ liệu và một hàm băm.
Nhược: nếu kẻ sửa có quyền ghi toàn bộ bảng, họ tính lại được cả chuỗi từ điểm sửa trở đi. Chuỗi chỉ chặn được người sửa một bản ghi, không chặn được người viết lại tất cả.
Nhược: càng làm cho việc xoá theo yêu cầu chủ thể dữ liệu trở nên khó, vì xoá một bản ghi làm gãy chuỗi.
Phương án D — Neo mã băm định kỳ ra ngoài
Định kỳ lấy mã băm tổng của toàn bộ chuỗi tại thời điểm đó và công bố ra một nơi nằm ngoài tầm kiểm soát của nền tảng, ví dụ gửi cho chính các bên trong lô qua một kênh độc lập. Sau khi một mã băm đã ra ngoài, không thể viết lại lịch sử trước thời điểm đó mà không bị phát hiện.
Ưu: là phương án duy nhất giải quyết được đúng vấn đề đặt ra ở mục 1 — trường hợp chính nền tảng bị nghi ngờ.
Ưu: điểm neo nằm ở tay các bên nên họ không phải tin nền tảng.
Ưu: chi phí gần như bằng không nếu điểm neo là một thông điệp gửi tới các bên.
Nhược: chỉ bảo vệ được phần lịch sử trước điểm neo gần nhất; khoảng giữa hai điểm neo vẫn có thể bị viết lại.
Nhược: các bên phải giữ lại mã băm đã nhận, mà phần lớn người dùng sẽ không để ý tới việc đó.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Ghi đè được | B. Chỉ thêm | C. Chuỗi băm | D. Neo ra ngoài
Chứng minh được tính toàn vẹn | 30% | 1 | 3 | 4 | 5
Đứng vững khi nền tảng bị nghi ngờ | 25% | 1 | 1 | 3 | 5
Bên thứ ba tự kiểm chứng được | 20% | 1 | 2 | 5 | 5
Tương thích quyền xoá của chủ thể dữ liệu | 15% | 5 | 2 | 2 | 2
Chi phí triển khai | 10% | 5 | 5 | 4 | 4
Điểm có trọng số | 100% | 2,00 | 2,35 | 3,65 | 4,45
Điểm đáng chú ý là tiêu chí thứ tư đi ngược chiều với ba tiêu chí đầu: càng khoá chặt để bảo đảm toàn vẹn thì càng khó đáp ứng yêu cầu xoá dữ liệu. Đây không phải nhược điểm của một phương án cụ thể mà là một mâu thuẫn thật giữa hai nghĩa vụ pháp lý, và mục 6.3 dành riêng để xử lý nó.
5. Phương án được chọn và lý do
Quyết định Chọn C cộng D. Nhật ký chỉ thêm, mỗi bản ghi chứa mã băm của bản ghi trước tạo thành chuỗi liên kết, và mã băm tổng được neo ra ngoài định kỳ bằng cách gửi tới chính các bên trong lô, tối thiểu tại ba thời điểm: khi khoá vốn, khi chốt bảng quyết toán, và khi đóng lô. Dữ liệu cá nhân không nằm trong chuỗi mà nằm ở kho riêng, chuỗi chỉ chứa mã băm của chúng.
Ý tưởng cốt lõi của lựa chọn này là tách hai thứ vốn hay bị gộp làm một: bằng chứng rằng một dữ liệu đã tồn tại ở một thời điểm, và bản thân dữ liệu đó. Cái thứ nhất chỉ cần một mã băm, nó không chứa thông tin cá nhân nào và có thể giữ vĩnh viễn. Cái thứ hai chứa thông tin cá nhân và phải chịu toàn bộ quy định về bảo vệ dữ liệu, gồm cả quyền xoá. Tách ra thì hai nghĩa vụ tưởng như mâu thuẫn lại cùng thoả được.
Những đánh đổi đã chấp nhận
Thứ nhất, khoảng thời gian giữa hai điểm neo vẫn có thể bị viết lại mà không phát hiện được. Nhóm chấp nhận vì ba điểm neo bắt buộc đã phủ đúng những mốc có giá trị tiền tệ lớn nhất, và vì tăng tần suất neo sẽ làm phiền người dùng tới mức họ bỏ qua. Thứ hai, cơ chế phụ thuộc vào việc các bên giữ lại mã băm đã nhận, mà phần lớn sẽ không giữ; giá trị thật vì vậy chỉ hiện ra với bên nào có ý thức lưu giữ. Thứ ba, khi chủ thể yêu cầu xoá dữ liệu, gói bằng chứng của lô đó mất một phần nội dung và chỉ còn mã băm cùng ghi nhận rằng dữ liệu đã được xoá theo yêu cầu hợp pháp.
6. Thiết kế chi tiết
6.1 Cấu trúc bản ghi nhật ký
Trường | Nội dung
Số thứ tự | Tăng đơn điệu, không có khoảng trống. Khoảng trống là dấu hiệu có bản ghi bị xoá.
Thời điểm | Do máy chủ cấp, không lấy từ thiết bị người dùng.
Chủ thể hành động | Định danh người hoặc tiến trình đã tạo ra sự kiện.
Loại sự kiện và đối tượng | Mã loại sự kiện và định danh của đối tượng bị tác động.
Mã băm nội dung | Mã băm của dữ liệu chi tiết nằm ở kho riêng. Bản ghi nhật ký không chứa dữ liệu cá nhân.
Mã băm bản ghi trước | Liên kết chuỗi. Bản ghi đầu tiên của mỗi lô lấy giá trị khởi tạo cố định.
Ghi nhật ký cho mọi thay đổi liên quan tới giá trị tiền tệ, quyền sở hữu, hợp đồng hoặc Chi phí chuẩn, kể cả các tham số khoá cùng Chi phí chuẩn theo phiếu v1.4 (giá bán mỗi kg, giá sàn, ngưỡng tỷ lệ sống và các bậc thù lao) và số kg cân thực tế khi giao đơn. Không ghi thao tác đọc, vì khối lượng lớn mà giá trị chứng cứ thấp — trừ việc đọc hồ sơ định danh của người khác, vốn là hành vi cần theo dõi theo nghĩa vụ bảo vệ dữ liệu.
6.2 Gói bằng chứng
Bất kỳ bên nào trong một lô đều xuất được một gói chỉ đọc gồm: hợp đồng đã ký kèm mã băm và thời điểm ký; toàn bộ bản ghi giao dịch tiền đã đối soát; nhật ký sản xuất và hình ảnh kèm giờ máy chủ, vị trí và số hộp, trong đó chi tiết hộp chỉ gồm các hàng hộp mà bên xuất gói được quyền xem, các hàng khác ở mức số liệu cấp lô (phiếu v1.4); các đơn bán của lô (đơn đặt trước kèm số kg cân và mã QR, đơn có hoá đơn, tiền cọc bị mất, đơn hàng cuối) cùng ghi nhận thu hoạch theo hộp; bảng quyết toán kèm vết tính toán đầy đủ từ dữ liệu gốc tới con số cuối; và trích xuất nhật ký kiểm toán của lô. Gói có mã băm tổng và một mã tra cứu để bên thứ ba kiểm chứng độc lập.
Điểm phải làm đúng: gói phải chứa đủ dữ liệu để người nhận tự tính lại kết quả quyết toán, chứ không chỉ chứa con số cuối cùng. Một gói chỉ có kết luận thì vẫn là lời khai của nền tảng; một gói có đủ dữ liệu gốc và công thức thì người nhận kiểm chứng được mà không cần tin ai.
6.3 Xử lý mâu thuẫn giữa toàn vẹn và quyền xoá
Đây là phần khó nhất và là lý do phải tách dữ liệu ra khỏi chuỗi. Quy tắc gồm bốn điểm.
Chuỗi nhật ký chỉ chứa mã băm, không chứa dữ liệu cá nhân, nên bản thân chuỗi không phải là dữ liệu cá nhân và giữ được vĩnh viễn.
Dữ liệu cá nhân nằm ở kho riêng, có thể xoá mà không làm gãy chuỗi. Sau khi xoá, mã băm vẫn ở lại và vẫn chứng minh được rằng một dữ liệu với nội dung xác định đã tồn tại tại thời điểm đó.
Khi nhận yêu cầu xoá, hệ thống đáp ứng trong thời hạn luật định, ghi chính việc xoá đó thành một sự kiện trong nhật ký, và đánh dấu các gói bằng chứng liên quan là đã khuyết một phần kèm lý do.
Quyền xoá không tuyệt đối khi dữ liệu còn cần cho việc thực hiện hợp đồng đang có hiệu lực. Ranh giới cụ thể phải do người có chuyên môn pháp luật xác định; thiết kế chỉ bảo đảm rằng cả hai hướng đều khả thi về mặt kỹ thuật.
6.4 Neo mã băm
Tại ba mốc bắt buộc, hệ thống tính mã băm tổng của toàn bộ chuỗi nhật ký của lô và gửi tới mọi bên trong lô qua kênh liên lạc đã đăng ký, kèm hướng dẫn ngắn gọn về việc lưu lại. Mã băm cũng hiển thị trên trang lô và đưa vào gói bằng chứng. Khi có tranh chấp, bất kỳ bên nào cũng đối chiếu được mã băm họ nhận lúc đó với mã băm tính lại từ dữ liệu hiện tại.
6.5 Bảo vệ dữ liệu nhạy cảm
Hệ thống phân loại dữ liệu theo mức nhạy cảm và giới hạn quyền truy cập theo vai trò và theo phạm vi lô: người dùng chỉ thấy dữ liệu của lô mình tham gia; trong một lô, nhà đầu tư chỉ xem chi tiết hộp (ảnh, thức ăn, sức khoẻ…) của các hàng hộp mình góp, người khác chỉ thấy số liệu cấp lô, còn khách mua sỉ chỉ xem qua mã QR của đơn mình: trại, lô và hồ sơ thu hoạch của các hộp giao cho đơn đó (phiếu v1.4). Phải có quy trình phát hiện và báo cáo sự cố trong 72 giờ, quy trình tiếp nhận và đáp ứng yêu cầu của chủ thể dữ liệu theo đúng các mốc thời hạn ở mục 2, và bản ghi lưu lại bằng chứng về sự đồng ý của chủ thể — vì theo quy định mới, nghĩa vụ chứng minh đã có sự đồng ý thuộc về bên kiểm soát dữ liệu.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tính liên tục của chuỗi | Chạy kiểm tra định kỳ toàn bộ chuỗi, đếm số điểm gãy | 0 điểm gãy
Tỷ lệ lô đủ ba điểm neo | Số lô đã gửi đủ ba mã băm chia tổng số lô đã đóng | 100%
Thời gian đáp ứng yêu cầu chủ thể dữ liệu | Trung bình số ngày từ khi nhận yêu cầu tới khi hoàn tất | Trong thời hạn luật định
Tỷ lệ gói bằng chứng tự kiểm chứng được | Số gói mà người nhận tính lại ra đúng kết quả quyết toán chia tổng số gói xuất ra | 100%
Số sự cố dữ liệu và thời gian báo cáo | Đếm sự cố và đo thời gian từ phát hiện tới báo cáo | Dưới 72 giờ
8. Điều không được làm
Không cho bất kỳ tài khoản quản trị nào quyền sửa hay xoá bản ghi nhật ký. Sửa dữ liệu sai được thực hiện bằng một bản ghi đính chính mới, không bằng việc sửa bản ghi cũ.
Không đưa dữ liệu cá nhân vào chuỗi nhật ký. Chuỗi phải giữ được vĩnh viễn, mà dữ liệu cá nhân thì không được phép giữ vĩnh viễn — trộn hai thứ làm cả hai nghĩa vụ đều không thoả.
Không xuất gói bằng chứng chỉ có kết luận mà thiếu dữ liệu gốc và vết tính toán. Một gói như vậy chỉ là lời khai của nền tảng dưới dạng trang trọng hơn.
Không từ chối yêu cầu xoá dữ liệu với lý do cần giữ để làm bằng chứng, khi chưa xác định được cơ sở pháp lý cho việc từ chối. Thiết kế đã tách dữ liệu khỏi chuỗi chính là để không phải viện tới lý do đó.
Không đưa dữ liệu cá nhân hay hình ảnh của người dùng vào các công cụ trí tuệ nhân tạo công cộng dưới bất kỳ hình thức nào, kể cả để thử nghiệm.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Chưa có ý kiến pháp lý về việc một chuỗi băm do chính nền tảng tạo ra được toà án đánh giá thế nào trong thực tế, dù Điều 11 Luật Giao dịch điện tử 2023 cho phép xét giá trị chứng cứ theo độ tin cậy của cách lưu trữ.
Chưa xác định ranh giới cụ thể giữa quyền yêu cầu xoá dữ liệu và nhu cầu giữ dữ liệu để thực hiện hợp đồng đang có hiệu lực.
Chưa xác định CrabShare có thuộc nhóm tổ chức tài chính phải báo cáo sự cố trong 72 giờ hay không; nhóm chọn áp dụng mốc đó để an toàn.
Chưa đánh giá chi phí lưu trữ dài hạn của hình ảnh bằng chứng, vốn chiếm phần lớn dung lượng.
Chưa khảo sát các dịch vụ cấp dấu thời gian được cấp phép, vốn là cách mạnh hơn để neo mã băm nhưng phát sinh chi phí.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Cách xử lý mâu thuẫn giữa nghĩa vụ giữ bằng chứng và quyền yêu cầu xoá dữ liệu đã chốt ở mục 6.3: tách mã băm ra khỏi dữ liệu, chuỗi băm không chứa thông tin cá nhân nên giữ được vĩnh viễn, dữ liệu gốc xoá được mà chuỗi không gãy. Ba mốc neo bắt buộc đã định ở mục 6.4. Ngoài ra ghi nhận thêm: Điều 7 Luật số 91/2025/QH15 liệt kê các hành vi bị nghiêm cấm với dữ liệu cá nhân, trong đó có mua bán dữ liệu, và Điều 8 đặt mức phạt có thể tới 5% doanh thu năm.
Đọc trực tiếp Điều 10 và Điều 11 Luật Giao dịch điện tử 2023 và đối chiếu thiết kế với từng điều kiện của bản gốc.
Đọc Luật số 91/2025/QH15 và Nghị định 356/2025/NĐ-CP, lập danh mục nghĩa vụ áp cho dự án kèm tình trạng đáp ứng.
Viết công cụ kiểm tra chuỗi và chạy tự động theo lịch, báo động ngay khi phát hiện điểm gãy.
Xây quy trình tiếp nhận yêu cầu của chủ thể dữ liệu kèm đồng hồ đếm theo từng mốc thời hạn luật định.
Khảo sát chi phí dịch vụ cấp dấu thời gian được cấp phép để cân nhắc thay cho cách neo hiện tại ở giai đoạn vận hành thật.
