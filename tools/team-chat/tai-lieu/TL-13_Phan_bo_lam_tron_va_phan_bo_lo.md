# TL-13_Phan_bo_lam_tron_va_phan_bo_lo

TL-13
Phân bổ, làm tròn và phân bổ lỗ
Chia Revenue Pool cho từng nhà đầu tư sao cho tổng luôn khớp đúng đến đồng, kể cả khi lô lỗ
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Quyết toán tài chính: phân bổ Revenue Pool, làm tròn, và phân bổ lỗ
Trạng thái | Đã chốt — làm căn cứ cho TL-12, TL-14
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – sửa tổng bảng điểm và nêu tiêu chí phân định giữa các phương án hoà theo phiếu
1. Vấn đề cần giải quyết
Mỗi khi một Batch kết thúc chu kỳ nuôi, hệ thống phải chia một khoản tiền duy nhất — Revenue Pool — cho nhiều nhà đầu tư có tỷ lệ góp vốn khác nhau. Đây là bài toán số học tưởng chừng đơn giản: lấy số tiền nhân với tỷ lệ. Nhưng trong thực tế vận hành, nó sinh ra ba loại vấn đề mà nếu không xử lý dứt khoát sẽ trở thành tranh chấp.
Thứ nhất là vấn đề làm tròn. Khi Revenue Pool là 47.832.000 đồng và một nhà đầu tư góp 12,345% tổng vốn, phép nhân cho ra 5.904.830,04 đồng. Không ai nhận được 0,04 đồng. Nếu mỗi khoản chia đều bị làm tròn xuống, tổng các khoản chia sẽ nhỏ hơn Pool, và phần chênh lệch biến mất khỏi hệ thống mà không ai chịu trách nhiệm. Nếu làm tròn lên, tổng vượt Pool và nền tảng phải bù tiền từ đâu đó.
Thứ hai là vấn đề thẩm quyền của con số. Nhà đầu tư nhìn thấy trên giao diện dòng chữ “Bạn sở hữu 4,08% lô này”. Khi bảng quyết toán hiện ra với số tiền 1.952.400 đồng, họ tự nhân 4,08% với Pool và ra 1.951.987,2 đồng. Chênh lệch 413 đồng. Câu hỏi “tại sao các anh trả tôi ít hơn 413 đồng?” không phải là gian lận — đó là hệ quả của việc hiển thị một con số đã làm tròn như thể nó là con số có thẩm quyền.
Thứ ba là vấn đề phân bổ lỗ. Khi doanh thu thực thu của Lô thấp hơn Standard Cost đã khoá, Revenue Pool âm. Cần một quy tắc rõ ràng: ai chịu lỗ, chịu bao nhiêu, và giới hạn trách nhiệm của mỗi người ở đâu. Nếu không có quy tắc, mỗi lần lỗ là một cuộc thương lượng lại từ đầu.
Câu hỏi mà tài liệu này phải trả lời được trong một câu
Điểm mấu chốt Làm thế nào để phân bổ Revenue Pool — dương hoặc âm — cho từng nhà đầu tư sao cho tổng các khoản chia khớp chính xác tuyệt đối với Pool, kết quả tất định và tái lập được, và con số hiển thị trên giao diện không bao giờ mâu thuẫn với con số trên bảng quyết toán?
2. Ràng buộc chi phối lựa chọn
Năm ràng buộc dưới đây không phải là lựa chọn thiết kế mà là điều kiện bên ngoài ép lên bài toán phân bổ. Chúng loại bỏ phần lớn các phương án trước khi bàn tới thuật toán cụ thể.
Ràng buộc | Nội dung | Hệ quả đối với thiết kế
Đơn vị tiền tệ nhỏ nhất là đồng | Khoản chia cho mỗi nhà đầu tư phải là số nguyên đồng. Không có đơn vị nhỏ hơn đồng trong hệ thống ngân hàng Việt Nam. | Thuật toán phải xử lý phần dư dưới một đồng mà không làm mất hoặc thừa tiền.
Tổng các khoản chia phải khớp Pool | Khoản tiền trong tài khoản chuyên dùng là một con số xác định. Nếu tổng các khoản chia không khớp, hệ thống hoặc để lại tiền không ai nhận, hoặc phải bù từ nguồn khác. | Thuật toán phải phân bổ toàn bộ Pool, không để lại phần dư nào không được gán cho ai.
Tính tất định và tái lập được | Cùng một bộ dữ liệu đầu vào phải luôn cho ra cùng một kết quả phân bổ, bất kể thứ tự xử lý các nhà đầu tư trong danh sách. | Thuật toán không được phụ thuộc vào thứ tự duyệt. Mọi yếu tố quyết định kết quả phải nằm trong dữ liệu đầu vào.
Hiển thị tỷ lệ phần trăm không được là căn cứ tính toán | Phần trăm sở hữu hiển thị cho nhà đầu tư là số làm tròn để đọc. Con số dùng để tính toán phải là số tiền đã góp trên tổng vốn. | Cần tách biệt rõ giữa con số hiển thị (làm tròn) và con số có thẩm quyền (chính xác).
Phân bổ lỗ có trần | Khi Revenue Pool âm, nhà đầu tư không được yêu cầu góp thêm vốn để bù lỗ. Trần lỗ là số tiền họ đã góp. | Thuật toán phân bổ lỗ phải kẹp từng khoản lỗ vào khoảng [0, vốn đã góp], đồng thời vẫn khớp tổng lỗ với Pool âm.
3. Các phương án đã cân nhắc
Bốn phương án dưới đây đã được xem xét. Mỗi phương án đều có tiền lệ trong phân bổ đại diện hoặc trong kế toán doanh nghiệp. Chúng được trình bày đầy đủ kèm nhược điểm để cho thấy quyết định cuối cùng là kết quả của việc loại trừ có lý do.
Phương án A — Chia theo phần trăm làm tròn
Tính tỷ lệ phần trăm sở hữu của từng nhà đầu tư, làm tròn đến hai chữ số thập phân, rồi nhân với Revenue Pool để ra số tiền mỗi người nhận. Đây là cách trực quan nhất và khớp với con số hiển thị trên giao diện.
Ưu: Đơn giản, dễ hiểu, nhà đầu tư có thể tự kiểm tra bằng máy tính cá nhân.
Ưu: Con số hiển thị trên giao diện khớp với con số dùng để tính toán.
Nhược: Tổng các khoản chia không khớp Pool. Sai số tích lũy từ mỗi lần nhân có thể lên tới vài trăm nghìn đồng trên một Pool vài trăm triệu, tùy số lượng nhà đầu tư và phân bố phần lẻ.
Nhược: Kết quả phụ thuộc vào việc làm tròn phần trăm ở bước trung gian. Hai cách làm tròn khác nhau cho ra hai kết quả khác nhau trên cùng dữ liệu gốc, vi phạm yêu cầu tất định.
Nhược: Không xử lý được trường hợp tổng phần trăm sau làm tròn khác 100%. Phải thêm một bước điều chỉnh tùy ý, và bước đó lại mở ra câu hỏi điều chỉnh ai.
Phương án B — Chia theo số tiền, làm tròn xuống, phần dư để lại
Tính chính xác số tiền mỗi nhà đầu tư được hưởng, làm tròn xuống đến đồng, cộng tất cả các khoản đã làm tròn, và phần dư so với Pool được giữ lại trong một quỹ dự phòng hoặc chuyển sang Batch sau. Đây là cách xử lý phổ biến trong kế toán khi phần lẻ không đáng kể.
Ưu: Đơn giản, mỗi khoản chia là một số nguyên đồng, không có tranh chấp về phần lẻ.
Ưu: Không bao giờ vượt Pool, nên nền tảng không phải bù tiền.
Nhược: Phần dư không thuộc về ai. Nhà đầu tư có tỷ lệ lớn thường là người mất phần dư, vì phần lẻ của họ lớn hơn về giá trị tuyệt đối.
Nhược: Không có cơ sở pháp lý để giữ phần dư lại. Trong quan hệ dân sự, tiền của nhà đầu tư phải về tay nhà đầu tư hoặc phải có thoả thuận rõ ràng về việc giữ lại.
Nhược: Quỹ dự phòng tích lũy theo thời gian tạo ra một khoản tiền không có chủ, và việc quản lý khoản tiền đó lại đặt ra câu hỏi về vai trò của nền tảng — đúng loại câu hỏi mà TL-01 đã trả lời là nền tảng không giữ tiền.
Phương án C — Thuật toán largest-remainder
Tính số tiền chính xác mỗi nhà đầu tư được hưởng dưới dạng số thực. Gán cho mỗi người phần nguyên (làm tròn xuống) của số tiền đó. Tổng phần nguyên sẽ nhỏ hơn Pool. Phần chênh lệch được phân bổ từng đồng một cho những người có phần thập phân lớn nhất, theo thứ tự giảm dần, cho đến khi tổng khớp Pool. Đây là thuật toán Hamilton, còn gọi là Hare-Niemeyer hoặc Vinton, được dùng trong phân bổ ghế đại diện tỷ lệ ở nhiều quốc gia.
Ưu: Tổng các khoản chia khớp Pool chính xác đến từng đồng. Không thừa, không thiếu.
Ưu: Kết quả tất định và tái lập được. Cùng dữ liệu đầu vào luôn cho cùng kết quả, vì thứ tự ưu tiên được xác định bởi phần thập phân chứ không bởi thứ tự duyệt.
Ưu: Không thiên vị nhà đầu tư lớn hay nhỏ. Phần thập phân quyết định ai được thêm một đồng không tương quan với quy mô vốn góp.
Nhược: Thuật toán khó giải thích cho nhà đầu tư không có nền tảng kỹ thuật. Cần một trang giải thích kèm ví dụ số cụ thể trong tài liệu công khai.
Nhược: Trong một số cấu hình dân số và số ghế cụ thể, thuật toán Hamilton có thể mắc nghịch lý Alabama — tăng tổng số ghế lại làm giảm số ghế của một bang. Nghịch lý này có xác suất xảy ra thấp và không ảnh hưởng đến tính đúng đắn của tổng, nhưng cần được biết đến và ghi nhận trong tài liệu.
Nhược: Phải xử lý trường hợp nhiều nhà đầu tư có cùng phần thập phân. Cần một quy tắc phụ để phá thế đồng hạng, và quy tắc đó phải cũng tất định.
Phương án D — Thuật toán Hamilton có ưu tiên nhà đầu tư nhỏ
Đây là biến thể của phương án C, nhưng khi phân bổ phần dư, ưu tiên nhà đầu tư có vốn góp nhỏ hơn thay vì ưu tiên phần thập phân lớn nhất. Mục đích là bảo vệ nhà đầu tư nhỏ khỏi việc mất phần lẻ tích lũy qua nhiều Batch.
Ưu: Có lợi cho nhà đầu tư nhỏ, phù hợp với định hướng dân chủ hoá đầu tư.
Ưu: Tổng vẫn khớp Pool nếu quy tắc phá thế đồng hạng được thiết kế đúng.
Nhược: Vi phạm nguyên tắc tỷ lệ thuận. Một nhà đầu tư nhỏ có thể nhận thêm đồng trong khi một nhà đầu tư lớn có phần thập phân lớn hơn không nhận được gì. Điều này tạo ra sự bất công có hệ thống theo hướng ngược lại.
Nhược: Khó giải thích hơn phương án C. Nhà đầu tư lớn sẽ hỏi tại sao phần thập phân của họ lớn hơn mà không được thêm đồng nào.
Nhược: Không giải quyết được vấn đề gốc. Phần dư dưới một đồng là không đáng kể về giá trị. Việc thiết kế một quy tắc ưu tiên riêng cho nhà đầu tư nhỏ để giải quyết một vấn đề trị giá vài nghìn đồng là sự phức tạp hoá không tương xứng.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí dưới đây được đặt ra trước khi chấm, áp dụng như nhau cho cả bốn phương án. Thang điểm từ 1 đến 5, điểm cao là tốt. Trọng số phản ánh thứ tự ưu tiên: tiêu chí khớp tổng và tất định có trọng số cao nhất vì chúng là điều kiện để bảng quyết toán có hiệu lực.
Tiêu chí | Trọng số | A. Phần trăm làm tròn | B. Làm tròn xuống, dư để lại | C. Largest-remainder | D. Hamilton ưu tiên nhỏ
Khớp tổng Pool chính xác | 30% | 1 | 2 | 5 | 4
Tất định và tái lập được | 25% | 1 | 3 | 4 | 4
Công bằng theo tỷ lệ vốn góp | 20% | 3 | 5 | 2 | 2
Khả năng giải thích cho nhà đầu tư | 15% | 5 | 4 | 3 | 3
Chi phí triển khai | 10% | 5 | 5 | 1 | 4
Điểm có trọng số | 100% | 2,40 | 3,45 | 3,45 | 3,45
Tính lại từ điểm thành phần, B, C và D hoà ở 3,45 và A thấp nhất với 2,40; con số 4,35 ghi trước đây cho C sai và đã sửa, điểm thành phần giữ nguyên. Tiêu chí phân định giữa ba phương án hoà là ràng buộc bắt buộc của phiếu v1.4: chia theo tỷ lệ vốn, làm tròn phần dư lớn nhất (mục 3.2 b), và bất biến bảo toàn Pool (mục 3.3 b, O1). Phương án B để lại phần dư nên trái bảo toàn Pool; phương án D ưu tiên nhà đầu tư nhỏ thay vì phần dư lớn nhất nên trái cách làm tròn của phiếu; chỉ C khớp cả hai. Về từng phương án: B đạt điểm cao ở tiêu chí giải thích và chi phí triển khai, nhưng thất bại nặng ở tiêu chí khớp tổng — tiêu chí có trọng số cao nhất. Phần dư không thuộc về ai, và trong một hệ thống mà mọi khoản tiền đều phải có chủ, điều đó là không thể chấp nhận. Phương án D sửa được vấn đề khớp tổng của phương án B nhưng làm hỏng tính công bằng theo tỷ lệ, đồng thời thêm phức tạp mà không giải quyết vấn đề gốc. Phương án A là phương án trực quan nhất nhưng không đáp ứng được hai tiêu chí quan trọng nhất. Phương án C dẫn đầu ở tiêu chí khớp tổng Pool, đồng dẫn đầu ở tiêu chí tất định, và có điểm thấp nhất ở chi phí triển khai; nó được chọn vì là phương án duy nhất khớp ràng buộc của phiếu, không phải vì không có điểm yếu.
5. Phương án được chọn và lý do
Quyết định
Chọn phương án C. Khi Revenue Pool dương, thù lao Operator được trích trước theo TL-15; phần còn lại được phân bổ cho từng nhà đầu tư bằng thuật toán largest-remainder. Tổng các khoản chia cộng thù lao khớp chính xác tuyệt đối với Pool, không thừa không thiếu một đồng. Cùng một bộ dữ liệu đầu vào luôn cho ra cùng một kết quả phân bổ, không phụ thuộc thứ tự xử lý. Khi Revenue Pool âm, khoản lỗ cũng được phân bổ theo tỷ lệ vốn bằng đúng thuật toán này, với trần lỗ của mỗi nhà đầu tư đúng bằng số tiền họ đã góp; phần lỗ vượt quá vốn của nhà đầu tư do Operator chịu ngoài công thức, nền tảng không chịu phần nào (phiếu v1.4).
Lý do
Vì B, C và D hoà điểm, lý do chọn là ràng buộc của phiếu v1.4 nêu ở mục 4 (chia theo tỷ lệ vốn, làm tròn phần dư lớn nhất), không phải điểm số. C cũng là phương án duy nhất thoả đồng thời ba điều kiện cứng: tổng khớp Pool đến từng đồng, kết quả tất định trên cùng dữ liệu, và không thiên vị quy mô vốn góp. Ba phương án còn lại đều hỏng ít nhất một trong ba điều kiện đó.
Những đánh đổi đã chấp nhận
Chọn largest-remainder nghĩa là chấp nhận ba thứ, và nhóm nêu rõ ở đây thay vì giấu đi.
Thứ nhất, thuật toán khó giải thích cho người dùng cuối. Nhà đầu tư không có nền tảng kỹ thuật sẽ không tự kiểm tra được khoản chia của mình bằng máy tính cá nhân nếu chỉ nhìn vào tỷ lệ phần trăm. Hệ thống phải cung cấp một trang giải thích kèm ví dụ số cụ thể, và bảng quyết toán phải hiển thị cả số tiền chính xác lẫn phần thập phân trước khi phân bổ, để nhà đầu tư tự đối chiếu. Đây là chi phí giao diện và tài liệu, không phải chi phí thuật toán.
Thứ hai, thuật toán Hamilton có thể mắc nghịch lý Alabama trong một số cấu hình dữ liệu cụ thể. Nghịch lý này xảy ra khi tăng tổng số đơn vị được phân bổ lại làm giảm phần của một bên nào đó. Trong bối cảnh CrabShare, “tổng số đơn vị” là số đồng trong Revenue Pool, và “các bên” là nhà đầu tư. Nghịch lý có thể xảy ra về mặt lý thuyết nhưng xác suất thấp, và quan trọng hơn, nó không làm tổng các khoản chia lệch khỏi Pool. Vì điều kiện cứng của hệ thống là tổng khớp chứ không phải tính đơn điệu theo quy mô Pool, nghịch lý này không vi phạm ràng buộc nào. Nhóm ghi nhận nó như một giới hạn đã biết của thuật toán, không phải một lỗi cần sửa.
Thứ ba, khi nhiều nhà đầu tư có cùng phần thập phân, cần một quy tắc phá thế đồng hạng. Nhóm chọn quy tắc: ưu tiên người có số tiền góp lớn hơn; nếu vẫn bằng nhau, ưu tiên người có mã định danh nhỏ hơn theo thứ tự từ điển. Quy tắc này tất định, nhưng nó có nghĩa là trong một trường hợp hiếm, một nhà đầu tư lớn có thể nhận thêm một đồng mà một nhà đầu tư nhỏ không nhận được. Chênh lệch là một đồng, và quy tắc phá thế được công bố công khai trước khi Batch mở góp vốn.
6. Cách làm
6.1 Luồng xử lý phân bổ
Quy trình phân bổ gồm năm bước, chạy hoàn toàn trên dữ liệu đã được đối soát theo BR-54 và BR-41. Không có bước nào phụ thuộc vào thao tác thủ công.
Bước một — xác định Pool và thù lao. Settlement engine tính Revenue Pool theo công thức BR-03 (TL-12 mục 6.1): doanh thu thực thu của Lô (bốn dòng theo phiếu v1.4) trừ Standard Cost đã khoá. Pool có thể dương, bằng không, hoặc âm. Khi Pool dương, trích thù lao Operator = floor(Pool × tỷ lệ thù lao), tỷ lệ 5–10% giảm theo bậc khi tỷ lệ sống dưới ngưỡng (TL-15); phần đem chia cho nhà đầu tư là D = Pool − thù lao. Khi Pool bằng không hoặc âm, thù lao bằng 0 và D = Pool.
Bước hai — xác định danh sách nhà đầu tư và vốn góp. Lấy danh sách tất cả các khoản góp vốn đã được xác nhận vào tài khoản chuyên dùng của Batch, bao gồm cả khoản góp của Operator với vai trò nhà đầu tư thông thường. Vốn góp của mỗi người là số tiền thực nhận, không phải số tiền cam kết.
Bước ba — tính phần chính xác. Với mỗi nhà đầu tư i, tính:
Điểm mấu chốt exact_i = D × (capital_i / total_capital)
trong đó capital_i là vốn góp của nhà đầu tư i, và total_capital là tổng vốn góp của tất cả nhà đầu tư trong Batch.
Bước bốn — phân bổ phần nguyên. Gán cho mỗi nhà đầu tư:
Điểm mấu chốt floor_i = ⌊exact_i⌋
Tính tổng các phần nguyên: sum_floor = Σ floor_i
Phần chênh lệch cần phân bổ thêm: remaining = D − sum_floor
Vì mỗi floor_i đã được làm tròn xuống, remaining là một số nguyên không âm và nhỏ hơn số lượng nhà đầu tư.
Bước năm — phân bổ phần dư. Sắp xếp các nhà đầu tư theo phần thập phân frac_i = exact_i − floor_i, giảm dần. Nếu hai nhà đầu tư có cùng frac_i, áp dụng quy tắc phá thế đồng hạng ở mục 5. Cộng thêm 1 đồng vào khoản chia của remaining nhà đầu tư đứng đầu danh sách. Khoản chia cuối cùng của nhà đầu tư i là:
Điểm mấu chốt share_i = floor_i + 1 nếu i nằm trong nhóm được cộng thêm, ngược lại là floor_i.
Kết quả: Σ share_i = D, nên Σ share_i + thù lao Operator = Pool, chính xác đến từng đồng. Số mỗi nhà đầu tư thực nhận là vốn đã góp cộng share_i. Ví dụ phiếu v1.4: Pool 200.000.000 đ, thù lao 10% là 20.000.000 đ, D = 180.000.000 đ; A góp 15% nhận 15.000.000 + 27.000.000 = 42.000.000 đ, B như A, C góp 70% nhận 70.000.000 + 126.000.000 = 196.000.000 đ.
6.2 Phân bổ lỗ
Khi Pool âm, quy trình giống hệt về mặt thuật toán, nhưng có thêm hai ràng buộc.
Ràng buộc thứ nhất — trần lỗ. Mỗi nhà đầu tư chỉ chịu lỗ tối đa bằng số tiền đã góp, và phần âm chia theo đúng tỷ lệ vốn đã xác nhận. Theo phiếu v1.4, phần âm không thể vượt tổng vốn, vì quyết toán chỉ trừ Standard Cost đã khoá của số hộp thực sự được cấp vốn, khoản này do vốn góp trả trước khi thả giống; vì vậy khi chia theo tỷ lệ, |share_i| không vượt capital_i và không cần phân bổ lại cho ai. Nếu dữ liệu cho phần âm vượt tổng vốn, mỗi nhà đầu tư mất đúng vốn góp, phần vượt được ghi riêng là lỗ không phân bổ và do Operator chịu ngoài công thức; phần vượt đó không bao giờ chia thêm cho nhà đầu tư khác. Ví dụ phiếu v1.4: Pool −30.000.000 đ; A góp 50.000.000 đ chịu −15.000.000 đ và nhận 35.000.000 đ; B góp 30.000.000 đ chịu −9.000.000 đ và nhận 21.000.000 đ; C góp 20.000.000 đ chịu −6.000.000 đ và nhận 14.000.000 đ; tổng nhận 70.000.000 đ, đúng bằng số tiền còn trong tài khoản của lô.
Ràng buộc thứ hai — Operator không nhận thù lao. Khi Pool âm, phần thù lao Operator theo BR-30 (TL-15 mục 6.1) bằng không. Điều này không ảnh hưởng đến thuật toán phân bổ giữa các nhà đầu tư, nhưng phải được ghi nhận trong bảng quyết toán để Operator thấy rõ khoản thù lao bị mất.
6.3 Bảng dữ liệu
Đề xuất cấu trúc dữ liệu, chưa phải lược đồ thật. Lược đồ hiện tại (V001–V017, xem Phụ lục A của tài liệu thiết kế CSDL) lưu kết quả quyết toán ở bảng settlement và settlement_line; bảng settlement_allocation dưới đây là đề xuất, kiểu dữ liệu ghi theo cách chung, chưa theo SQL Server:
Trường | Kiểu | Ý nghĩa
allocation_id | UUID | Khoá chính
batch_id | UUID | Batch được quyết toán
investor_id | UUID | Nhà đầu tư
capital_amount | BIGINT | Vốn đã góp (đồng)
exact_amount | DECIMAL | Số tiền chính xác trước làm tròn
floor_amount | BIGINT | Phần nguyên trước phân bổ dư
fractional_part | DECIMAL | Phần thập phân dùng để sắp xếp
remainder_rank | INT | Thứ hạng ưu tiên phần dư (1 = cao nhất)
allocated_amount | BIGINT | Số tiền cuối cùng được chia
loss_capped | BOOLEAN | Khoản lỗ có chạm trần, tức mất toàn bộ vốn góp, hay không
created_at | TIMESTAMP | Ngày tạo bản ghi
Đề xuất bảng settlement_batch cho thông tin tổng hợp của Batch (lược đồ hiện tại dùng bảng settlement):
Trường | Kiểu | Ý nghĩa
batch_id | UUID | Khoá chính
revenue_pool | BIGINT | Revenue Pool (có thể âm)
survival_rate_pct | DECIMAL | Tỷ lệ sống của Lô, dùng chọn bậc thù lao (bổ sung theo phiếu v1.4)
remuneration_rate_pct | DECIMAL | Tỷ lệ thù lao áp dụng sau khi xét bậc (bổ sung theo phiếu v1.4)
operator_remuneration | BIGINT | Thù lao Operator đã trích khỏi Pool; bằng 0 khi Pool ≤ 0 (bổ sung theo phiếu v1.4)
total_capital | BIGINT | Tổng vốn góp
investor_count | INT | Số nhà đầu tư
remaining_to_allocate | INT | Số đồng cần phân bổ thêm (≥ 0)
allocation_method | VARCHAR | Giá trị cố định: 'LARGEST_REMAINDER'
tie_breaker_rule | VARCHAR | Giá trị cố định: 'CAPITAL_DESC_UUID_ASC'
completed_at | TIMESTAMP | Ngày phân bổ hoàn tất
6.4 Các ca lệch
Ca 1 — Pool dương, một nhà đầu tư duy nhất. exact_1 = Pool. floor_1 = Pool. remaining = 0. Khoản chia bằng đúng Pool. Không cần phân bổ dư.
Ca 2 — Pool dương, remaining lớn hơn số nhà đầu tư. Không thể xảy ra về mặt toán học, vì mỗi floor_i nhỏ hơn exact_i ít nhất 0 và nhiều nhất là xấp xỉ 1. Tổng chênh lệch remaining nhỏ hơn số nhà đầu tư. Hệ thống kiểm tra điều kiện remaining < investor_count trước khi phân bổ, và nếu vi phạm thì dừng với lỗi dữ liệu.
Ca 3 — Pool âm. Phần âm chia theo tỷ lệ vốn bằng cùng thuật toán. Theo phiếu v1.4 phần âm không vượt tổng vốn nên không khoản lỗ nào vượt vốn góp; nếu dữ liệu cho phần âm vượt tổng vốn, mỗi nhà đầu tư mất đúng vốn góp và phần vượt ghi là lỗ không phân bổ, do Operator chịu ngoài công thức. Khi không đơn nào hoàn tất, ví dụ trong phiếu là Pool −100.000.000 đ, mỗi nhà đầu tư nhận 0 đ và mất đúng số vốn đã góp, không ai nợ thêm.
Ca 4 — Pool bằng không. exact_i = 0 với mọi i. floor_i = 0. remaining = 0. Mọi khoản chia bằng 0. Bảng quyết toán ghi nhận Pool bằng không và không có khoản chia nào. Trường hợp này xảy ra khi doanh thu thực thu của Lô đúng bằng Standard Cost đã khoá.
Ca 5 — Nhiều nhà đầu tư cùng phần thập phân. Áp dụng quy tắc phá thế: ưu tiên vốn góp lớn hơn, sau đó ưu tiên UUID nhỏ hơn theo thứ tự từ điển. Kết quả tất định, nhưng phải ghi log rõ nhà đầu tư nào được cộng thêm đồng do quy tắc phá thế, để có thể giải thích khi bị hỏi.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Sai số tổng phân bổ | Pool − (Σ share_i + thù lao Operator) | Bằng 0 tuyệt đối | Bất kỳ giá trị khác 0 là lỗi hệ thống, không phải sai số cho phép
Tỷ lệ nhà đầu tư chạm trần lỗ | Số nhà đầu tư có loss_capped = true chia tổng số nhà đầu tư | Theo dõi xu hướng | Tăng liên tục nghĩa là Standard Cost đang bị đặt quá cao so với doanh thu thực tế
Thời gian chạy thuật toán | Thời gian từ khi Pool chốt đến khi bảng phân bổ hoàn tất | Dưới 5 giây | Vượt ngưỡng nghĩa là thuật toán bị gọi lại hoặc dữ liệu đầu vào có vấn đề
Số lần phá thế đồng hạng | Số lần quy tắc phá thế được áp dụng chia tổng số Batch đã quyết toán | Theo dõi xu hướng | Tỷ lệ cao bất thường có thể là dấu hiệu của phân bố vốn góp bị dồn cục
8. Điều không được làm
Không dùng phần trăm hiển thị để tính toán. Mọi phép tính phân bổ phải dùng số tiền góp trên tổng vốn, không dùng phần trăm đã làm tròn trên giao diện. Phần trăm chỉ là nhãn hiển thị. Vi phạm điều này tạo ra chênh lệch giữa con số nhà đầu tư tự tính và con số hệ thống trả, và chênh lệch đó là tranh chấp.
Không giữ lại phần dư dưới một đồng. Sau khi phân bổ, tổng các khoản chia phải bằng đúng Pool. Không được để lại bất kỳ khoản dư nào trong tài khoản chuyên dùng với danh nghĩa “quỹ dự phòng” hoặc “chờ xử lý”. Tiền của nhà đầu tư phải về tay nhà đầu tư trong cùng một lần phân bổ.
Không gọi thêm vốn để bù lỗ. Khi Pool âm, khoản lỗ tối đa của mỗi nhà đầu tư là số tiền họ đã góp. Không có cơ chế yêu cầu góp thêm, không có cơ chế trừ vào Batch sau. Cơ chế gọi thêm vốn biến khoản góp vốn thành một dạng nghĩa vụ nợ, đi ngược lại bản chất đầu tư rủi ro của mô hình.
Không để thứ tự duyệt ảnh hưởng đến kết quả. Thuật toán phải sắp xếp theo phần thập phân trước khi phân bổ, không được dựa vào thứ tự nhà đầu tư trong cơ sở dữ liệu. Cùng dữ liệu vào, cùng kết quả ra, bất kể truy vấn lấy danh sách theo thứ tự nào.
Không phân bổ lỗ cho Operator khác với nhà đầu tư. Operator tham gia Batch với vai trò nhà đầu tư thông thường và chịu lỗ theo đúng tỷ lệ vốn góp của mình. Chỉ có thù lao Operator bị mất khi Pool âm, không có cơ chế chuyển lỗ từ nhà đầu tư sang Operator. Phần lỗ vượt quá vốn của nhà đầu tư, tức chi vượt Standard Cost đã khoá, do Operator tự trả ngoài công thức; nền tảng không chịu phần nào (phiếu v1.4).
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Nghịch lý Alabama chưa được mô phỏng trên dữ liệu thực tế của CrabShare. Xác suất xảy ra thấp nhưng chưa có bằng chứng định lượng từ chính tập dữ liệu vận hành. Cần chạy mô phỏng với các phân bố vốn góp khác nhau để đo tần suất.
Quy tắc phá thế đồng hạng bằng UUID nhỏ hơn chưa được thử nghiệm trong tình huống có hàng trăm nhà đầu tư với phần thập phân giống nhau. Cần kiểm tra hiệu năng của bước sắp xếp trong điều kiện đó.
Trần lỗ chưa được thử với dữ liệu sinh tự động. Cần viết test case cho Pool âm sát tổng vốn, cho Pool bằng âm tổng vốn (mỗi người nhận 0 đ) và cho dữ liệu có phần âm vượt tổng vốn, khi đó phần vượt phải được ghi là lỗ không phân bổ chứ không chia thêm cho nhà đầu tư nào.
Các viện dẫn về thuật toán largest-remainder và nghịch lý Alabama trong tài liệu này dựa trên tài liệu học thuật và nguồn công khai. Chưa có thẩm định của người có chuyên môn toán học hoặc kế toán về việc áp dụng chúng vào bối cảnh cụ thể của CrabShare.
9.2 Việc cần làm tiếp
Viết tài liệu giải thích thuật toán largest-remainder cho nhà đầu tư, kèm ví dụ số cụ thể từ một Batch đã quyết toán, dưới dạng một trang HTML hiển thị trên trang Batch.
Chạy mô phỏng nghịch lý Alabama trên các phân bố vốn góp khác nhau — tập trung vào phân bố có một nhà đầu tư chiếm trên 50% và nhiều nhà đầu tư nhỏ — để định lượng tần suất và công bố kết quả trong tài liệu cập nhật.
Xây dựng test case từ các ví dụ tính tay của phiếu v1.4: vụ lỗ Pool −30.000.000 đ, trường hợp không đơn nào hoàn tất với Pool −100.000.000 đ, vụ lời có thù lao 20.000.000 đ, và trường hợp tỷ lệ sống 80% làm thù lao giảm còn 10.000.000 đ.
Rà soát và cập nhật BR-10 trong PRD để làm rõ: phần trăm hiển thị là số làm tròn hai chữ số thập phân, con số có thẩm quyền là số tiền góp trên tổng vốn, và bảng quyết toán luôn hiển thị cả hai bên cạnh nhau.
Bổ sung vào mẫu hợp đồng giữa nhà đầu tư và người nuôi một điều khoản ghi rõ phương pháp phân bổ là largest-remainder, quy tắc phá thế đồng hạng, trần lỗ bằng vốn đã góp, giá sàn và các bậc giảm thù lao (phiếu v1.4, mục 4).
Xin ý kiến một người có chuyên môn kế toán về việc liệu có cần điều chỉnh thuật toán để tuân thủ một quy định cụ thể nào của Nghị định 174/2016/NĐ-CP về làm tròn số trong báo cáo tài chính hay không.
