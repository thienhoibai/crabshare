# TL-04_Xac_thuc_bang_chung_nuoi

TL-04
Xác thực bằng chứng nuôi
Làm sao biết bộ ảnh nộp ở mốc này là ảnh mới của đúng hộp, đúng lô này, khi ảnh đến từ ứng dụng hoặc qua API nhận dữ liệu và nền tảng chỉ kiểm soát được một phần khâu chụp
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Cơ chế phát hiện bằng chứng bị tái sử dụng và cách chấm điểm rủi ro. Không bao gồm quy tắc mở mốc (xem TL-03).
Căn cứ | TL-03 mục 6.2 — điều kiện mở đợt 2 và đợt 3 dựa trên ngưỡng rủi ro của bằng chứng
Trạng thái | Đã chốt hướng, cần chạy thực nghiệm để xác định ngưỡng
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – bỏ tiền ký quỹ của người nuôi, thay bằng thù lao giảm theo bậc và điểm uy tín, theo quyết định của nhóm (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Theo TL-03, việc mở đợt giải ngân thứ hai và thứ ba phụ thuộc vào bộ bằng chứng nuôi: hình ảnh, thời điểm, số hộp, cho ăn, sức khoẻ và sự kiện của từng hộp. Cổng bằng chứng đó chỉ có giá trị nếu bằng chứng khó làm giả. Nếu người nuôi chỉ cần nộp lại ảnh cũ là mở được mốc thì cơ chế giải ngân theo mốc chỉ còn là hình thức, và toàn bộ lập luận chọn mô hình giữ tiền ở TL-02 mất ý nghĩa.
Có một ràng buộc làm bài toán khó hơn so với các nền tảng tương tự: nền tảng chỉ kiểm soát được một phần khâu chụp. Theo phiếu v1.4, bằng chứng chủ yếu là ảnh chụp trực tiếp trong ứng dụng CrabShare, có giờ máy chủ, vị trí và số hộp nhìn thấy trong ảnh, kèm yêu cầu chụp ngẫu nhiên; dữ liệu thiết bị và camera thì đến qua một API nhận dữ liệu từ tool giả lập thay cho phần cứng. Chụp trong ứng dụng chặn được việc chọn ảnh cũ từ thư viện, nhưng không chặn được thiết bị đã can thiệp hệ điều hành, việc chụp lại màn hình chứa ảnh cũ, hay ảnh gửi qua API; vì vậy mỗi ảnh vẫn phải được so với toàn bộ kho ảnh đã nộp. Mô-đun nhận diện cua của nhóm chỉ kiểm tra trong hộp có cua hay không; kết quả của nó chỉ là một tín hiệu, không tự loại bằng chứng.
Hai kịch bản gian lận cần chặn. Kịch bản thứ nhất là nộp lại ảnh cũ của chính lô đó ở mốc sau. Kịch bản thứ hai, nguy hiểm hơn, là người nuôi vận hành nhiều lô nhưng chỉ nuôi thật một lô, rồi dùng ảnh của lô đó làm bằng chứng cho tất cả các lô còn lại.
Điều kiện mà lời giải phải thoả Không dựa hoàn toàn vào việc kiểm soát thiết bị chụp. Không đòi tập ảnh gian lận có nhãn. Không chặn nhầm người nuôi thật. Và phải phát hiện được cả tái sử dụng chéo lô, không chỉ trong một lô.
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Chỉ kiểm soát được một phần khâu chụp | Theo phiếu v1.4, ảnh chụp trực tiếp trong ứng dụng có giờ máy chủ, vị trí và số hộp; dữ liệu thiết bị và camera đến qua API nhận dữ liệu từ tool giả lập, không có phần cứng thật. | Biện pháp phía ứng dụng dùng được nhưng không đủ một mình; vẫn phải so khớp mọi ảnh với kho ảnh đã nộp, kể cả ảnh đến qua API.
Không có dữ liệu huấn luyện | Không có tập ảnh gian lận đã gán nhãn, và không có cách tạo ra tập đó ở quy mô cần thiết. | Loại bỏ mọi phương án đòi huấn luyện một mô hình phân loại thật/giả.
Ảnh thật trong cùng một lô vốn đã giống nhau | Cùng một bể chụp cách nhau ba ngày trông gần như giống hệt. | Một ngưỡng tương đồng đơn thuần sẽ gắn cờ nhầm hàng loạt người nuôi trung thực.
Quy mô dữ liệu nhỏ | Một lô khoảng ba mốc, mỗi mốc khoảng mười ảnh. Một nghìn lô là ba mươi nghìn ảnh. | Không cần hạ tầng tìm kiếm vector chuyên dụng; quét tuyến tính là đủ.
Thời gian của một kỳ đồ án | Phải hoàn thành, đo được và báo cáo được trong một học kỳ. | Ưu tiên kỹ thuật không cần huấn luyện, có thư viện sẵn, và có cách tự sinh tập thử để đánh giá.
3. Các phương án đã cân nhắc
Phương án A — Tin lời khai và duyệt thủ công
Người nuôi nộp ảnh, một người của nền tảng xem và quyết định đạt hay không đạt.
Ưu: không cần xây gì, linh hoạt, con người nhìn ra những thứ máy không nhìn ra.
Nhược: mắt người không phát hiện được ảnh trùng khi kho ảnh đã lớn, và càng không phát hiện được ảnh dùng chéo giữa các lô khác nhau.
Nhược: không nhân rộng được. Một trăm lô mỗi tháng là ba nghìn ảnh phải xem bằng mắt.
Nhược: không tạo ra đóng góp kỹ thuật nào cho đồ án.
Phương án B — Bắt buộc chụp trong ứng dụng kèm mã thách thức
Hệ thống sinh một mã ngẫu nhiên có hiệu lực ngắn; người nuôi phải để mã đó lọt vào khung hình, chụp trực tiếp trong ứng dụng, không được chọn ảnh từ thư viện. Ảnh cũ không thể chứa một mã vừa được sinh ra mười phút trước.
Ưu: là biện pháp mạnh nhất và rẻ nhất trong toàn bộ danh sách khi áp dụng được.
Nhược: bản trước không áp dụng được vì khâu chụp thuộc đối tác. Theo phiếu v1.4 khâu chụp đã nằm trong ứng dụng CrabShare, nên biện pháp này áp dụng được dưới dạng chụp trực tiếp có giờ máy chủ, vị trí, số hộp trong khung hình và yêu cầu chụp ngẫu nhiên; ảnh đến qua API nhận dữ liệu thì không có lớp chặn này.
Nhược: ngay cả khi áp dụng được, một thiết bị đã can thiệp hệ điều hành vẫn có thể vượt qua lớp chặn phía ứng dụng.
Phương án C — Huấn luyện một mô hình phân loại ảnh thật hay ảnh tái sử dụng
Xây một mô hình học sâu nhận đầu vào là một ảnh và trả về xác suất ảnh đó là bằng chứng gian lận.
Ưu: nghe có vẻ là ứng dụng AI rõ ràng nhất, dễ trình bày.
Nhược: bài toán được đặt sai. Tái sử dụng không phải là thuộc tính của một tấm ảnh mà là quan hệ giữa tấm ảnh đó với những tấm đã nộp trước. Một ảnh tái sử dụng, xét riêng lẻ, là một ảnh hoàn toàn thật.
Nhược: cần tập dữ liệu có nhãn mà dự án không có và không tạo ra được.
Nhược: chi phí huấn luyện và thời gian vượt quá khuôn khổ một kỳ.
Phương án D — So khớp bằng hash tri giác và embedding có sẵn
Biểu diễn mỗi ảnh thành một mã ngắn, lưu lại, và so ảnh mới với toàn bộ ảnh đã nộp. Hash tri giác bắt trường hợp cùng một tấm ảnh bị cắt, xoay, đổi sáng hay nén lại; embedding từ một mô hình đã huấn luyện sẵn bắt trường hợp khác tấm nhưng cùng một buổi chụp. Không huấn luyện gì cả.
Ưu: đặt đúng bản chất bài toán — so khớp, không phải phân loại. Không cần dữ liệu huấn luyện.
Ưu: chi phí tính toán rất nhỏ, cho phép quét toàn bộ kho ảnh chứ không chỉ trong một lô, nên bắt được tái sử dụng chéo lô.
Ưu: đo được. Có thể tự sinh tập thử và báo cáo độ chính xác, tạo ra phần thực nghiệm cho đồ án.
Nhược: sinh ra dương tính giả khi ảnh thật trong cùng một lô vốn đã giống nhau, nên không được dùng để tự động từ chối.
Nhược: không phát hiện được ảnh mới chụp ở một trại khác. Đây là giới hạn không thể vượt bằng kỹ thuật so ảnh.
Phương án E — Dựa vào chỉ số sinh trắc do AI của đối tác trả về
Đối tác trả về số đo của cua đọc từ ảnh. Nếu ảnh bị dùng lại thì số đo trả về giống hệt một cách máy móc; nếu nuôi thật thì kích thước phải tăng theo thời gian.
Ưu: gần như không có dương tính giả, vì hai lần đo cua thật không bao giờ ra con số trùng khít.
Ưu: không tốn gì để xây, vì số đo đã có sẵn trong phản hồi API.
Ưu: gắn với sinh học của con cua chứ không gắn với điểm ảnh, nên khó lách hơn.
Nhược: lượng thông tin thấp. Một người gian lận biết cơ chế có thể chụp ảnh mới của đàn cua khác để có số đo khác.
Nhược: phụ thuộc hoàn toàn vào việc đối tác đồng ý trả về trường dữ liệu này.
Nhược: theo phiếu v1.4 không còn đối tác AI, và nhận diện kích cỡ, cua lột, cua chết nằm ngoài phạm vi, nên phương án này không còn áp dụng được.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Thủ công | B. Mã thách thức | C. Huấn luyện mô hình | D. So khớp hash | E. Chỉ số sinh trắc
Áp dụng được với kiến trúc hiện tại | 30% | 5 | 1 | 3 | 5 | 4
Bắt được tái sử dụng chéo lô | 25% | 1 | 4 | 2 | 5 | 3
Không cần dữ liệu huấn luyện | 15% | 5 | 5 | 1 | 5 | 5
Ít chặn nhầm người trung thực | 15% | 4 | 5 | 2 | 2 | 5
Khả thi trong một kỳ | 10% | 5 | 3 | 1 | 5 | 5
Tạo ra kết quả đo được cho đồ án | 5% | 1 | 2 | 4 | 5 | 3
Điểm có trọng số | 100% | 3,65 | 3,20 | 2,15 | 4,55 | 4,10
Không phương án nào đủ một mình. Phương án D mạnh nhất ở việc bắt tái sử dụng nhưng yếu nhất ở việc không chặn nhầm; phương án E ngược lại. Đây là trường hợp mà lời giải đúng là kết hợp chứ không phải chọn một. Lưu ý cập nhật theo phiếu v1.4: bảng điểm trên chấm theo kiến trúc cũ, khi khâu chụp thuộc đối tác AI. Nay khâu chụp nằm trong ứng dụng nên phương án B áp dụng được và được đưa vào lời giải ở mục 5, còn phương án E không còn áp dụng; điểm số được giữ nguyên để lưu vết lập luận.
5. Phương án được chọn và lý do
Quyết định Kết hợp bốn lớp theo vai trò khác nhau. Lớp thu là phương án B dưới dạng phiếu v1.4 quy định: ảnh chụp trực tiếp trong ứng dụng, có giờ máy chủ, vị trí và số hộp nhìn thấy trong ảnh, cùng yêu cầu chụp ngẫu nhiên. Phương án D là tín hiệu chính: băm SHA-256 nguyên file và hash tri giác, quét ba vòng với phạm vi khác nhau. Tín hiệu phụ cộng vào điểm rủi ro là kết quả của mô-đun nhận diện cua của nhóm, vốn chỉ kiểm tra trong hộp có cua hay không, thay cho phương án E. Phương án A là lớp cuối: hồ sơ vượt ngưỡng được chuyển cho Người thẩm định bằng chứng; hệ thống và kết quả nhận diện không bao giờ tự động loại bằng chứng.
Lý do kết hợp thay vì chọn một nằm ở chỗ hai loại sai khác nhau có chi phí khác nhau. Bỏ lọt một bộ bằng chứng giả làm mất tiền của nhà đầu tư. Chặn nhầm một người nuôi trung thực làm dừng dòng tiền của một lô đang nuôi thật, và hậu quả của nó là đàn cua đói. Vì chi phí của việc chặn nhầm cao như vậy, hệ thống được thiết kế để gắn cờ chứ không để từ chối.
Điều không thể giải quyết, nói rõ từ đầu
Không biện pháp nào trong nhóm này phát hiện được người chụp ảnh mới của một đàn cua khác. Đó không phải là hạn chế của cách làm đã chọn mà là giới hạn của mọi cách so ảnh. Phần rủi ro đó được đẩy sang các chỗ khác: số hộp phải nhìn thấy trong khung hình và vị trí chụp do ứng dụng ghi, để bằng chứng gắn với đúng hộp của đúng lô; yêu cầu chụp ngẫu nhiên; thù lao của người nuôi giảm theo bậc khi tỷ lệ sống thấp (TL-15) và điểm uy tín; và điều khoản trong hợp đồng hai bên. Mục tiêu đúng của thiết kế này là làm cho gian lận tốn công hơn nuôi thật và để lại dấu vết kiểm chứng được, không phải làm cho gian lận trở nên bất khả thi.
6. Thiết kế chi tiết
6.1 Ba vòng so khớp
Mỗi vòng có một phạm vi và một mục tiêu riêng. Điểm đáng chú ý là vòng có phạm vi rộng nhất lại là vòng rẻ nhất về tính toán, nên không có lý do gì để thu hẹp nó.
Vòng | Phạm vi so sánh | Kỹ thuật | Bắt được gì
Vòng 1 | Toàn bộ ảnh đã nộp trong hệ thống, mọi lô, mọi người nuôi, mọi thời điểm | Mã băm SHA-256 nguyên file, sau đó hash tri giác 64 bit; so bằng khoảng cách Hamming | Nộp lại đúng file cũ; nộp lại ảnh đã cắt, xoay, đổi sáng hoặc nén lại; dùng chung kho ảnh giữa các lô và giữa các người nuôi
Vòng 2 | Ảnh của chính người nuôi đó trong 12 tháng gần nhất | Vector đặc trưng từ một mô hình thị giác đã huấn luyện sẵn; so bằng độ tương đồng cosin | Chụp nhiều tấm trong một buổi rồi rải ra nhiều mốc hoặc nhiều lô — các tấm khác nhau nhưng cùng một cảnh
Vòng 3 | Các bộ bằng chứng của chính lô đó theo trục thời gian | So mức độ thay đổi hình ảnh giữa các mốc với các sự kiện hộp đã ghi (thả giống, cho ăn, chết, thả bù) | Bộ bằng chứng không thể hiện thay đổi nào tương ứng với thời gian đã trôi qua
6.2 Vì sao quét toàn bộ kho không gây quá tải
Hash tri giác là một số nguyên 64 bit. So hai ảnh là phép XOR hai số rồi đếm số bit khác nhau, tức một lệnh của bộ xử lý. Với ba mươi nghìn ảnh, toàn bộ kho hash chiếm khoảng 240 kilobyte và một lần quét mất vài mili giây. Ngay cả ở quy mô một triệu ảnh, kho hash cũng chỉ 8 megabyte và một lần quét tuyến tính mất vài chục mili giây. Việc này lại chạy nền sau khi nhận ảnh chứ không chặn người dùng đứng chờ, nên ngân sách thời gian còn rộng hơn nữa.
Vòng 2 nặng hơn vì vector đặc trưng dài hơn nhiều, nhưng phạm vi của nó lại hẹp: một người nuôi có một trăm lô, mỗi lô ba mươi ảnh là ba nghìn vector. Quét tuyến tính trong phạm vi đó mất dưới mười mili giây. Kết luận là ở quy mô của dự án không cần chia nhỏ theo lô, không cần đánh chỉ mục xấp xỉ và không cần cơ sở dữ liệu vector chuyên dụng.
6.3 Nghịch lý có ích: trùng chéo lô dễ kết luận hơn trùng trong lô
Trong cùng một lô, hai tấm ảnh chụp cùng một bể cách nhau ba ngày giống nhau là chuyện bình thường, nên độ tương đồng cao chỉ là một nghi ngờ mang tính xác suất. Nhưng cùng một tấm ảnh xuất hiện ở hai lô khác nhau thì không có cách giải thích lương thiện nào; đó là một mâu thuẫn cứng chứ không phải một nghi ngờ. Kịch bản gian lận đáng lo nhất lại chính là kịch bản dễ kết luận nhất, và đó là lý do vòng 1 được đặt ở phạm vi toàn hệ thống.
6.4 Dữ liệu lưu trữ
Mỗi ảnh nhận về sinh ra một bản ghi gồm mã ảnh, mã lô, số hộp, mã người nuôi, mã mốc, nguồn ảnh (ứng dụng hay API nhận dữ liệu), mã băm SHA-256 nguyên file, hash tri giác, vector đặc trưng, giờ máy chủ, vị trí chụp và kết quả nhận diện có cua hay không. Hash được tính ngay tại thời điểm nhận, trong cùng giao dịch ghi ảnh, nên không bao giờ phát sinh việc phải tính bù cho dữ liệu cũ.
6.5 Trường dữ liệu bắt buộc của mỗi bằng chứng
Theo phiếu v1.4 không còn đối tác AI: ảnh đến từ ứng dụng CrabShare hoặc qua API nhận dữ liệu của chính nền tảng, với tool giả lập thiết bị và camera thay cho phần cứng. Bốn trường dưới đây là tối thiểu cho mọi bằng chứng, dù đến từ nguồn nào.
Trường | Vai trò | Nếu không có thì mất gì
Mã phiên bằng chứng do CrabShare phát trước khi chụp | Neo mốc thời gian. Ảnh phải nộp trong cửa sổ hiệu lực của mã; mỗi yêu cầu chụp ngẫu nhiên cũng phát một mã như vậy. | Mất khả năng khẳng định bộ ảnh thuộc về một phiên do hệ thống khởi tạo; việc rải ảnh cũ không để lại dấu vết.
Giờ máy chủ và thời điểm chụp, tách biệt với thời điểm gửi | Cho phép đối chiếu độ lệch giữa lúc chụp và lúc nộp. | Mất một tín hiệu rẻ; ảnh chụp từ tuần trước nộp hôm nay trông giống ảnh mới.
Định danh thiết bị chụp | Phát hiện bộ bằng chứng của nhiều lô cùng đến từ một thiết bị trong khoảng thời gian không hợp lý. | Mất khả năng phát hiện một người chụp hộ cho nhiều lô.
Số hộp nhìn thấy trong khung hình | Gắn bằng chứng với đúng hộp của đúng lô, thay vì chỉ gắn với một cảnh nuôi cua nào đó. | Mất lớp phòng vệ duy nhất trước kịch bản chụp ảnh mới ở trại khác.
6.6 Điểm rủi ro và luồng xử lý
Ba vòng so khớp và các tín hiệu phụ được cộng lại thành một điểm rủi ro cho mỗi bộ bằng chứng, không phải cho mỗi ảnh. Điểm này chỉ có ba mức hành động: dưới ngưỡng thứ nhất thì mốc mở bình thường; giữa hai ngưỡng thì mốc vẫn mở nhưng bộ bằng chứng được đánh dấu ở cấp lô, còn ảnh chi tiết chỉ hiện cho nhà đầu tư có hàng hộp chứa các hộp đó; trên ngưỡng thứ hai thì mốc tạm dừng, hồ sơ chuyển cho Người thẩm định bằng chứng và đi vào luồng giải trình đã mô tả ở TL-03 mục 6.4.
Không có mức nào là tự động từ chối. Lý do đã nêu ở mục 5: chi phí của việc chặn nhầm một lô đang nuôi thật cao hơn chi phí của việc để một hồ sơ đáng ngờ đi qua thêm một vòng xem xét của con người.
6.7 Ai xem hồ sơ bị gắn cờ
Người xem là Người thẩm định bằng chứng (Evidence Reviewer), một quyền riêng gắn cho tài khoản quản trị viên được chỉ định và tách khỏi quyền quản trị chung, quyền hạn định ở mục 6.3 và 6.4 của TL-01: chỉ xem được bằng chứng của lô đang gắn cờ, không xem hồ sơ định danh, không nhìn thấy số tiền của lô, không sửa dữ liệu, và chỉ ghi được một trong ba kết luận là đạt, không đạt, hoặc cần bổ sung. Cùng một vai trò này cũng xét bản giải trình ở TL-03 mục 6.4.2.
Về lo ngại rằng thêm vai trò sẽ làm hệ thống phình ra, con số cụ thể như sau. Một trăm lô mỗi tháng, ba mốc mỗi lô là ba trăm bộ bằng chứng; ngưỡng gắn cờ đặt quanh năm phần trăm thì còn khoảng mười lăm bộ phải xem bằng mắt, mỗi bộ vài phút, tổng khoảng một giờ mỗi tháng. Công việc song song hoàn toàn nên thêm người là thêm năng lực tuyến tính, không phát sinh phối hợp.
Hai điều kiện để giữ cho nó không phình: không tạo màn hình riêng mà chỉ thêm một bộ lọc hồ sơ gắn cờ vào trang quản trị đã có; và hồ sơ được phân công tự động theo hàng đợi, người xét không tự chọn lô, không xét lô mình có góp vốn và không xét lô của người nuôi mà mình có quan hệ. Hồ sơ ở mức nghiêm trọng nhất thì hai người xét độc lập, lệch kết luận thì leo thang.
Điều này cũng trả lời câu hỏi vì sao không bỏ hẳn người xem. Bỏ đi thì chỉ còn hai lựa chọn: tự động từ chối theo ngưỡng, sẽ cắt vốn nhầm một lô đang nuôi thật và hậu quả là đàn cua đói; hoặc gắn cờ rồi vẫn cho qua, khi đó cả cơ chế chỉ còn là trang trí.
6.8 Điều khoản bắt buộc trong hợp đồng hai bên
Phần rủi ro mà kỹ thuật không xử lý được — người nuôi chụp ảnh mới của một đàn cua khác — không có chỗ nào khác để đặt ngoài hợp đồng. Mẫu hợp đồng vì vậy không được phát hành nếu thiếu bốn nội dung dưới đây, và hệ thống kiểm tra sự hiện diện của chúng khi duyệt phiên bản mẫu.
Nghĩa vụ nộp bằng chứng trung thực: người nuôi cam kết mọi hình ảnh và số liệu nộp lên là của đúng lô, đúng thời điểm, chưa từng được nộp cho bất kỳ lô nào khác.
Nghĩa vụ hợp tác kiểm chứng: khi hồ sơ bị gắn cờ, người nuôi có nghĩa vụ giải trình theo biểu mẫu trong thời hạn quy định và nộp bằng chứng bổ sung nếu được yêu cầu.
Chế tài khi phát hiện tái sử dụng bằng chứng: đình chỉ giải ngân phần còn lại, kích hoạt thanh lý sớm, trừ điểm uy tín và ghi nhận vĩnh viễn vào hồ sơ uy tín. Không có tiền ký quỹ để trừ: phiếu v1.4 không có khoản ký quỹ của người nuôi và nền tảng không giữ tiền.
Thừa nhận giới hạn của cơ chế: hai bên xác nhận rằng cơ chế kiểm chứng của nền tảng chỉ phát hiện việc tái sử dụng bằng chứng, không bảo đảm bằng chứng phản ánh đúng đàn cua của lô, và phần rủi ro còn lại do hai bên tự chịu theo hợp đồng.
7. Đo lường và kế hoạch thực nghiệm
Phần này vừa là cách đo chất lượng khi vận hành, vừa là phần đóng góp thực nghiệm của đồ án. Điểm thuận lợi là tập thử có thể tự sinh, không cần dữ liệu gian lận thật.
7.1 Cách dựng tập thử
Lấy một tập ảnh gốc chụp tại trại, chia theo lô và theo mốc.
Sinh các biến thể của một phần ảnh gốc: cắt, xoay, lật, đổi độ sáng và tương phản, nén lại ở nhiều mức chất lượng, đổi kích thước, chụp lại màn hình.
Trộn các biến thể đó vào luồng nộp như thể là bằng chứng mới, và ghi lại nhãn đúng để đối chiếu.
Tạo thêm kịch bản chéo lô: gán ảnh của lô A làm bằng chứng của lô B.
Chạy ba vòng so khớp và đo kết quả ở nhiều ngưỡng khác nhau.
7.2 Chỉ số
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ phát hiện ảnh tái sử dụng | Số biến thể bị gắn cờ chia tổng số biến thể đã trộn vào | Trên 90% ở vòng 1
Tỷ lệ báo nhầm | Số bộ bằng chứng thật bị gắn cờ chia tổng số bộ thật | Dưới 5%
Tỷ lệ phát hiện chéo lô | Số trường hợp ảnh của lô A dùng cho lô B bị phát hiện | Trên 95%
Thời gian xử lý mỗi ảnh | Trung bình thời gian từ khi nhận ảnh tới khi có điểm rủi ro | Dưới 2 giây
Tỷ lệ hồ sơ gắn cờ được người xem xác nhận là gian lận | Số hồ sơ gắn cờ bị kết luận gian lận chia tổng hồ sơ gắn cờ | Theo dõi; quá thấp nghĩa là ngưỡng đang đặt quá nhạy
Độ chính xác của mô-đun nhận diện cua | Precision và recall trên tập kiểm tra tách riêng (phiếu v1.4) | Precision ≥ 0,85 và recall ≥ 0,80; chưa đạt thì kết quả chỉ dùng như tín hiệu yếu
8. Điều không được làm
Không tự động từ chối bằng chứng chỉ dựa trên một ngưỡng tương đồng. Ảnh thật của cùng một bể vốn đã giống nhau, nên ngưỡng tự động sẽ chặn nhầm người nuôi trung thực và hậu quả là một lô đang sống bị cắt vốn.
Không dùng điểm rủi ro để xếp hạng hay chấm điểm người nuôi công khai. Khi một con số được dùng để đánh giá con người, dữ liệu đầu vào bắt đầu bị bóp méo và cả cơ chế theo dõi mất giá trị. Điểm rủi ro chỉ dùng để mở hoặc khoá mốc của chính lô đó.
Không đưa hình ảnh và dữ liệu của người nuôi vào các công cụ trí tuệ nhân tạo công cộng để nhờ đánh giá. Mọi xử lý phải diễn ra trong hệ thống, kể cả mô-đun nhận diện cua.
Không coi việc một bộ bằng chứng đi qua được ba vòng là bằng chứng rằng lô đang được nuôi thật. Nó chỉ có nghĩa là không phát hiện dấu hiệu tái sử dụng, và hai điều đó khác nhau.
Không xoá hash và vector của ảnh cũ để tiết kiệm dung lượng. Toàn bộ giá trị của cơ chế nằm ở kho lịch sử; kho càng dài thì khả năng phát hiện càng cao, và dung lượng thì không đáng kể.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Bốn trường ở mục 6.5 mới được đặc tả cho ảnh chụp trong ứng dụng; với dữ liệu đến qua API nhận dữ liệu, chúng chưa được kiểm chứng trên tool giả lập thiết bị và camera.
Các ngưỡng gắn cờ chưa được xác định; chúng phải đến từ thực nghiệm ở mục 7 chứ không thể đặt trước.
Chưa đánh giá được ảnh hưởng của điều kiện chụp thực tế — thiếu sáng, hơi nước trên ống kính, góc chụp rất hẹp — lên độ ổn định của hash tri giác.
Cơ chế này không phát hiện được ảnh mới chụp tại một trại khác, và không có kế hoạch kỹ thuật nào để vượt qua giới hạn đó. Phần rủi ro này được đẩy sang số hộp trong khung hình, vị trí chụp, yêu cầu chụp ngẫu nhiên, thù lao giảm theo bậc khi tỷ lệ sống thấp, điểm uy tín và điều khoản hợp đồng ở mục 6.8.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Vai trò người xem hồ sơ gắn cờ và bộ điều khoản hợp đồng về bằng chứng nay đã chốt trong mục 6.7 và 6.8. Phần còn lại cần dữ liệu hoặc thoả thuận từ bên ngoài nhóm.
Xác nhận với trại đã phỏng vấn những trường ở mục 6.5 mà hệ thống của trại gửi được qua API nhận dữ liệu chung; trong lúc chờ, chạy thử bằng tool giả lập thiết bị và camera, ưu tiên trường mã phiên bằng chứng và số hộp.
Thu thập một tập ảnh gốc tại trại đủ lớn để dựng tập thử theo mục 7.1.
Chạy thực nghiệm để xác định hai ngưỡng gắn cờ, báo cáo kết quả dưới dạng bảng độ chính xác theo từng ngưỡng.
Đưa bốn điều khoản ở mục 6.8 vào mẫu hợp đồng và rà soát cùng toàn bộ mẫu.
