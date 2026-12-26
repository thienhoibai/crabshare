# TL-01_Ranh_gioi_vai_tro_nen_tang

TL-01
Ranh giới vai trò của nền tảng
CrabShare đảm nhiệm việc gì, không đảm nhiệm việc gì, và vì sao ranh giới nằm ở đúng chỗ đó
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Toàn hệ thống. Tài liệu này chi phối mọi tài liệu quyết định khác.
Trạng thái | Đã chốt — làm căn cứ cho TL-02, TL-03, TL-04
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – áp dụng quyết định của nhóm về điều kiện mở Lô (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
CrabShare đứng giữa ba hoạt động mà pháp luật Việt Nam đều đặt điều kiện: huy động vốn từ nhiều người, giữ và chuyển tiền của người khác, và đưa thực phẩm tươi sống ra thị trường. Mỗi hoạt động này, nếu nền tảng tự nhận làm, đều kéo theo một loại giấy phép hoặc một loại trách nhiệm pháp lý mà một đồ án tốt nghiệp không thể đáp ứng.
Trong quá trình xây dựng, phạm vi của hệ thống đã ba lần dịch chuyển: từ một sàn giao dịch giữ tiền và ký hợp đồng, sang một công cụ thuần thông tin không chạm vào dòng tiền, rồi quay lại mô hình có bên thứ ba giữ tiền, và đến phiếu v1.4 thì việc bán chuyển từ gian hàng bán lẻ sang đặt trước sỉ có cọc. Mỗi lần dịch chuyển kéo theo hàng chục quy tắc nghiệp vụ phải viết lại. Nguyên nhân gốc không nằm ở kỹ thuật mà nằm ở chỗ chưa có một văn bản nào phát biểu dứt khoát nền tảng nhận làm gì và không nhận làm gì.
Hệ quả cụ thể của việc thiếu ranh giới gồm ba thứ. Thứ nhất, tài liệu nghiệp vụ phình ra vì mọi tình huống đều được coi là trách nhiệm của nền tảng, kể cả tranh chấp dân sự giữa hai bên. Thứ hai, nhóm không trả lời được câu hỏi rủi ro pháp lý nằm ở đâu, vì không biết mình đang đứng ở vai nào. Thứ ba, khi đứng trước hội đồng, không có cách nào chứng minh rằng phạm vi hiện tại là kết quả của một lựa chọn có cân nhắc chứ không phải là thứ còn lại sau khi cắt bớt cho kịp tiến độ.
Câu hỏi mà tài liệu này phải trả lời được trong một câu CrabShare là ai trong quan hệ giữa nhà đầu tư và người nuôi, và trách nhiệm của nền tảng dừng lại ở đâu?
2. Ràng buộc chi phối lựa chọn
Không gian lựa chọn của dự án bị bó lại bởi năm ràng buộc dưới đây. Chúng không phải là giả định của nhóm mà là điều kiện bên ngoài, kiểm chứng được, và chính chúng loại bỏ phần lớn các phương án trước khi bàn tới kỹ thuật.
Ràng buộc | Nội dung | Hệ quả đối với thiết kế
Giấy phép trung gian thanh toán | Nghị định 52/2024/NĐ-CP đặt điều kiện cho dịch vụ ví điện tử, hỗ trợ thu hộ chi hộ và cổng thanh toán, trong đó có yêu cầu vốn điều lệ 50 tỷ đồng. | Nền tảng không thể tự giữ tiền của nhà đầu tư trên tài khoản của mình.
Khuôn khổ thử nghiệm fintech | Nghị định 94/2025/NĐ-CP có hiệu lực 01/7/2025 cho phép thử nghiệm cho vay ngang hàng, nhưng yêu cầu việc giải ngân và thanh toán phải thực hiện qua tài khoản thanh toán. | Ngay cả trong cơ chế thử nghiệm, nền tảng vẫn không được là nơi tiền dừng lại.
Ranh giới hoạt động quản lý quỹ | Năm 2022 UBCKNN cảnh báo một số nền tảng huy động vốn qua hợp đồng hợp tác kinh doanh vì có dấu hiệu quản lý quỹ và quản lý danh mục đầu tư khi chưa được cấp phép. | Nền tảng không được hứa lợi nhuận, không được quản lý vốn thay nhà đầu tư, không được quyết định thay họ.
An toàn thực phẩm | Luật An toàn thực phẩm 2010 đặt trách nhiệm ghi nhãn, hạn sử dụng và điều kiện bảo quản lên tổ chức, cá nhân sản xuất kinh doanh thực phẩm. | Trách nhiệm này thuộc về bên trực tiếp nuôi và bán, không thuộc về nền tảng công nghệ.
Nguồn lực đồ án | Một kỳ triển khai, nhóm sinh viên, không có pháp nhân được cấp phép, không có vốn thật. | Mọi phương án đòi hỏi giấy phép hoặc pháp nhân đặc thù đều nằm ngoài tầm thực hiện.
3. Các phương án đã cân nhắc
Bốn phương án dưới đây đều đã được xem xét nghiêm túc, mỗi phương án đều có tiền lệ thực tế ở Việt Nam hoặc nước ngoài. Chúng được trình bày đầy đủ kèm nhược điểm để cho thấy quyết định cuối cùng là kết quả của việc loại trừ có lý do, không phải là lựa chọn mặc định.
Phương án A — Sàn giao dịch đầy đủ
Nền tảng nhận tiền của nhà đầu tư vào tài khoản của mình, đứng tên trong hợp đồng với cả hai bên, quản lý việc chi tiền cho người nuôi, tổ chức bán hàng và chia lợi nhuận. Đây là mô hình trực quan nhất với người dùng vì chỉ có một đối tác duy nhất để tin cậy.
Ưu: trải nghiệm liền mạch, nền tảng kiểm soát toàn bộ dòng tiền nên số liệu quyết toán chắc chắn đúng.
Ưu: dễ xử lý tranh chấp vì nền tảng là một bên trong hợp đồng.
Nhược: cần giấy phép trung gian thanh toán với điều kiện vốn điều lệ 50 tỷ đồng theo Nghị định 52/2024.
Nhược: việc đứng ra huy động vốn của nhiều người rồi tự quản lý dễ bị xếp vào hoạt động quản lý quỹ, đúng loại hành vi UBCKNN đã cảnh báo năm 2022.
Nhược: nền tảng gánh toàn bộ trách nhiệm dân sự khi lô cua thất bại.
Phương án B — Công cụ thuần thông tin
Nền tảng chỉ đăng tin cơ hội góp vốn, cung cấp mẫu hợp đồng để hai bên tải về, và hiển thị nhật ký nuôi do người nuôi tự khai. Tiền chuyển thẳng từ nhà đầu tư sang người nuôi, nền tảng không biết và không cần biết. Đây chính là phương án nhóm đã triển khai ở bản PRD V6 đến V10.
Ưu: rủi ro pháp lý gần như bằng không, nền tảng chỉ là nơi đăng tin.
Ưu: khối lượng triển khai nhỏ, chắc chắn hoàn thành trong một kỳ.
Nhược: không giải được bài toán cốt lõi là niềm tin. Nhà đầu tư chuyển tiền xong không có cơ chế nào ngăn người nuôi sử dụng sai mục đích hoặc biến mất.
Nhược: doanh thu quyết toán hoàn toàn dựa trên lời khai của bên có lợi ích trong con số đó.
Nhược: giá trị công nghệ thấp, phần đóng góp của đồ án mỏng.
Phương án C — Công cụ điều phối, bên thứ ba có giấy phép giữ tiền
Tiền của nhà đầu tư vào một tài khoản chuyên dùng do một tổ chức trung gian thanh toán đã được cấp phép quản lý, mở riêng cho từng lô. Nền tảng không chạm vào tiền nhưng nắm toàn bộ logic nghiệp vụ: tính các mốc giải ngân, đối soát giao dịch, phát lệnh chi cho bên giữ tiền, tính quyết toán. Hợp đồng vẫn là quan hệ trực tiếp giữa nhà đầu tư và người nuôi, nền tảng chỉ cung cấp mẫu và lưu bản ký.
Ưu: giải được bài toán niềm tin mà không cần giấy phép, vì bên giữ tiền là bên đã có giấy phép.
Ưu: mọi khoản thu chi đều có chứng từ ngân hàng nên số liệu quyết toán kiểm chứng được.
Ưu: phần đóng góp công nghệ của đồ án nằm đúng chỗ — điều phối, đối soát, xác thực bằng chứng.
Nhược: phụ thuộc vào một nhà cung cấp bên ngoài, và chưa nhà cung cấp nào công bố thời gian giữ tiền tối đa.
Nhược: phát sinh phí giao dịch trên mỗi lệnh thu và lệnh chi.
Nhược: phải làm việc với môi trường thử nghiệm của nhà cung cấp, không chạy được tiền thật trong phạm vi đồ án.
Phương án D — Hợp tác với công ty quản lý quỹ được cấp phép
Định tuyến toàn bộ quan hệ góp vốn qua một công ty quản lý quỹ có giấy phép, nền tảng chỉ là giao diện. Đây là con đường một số nền tảng đầu tư trong nước đã chọn sau cảnh báo của UBCKNN.
Ưu: đúng pháp lý một cách triệt để nhất trong bốn phương án.
Nhược: đòi hỏi một hợp đồng thương mại với tổ chức được cấp phép, nằm hoàn toàn ngoài tầm của một nhóm sinh viên.
Nhược: sản phẩm góp vốn vào một lô cua cụ thể không khớp với danh mục sản phẩm mà các công ty quản lý quỹ đang phân phối.
Nhược: nếu định tuyến qua quỹ thì phần lớn logic nghiệp vụ của đồ án bị chuyển sang phía đối tác, đồ án không còn gì để xây.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí dưới đây được đặt ra trước khi chấm, áp dụng như nhau cho cả bốn phương án. Thang điểm từ 1 đến 5, điểm cao là tốt. Trọng số phản ánh thứ tự ưu tiên của dự án: một phương án không hợp pháp thì không còn gì để bàn, nên tiêu chí pháp lý có trọng số cao nhất.
Tiêu chí | Trọng số | A. Sàn đầy đủ | B. Thuần thông tin | C. Bên thứ ba giữ tiền | D. Qua quỹ
Khả thi về pháp lý | 35% | 1 | 5 | 4 | 5
Giải được bài toán niềm tin | 25% | 5 | 1 | 4 | 4
Khả thi trong phạm vi đồ án | 20% | 1 | 5 | 4 | 1
Giá trị công nghệ của đóng góp | 15% | 4 | 2 | 5 | 1
Chi phí vận hành | 5% | 2 | 5 | 3 | 2
Điểm có trọng số | 100% | 2,50 | 3,55 | 4,10 | 3,20
Phương án B đạt điểm cao ở hai tiêu chí đầu nhưng thất bại ở tiêu chí quan trọng thứ hai: nó không giải quyết được vấn đề mà dự án sinh ra để giải quyết. Phương án D đúng pháp lý nhưng không thực hiện được và làm rỗng phần đóng góp của đồ án. Phương án A bị loại ngay ở tiêu chí đầu tiên. Phương án C không phải là phương án tốt nhất ở bất kỳ tiêu chí đơn lẻ nào, nhưng là phương án duy nhất không có điểm liệt ở tiêu chí nào.
5. Phương án được chọn và lý do
Quyết định Chọn phương án C. CrabShare là công cụ điều phối và đối soát, không phải sàn giao dịch. Tiền của lô, gồm tiền góp của nhà đầu tư và tiền cọc, tiền hàng của khách mua sỉ, do một tổ chức trung gian thanh toán được cấp phép giữ trên tài khoản chuyên dùng của từng lô. Hợp đồng là quan hệ dân sự trực tiếp giữa nhà đầu tư và người nuôi.
Lý do chọn không phải vì phương án C tốt nhất ở mọi mặt, mà vì nó là phương án duy nhất thoả đồng thời hai điều kiện cứng: không đòi hỏi giấy phép mà nhóm không có, và vẫn đặt được một bên trung lập giữa nhà đầu tư và người nuôi. Ba phương án còn lại đều hỏng ít nhất một trong hai điều kiện đó.
Những đánh đổi đã chấp nhận
Chọn phương án C nghĩa là chấp nhận ba thứ, và nhóm nêu rõ ở đây thay vì giấu đi. Thứ nhất, hệ thống phụ thuộc vào một nhà cung cấp bên ngoài mà nhóm không kiểm soát được chính sách, kể cả thời gian giữ tiền tối đa — không nhà cung cấp nào công bố con số này. Thứ hai, mỗi lệnh thu và lệnh chi đều phát sinh phí, và phí này do CrabShare chịu, bù lại bằng khoản phí mở lô thu trên mỗi đợt huy động. Thứ ba, trong phạm vi đồ án toàn bộ luồng tiền chạy trên môi trường thử nghiệm, nên kết quả chứng minh được tính đúng đắn của quy trình chứ chưa chứng minh được độ ổn định khi có tiền thật.
6. Ranh giới cụ thể
6.1 Bốn việc CrabShare đảm nhiệm
Kết nối và công bố cơ hội. Người nuôi tạo một lô theo hàng hộp, kèm Chi phí chuẩn, giá bán mỗi kg (có gợi ý của module giá), giá sàn, ngưỡng tỷ lệ sống cùng các bậc thù lao, bán kính giao hàng và các mốc giải ngân dự kiến. Nền tảng kiểm tra tính đầy đủ của hồ sơ, quản trị viên duyệt, rồi công bố cho nhà đầu tư chọn hàng hộp và cho khách mua sỉ đặt trước có cọc. Lô chỉ mở khi vốn đã xác nhận đạt vốn tối thiểu khả thi và tỷ lệ đặt trước đạt mức tối thiểu do quản trị viên cấu hình; nếu không, tiền góp và tiền cọc được hoàn. Vốn đóng ở mức giữa vốn tối thiểu khả thi và vốn mục tiêu thì chỉ các hộp được cấp vốn đưa vào nuôi, phần vốn không quy đổi được thành hộp (nếu có) được hoàn lại.
Sinh hồ sơ và mẫu hợp đồng. Nền tảng tạo sẵn bản hợp đồng đã điền các thông số của lô, gồm quy tắc phân bổ lỗ, giá sàn và các bậc thù lao, để các bên ký số tuần tự qua dịch vụ ký số Viettel (môi trường sandbox). Nền tảng lưu bản ký làm bằng chứng, không phải là một bên ký.
Theo dõi tiến độ và ghi nhận bằng chứng. Nền tảng nhận nhật ký, sự kiện hộp và ảnh chụp trực tiếp trong ứng dụng, hoặc dữ liệu gửi qua một API nhận dữ liệu từ tool giả lập thiết bị và camera; chấm điểm rủi ro của bằng chứng; cho nhà đầu tư xem chi tiết hộp trong các hàng hộp của mình, còn người khác chỉ thấy số liệu cấp lô.
Tính toán và phát lệnh. Nền tảng tính các mốc giải ngân, đối soát giao dịch ngân hàng qua webhook (tiền góp, tiền cọc và tiền hàng), tính quyết toán khi lô đóng, và sau khi quản trị viên duyệt thì phát lệnh chi cho tổ chức giữ tiền thực hiện.
6.2 Bảy việc CrabShare không đảm nhiệm
Mỗi dòng dưới đây đều có một lý do đứng sau. Danh sách này có giá trị ngang với danh sách việc làm, vì nó là thứ ngăn hệ thống phình ra và là thứ trả lời câu hỏi trách nhiệm pháp lý dừng ở đâu.
Không làm | Vì sao
Giữ tiền của người dùng trên tài khoản của CrabShare | Đây là dịch vụ trung gian thanh toán có điều kiện theo Nghị định 52/2024, trong đó có yêu cầu vốn điều lệ 50 tỷ đồng. Nền tảng không đáp ứng được nên chuyển việc này cho tổ chức đã được cấp phép.
Là một bên trong hợp đồng góp vốn | Quan hệ góp vốn là quan hệ dân sự giữa nhà đầu tư và người nuôi. Nếu nền tảng ký vào đó thì nền tảng trở thành bên chịu trách nhiệm khi lô thất bại, và việc huy động vốn của nhiều người về một đầu mối dễ bị xếp vào hoạt động quản lý quỹ chưa được cấp phép.
Bảo đảm lợi nhuận hoặc cam kết hoàn vốn | Bảo đảm lợi nhuận là dấu hiệu rõ nhất của hoạt động quản lý quỹ và quản lý danh mục đầu tư. Nền tảng không hứa con số nào và không hiển thị lợi nhuận dự kiến hay lợi suất (TL-05 mục 8). Giá sàn của đơn hàng cuối do bên thu mua cam kết, nền tảng không bảo lãnh.
Trực tiếp nuôi cua hoặc điều hành trại | Nền tảng không có năng lực kỹ thuật và không hiện diện tại địa điểm nuôi. Mọi quyết định kỹ thuật thuộc về người nuôi, và trách nhiệm về chất lượng, an toàn thực phẩm cũng vậy.
Trực tiếp bán hàng, vận chuyển và thu tiền hàng | Người nuôi là bên đặt giá, tổ chức giao hàng trong bán kính của trại và chịu trách nhiệm về hàng hoá. Nền tảng chỉ cung cấp kênh đặt trước sỉ có cọc (phiếu v1.4 đã bỏ gian hàng bán lẻ và giỏ hàng), ghi số kg cân khi giao, mã QR của đơn và cơ chế đối soát để biết tiền đã thực về hay chưa.
Phân xử tranh chấp thay cơ quan tài phán | Nền tảng cung cấp dữ liệu và bằng chứng đã ghi nhận để hai bên tự thương lượng, và cung cấp cùng bộ dữ liệu đó cho cơ quan có thẩm quyền nếu được yêu cầu. Nền tảng không ra phán quyết và không cưỡng chế bên nào.
Tài trợ tài sản cố định cho người nuôi | CrabShare tài trợ VỐN LƯU ĐỘNG cho một chu kỳ sản xuất, không tài trợ tài sản cố định. Ngân sách của một lô không được chứa khoản mua tài sản dùng cho nhiều vụ, chỉ chứa phần khấu hao phân bổ cho chu kỳ đó. Hai lý do: nếu gộp giá mua thiết bị vào lô đầu thì nhà đầu tư lô đó trả toàn bộ tài sản mà hàng chục lô sau dùng miễn phí; và một sản phẩm tài trợ thiết bị có lịch hoàn trả cố định kèm tài sản bảo đảm là một khoản vay, rơi vào phạm vi cho vay ngang hàng của Nghị định 94/2025/NĐ-CP. Người nuôi chưa đủ thiết bị vẫn tham gia được bằng cách THUÊ, vì tiền thuê là chi phí của đúng chu kỳ đó.
6.3 Ai chịu trách nhiệm việc gì
Bảng dưới đây gán trách nhiệm cuối cùng cho từng hoạt động. Một hoạt động chỉ có một bên chịu trách nhiệm cuối cùng; các bên khác có thể tham gia nhưng không gánh hậu quả.
Hoạt động | Bên chịu trách nhiệm cuối cùng | Vai trò của CrabShare
Quyết định góp vốn vào lô nào | Nhà đầu tư | Cung cấp thông tin đầy đủ và trung thực
Kỹ thuật nuôi và chất lượng cua | Người nuôi | Ghi nhận bằng chứng, không can thiệp kỹ thuật
An toàn thực phẩm, ghi nhãn, hạn sử dụng | Người nuôi | Yêu cầu khai báo và hiển thị thông tin
Giữ tiền và thực hiện lệnh chuyển | Tổ chức trung gian thanh toán được cấp phép | Phát lệnh, không cầm tiền
Nội dung và hiệu lực hợp đồng | Hai bên ký | Cung cấp mẫu, lưu bản ký
Tính toán quyết toán | CrabShare | Tính theo công thức công khai trên dữ liệu đã đối soát
Bán và giao hàng cho khách mua sỉ | Người nuôi | Cung cấp kênh đặt trước có cọc, ghi số kg cân khi giao, mã QR của đơn và đối soát tiền về; không bán, không giao hàng
Mua phần dư theo giá sàn qua đơn hàng cuối | Bên cam kết thu mua, nằm ngoài hệ thống | Công bố giá sàn trước khi gọi vốn và ghi nhận đơn hàng cuối có hoá đơn; không bảo lãnh giá sàn
Phần lỗ vượt quá vốn đã góp của nhà đầu tư | Người nuôi | Tính phân bổ lỗ theo quy tắc đã ghi trong mẫu hợp đồng; nền tảng không chịu phần nào
Nhận diện cua trong ảnh | CrabShare, với mô-đun nhận diện cua của nhóm | Chỉ kiểm tra trong hộp có cua hay không; kết quả là một tín hiệu của điểm rủi ro, không tự loại bằng chứng
Xét bằng chứng nuôi bị gắn cờ | Người thẩm định bằng chứng (quyền Evidence Reviewer của quản trị viên nền tảng) | Chỉ xác nhận bằng chứng đạt hay không đạt tiêu chí kỹ thuật; việc mốc mở là hệ quả tự động của quy tắc, không phải quyết định của người
Nộp thuế phát sinh từ lô | Người nuôi, với tư cách bên kê khai | Tính, trích khoản thuế tại tài khoản của lô và phát lệnh; không khấu trừ và không nộp thay
Giải quyết tranh chấp | Hai bên, hoặc cơ quan tài phán | Cung cấp dữ liệu, không phán quyết
6.4 Vì sao có quyền Người thẩm định bằng chứng mà ranh giới vẫn giữ được
Việc mở mốc giải ngân phụ thuộc vào bằng chứng nuôi, và bằng chứng thì có lúc không rõ đạt hay không đạt. Ba cách xử lý đều có vấn đề: để nhà đầu tư tự duyệt thì lô có ba mươi người sẽ tắc; để hệ thống tự động từ chối theo ngưỡng thì sẽ cắt vốn nhầm một lô đang nuôi thật và hậu quả là đàn cua đói; để quyền quản trị chung kiêm luôn việc này thì vừa quá rộng quyền vừa sai chuyên môn.
Giải pháp là một quyền riêng với phạm vi hẹp, phiếu v1.4 gọi là Người thẩm định bằng chứng (Evidence Reviewer) và gắn cho tài khoản quản trị viên được chỉ định chứ không thêm actor mới: chỉ xem được bằng chứng của lô đang có hồ sơ gắn cờ, không xem được hồ sơ định danh, không nhìn thấy số tiền của lô, không sửa được dữ liệu, và chỉ ghi được một trong ba kết luận là đạt, không đạt, hoặc cần bổ sung. Họ không quyết định có chi tiền hay không — mốc mở ra là hệ quả tự động của quy tắc. Nhờ vậy nền tảng vẫn không phân xử.
Về khối lượng, đây không phải một phân hệ mới. Với một trăm lô mỗi tháng và ba mốc mỗi lô là ba trăm bộ bằng chứng; ngưỡng gắn cờ đặt quanh năm phần trăm thì còn khoảng mười lăm bộ phải xem bằng mắt, tức khoảng một giờ mỗi tháng. Công việc này song song hoàn toàn nên thêm người là thêm năng lực tuyến tính. Hai điều kiện để nó không phình: không tạo màn hình riêng, chỉ thêm bộ lọc hồ sơ gắn cờ vào trang quản trị đã có; và hồ sơ được phân công tự động theo hàng đợi kèm luật tránh xung đột lợi ích, người xét không được xét lô mình có góp vốn.
6.5 Thứ bậc tài liệu và cách xử lý mâu thuẫn
Dự án hiện có ba lớp tài liệu mô tả cùng một hệ thống, và chúng không phải lúc nào cũng khớp nhau. Nếu không quy định trước lớp nào thắng thì mỗi lần phát hiện lệch lại mất một buổi tranh luận, và tệ hơn là mỗi người sửa một nơi khác nhau. Thứ bậc dưới đây áp cho toàn bộ dự án.
Lớp | Vai trò | Khi mâu thuẫn thì xử lý thế nào
Phiếu đăng ký đề tài | Văn bản đăng ký với nhà trường. Ghi phạm vi, mục tiêu và các cam kết ban đầu. Nhà trường cho phép nhóm đề xuất sửa nội dung, nên đây là văn bản SỬA ĐƯỢC chứ không phải hằng số. | Sửa được, nhưng phải sửa ra mặt giấy. Khi một tài liệu quyết định đi khác Phiếu, nêu rõ chỗ khác và lý do ngay trong tài liệu đó, rồi gom vào một phụ lục điều chỉnh Phiếu trình giảng viên hướng dẫn. Điều cấm là im lặng đi khác, không phải việc sửa.
Tài liệu quyết định (TL) | GỐC NGHIỆP VỤ. Mỗi tài liệu chốt một quyết định kèm phương án đã loại và lý do. | Thắng khi mâu thuẫn với PRD. Lý do: tài liệu quyết định chứa lập luận, PRD chỉ chứa kết luận; khi hai bên lệch thì bên có lập luận là bên đã được suy nghĩ kỹ hơn.
PRD và bộ quy tắc nghiệp vụ | Bản dẫn xuất. Diễn đạt các quyết định thành quy tắc để đặc tả và lập trình. | Phải sửa theo tài liệu quyết định, không được giữ bản cũ. Mỗi quy tắc nghiệp vụ phải trỏ về đúng một tài liệu quyết định; quy tắc không trỏ về đâu là quy tắc chưa có ai chịu trách nhiệm.
Đặc tả và mã nguồn | Lớp thực thi. | Theo PRD. Phát hiện lệch thì sửa ngược lên chứ không vá tại chỗ.
Có một lý do thực tế khiến tài liệu quyết định phải là gốc chứ không phải PRD: bản PRD hiện tại được viết cho mô hình nền tảng không chạm tiền, trong khi dự án đã chuyển sang mô hình bên thứ ba giữ tiền. Một loạt quy tắc trong đó đang nói ngược với thiết kế hiện hành. Nếu lấy PRD làm gốc thì phải kéo ngược toàn bộ thiết kế về một mô hình đã bị loại bỏ. Toàn bộ chỗ lệch giữa ba lớp tài liệu được liệt kê ở một chỗ duy nhất là sổ xung đột kèm theo bộ tài liệu này; mỗi dòng có một ô quyết định, và khi ô đó được điền thì cả ba lớp được sửa cùng lúc chứ không sửa lẻ. Mã BR-xx dẫn trong các TL là mã của bộ quy tắc PRD cũ; tài liệu thiết kế CSDL nay đánh mã quy tắc dữ liệu riêng là DR-nn, kèm cột “Mã cũ” giữ mã của các bản trước của chính tài liệu đó, nên mã BR trong TL và mã DR trong tài liệu CSDL là hai danh mục khác nhau. Danh mục BR duy nhất sẽ được lập trong SRS, kèm bảng ánh xạ từ mã cũ; trong lúc chờ, mỗi chỗ dẫn mã BR trong TL được đọc theo mục TL định nghĩa quy tắc đó.
7. Đo lường
Ranh giới vai trò là một quyết định thiết kế, nên nó cũng phải đo được. Bốn chỉ số dưới đây cho biết ranh giới đang giữ được hay đang bị xói mòn trong lúc vận hành.
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Tỷ lệ dòng tiền có chứng từ đối soát | Số giao dịch khớp tự động qua dữ liệu ngân hàng chia tổng số giao dịch | Trên 95% | Thấp nghĩa là nền tảng đang phải tin vào lời khai, tức đang mất vai trò đối soát
Số lần can thiệp thủ công trên mỗi lô | Đếm các thao tác quản trị viên phải sửa dữ liệu bằng tay | Dưới 2 lần | Cao nghĩa là quy trình chưa đủ chặt và nền tảng đang làm thay việc của bên khác
Tỷ lệ tranh chấp phải đưa ra ngoài nền tảng | Số vụ hai bên không tự giải quyết được chia tổng số lô đã đóng | Dưới 5% | Cao nghĩa là bằng chứng ghi nhận chưa đủ để hai bên tự thương lượng
Số yêu cầu vượt phạm vi bị từ chối | Đếm các yêu cầu của người dùng rơi vào danh sách bảy việc không làm | Theo dõi xu hướng | Tăng liên tục ở một hạng mục là dấu hiệu ranh giới đặt sai chỗ và cần xem lại
8. Điều không được làm khi vận dụng tài liệu này
Ranh giới chỉ có tác dụng nếu nó được giữ cả khi bất tiện. Bốn điều dưới đây là những chỗ mà sức ép thực tế sẽ đẩy nhóm vượt ranh giới, và tài liệu này nêu trước để có căn cứ từ chối.
Không nhận giữ tiền tạm thời "cho nhanh" khi bên thứ ba gặp sự cố. Một lần ngoại lệ là một lần nền tảng trở thành nơi tiền dừng lại, và toàn bộ lập luận pháp lý ở mục 2 sụp đổ.
Không đưa ra lời khuyên nên góp vào lô nào. Xếp hạng, gợi ý ưu tiên hay chấm điểm hấp dẫn của lô đều là hành vi tư vấn đầu tư. Nền tảng chỉ hiển thị dữ liệu và để nhà đầu tư tự so sánh. Khoảng giá mà module giá gợi ý (phiếu v1.4) là gợi ý giá bán cho người nuôi khi đặt giá, không phải gợi ý đầu tư, và không bao giờ được hiển thị thành lợi nhuận dự kiến hay lợi suất.
Không dùng số liệu rủi ro của bằng chứng để xếp hạng công khai người nuôi. Khi một con số được dùng để đánh giá con người, dữ liệu đầu vào sẽ bắt đầu bị bóp méo và cả cơ chế theo dõi mất giá trị. Điểm rủi ro chỉ dùng để mở hoặc khoá mốc giải ngân của chính lô đó.
Không đứng ra thương lượng hộ hoặc ép một bên nhận thoả thuận. Nền tảng cung cấp dữ liệu và dừng lại ở đó; vượt qua là nhận trách nhiệm của một bên trong tranh chấp.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Các viện dẫn pháp lý trong tài liệu này do nhóm tự tra cứu và ghi kèm ngày tra cứu, chưa qua thẩm định của người có chuyên môn pháp luật. Chúng đủ để giải thích lựa chọn thiết kế, chưa đủ để làm cơ sở pháp lý khi vận hành thật.
Chưa có hợp đồng hay xác nhận nào từ một tổ chức trung gian thanh toán về việc nhận giữ tiền theo mô hình một tài khoản cho mỗi lô. Toàn bộ luồng tiền hiện chạy trên môi trường thử nghiệm.
Thời gian giữ tiền tối đa mà các nhà cung cấp cho phép không được đơn vị nào công bố, nên con số trong thiết kế là ước lượng theo chu kỳ nghiệp vụ.
Mô-đun nhận diện cua của nhóm (chỉ kiểm tra trong hộp có cua hay không) chưa được đánh giá theo ngưỡng của phiếu v1.4 là precision ≥ 0,85 và recall ≥ 0,80 trên tập kiểm tra tách riêng; khi chưa đạt, kết quả chỉ được dùng như tín hiệu yếu.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Những câu hỏi thiết kế từng để ngỏ ở bản trước nay đã được trả lời ngay trong mục 6: ranh giới với tài sản cố định ở 6.2, vai trò xét bằng chứng ở 6.3 và 6.4, nghĩa vụ thuế ở 6.3. Phần còn lại dưới đây đều cần một bên ngoài nhóm mới hoàn tất được.
Liên hệ ít nhất hai tổ chức trung gian thanh toán để xác nhận khả năng mở tài khoản chuyên dùng theo lô, thời gian giữ tiền cho phép, và khả năng nộp thuế điện tử thay cho người nuôi.
Xác nhận với trại đã phỏng vấn các trường dữ liệu mà hệ thống của trại hoặc tool giả lập thiết bị và camera sẽ gửi qua API nhận dữ liệu chung: mã phiên bằng chứng, thời điểm chụp, định danh thiết bị, số hộp.
Xin ý kiến người có chuyên môn pháp luật về ba điểm: hình thức hợp đồng giữa nhà đầu tư và người nuôi, ranh giới giữa việc hiển thị khoảng giá gợi ý, giá sàn và hành vi tư vấn đầu tư, và việc hộ kinh doanh có được coi là tổ chức theo điểm c khoản 5 Điều 7 Nghị định 126/2020/NĐ-CP hay không.
Đưa bảy điều không làm vào điều khoản của mẫu hợp đồng, để ranh giới có hiệu lực pháp lý chứ không chỉ nằm trong tài liệu nội bộ.
