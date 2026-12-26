# TL-15_Thu_lao_Operator_va_phi_nen_tang

TL-15
Thù lao Operator và phí nền tảng
Người nuôi được trả công thế nào và nền tảng thu phí theo cơ sở nào mà không thành môi giới đầu tư
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Cấu trúc thu nhập của Operator và nền tảng, độc lập với dòng vốn của Batch
Trạng thái | Đã chốt — làm căn cứ cho TL-12, TL-13, TL-14
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – áp dụng quyết định của nhóm về điều kiện mở Lô, tỷ lệ sống, bỏ trần góp của Operator và biểu quyết khi có xung đột lợi ích; bỏ khoản bồi thường bằng tiền cọc trừ vào thù lao (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
CrabShare vận hành theo mô hình công cụ điều phối: nền tảng không giữ tiền, không đứng tên trong hợp đồng góp vốn, và không bảo đảm lợi nhuận cho bất kỳ ai. Ranh giới đó đã được chốt tại TL-01. Nhưng ranh giới ấy chỉ nói nền tảng không làm gì; nó không nói nền tảng sống bằng gì, và cũng không nói người nuôi — bên trực tiếp vận hành lô cua — được trả công theo cơ chế nào. Thiếu hai câu trả lời đó, mô hình có một lỗ hổng: nền tảng buộc phải tìm cách thu tiền từ đâu đó, và cách dễ nhất là thu theo phần trăm dòng tiền. Đó chính là cách mà mọi nền tảng huy động vốn trái phép đã làm.
Vấn đề không nằm ở chỗ “nền tảng có nên thu phí hay không” — câu hỏi đó đã được trả lời là có. Vấn đề nằm ở chỗ thu phí theo cơ chế nào để không tự biến mình thành một bên môi giới đầu tư. Khi doanh thu của nền tảng tăng tỷ lệ thuận với số vốn huy động được, mỗi đồng vốn rót vào hệ thống đều mang lại lợi ích trực tiếp cho nền tảng, bất kể lô cua đó có sinh lời hay không. Động cơ của nền tảng lúc đó là huy động càng nhiều càng tốt — đúng dấu hiệu nhận diện hoạt động môi giới đầu tư mà UBCKNN đã cảnh báo năm 2022 đối với các nền tảng huy động vốn qua hợp đồng hợp tác kinh doanh khi chưa được cấp phép.
Song song đó, Operator — người nuôi — cần một cơ chế thù lao gắn thu nhập của mình vào kết quả thật của lô, không vào quy mô vốn mà mình huy động được. Nếu Operator được trả cố định theo số vốn gọi được, người nuôi có động cơ gọi thật nhiều vốn rồi nuôi sơ sài. Nếu Operator không được trả gì khi lô lỗ, người nuôi có động cơ bỏ lô giữa chừng và tìm cách thoát trách nhiệm.
Câu hỏi mà tài liệu này phải trả lời được trong một câu
Điểm mấu chốt Nền tảng và Operator mỗi bên kiếm tiền bằng cơ chế nào mà không tạo ra động cơ huy động vốn bằng mọi giá, và không biến CrabShare thành một bên môi giới đầu tư?
2. Ràng buộc chi phối lựa chọn
Không gian lựa chọn bị bó lại bởi các ràng buộc dưới đây. Chúng không phải là giả định của nhóm mà là điều kiện bên ngoài, kiểm chứng được, và chúng loại bỏ phần lớn phương án trước khi bàn tới chi tiết kỹ thuật.
Ràng buộc | Nội dung | Hệ quả đối với thiết kế
Cảnh báo UBCKNN 2022 | Năm 2022, UBCKNN khuyến cáo nhà đầu tư về các website, app giao dịch có dấu hiệu hoạt động kinh doanh chứng khoán và huy động vốn khi chưa được cấp phép. Dấu hiệu nhận diện chính là việc nền tảng hưởng lợi trực tiếp từ dòng vốn rót vào hệ thống. | Cấu trúc doanh thu của nền tảng không được tăng tỷ lệ thuận với quy mô vốn huy động. Mọi cơ chế thu phí theo phần trăm vốn đều bị loại trừ.
Ranh giới vai trò tại TL-01 | CrabShare không giữ tiền, không là một bên trong hợp đồng góp vốn, không bảo đảm lợi nhuận, không tư vấn đầu tư. | Phí nền tảng phải thu ngoài luồng vốn của Batch và không được trừ vào Revenue Pool. Operator là bên trả phí, không phải nhà đầu tư.
Nguyên tắc phân bổ rủi ro trong hợp đồng hợp tác kinh doanh | Thông lệ trong các hợp đồng hợp tác nông nghiệp tại Việt Nam là các bên chia sẻ lợi nhuận và rủi ro theo tỷ lệ vốn góp thực tế. Trong trường hợp hợp tác nuôi tôm, các bên thường thỏa thuận chia đều lãi và lỗ (cần bổ sung nguồn). | Thù lao Operator không được biến Operator thành bên được bảo toàn thu nhập bất kể kết quả lô. Operator phải chịu rủi ro cùng nhà đầu tư khi lô lỗ.
Nguồn lực đồ án | Một kỳ triển khai, nhóm sinh viên, không có pháp nhân được cấp phép, không có vốn thật. | Mọi phương án đòi hỏi giấy phép hoặc pháp nhân đặc thù đều nằm ngoài tầm thực hiện. Nền tảng phải có doanh thu từ những gì nó thực sự làm được: tạo hồ sơ, lưu trữ, đối soát.
Chu kỳ nuôi ngắn và vốn nhỏ | Chu kỳ nuôi 2–4 tuần, giá trị lô cua không lớn. Một khoản phí cố định tính theo hồ sơ có thể chiếm tỷ trọng đáng kể so với chi phí vận hành của Operator. | Phí cần phân bậc theo quy mô hồ sơ để không đánh vào các lô nhỏ, vốn là phần lớn hoạt động của nền tảng.
3. Các phương án đã cân nhắc
Bốn phương án dưới đây đều đã được xem xét nghiêm túc. Mỗi phương án đều có tiền lệ thực tế trên thị trường. Chúng được trình bày đầy đủ kèm nhược điểm để cho thấy quyết định cuối cùng là kết quả của việc loại trừ có lý do.
Phương án A — Phí theo phần trăm vốn huy động
Nền tảng thu một tỷ lệ phần trăm trên tổng số vốn mà Operator gọi được cho mỗi Batch. Đây là cách phổ biến nhất trên thị trường gọi vốn cộng đồng quốc tế. Chẳng hạn, một số nền tảng tại Việt Nam áp mức phí từ 5% đến 40% trên tổng số tiền gọi vốn thực nhận. Indiegogo thu 5% trên các khoản đóng góp, cộng phí xử lý thanh toán. Spacehive thu phí nền tảng 7,5% cộng VAT. Wefunder thu 7,9% cộng 1.000 USD/năm (các mức phí này cần bổ sung nguồn).
Ưu: Doanh thu nền tảng tăng tuyến tính với quy mô hoạt động. Dễ dự báo dòng tiền.
Ưu: Không phụ thuộc vào kết quả nuôi — nền tảng có thu nhập kể cả khi lô lỗ.
Nhược: Đây chính là dấu hiệu nhận diện hoạt động môi giới đầu tư mà UBCKNN cảnh báo năm 2022. Khi nền tảng hưởng lợi trực tiếp từ dòng vốn rót vào hệ thống, động cơ của nền tảng là huy động càng nhiều càng tốt, bất kể chất lượng dự án.
Nhược: Trái với ranh giới tại TL-01. Nền tảng không được là bên hưởng lợi từ quyết định góp vốn của nhà đầu tư.
Phương án B — Phí theo phần trăm doanh thu
Nền tảng thu một tỷ lệ phần trăm trên doanh thu thực thu của mỗi Batch sau khi bán hàng. Phương án này loại bỏ động cơ huy động vốn bằng mọi giá, vì nền tảng chỉ được trả khi lô thực sự có doanh thu.
Ưu: Động cơ của nền tảng gắn với kết quả kinh doanh của lô, không gắn với quy mô vốn.
Ưu: Không tạo dấu hiệu môi giới đầu tư rõ rệt như phương án A.
Nhược: Vẫn còn phụ thuộc vào một con số do hoạt động bán hàng quyết định. Nếu lô bán chậm, nền tảng không có thu nhập dù đã hoàn thành toàn bộ công việc đối soát và lưu trữ.
Nhược: Phí biến động khiến nền tảng khó dự báo chi phí vận hành. Với chu kỳ nuôi 2–4 tuần, dòng tiền nền tảng rất thất thường.
Nhược: Vẫn nằm trong luồng doanh thu của Batch, tức vẫn là một khoản trích từ kết quả kinh doanh — dễ gây hiểu lầm rằng nền tảng là một bên trong quan hệ góp vốn.
Phương án C — Phí cố định theo hồ sơ nghiệp vụ
Nền tảng thu phí cố định cho từng hồ sơ nghiệp vụ mà nó thực sự tạo ra và lưu trữ: phí khởi tạo Batch, phí lưu trữ và đối chiếu mỗi bộ hợp đồng, phí xuất gói bằng chứng vượt hạn mức miễn phí. Phí được phân bậc theo quy mô hồ sơ để tránh đánh nặng vào các lô nhỏ. Đây là mô hình “phí theo hồ sơ” tương tự cách các nền tảng gọi vốn cộng đồng thu phí cố định cho mỗi chiến dịch, hoặc các dịch vụ lưu trữ số thu phí theo dung lượng và số lượng tài liệu.
Ưu: Doanh thu nền tảng tỷ lệ thuận với khối lượng công việc thực tế mà nền tảng làm, không tỷ lệ thuận với vốn huy động. Không tạo dấu hiệu môi giới đầu tư.
Ưu: Phí thu ngoài luồng vốn của Batch. Không trừ vào Revenue Pool. Không ảnh hưởng đến quyền lợi của nhà đầu tư.
Ưu: Operator biết trước chi phí phải trả, giống như biết trước Standard Cost. Không phát sinh bất ngờ khi quyết toán.
Nhược: Nếu phí quá cao so với giá trị lô, Operator nhỏ sẽ bị đẩy ra khỏi nền tảng. Cần phân bậc cẩn thận.
Nhược: Nền tảng không hưởng lợi khi lô thành công — thu nhập của nền tảng không tăng khi Operator huy động được nhiều vốn hơn. Về mặt kinh doanh, đây là nhược điểm chấp nhận được vì nó chính là cơ chế bảo vệ ranh giới pháp lý.
Phương án D — Miễn phí, kiếm tiền từ dịch vụ phụ trợ
Nền tảng không thu phí từ Operator. Doanh thu đến từ các dịch vụ phụ trợ: bán dữ liệu thị trường tổng hợp, quảng cáo của nhà cung cấp thức ăn và con giống, dịch vụ xếp hạng tín dụng cho Operator. Đây là mô hình của một số nền tảng gọi vốn cộng đồng miễn phí cho người gọi vốn.
Ưu: Không có rào cản gia nhập. Operator nhỏ không phải lo về chi phí.
Ưu: Hoàn toàn không chạm vào luồng vốn của Batch.
Nhược: Không có doanh thu trong giai đoạn đầu. Với một đồ án tốt nghiệp không có vốn, đây là phương án không khả thi.
Nhược: Bán dữ liệu thị trường đòi hỏi phải có dữ liệu trước — nhưng dữ liệu chỉ có khi đã có nhiều Batch đang vận hành. Đây là bài toán con gà và quả trứng.
Nhược: Quảng cáo của nhà cung cấp thức ăn tạo ra xung đột lợi ích: nền tảng có động cơ gợi ý Operator mua thức ăn của nhà tài trợ, dù đó có thể không phải lựa chọn tốt nhất.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí dưới đây được đặt ra trước khi chấm, áp dụng như nhau cho cả bốn phương án. Thang điểm từ 1 đến 5, điểm cao là tốt. Trọng số phản ánh thứ tự ưu tiên: một phương án vi phạm ranh giới pháp lý thì không còn gì để bàn, nên tiêu chí tuân thủ ranh giới có trọng số cao nhất.
Tiêu chí | Trọng số | A. % vốn | B. % doanh thu | C. Phí cố định | D. Miễn phí
Tuân thủ ranh giới TL-01 và cảnh báo UBCKNN | 35% | 1 | 2 | 5 | 4
Khả thi trong phạm vi đồ án | 20% | 5 | 5 | 4 | 1
Bảo vệ lợi ích nhà đầu tư | 15% | 3 | 3 | 5 | 3
Dự báo được chi phí cho Operator | 15% | 2 | 2 | 5 | 5
Tạo động cơ đúng cho Operator | 15% | 2 | 4 | 5 | 3
Điểm có trọng số | 100% | 2,40 | 3,05 | 4,80 | 3,25
Phương án A thất bại ngay ở tiêu chí quan trọng nhất: nó biến doanh thu nền tảng thành hàm số của vốn huy động, đúng dấu hiệu mà UBCKNN đã cảnh báo. Phương án B cải thiện được vấn đề động cơ nhưng vẫn để phí nằm trong luồng doanh thu của Batch, và nền tảng không có thu nhập khi lô bán chậm — một rủi ro vận hành không cần thiết. Phương án D khả thi về mặt ranh giới nhưng không khả thi về mặt tài chính trong phạm vi đồ án. Phương án C không phải là phương án tốt nhất ở bất kỳ tiêu chí đơn lẻ nào, nhưng là phương án duy nhất không có điểm liệt ở tiêu chí nào, và có điểm cao nhất ở tiêu chí quan trọng nhất.
5. Phương án được chọn và lý do
Quyết định
Chọn phương án C. Thù lao Operator gồm hai phần: phần trăm chia sẻ trên Revenue Pool dương (khung đề xuất 5–10%, giảm theo bậc khi tỷ lệ sống dưới ngưỡng; ngưỡng và các bậc đặt lúc tạo Lô và được quản trị viên duyệt theo phiếu v1.4), và quyền tự góp vốn vào chính Batch mình vận hành với vai trò nhà đầu tư thông thường. Khi Revenue Pool âm hoặc bằng không, Operator không nhận thù lao. Phí nền tảng là phí cố định theo hồ sơ nghiệp vụ, phân bậc theo quy mô, thu ngoài luồng vốn của Batch và do Operator trả.
Lý do
Lý do chọn không phải vì phương án C tốt nhất ở mọi mặt, mà vì nó là phương án duy nhất thoả đồng thời hai điều kiện: doanh thu nền tảng không tăng tỷ lệ thuận với vốn huy động, và Operator có động cơ gắn với kết quả thật của lô. Phần thù lao Operator theo phần trăm Revenue Pool dương giải quyết bài toán động cơ: Operator chỉ được trả khi lô có lãi thật, và số tiền Operator nhận được phụ thuộc vào việc lô lãi bao nhiêu, không phụ thuộc vào việc gọi được bao nhiêu vốn. Bậc giảm theo tỷ lệ sống của phiếu v1.4 gắn thêm thù lao với chất lượng nuôi: tỷ lệ sống dưới ngưỡng thì thù lao giảm, và thù lao không bao giờ tăng khi tỷ lệ sống giảm.
Những đánh đổi đã chấp nhận
Chọn phương án C có ba đánh đổi đáng kể. Thứ nhất, nền tảng có doanh thu thấp hơn so với mô hình thu theo phần trăm vốn, đặc biệt trong giai đoạn đầu khi số lượng Batch còn ít. Với một đồ án tốt nghiệp không có áp lực lợi nhuận, đây là đánh đổi chấp nhận được. Thứ hai, Operator phải trả phí trước khi lô sinh lời, vì phí khởi tạo Batch được thu ngay khi tạo hồ sơ. Điều này có thể khiến Operator nhỏ e ngại, nhưng nó phản ánh đúng nguyên tắc: nền tảng đã làm việc (tạo hồ sơ, thiết lập tài khoản chuyên dùng, sinh mã đối chiếu), nên nền tảng được trả cho công việc đó. Thứ ba, khung thù lao Operator 5–10% cần chốt số cụ thể. Con số càng thấp thì Operator càng có động cơ vận hành tốt, nhưng nếu quá thấp, Operator sẽ không thấy đủ hấp dẫn để tham gia nền tảng. Trong phạm vi đồ án, con số 7% được chọn làm mặc định, có thể điều chỉnh theo thoả thuận từng lô nhưng không vượt khung.
6. Cách làm
6.1 Cấu trúc thù lao Operator
Thù lao Operator gồm hai thành phần độc lập:
Thành phần 1 — Chia sẻ Revenue Pool dương. Khi kết quả quyết toán của Batch cho Revenue Pool dương (doanh thu thực thu của Lô lớn hơn Standard Cost đã khoá của số hộp được cấp vốn), Operator được hưởng một tỷ lệ phần trăm trên Revenue Pool. Công thức:
Điểm mấu chốt Thù lao Operator = floor(Tỷ lệ thù lao áp dụng × max(0, Revenue Pool))
Trong đó Revenue Pool được tính theo công thức tại TL-12: Revenue Pool = doanh thu thực thu của Lô − Standard Cost đã khoá của số hộp được cấp vốn. Khi Revenue Pool âm hoặc bằng không, thù lao Operator bằng không. Operator không được bù lỗ từ bất kỳ nguồn nào khác.
Tỷ lệ thù lao cơ sở mặc định là 7%, khung cho phép từ 5% đến 10%. Theo phiếu v1.4, Operator đặt tỷ lệ cơ sở cùng ngưỡng tỷ lệ sống và các bậc giảm khi tạo Lô; quản trị viên duyệt cùng Lô, và các con số này được ghi vào mẫu hợp đồng trước khi mở gọi vốn. Chúng được khoá cứng cùng lúc với Standard Cost và không được thay đổi trong suốt vòng đời Batch.
Bậc giảm theo tỷ lệ sống. Tỷ lệ thù lao áp dụng bằng tỷ lệ cơ sở khi tỷ lệ sống của Lô đạt ngưỡng, và giảm theo các bậc đã duyệt khi tỷ lệ sống dưới ngưỡng; thù lao không bao giờ tăng khi tỷ lệ sống giảm. Ví dụ trong phiếu v1.4: Revenue Pool 200.000.000 đ, ngưỡng 85%, tỷ lệ cơ sở 10%; tỷ lệ sống 90% thì thù lao là 20.000.000 đ, tỷ lệ sống 80% thì thù lao giảm một nửa, còn 10.000.000 đ. Phần thù lao bị giảm ở lại trong phần chia cho nhà đầu tư, nên tổng chi trả cộng thù lao vẫn bằng đúng doanh thu. Tỷ lệ sống dùng để chọn bậc = 1 − (số con chết trong kỳ nuôi ÷ số con thả ban đầu ở các hộp được cấp vốn). Con thả bù mà chết vẫn tính là chết. Cua chết khi vận chuyển không tính vào tỷ lệ sống, nhưng làm giảm doanh thu vì không thu tiền khách. Cách tính này là quyết định của nhóm, đã được trưởng nhóm xác nhận.
Thành phần 2 — Quyền tự góp vốn. Operator được quyền góp vốn vào chính Batch mình vận hành với vai trò nhà đầu tư thông thường, hưởng đầy đủ quyền và nghĩa vụ như mọi nhà đầu tư khác. Khoản góp này không được ưu đãi về tỷ lệ chia, không được miễn trừ rủi ro, và không được tính vào phần thù lao. Mục đích của thành phần này là để Operator có “da trong cuộc” — nếu lô lỗ, Operator mất tiền góp giống như mọi người. Cần phân biệt rõ: người nuôi ĐƯỢC góp vốn nhưng KHÔNG được đặt trước (mua) từ lô của chính mình, và bên liên quan của người nuôi cũng vậy (phiếu v1.4; cơ chế cam kết bao tiêu ở TL-30 đã bỏ). Hai việc ngược chiều nhau về lợi ích. Góp vốn đặt người nuôi cùng phía với nhà đầu tư — doanh thu càng cao thì cả hai cùng được, nên nó là cơ chế chống rủi ro đạo đức và được khuyến khích. Đặt trước đặt họ ở phía mua với giá mỗi kg đã chốt trước, trong khi chính họ là người đặt giá bán, nên lợi ích ngược chiều và bị cấm.
Phiếu v1.4 không đặt trần phần góp của Operator: ví dụ vụ lời trong phiếu có Operator góp 70% tổng vốn như nhà đầu tư thông thường, nên trần 30% ở bản trước được bỏ. Thay vào đó, tỷ lệ góp của Operator phải được hiển thị công khai trên trang Batch trước khi nhà đầu tư góp (TL-09 mục 6.3). Operator góp như nhà đầu tư thường, nhưng không được biểu quyết ở các quyết định có xung đột lợi ích của Lô mình vận hành, như đổi mốc ở TL-03 mục 6.5: phần góp của Operator và bên liên quan không được tính vào ngưỡng đa số, cùng quy tắc với TL-30. Việc bỏ trần và quy tắc biểu quyết này là quyết định của nhóm, đã được trưởng nhóm xác nhận.
6.2 Cấu trúc phí nền tảng
Phí nền tảng được thu theo ba loại hồ sơ nghiệp vụ. Mỗi loại có một biểu phí phân bậc theo quy mô. Theo phiếu v1.4, quản trị viên cấu hình mức phí; các mức trong bảng dưới là giá trị mặc định.
Bảng 6.2 — Biểu phí nền tảng
Loại phí | Mô tả | Cách tính | Mức phí
Phí khởi tạo Batch | Thu khi Operator tạo Batch mới và Standard Cost được khoá | Cố định, phân bậc theo tổng ngân sách Batch | 500.000đ cho Batch dưới 50 triệu; 1.000.000đ cho Batch từ 50–200 triệu; 2.000.000đ cho Batch trên 200 triệu
Phí lưu trữ và đối chiếu hợp đồng | Thu khi một bộ hợp đồng góp vốn được ký số tuần tự qua dịch vụ ký số Viettel và lưu trên nền tảng | Cố định trên mỗi bộ hợp đồng | 50.000đ/bộ
Phí xuất gói bằng chứng | Thu khi Operator yêu cầu xuất gói bằng chứng vượt hạn mức miễn phí (10 gói/tháng) | Cố định trên mỗi gói xuất | 100.000đ/gói
Tất cả phí nền tảng được thu ngoài luồng vốn của Batch. Operator thanh toán phí bằng tiền mặt hoặc chuyển khoản vào tài khoản vận hành của CrabShare (không phải tài khoản chuyên dùng của Batch). Phí không được trừ vào vốn gọi được, không được trừ vào doanh thu thực thu của Lô, và không được tính vào Revenue Pool. Nhà đầu tư và khách mua hàng không trả bất kỳ khoản phí nào cho CrabShare.
6.3 Luồng xử lý khi quyết toán
Khi Settlement engine chạy cho một Batch đã đóng, luồng xử lý thù lao Operator như sau:
Tính Revenue Pool = doanh thu thực thu của Lô (bốn dòng theo TL-12) − Standard Cost đã khoá của số hộp được cấp vốn.
Nếu Revenue Pool ≤ 0: thù lao Operator = 0. Ghi nhận sự kiện Operator_Fee_Waived với lý do Revenue_Pool_Not_Positive.
Nếu Revenue Pool > 0: xác định tỷ lệ thù lao áp dụng theo bậc ứng với tỷ lệ sống thực tế của Lô (cách tính ở mục 6.1), rồi tính thù lao Operator = floor(Tỷ lệ áp dụng × Revenue Pool).
Giao trễ hoặc sai loại, sai cỡ không sinh khoản bồi thường riêng và không trừ vào thù lao: khách đi theo luồng khiếu nại hay trả hàng, phần kg bị ảnh hưởng được hoàn cho khách, nên doanh thu giảm tương ứng. Theo phiếu v1.4, thù lao chỉ giảm theo bậc tỷ lệ sống. Cua chết hoặc hỏng khi vận chuyển thì không trừ vào thù lao: theo phiếu v1.4, cua đó không tính tiền khách nên doanh thu giảm và nhà đầu tư chịu theo tỷ lệ vốn, trong trần lỗ (TL-12 mục 6.3).
Phần còn lại của Revenue Pool sau khi trừ thù lao Operator được phân bổ cho các nhà đầu tư theo thuật toán largest-remainder tại TL-13.
Thù lao Operator được ghi nhận là một khoản chi từ tài khoản chuyên dùng của Batch, đối soát bằng dữ liệu giao dịch chiều ra như mọi khoản hoàn vốn khác.
6.4 Các ca lệch
Ca lệch 1 — Operator vừa nhận thù lao vừa là nhà đầu tư. Nếu Operator có góp vốn vào Batch, Operator nhận hai khoản tách biệt: thù lao tính trên tỷ lệ phần trăm Revenue Pool, và phần chia Revenue Pool tính trên tỷ lệ vốn góp. Hai khoản này được tính độc lập và ghi nhận thành hai dòng riêng trên bảng quyết toán. Không được gộp lại để tránh nhầm lẫn. Ví dụ phiếu v1.4: C vừa là Operator vừa góp 70%, nhận dòng thù lao 20.000.000 đ và dòng chia cho nhà đầu tư 196.000.000 đ, ghi riêng trên bảng quyết toán.
Ca lệch 2 — Operator không góp vốn nhưng vẫn muốn nhận thù lao. Được. Thù lao không phụ thuộc vào việc Operator có góp vốn hay không. Tuy nhiên, nếu Operator không góp vốn, Operator không có “da trong cuộc” và điều này được hiển thị công khai trên trang Batch để nhà đầu tư biết.
Ca lệch 3 — Tỷ lệ thù lao hoặc bậc giảm chưa được đặt. Nếu Operator không nhập tỷ lệ cơ sở, hệ thống dùng giá trị mặc định 7%. Ngưỡng tỷ lệ sống và các bậc giảm là nội dung quản trị viên phải duyệt cùng Lô theo phiếu v1.4, nên Lô thiếu các giá trị này không được duyệt và không chuyển sang Funding được. Các giá trị được hiển thị rõ trên màn hình ký hợp đồng và không thể sửa sau khi Batch chuyển sang trạng thái Funding.
Ca lệch 4 — Phí nền tảng chưa được thanh toán. Nếu Operator chưa trả phí khởi tạo Batch, Batch vẫn được tạo nhưng bị chặn ở trạng thái Draft và không thể chuyển sang Funding. Điều này ngăn tình huống Operator gọi được vốn rồi mới phát sinh tranh chấp về phí.
Ca lệch 5 — Tỷ lệ sống dưới ngưỡng. Thù lao tính theo tỷ lệ của bậc tương ứng thay vì tỷ lệ cơ sở, và phần giảm ở lại trong phần chia cho nhà đầu tư. Ví dụ phiếu v1.4: Pool 200.000.000 đ, ngưỡng 85%, tỷ lệ cơ sở 10%; tỷ lệ sống 80% thì thù lao còn 10.000.000 đ thay vì 20.000.000 đ.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Tỷ lệ Batch có Revenue Pool dương | Số Batch có Revenue Pool > 0 chia tổng số Batch đã đóng | Trên 60% | Thấp nghĩa là mô hình nuôi chưa hiệu quả, hoặc Standard Cost đặt quá cao so với thực tế
Tỷ lệ thù lao Operator trên Revenue Pool trung bình | Tổng thù lao Operator chia tổng Revenue Pool dương của tất cả Batch | Không vượt 10%; thấp hơn tỷ lệ cơ sở chỉ khi có bậc giảm theo tỷ lệ sống | Vượt 10%, hoặc thấp hơn tỷ lệ cơ sở mà không có bậc giảm tương ứng, nghĩa là có Batch đang áp tỷ lệ sai hoặc cấu hình hệ thống bị lỗi
Tỷ lệ Operator góp vốn vào Batch mình vận hành | Số Batch có Operator góp vốn chia tổng số Batch | Trên 50% | Thấp nghĩa là Operator không có “da trong cuộc”, cần xem lại động cơ tham gia
Tỷ lệ Batch nhỏ bị từ chối do phí | Số Batch dưới 50 triệu bị Operator huỷ tạo chia tổng số Batch dưới 50 triệu | Dưới 10% | Cao nghĩa là biểu phí phân bậc đang chưa phù hợp với lô nhỏ
Số khiếu nại về phí nền tảng | Số khiếu nại liên quan đến phí chia tổng số giao dịch phí | Dưới 1% | Cao nghĩa là Operator chưa hiểu rõ cơ chế phí hoặc phí chưa được hiển thị đủ rõ
8. Điều không được làm
Không thu phí nền tảng theo phần trăm vốn huy động. Đây là dấu hiệu nhận diện môi giới đầu tư rõ nhất. Mọi thoả thuận phí giữa CrabShare và Operator đều phải là phí cố định theo hồ sơ.
Không trừ phí nền tảng vào Revenue Pool. Phí nền tảng là chi phí vận hành của Operator, không phải chi phí của Batch. Trừ vào Revenue Pool là làm giảm lợi nhuận của nhà đầu tư để trả cho nền tảng — một hành vi không khác gì nền tảng đang hưởng lợi từ dòng vốn đầu tư.
Không cho Operator nhận thù lao khi Revenue Pool âm hoặc bằng không. Nếu cho Operator nhận thù lao tối thiểu khi lô lỗ, động cơ của Operator bị bóp méo: Operator có thể chấp nhận lô lỗ vì vẫn có thu nhập, trong khi nhà đầu tư mất tiền.
Không ưu đãi phần góp của Operator. Operator góp bao nhiêu cũng chia theo đúng tỷ lệ vốn và chịu lỗ như nhà đầu tư thường. Phiếu v1.4 không đặt trần phần góp (ví dụ vụ lời có Operator góp 70%), nên tỷ lệ góp của Operator phải được hiển thị công khai trên trang Batch trước khi nhà đầu tư góp.
Không miễn phí nền tảng dưới bất kỳ hình thức “dùng thử” nào. Miễn phí tạm thời tạo kỳ vọng sai và làm xói mòn nguyên tắc thu phí theo hồ sơ. Nếu cần hỗ trợ Operator nhỏ, dùng chính sách phân bậc phí, không dùng miễn phí.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Khung thù lao Operator 5–10% và con số mặc định 7% chưa được kiểm chứng bằng dữ liệu thực tế về mức thù lao mà người nuôi cua biển sẵn sàng chấp nhận. Con số này dựa trên thông lệ chia lợi nhuận trong các hợp đồng hợp tác nông nghiệp tại Việt Nam, nơi các bên thường chia đều lãi và lỗ (cần bổ sung nguồn), nhưng chưa có khảo sát cụ thể cho mô hình nuôi cua ngắn hạn 2–4 tuần.
Biểu phí nền tảng chưa được kiểm chứng về mặt tâm lý chấp nhận. Phí khởi tạo Batch 500.000đ cho lô dưới 50 triệu có thể là rào cản với Operator nhỏ, nhưng chưa có dữ liệu thực nghiệm.
Việc không đặt trần phần góp của Operator, và không tính phần góp đó khi biểu quyết các quyết định có xung đột lợi ích (mục 6.1, cùng quy tắc với TL-30), là quyết định của nhóm, đã được trưởng nhóm xác nhận. Trần 30% ở bản trước đã bỏ vì phiếu v1.4 không đặt trần (ví dụ vụ lời có Operator góp 70%).
Định nghĩa tỷ lệ sống ở mục 6.1 (mẫu số là số con thả ban đầu ở các hộp được cấp vốn, con thả bù mà chết vẫn tính là chết, cua chết khi vận chuyển không tính) là quyết định của nhóm, đã được trưởng nhóm xác nhận. Ngoài ví dụ trong phiếu v1.4 (ngưỡng 85%; tỷ lệ sống 80% thì thù lao giảm một nửa), chưa có các bậc cụ thể.
9.2 Việc cần làm tiếp
Phỏng vấn ít nhất 5 Operator tiềm năng để xác định mức thù lao tối thiểu mà họ thấy đủ hấp dẫn để tham gia nền tảng, và mức phí khởi tạo Batch mà họ thấy chấp nhận được.
Đưa cấu trúc thù lao và biểu phí vào mẫu hợp đồng hợp tác, để các con số này có hiệu lực pháp lý ràng buộc giữa Operator và nhà đầu tư.
Xây dựng trang giải thích cơ chế thù lao và phân bổ bằng đúng các ví dụ tính tay trong phiếu v1.4 (vụ lời, vụ lỗ và trường hợp tỷ lệ sống 80%), không cho nhập dự báo doanh thu và không hiển thị lợi nhuận dự kiến hay lợi suất (TL-05 mục 8).
Rà soát lại toàn bộ quy tắc nghiệp vụ liên quan đến dòng tiền để đảm bảo không có bất kỳ khoản phí nào của nền tảng bị lẫn vào luồng vốn của Batch.
Xin ý kiến chuyên gia pháp lý về việc liệu cấu trúc phí cố định theo hồ sơ có đủ để tránh bị xếp vào hành vi môi giới đầu tư hay không, đặc biệt trong bối cảnh chưa có khung pháp lý cụ thể cho mô hình này tại Việt Nam.
