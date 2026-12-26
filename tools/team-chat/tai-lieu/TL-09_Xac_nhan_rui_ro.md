# TL-09_Xac_nhan_rui_ro

TL-09
Xác nhận rủi ro trước khi góp vốn
Nhà đầu tư phải hiểu những gì trước khi chuyển tiền, và làm sao biết họ đã thực sự hiểu chứ không chỉ bấm cho qua
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Nội dung rủi ro phải công bố và cơ chế ghi nhận sự xác nhận. Không bao gồm điều khoản hợp đồng.
Căn cứ | TL-05 mục 5 — nhà đầu tư không được pháp luật chứng khoán bảo vệ; TL-02 — tiền do bên thứ ba giữ
Trạng thái | Đã chốt hướng, danh sách rủi ro phải cập nhật lại toàn bộ theo mô hình mới
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – đổi quyết định sang phương án B (tick từng ý) theo bảng điểm và sửa các quy tắc đi kèm; viết lại câu về mô hình giữ tiền cũ (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Theo TL-05, nhà đầu tư trong mô hình này không được pháp luật chứng khoán bảo vệ. Theo TL-12, khi lô lỗ thì họ mất tiền và không có cơ chế hoàn vốn. Theo TL-01, nền tảng không bảo lãnh nghĩa vụ và không phân xử tranh chấp. Ba điều đó đều đúng và đều là lựa chọn có chủ đích, nhưng chúng chỉ chính đáng khi người bỏ tiền biết trước.
Vấn đề thực tế là cơ chế thông báo rủi ro phổ biến nhất — một ô tick kèm dòng chữ tôi đã đọc và đồng ý với điều khoản — gần như không truyền đạt được gì. Ai cũng bấm, không ai đọc, và cả hai bên đều biết là không ai đọc. Nó tạo ra một bằng chứng hình thức rằng người dùng đã được thông báo, trong khi trên thực tế họ không được thông báo gì.
Với một sản phẩm mà người dùng có thể mất toàn bộ số tiền đã bỏ ra, bằng chứng hình thức đó không đủ về mặt đạo đức, và nhiều khả năng cũng không đủ khi có tranh chấp, vì thứ được xét là người dùng có thực sự được cung cấp thông tin hay không.
Câu hỏi mà tài liệu này phải trả lời Nhà đầu tư phải được biết chính xác những rủi ro nào trước khi chuyển tiền, và cơ chế nào làm cho việc biết đó là thật chứ không phải là một ô tick?
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Không có lớp bảo vệ của pháp luật chứng khoán | UBCKNN đã nêu trong cảnh báo năm 2022 rằng nhà đầu tư ở các mô hình tương tự có thể gặp rủi ro khi tranh chấp và không được pháp luật về chứng khoán bảo vệ. | Thông tin này phải nằm trong danh sách rủi ro công bố, không được né tránh.
Nghĩa vụ cung cấp thông tin | Pháp luật dân sự và pháp luật bảo vệ quyền lợi người tiêu dùng đặt nghĩa vụ cung cấp thông tin trung thực, đầy đủ cho bên cung cấp dịch vụ. | Nghĩa vụ là cung cấp thông tin thật sự, không phải là có được chữ ký xác nhận.
Mô hình đã thay đổi | Danh sách rủi ro hiện có trong tài liệu nghiệp vụ được viết cho mô hình tiền đi thẳng vào tài khoản đứng tên người nuôi, nền tảng không chạm vào dòng tiền. Mô hình đó nay đã đổi sang tài khoản chuyên dùng của lô do tổ chức trung gian thanh toán giữ; nền tảng vẫn không giữ tiền. | Phải viết lại toàn bộ danh sách, không chỉnh sửa từng dòng.
Không được tạo cảm giác an toàn sai | Mô hình mới có bên thứ ba giữ tiền, nghe an toàn hơn hẳn mô hình cũ. | Chính vì vậy phải nói rõ bên thứ ba giữ tiền không có nghĩa là vốn được bảo đảm; rủi ro sản xuất vẫn nguyên vẹn.
Ma sát khi đăng ký | Mọi bước bắt buộc thêm đều làm giảm số người hoàn tất. | Cơ chế phải đủ nặng để truyền đạt được nhưng không nặng tới mức người dùng bỏ giữa chừng.
3. Các phương án đã cân nhắc
Phương án A — Một ô tick điều khoản chung
Một dòng duy nhất kèm liên kết tới điều khoản sử dụng, người dùng tick rồi đi tiếp.
Ưu: không có ma sát, chuẩn mực quen thuộc, triển khai trong vài phút.
Nhược: không truyền đạt được gì. Cả hai bên đều biết người dùng không đọc.
Nhược: giá trị chứng cứ yếu, vì thứ được xét khi tranh chấp là người dùng có thực sự được thông tin hay không.
Nhược: với sản phẩm có thể mất toàn bộ vốn, đây là mức công bố không tương xứng với mức rủi ro.
Phương án B — Tick từng ý rủi ro riêng biệt
Mỗi rủi ro là một dòng ngắn, viết bằng ngôn ngữ thường, có ô tick riêng. Phải tick đủ mới mở được chức năng góp vốn.
Ưu: người dùng buộc phải đưa mắt qua từng ý thay vì một khối văn bản.
Ưu: mỗi lần tick là một bản ghi riêng, nên biết được người dùng đã xác nhận đúng những ý nào, ở phiên bản văn bản nào, vào lúc nào.
Ưu: ma sát vừa phải, khoảng một phút.
Nhược: vẫn có thể tick liên tiếp mà không đọc, chỉ là tốn công hơn một chút.
Nhược: danh sách dài sẽ bị bỏ qua, nên số ý phải giới hạn.
Phương án C — Tick từng ý kèm bài kiểm tra hiểu biết
Sau khi tick, người dùng trả lời vài câu hỏi trắc nghiệm về chính những rủi ro đó. Sai thì phải đọc lại và làm lại.
Ưu: là phương án duy nhất tạo ra bằng chứng về việc hiểu chứ không chỉ về việc đã xem.
Ưu: có tiền lệ trong các sản phẩm tài chính có mức rủi ro cao ở nhiều thị trường.
Nhược: ma sát lớn, một tỷ lệ đáng kể người dùng sẽ bỏ dở.
Nhược: bị lách dễ dàng sau lần đầu, vì bộ câu hỏi cố định thì người dùng thứ hai đã biết đáp án.
Nhược: dễ trượt thành hình thức nếu câu hỏi quá dễ, mà khó quá thì chặn nhầm người thật.
Phương án D — Video giải thích bắt buộc xem hết
Một video ngắn giải thích rủi ro, không cho tua, xem hết mới mở chức năng góp vốn.
Ưu: truyền đạt tốt với người ngại đọc.
Nhược: không có bằng chứng nào cho thấy người dùng thực sự xem, chỉ có bằng chứng là trình phát đã chạy hết.
Nhược: tốn công sản xuất và phải làm lại mỗi khi chính sách đổi, mà chính sách của dự án này đổi thường xuyên.
Nhược: không tạo được bản ghi theo từng ý rủi ro.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Tick chung | B. Tick từng ý | C. Tick + kiểm tra | D. Video
Thực sự truyền đạt được rủi ro | 30% | 1 | 4 | 5 | 3
Giá trị làm bằng chứng khi tranh chấp | 25% | 2 | 5 | 5 | 2
Ít cản trở người dùng hoàn tất | 20% | 5 | 4 | 2 | 2
Cập nhật được khi chính sách đổi | 15% | 5 | 5 | 4 | 1
Chi phí triển khai | 10% | 5 | 5 | 3 | 2
Điểm có trọng số | 100% | 3,05 | 4,50 | 4,05 | 2,15
Phương án B đạt điểm cao nhất (4,50), C đứng thứ hai (4,05), A (3,05) và D (2,15) thấp hơn. Phương án C truyền đạt tốt nhất nhưng thua ở hai tiêu chí vận hành, và có một điểm yếu mà bảng điểm không thể hiện được: bài kiểm tra với bộ câu hỏi cố định sẽ bị lan truyền đáp án, nên nó chỉ giữ được tác dụng trong thời gian đầu.
Nhưng bảng điểm này có một chỗ yếu mà nhóm phải nói rõ. Tiêu chí thứ nhất, thực sự truyền đạt được rủi ro, chiếm trọng số lớn nhất nhưng KHÔNG CÓ BẰNG CHỨNG nào cho thấy tick từng ý làm người ta đọc nhiều hơn tick một ô. Điểm số của tiêu chí đó là phỏng đoán chứ không phải đo đạc. Kết luận không phụ thuộc vào chỗ yếu này: đặt tiêu chí đó sang một bên và chấm lại trên bốn tiêu chí còn lại đúng theo điểm trong bảng, phương án B vẫn dẫn đầu với 3,30 trên 70% trọng số còn lại (A 2,75, C 2,55, D 1,25), nhờ giá trị làm bằng chứng khi tranh chấp. Vì vậy nhóm chọn B theo bảng điểm.
5. Phương án được chọn và lý do
Quyết định Chọn phương án B, phương án có điểm cao nhất ở mục 4. Chín ý rủi ro hiển thị thành chín dòng riêng, ngôn ngữ thường, mỗi dòng một câu và có ô tick riêng; ba ý nặng nhất được làm nổi bật về mặt thị giác. Chức năng góp vốn chỉ mở khi đã tick đủ chín ô. Mỗi lần tick được lưu thành một bản ghi riêng, và lần xác nhận phải lưu đủ bốn thứ nêu ở mục 6.1. Quyết định đã được trưởng nhóm xác nhận.
Lý do chọn: B có điểm cao nhất (4,50) và vẫn dẫn đầu khi bỏ tiêu chí chưa kiểm chứng được (mục 4). Phiếu v1.4 không có ràng buộc nào về hình thức xác nhận rủi ro buộc phải chọn phương án khác; chín ô tick nằm trên một màn hình nên không trái yêu cầu một lần góp vốn tối đa 5 màn hình (phiếu v1.4 mục 3.2 d).
Lý do sâu hơn: giá trị pháp lý của việc xác nhận không đến từ số ô tick mà từ bản ghi: nội dung rõ ràng và cụ thể, bằng chứng về phiên bản người dùng đã nhìn thấy, dấu thời gian, và bằng chứng người dùng đã xác nhận từng ý. Chín ô tick cho đúng thứ cuối cùng đó: biết người dùng đã xác nhận ý nào, ở phiên bản nào, lúc nào (mục 6.1).
Chín ô tick tốn khoảng một phút, đúng mức ma sát vừa phải mà ràng buộc ở mục 2 đặt ra. Tỷ lệ hoàn tất và thời gian dừng ở bước này được đo ở mục 7 để biết cơ chế có quá nặng hay không.
Những đánh đổi đã chấp nhận
Cơ chế này không bảo đảm người dùng hiểu: người dùng vẫn có thể tick liên tiếp mà không đọc, chỉ tốn công hơn một chút. Nó tạo ra bằng chứng tốt về việc từng ý đã được cung cấp và đã được xác nhận; nhóm nói rõ điều này thay vì tuyên bố rằng người dùng đã hiểu rủi ro. Đánh đổi thứ hai là ma sát cao hơn một ô tick chung, nên danh sách phải giữ ở chín ý ngắn; danh sách dài sẽ bị bỏ qua.
Hệ quả cho quản lý phiên bản
Với chín ô tick, mỗi lần sửa nội dung có thể tính xem ý nào đã đổi và ai đã xác nhận ý nào. Để giữ việc này đơn giản, cả danh sách vẫn dùng một số phiên bản: phiên bản người dùng đã xác nhận khác phiên bản hiện hành thì phải tick lại cả chín ý (mục 6.2). Bản ghi từng ý dùng để chứng minh khi tranh chấp, không dùng để xác nhận lại từng phần.
6. Danh sách rủi ro phải công bố
Danh sách cũ được viết cho mô hình tiền đi thẳng vào tài khoản đứng tên người nuôi, nền tảng không chạm vào dòng tiền. Mô hình đó nay đã đổi: tiền nằm trong tài khoản chuyên dùng của lô do tổ chức trung gian thanh toán giữ, còn nền tảng vẫn không giữ tiền. Vì vậy danh sách phải viết lại toàn bộ. Chín ý dưới đây là bản thay thế. Cột cuối đánh dấu ba ý được làm nổi bật về mặt thị giác — khác màu hoặc có viền — vì chúng là ba chỗ trái trực giác nhất; mỗi ý có ô tick riêng.
# | Nội dung phải xác nhận | Vì sao có mặt trong danh sách | Hiển thị
1 | Tôi có thể mất toàn bộ số tiền đã góp. Đây là hoạt động đầu tư sản xuất, không phải gửi tiết kiệm. | Đây là rủi ro lớn nhất và là điều bị hiểu nhầm nhiều nhất. | Nổi bật
2 | Nếu cua chết nhiều hơn dự phòng hao hụt, kể cả chết khi vận chuyển, doanh thu của lô giảm và tôi chịu phần giảm đó theo tỷ lệ vốn, tối đa bằng số tiền đã góp; lô không tự dừng và không hoàn vốn cho tôi. | Đây là quy tắc trái với trực giác nhất của cả hệ thống; không nói rõ sẽ thành tranh chấp. | Nổi bật
3 | Quan hệ của tôi là hợp đồng dân sự với người nuôi. Tôi không được pháp luật về chứng khoán bảo vệ. | UBCKNN đã nêu đúng điểm này trong cảnh báo năm 2022 với các mô hình tương tự. | Nổi bật
4 | CrabShare không giữ tiền của tôi và không bảo lãnh cho bất kỳ nghĩa vụ nào. Tiền do một tổ chức trung gian thanh toán được cấp phép giữ hộ. | Thay thế ý cũ vốn nói tài khoản đứng tên người nuôi. | Thường
5 | Việc có bên thứ ba giữ tiền không có nghĩa là vốn của tôi được bảo đảm. Nó chỉ làm tiền không nằm trong tay người nuôi trước khi tới mốc. | Ý mới, sinh ra từ chính mô hình mới. Đây là cảm giác an toàn sai dễ xuất hiện nhất. | Thường
6 | Đợt giải ngân đầu tiên được chi cho người nuôi trước khi có bằng chứng nuôi, và phần vốn đó chịu rủi ro ngay từ ngày đầu. | Ý mới theo TL-03. Đợt một chiếm phần lớn vốn nên người góp phải biết. | Thường
7 | Cua dư sau đặt trước được bán cho bên cam kết thu mua qua một đơn hàng cuối không dưới giá sàn, nhưng giá sàn do bên thu mua cam kết, CrabShare không bảo lãnh. Cua chết hoặc hỏng khi vận chuyển không được tính tiền khách, nên làm giảm doanh thu của lô. | Ý thay thế theo phiếu v1.4, bỏ việc nhận hiện vật cua cấp đông. Người góp dễ hiểu nhầm giá sàn là mức bảo đảm. | Thường
8 | Tôi không rút vốn khỏi lô đang nuôi. Chuyển nhượng chỉ được ghi nhận khi tôi tự tìm được người nhận và người nuôi chấp thuận. | Tính thanh khoản bằng không là điều người dùng quen với các sản phẩm khác không hình dung được. | Thường
9 | Tranh chấp giữa tôi và người nuôi được giải quyết ngoài nền tảng. CrabShare cung cấp dữ liệu, không phán xử. | Trực tiếp từ ranh giới ở TL-01. | Thường
6.1 Bốn thứ bản ghi xác nhận bắt buộc phải lưu
Đây là phần thực sự tạo ra giá trị pháp lý của chín ô tick. Thiếu bất kỳ thứ nào thì bản ghi mất phần lớn giá trị khi tranh chấp.
Thứ cần lưu | Vì sao
Toàn văn nội dung đã hiển thị tại thời điểm xác nhận | Lưu nguyên chữ chứ không chỉ lưu mã tham chiếu. Về sau nội dung sẽ đổi, và điều cần chứng minh là người dùng đã nhìn thấy đúng chữ gì vào lúc đó.
Mã phiên bản của danh sách rủi ro | Để đối chiếu nhanh và để biết người dùng có cần xác nhận lại hay không khi danh sách đổi.
Dấu thời gian do máy chủ cấp | Không lấy từ thiết bị người dùng, vì thời gian trên thiết bị sửa được.
Bản ghi của từng ý đã tick | Mỗi ý một bản ghi, gồm mã ý, phiên bản và dấu thời gian. Đây là thứ chứng minh người dùng đã xác nhận đúng từng ý, vốn là điều nghĩa vụ cung cấp thông tin cần chứng minh. Chức năng góp vốn chỉ mở khi đủ chín bản ghi của phiên bản hiện hành.
Các bản ghi này đi vào nhật ký kiểm toán theo cơ chế ở TL-08.
6.2 Khi nội dung rủi ro thay đổi
Mỗi lần danh sách đổi, hệ thống tạo một phiên bản mới. Người dùng có phiên bản đã xác nhận khác phiên bản hiện hành thì phải tick lại cả chín ý trước khi tham gia lô tiếp theo. Không có luồng xác nhận lại từng phần: cả danh sách dùng một số phiên bản để việc quản lý phiên bản đơn giản, còn bản ghi từng ý chỉ dùng làm bằng chứng. Lô đang chạy không bị ảnh hưởng, vì điều kiện của lô đó đã được chốt khi người dùng tham gia.
6.3 Công bố riêng theo từng lô
Danh sách chín ý là rủi ro chung của mô hình. Ngoài ra mỗi lô có thể có rủi ro riêng phải hiển thị ngay trên trang lô trước khi góp: lô đang chạy song song với các lô khác của cùng trại (BR-65), giá bán mỗi kg và giá sàn đã khoá cùng bên cam kết thu mua đơn hàng cuối, tỷ lệ đặt trước tối thiểu để lô được mở, ngưỡng tỷ lệ sống và các bậc giảm thù lao, lô có một người nắm phần lớn vốn (kể cả khi đó là người nuôi), người nuôi có lịch sử lô thua lỗ. Những thứ này không đưa vào danh sách tick vì chúng khác nhau theo từng lô, nhưng phải hiển thị ở nơi người dùng nhìn thấy trước khi bấm góp, không giấu sau một liên kết.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ hoàn tất bước xác nhận | Số người hoàn tất chia số người bắt đầu bước này | Trên 70%; thấp hơn nghĩa là cơ chế quá nặng
Thời gian trung bình dừng ở bước xác nhận | Đo từ khi mở tới khi hoàn tất | Trên 45 giây; dưới mức đó nghĩa là không ai đọc
Tỷ lệ bản ghi xác nhận đầy đủ bốn trường | Số lần xác nhận có đủ toàn văn, phiên bản, dấu thời gian và bản ghi của cả chín ý chia tổng số lần xác nhận | 100%
Tỷ lệ tranh chấp có viện dẫn nội dung đã xác nhận | Số vụ tranh chấp mà bản ghi xác nhận được dùng làm căn cứ chia tổng số vụ | Theo dõi; đây là thước đo giá trị thật của cơ chế
8. Điều không được làm
Không gộp chín ý thành một khối văn bản dài với một ô tick chung. Mỗi ý phải đứng riêng và có ô tick riêng; gộp lại thành một đoạn pháp lý là quay về phương án A.
Không mở chức năng góp vốn khi chưa tick đủ chín ý, và không thêm nút tick tất cả. Một nút như vậy biến chín ô tick trở lại thành một ô tick chung.
Không viết nội dung rủi ro bằng ngôn ngữ pháp lý. Mục tiêu là người đọc hiểu, không phải là câu chữ chặt chẽ; phần chặt chẽ thuộc về hợp đồng.
Không làm mềm nội dung để đỡ làm người dùng sợ. Đặc biệt không được bỏ hay làm nhẹ ý số hai về việc lô không tự dừng và không hoàn vốn khi cua chết nhiều, vì đó chính là điều trái trực giác nhất.
Không dùng việc đã tick như một lá chắn để né trách nhiệm cung cấp thông tin. Nếu một rủi ro thật chưa nằm trong danh sách thì việc người dùng đã tick không thay thế được.
Không cho phép bỏ qua bước này với lý do người dùng đã tham gia lô khác, khi phiên bản danh sách đã thay đổi kể từ lần xác nhận gần nhất.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Các ngưỡng ở mục 7 là giả thuyết cần đo, đặc biệt ngưỡng 45 giây. Không có nghiên cứu nào nhóm dựa vào để đặt con số đó.
Chưa có ý kiến pháp lý về giá trị của bản ghi xác nhận khi tranh chấp, và về việc bốn thứ ở mục 6.1 có đủ để chứng minh nghĩa vụ cung cấp thông tin đã hoàn thành hay không.
Danh sách chín ý do nhóm tự lập từ các quyết định thiết kế đã chốt; còn thiếu ít nhất một ý về dải phần trăm mất vốn khi lô bị thanh lý sớm, phải chờ kết quả mô phỏng ở TL-03.
Khi một rủi ro mới xuất hiện giữa lúc một lô đang chạy, cơ chế phiên bản ở mục 6.2 chỉ bắt xác nhận lại trước lô TIẾP THEO. Nhóm chấp nhận điều này vì điều kiện của lô đang chạy đã chốt khi người dùng tham gia, nhưng chưa xác minh cách hiểu đó có đứng vững khi tranh chấp hay không.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Hình thức xác nhận và cơ chế phiên bản nay đã chốt ở mục 5, 6.1 và 6.2; việc đổi sang phương án B đã được trưởng nhóm xác nhận. Luồng xác nhận lại từng phần không làm, vì cả danh sách dùng một số phiên bản. Phần còn lại cần người ngoài nhóm hoặc dữ liệu thật.
Đưa nội dung chín ý cho vài người ngoài ngành đọc thử, hỏi lại xem họ hiểu gì, rồi sửa câu chữ theo phản hồi.
Đo thời gian người dùng thật dừng ở bước này trong thử nghiệm và tỷ lệ hoàn tất, rồi hiệu chỉnh các ngưỡng ở mục 7.
Xin ý kiến pháp lý về giá trị của bản ghi bốn trường ở mục 6.1 và về việc có cần hình thức mạnh hơn hay không.
Sau khi có kết quả mô phỏng thanh lý sớm ở TL-03, bổ sung một ý rủi ro về dải phần trăm mất vốn vào danh sách.
