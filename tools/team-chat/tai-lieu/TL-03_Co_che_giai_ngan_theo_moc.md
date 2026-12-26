# TL-03_Co_che_giai_ngan_theo_moc

TL-03
Cơ chế giải ngân theo mốc
Góp vốn một lần, chi cho người nuôi nhiều lần: chia theo nguyên tắc nào, mở mốc bằng điều kiện gì, và xử lý ra sao khi mốc không đạt
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Quy tắc chia đợt chi cho người nuôi và quy tắc chia tiền về cho nhà đầu tư. Không bao gồm hạ tầng giữ tiền (xem TL-02) và cơ chế xác thực bằng chứng (xem TL-04).
Căn cứ | TL-01 mục 6.1 — nền tảng tính toán và phát lệnh; TL-02 mục 6.2 — dòng tiền giải ngân
Trạng thái | Đã chốt nguyên tắc, các tham số cần hiệu chỉnh bằng dữ liệu thật
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – áp dụng quyết định của nhóm về điều kiện mở Lô, Standard Cost dùng không hết, khấu hao, đơn có hoá đơn và biểu quyết đổi mốc (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Vốn của một lô được huy động trong một đợt mở ngắn, ba đến bảy ngày, và khoá lại thành một khoản duy nhất. Nhưng người nuôi không cần toàn bộ khoản đó ngay ngày đầu: tiền giống và thiết bị cần ngay khi thả, tiền thức ăn rải đều suốt chu kỳ, một phần chi phí chỉ phát sinh ở giai đoạn thu hoạch. Câu hỏi là chia khoản vốn đó thành mấy đợt, mỗi đợt bao nhiêu, và mở đợt sau bằng điều kiện gì.
Hai cực đều hỏng. Chi hết một lần thì toàn bộ rủi ro dồn vào ngày đầu tiên: nhà đầu tư mất khả năng dừng lỗ ngay khi có dấu hiệu bất thường, và mô hình quay về đúng tình trạng của phương án chuyển thẳng đã bị loại ở TL-02. Chi quá nhỏ giọt thì người nuôi không mua nổi giống, phải tự ứng vốn, và mô hình mất lý do tồn tại — vì lý do tồn tại của nó là người nuôi không có vốn.
Có một ràng buộc nữa ít được để ý nhưng quyết định rất nhiều: mỗi lệnh chi đều phát sinh phí, và theo TL-02 phí này do CrabShare chịu. Số đợt chi vì vậy không thể tuỳ ý tăng lên.
Bốn câu hỏi mà tài liệu này phải trả lời Chia mấy đợt? Mỗi đợt bao nhiêu? Mở đợt sau bằng điều kiện gì? Khi điều kiện không đạt mà cua đang sống trong bể thì xử lý thế nào?
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Chu kỳ nuôi rất ngắn | Mô hình vỗ béo và cua lột có chu kỳ từ thả tới thu hoạch chỉ 2–4 tuần. | Không có chỗ cho nhiều mốc. Một lô hai tuần không thể có năm đợt chi cách nhau ba ngày.
Cơ cấu chi phí lệch về đầu kỳ | Với mô hình vỗ béo, tiền mua cua giống chiếm phần lớn giá vốn và phải chi trọn vẹn ngay ngày thả. | Đợt đầu bắt buộc phải lớn, không thể ép xuống một tỷ lệ tròn cho đẹp.
Phí trên mỗi lệnh chi | Tổ chức giữ tiền thu phí theo lệnh; phí do CrabShare chịu và bù bằng phí mở lô. | Số đợt phải hữu hạn, ưu tiên hai tới ba đợt.
Cua là sinh vật sống | Khi đã thả giống, việc dừng cấp vốn không làm đàn cua dừng lại; chúng vẫn cần ăn và vẫn lớn hoặc chết. | Phải có đường xử lý riêng cho tình huống dừng chi giữa chừng, không thể chỉ hoàn tiền rồi bỏ mặc.
Quan hệ dân sự giữa hai bên | Theo TL-01, các mốc nằm trong hợp đồng hai bên ký, nền tảng chỉ đặt hẹn giờ theo con số đó. | Hệ thống không được tự ý đổi mốc; mọi thay đổi phải qua một yêu cầu có phê duyệt của cả hai bên.
3. Các phương án đã cân nhắc
Phương án A — Chi một lần toàn bộ khi khoá vốn
Ngay khi lô đạt vốn tối thiểu khả thi, toàn bộ khoản tiền được chuyển cho người nuôi. Nền tảng chỉ theo dõi tiến độ và quyết toán ở cuối chu kỳ.
Ưu: đơn giản nhất, chỉ một lệnh chi nên phí thấp nhất, không cần cơ chế đánh giá điều kiện mốc.
Ưu: người nuôi hoàn toàn chủ động về dòng tiền, không bị kẹt khi cần chi gấp.
Nhược: rủi ro dồn toàn bộ vào ngày đầu. Nếu người nuôi không thực hiện đúng cam kết, không còn khoản nào để dừng lại.
Nhược: mâu thuẫn với chính lý do chọn mô hình bên thứ ba giữ tiền ở TL-02. Giữ tiền rồi chi hết ngay thì việc giữ không còn ý nghĩa.
Phương án B — Chia đều theo tỷ lệ tròn
Chia cố định thành ba đợt theo tỷ lệ định sẵn, ví dụ 30% — 30% — 40%, áp dụng như nhau cho mọi lô bất kể mô hình nuôi và cơ cấu chi phí.
Ưu: dễ hiểu, dễ giải thích cho người dùng, dễ lập trình.
Ưu: rủi ro được rải đều theo thời gian.
Nhược: con số tròn không khớp với thực tế chi tiêu. Với mô hình vỗ béo, riêng tiền giống đã vượt xa 30%, nên đợt một không đủ để người nuôi mua giống và họ buộc phải tự ứng vốn.
Nhược: tỷ lệ đúng cho lô này sai cho lô khác, vì cơ cấu chi phí khác nhau theo mô hình nuôi.
Nhược: không có cơ sở để giải thích vì sao lại là 30 chứ không phải 40. Khi bị hỏi thì không trả lời được.
Phương án C — Chia theo hạng mục chi phí đến hạn
Không đặt tỷ lệ trước. Mỗi đợt gồm đúng các hạng mục chi phí phát sinh trong cửa sổ thời gian tương ứng, lấy thẳng từ bảng cơ cấu chi phí chuẩn đã khoá khi mở lô. Đợt một gồm toàn bộ tiền giống, thiết bị và thức ăn tuần đầu; các đợt sau gồm phần thức ăn, điện nước và công còn lại theo lịch.
Ưu: tỷ lệ mỗi đợt là hệ quả của số liệu, không phải một con số tự đặt. Khi bị hỏi vì sao đợt một là 58% thì câu trả lời là vì tiền giống và thiết bị cộng lại bằng 58%.
Ưu: tự động thích ứng với từng mô hình nuôi mà không cần cấu hình riêng.
Ưu: gắn trực tiếp với bảng chi phí chuẩn vốn đã là đầu vào của công thức quyết toán, nên không phát sinh nguồn dữ liệu mới.
Nhược: đợt một thường lớn, quanh 55–65%, nên phần vốn chưa được kiểm chứng ở thời điểm chi vẫn nhiều.
Nhược: phụ thuộc vào chất lượng của bảng chi phí chuẩn; nếu người nuôi khai sai cơ cấu thì lịch chi sai theo.
Phương án D — Chi theo yêu cầu phát sinh
Không có lịch trước. Người nuôi gửi yêu cầu chi kèm chứng từ mỗi khi cần, nhà đầu tư hoặc nền tảng duyệt từng yêu cầu.
Ưu: sát thực tế nhất, không chi thừa và không chi thiếu.
Nhược: số lệnh chi không kiểm soát được, phí giao dịch tăng theo.
Nhược: với lô có nhiều nhà đầu tư, việc lấy ý kiến duyệt cho từng yêu cầu là bế tắc vận hành.
Nhược: nhà đầu tư không có chuyên môn nuôi cua nên không có cơ sở để duyệt hay từ chối một khoản mua thức ăn.
Nhược: người nuôi không biết trước khi nào có tiền nên không lập được kế hoạch mua vật tư.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Một lần | B. Tỷ lệ tròn | C. Theo hạng mục | D. Theo yêu cầu
Giảm rủi ro cho nhà đầu tư | 30% | 1 | 4 | 4 | 5
Đủ tiền cho người nuôi đúng lúc | 25% | 5 | 2 | 5 | 3
Giải thích được cơ sở của con số | 20% | 3 | 1 | 5 | 4
Khả thi vận hành, số lệnh hữu hạn | 15% | 5 | 4 | 4 | 1
Tự thích ứng theo mô hình nuôi | 10% | 1 | 1 | 5 | 5
Điểm có trọng số | 100% | 3,00 | 2,60 | 4,55 | 3,70
Phương án B thua ở đúng tiêu chí mà nó tưởng là điểm mạnh. Một tỷ lệ tròn trông có vẻ minh bạch, nhưng khi bị hỏi vì sao lại là con số đó thì không có câu trả lời nào ngoài việc nó nhìn hợp lý. Phương án C ngược lại: tỷ lệ của nó có thể trông kỳ lạ, nhưng luôn truy được về một dòng chi phí cụ thể.
5. Phương án được chọn và lý do
Quyết định Chọn phương án C. Mỗi đợt chi bằng tổng các hạng mục chi phí đến hạn trong cửa sổ tương ứng, lấy từ bảng chi phí chuẩn đã khoá. Số đợt phụ thuộc độ dài chu kỳ: hai tuần thì hai đợt, ba tới bốn tuần thì ba đợt. Đợt đầu chi vô điều kiện sau khi khoá vốn; các đợt sau có cổng bằng chứng.
Lý do chính là khả năng giải thích. Mọi con số trong lịch chi đều truy được về một dòng chi phí mà người nuôi đã khai và nhà đầu tư đã nhìn thấy trước khi góp. Lý do thứ hai là nó không cần cấu hình riêng cho từng mô hình nuôi, mà tự suy ra từ dữ liệu vốn đã phải có.
Đánh đổi đã chấp nhận: đợt một lớn và chưa được kiểm chứng
Đây là điểm yếu thật của phương án và nhóm không giấu. Đợt một thường chiếm 55–65% tổng vốn và được chi trước khi có bất kỳ bằng chứng nuôi nào. Có ba lý do chấp nhận. Thứ nhất, khoản đó là tiền mua giống — không chi thì không có gì để nuôi, nên đây là điều kiện cần của cả mô hình. Thứ hai, nó không phải là hoàn toàn không kiểm chứng: người nuôi phải nộp hoá đơn mua giống và bằng chứng thả giống trong 48 giờ, và chính bộ bằng chứng đó là điều kiện mở đợt hai. Thứ ba, đây là rủi ro đầu tư đúng nghĩa và phải được nói rõ với nhà đầu tư trước khi họ góp, chứ không phải rủi ro cần giấu đi.
6. Thiết kế chi tiết
6.1 Lịch chi theo độ dài chu kỳ
Chu kỳ | Số đợt | Đợt 1 (ngày 0) | Đợt 2 | Đợt 3
Dưới 21 ngày | 2 | Giống, thiết bị, thức ăn tuần 1 | Phần chi phí còn lại, vào giữa chu kỳ | —
Từ 21 ngày trở lên | 3 | Giống, thiết bị, thức ăn tuần 1 | Thức ăn và vận hành giai đoạn giữa | Chi phí thu hoạch và đóng gói
Tỷ lệ của từng đợt không cố định mà bằng tổng các dòng chi phí thuộc đợt đó chia tổng chi phí chuẩn của lô. Hệ thống tính ra tỷ lệ này khi lô được duyệt mở và hiển thị công khai cho nhà đầu tư trước khi họ góp, cùng với ngày dự kiến của từng đợt.
Cần nói rõ ai là người quyết định: hệ thống chỉ ĐỀ XUẤT lịch mốc từ bảng chi phí chuẩn, người nuôi sửa được, hai bên ký, rồi hệ thống mới đặt hẹn giờ theo đúng con số đã ký. Nền tảng không áp đặt mốc cho bất kỳ lô nào, vì mốc là thoả thuận dân sự chứ không phải tham số hệ thống.
Một hạng mục không nằm trong lịch chi này: KHẤU HAO thiết bị. Khấu hao là một hạng mục của Chi phí chuẩn đã khoá để bù hao mòn tài sản của người nuôi, không phải dòng tiền phải chi ra để nuôi con cua — không ai dùng khoản khấu hao để mua thức ăn. Vì nằm trong Chi phí chuẩn, nó đã được tính trong số trừ của công thức Revenue Pool và không bị trừ thêm lần nữa; phần tiền này nằm lại ở tài khoản của lô và được chi cho người nuôi cùng lúc với thù lao ở bước quyết toán (TL-12 mục 6.1). Xếp nhầm khấu hao vào một đợt chi sẽ làm sai cả tỷ lệ các đợt lẫn số tiền người nuôi thực nhận trong lúc nuôi. Ngân sách của lô cũng không bao giờ chứa giá mua thiết bị, chỉ chứa phần khấu hao phân bổ cho chu kỳ.
6.2 Điều kiện mở từng đợt
Đợt | Điều kiện mở | Nếu không đạt
Đợt 1 | Lô đã chốt vốn, tức vốn đã xác nhận đạt vốn tối thiểu khả thi và đạt tỷ lệ đặt trước tối thiểu theo phiếu v1.4, và hợp đồng đã được ký số tuần tự đủ các bên qua dịch vụ ký số Viettel. Không có điều kiện về bằng chứng nuôi vì chưa có gì để chứng minh. | Không phát sinh. Nếu không đạt vốn tối thiểu khả thi hoặc không đạt tỷ lệ đặt trước tối thiểu thì lô không mở, hoàn trả toàn bộ cho nhà đầu tư và cho khách đã đặt cọc.
Đợt 2 | Đã có hoá đơn hoặc biên nhận mua giống; đã có bộ bằng chứng thả giống nộp trong 48 giờ sau đợt 1; bộ bằng chứng định kỳ của giai đoạn đạt ngưỡng rủi ro cho phép theo TL-04; số cua sống khai báo khớp với bằng chứng. | Cảnh báo lần một kèm yêu cầu giải trình trong 72 giờ. Không giải trình được thì chuyển sang luồng dừng chi ở mục 6.4.
Đợt 3 | Như đợt 2, cộng thêm kế hoạch thu hoạch đã được khai báo với ngày dự kiến và sản lượng ước tính. | Như đợt 2.
6.3 Thứ tự dòng tiền khi chia lại cho nhà đầu tư
Theo phiếu v1.4, tiền hàng không còn về rải rác trong nhiều tháng: phần lớn cua đã được đặt trước trong lúc gọi vốn và giao ngay khi thu hoạch, cua kém chất lượng và cua bán lại khi khách bỏ cọc bán qua đơn có hoá đơn, phần dư bán qua đơn hàng cuối khi hết hạn bán. Vì vậy tiền hàng được chia một lần khi quyết toán theo TL-14, sau khi mọi đơn đã qua hạn đổi trả, đơn có hoá đơn và đơn hàng cuối đã thu tiền, và quản trị viên đã duyệt bảng quyết toán. Lý do chỉ tính đơn đã qua hạn đổi trả là để luôn còn tiền trả khách khi có đơn bị hoàn, mà không phải giữ lại một khoản dự phòng tuỳ tiện.
Thứ tự phân bổ quan trọng hơn số tiền. Trước khi chia cho ai, phải trừ hai khoản có thứ tự ưu tiên cao hơn tại tài khoản của lô: tiền hoàn cho khách mua trong hạn đổi trả, và phần thuế phát sinh từ hoạt động của lô theo TL-07. Sau đó hoàn vốn cho nhà đầu tư theo đúng tỷ lệ góp, cho tới khi đủ Chi phí chuẩn đã khoá. Chỉ phần vượt qua mốc đó mới là Revenue Pool; từ đó trích thù lao người nuôi, giảm theo bậc khi tỷ lệ sống dưới ngưỡng, rồi chia phần còn lại theo tỷ lệ vốn. Nếu trả thù lao cho người nuôi trước khi chốt Pool mà cuối kỳ Pool âm thì phải đòi lại khoản đã trả, và trên thực tế không đòi được. Thứ tự đầy đủ nằm ở mục 6.4 của TL-02.
6.4 Khi mốc không đạt: dừng chi không phải là dừng lô
Đây là chỗ dễ thiết kế sai nhất. Khi đợt hai không đạt điều kiện, phản xạ tự nhiên là dừng chi và hoàn tiền còn lại cho nhà đầu tư. Nhưng lúc đó cua đang sống trong bể và là tài sản của chính các nhà đầu tư đó; hoàn tiền rồi bỏ mặc đàn cua là vừa mất tài sản vừa không sạch về trách nhiệm.
Luồng xử lý gồm bốn bước:
Cảnh báo và yêu cầu giải trình trong 72 giờ. Trạng thái của lô chuyển sang "cần giải trình" và hiển thị công khai với nhà đầu tư của lô.
Nếu giải trình được chấp nhận, mốc mở lại và lịch dịch tương ứng, có ghi nhận lý do vào lịch sử của lô.
Nếu không, hệ thống khoá lệnh chi còn lại và kích hoạt thanh lý sớm: thu hoạch đàn cua ở kích cỡ hiện tại và bán ra, dù chưa đạt kích cỡ mục tiêu.
Đơn đặt trước không giao được thì hoàn cọc cho khách trước khi tính Pool (phiếu v1.4). Phần vốn chưa chi được hoàn lại NGUYÊN VẸN theo tỷ lệ góp, không đi qua Revenue Pool. Sau đó Revenue Pool của lô được tính trên phần còn lại, và số trừ trong công thức là CHI PHÍ ĐÃ THỰC CHI, tức các đợt đã giải ngân từ Chi phí chuẩn đã khoá, chứ không phải toàn bộ ngân sách đã khoá. Lô đóng với kết quả thực tế và được ghi nhận như vậy. Đây là trường hợp duy nhất hoàn vốn chưa chi: lô chạy hết chu kỳ thì quyết toán trừ đủ Chi phí chuẩn đã khoá của số hộp được cấp vốn, và phần tiết kiệm, kể cả dự phòng hao hụt chưa dùng, thuộc người nuôi (TL-12 mục 6.1).
Vì sao phải tách phần vốn chưa chi ra khỏi Revenue Pool Lấy một lô góp 100, đã chi 40, còn 60 chưa chi, thanh lý bán được 30. Cách đúng: trả lại 60 chưa chi cộng 30 tiền bán, nhà đầu tư nhận 90 và lỗ 10 — đúng bằng 40 đã tiêu trừ 30 thu được. Cách sai là trả lại 60 rồi vẫn tính Pool bằng 30 trừ 100 ra âm 70: nhà đầu tư vừa được trả lại 60, vừa bị ghi lỗ vì chính 60 đó. Họ bị trừ hai lần cho một khoản tiền chưa bao giờ tiêu. Nguyên tắc: chỉ được trừ cái đã tiêu.
6.4.1 Mẫu văn bản giải trình
Bản giải trình không được để người nuôi viết tự do, vì mỗi người trình bày một kiểu thì không có cách nào đánh giá nhất quán. Hệ thống cung cấp biểu mẫu với các trường bắt buộc dưới đây; thiếu bất kỳ trường nào thì không nộp được.
Trường | Nội dung bắt buộc
Mốc liên quan | Mã lô, số thứ tự đợt, ngày dự kiến mở mốc và điều kiện nào không đạt
Lý do | Nguyên nhân cụ thể, phân loại theo nhóm: thời tiết, dịch bệnh, thiết bị hỏng, nguồn giống, sức khoẻ người nuôi, nguyên nhân khác
Bằng chứng bổ sung | Ảnh, biên nhận, hoặc số đo mới nộp kèm; nếu không có thì phải nêu vì sao không có
Thực trạng đàn cua | Số cá thể còn sống ước tính, tình trạng nước, lần cho ăn gần nhất
Cam kết khắc phục | Việc sẽ làm, mốc thời gian cụ thể, và điều kiện để coi là đã khắc phục
Đề nghị | Một trong ba: xin mở mốc như cũ, xin dời mốc kèm ngày mới, hoặc đề nghị thanh lý sớm
6.4.2 Ai đánh giá bản giải trình
Người đánh giá là Người thẩm định bằng chứng (quyền Evidence Reviewer của quản trị viên nền tảng), theo vai trò đã định ở mục 6.3 và 6.4 của TL-01. Họ chỉ xác nhận bằng chứng có đạt tiêu chí kỹ thuật hay không, không phán xử đúng sai về nghiệp vụ nuôi. Việc mốc mở ra là hệ quả tự động của quy tắc chứ không phải quyết định của người, và đó là cách giữ cho nền tảng vẫn không phân xử tranh chấp.
Ba phương án khác đều đã bị loại và nêu ở đây để khỏi phải hỏi lại: để nhà đầu tư tự duyệt thì lô có nhiều người sẽ tắc vì không lấy đủ ý kiến; để hệ thống tự từ chối theo ngưỡng thì sẽ cắt vốn nhầm một lô đang nuôi thật; để quyền quản trị chung kiêm luôn việc này thì vừa quá rộng quyền vừa sai chuyên môn; vì vậy phiếu v1.4 tách thành một quyền riêng.
6.5 Đổi mốc
Các mốc và điều kiện nằm trong hợp đồng hai bên ký; hệ thống chỉ đặt hẹn giờ theo những con số đó. Khi thực tế lệch — mưa bão kéo dài, cua chậm lớn, giá giống biến động — bên cần thay đổi gửi một yêu cầu nêu rõ mốc nào, đổi thành gì và vì sao. Yêu cầu chỉ có hiệu lực khi bên còn lại chấp thuận; với lô nhiều nhà đầu tư thì theo ngưỡng đa số tính trên tỷ lệ vốn góp đã ghi trong hợp đồng, không tính phần góp của người nuôi và bên liên quan, vì đây là quyết định có xung đột lợi ích (TL-15 mục 6.1, cùng quy tắc với TL-30). Mọi lần đổi đều lưu vào lịch sử của lô và hiển thị công khai. Hệ thống không bao giờ tự đổi mốc.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ mốc mở đúng hạn | Số mốc mở trong ngày dự kiến chia tổng số mốc | Trên 85%
Độ trễ trung bình của mốc | Trung bình số ngày lệch giữa ngày mở thực tế và ngày dự kiến | Dưới 2 ngày
Tỷ lệ lô phải thanh lý sớm | Số lô kích hoạt luồng 6.4 chia tổng số lô đã đóng | Dưới 10%
Tỷ lệ yêu cầu đổi mốc | Số lô có ít nhất một yêu cầu đổi mốc chia tổng số lô | Theo dõi xu hướng; tăng liên tục nghĩa là bảng chi phí chuẩn đang đặt sai
Sai lệch giữa chi thực tế và chi phí chuẩn | Chênh lệch tuyệt đối giữa tổng đã chi và chi phí chuẩn đã khoá, chia chi phí chuẩn | Dưới 10%
8. Điều không được làm
Không giữ tiền của lô lâu hơn cần thiết. Khi lô đủ điều kiện quyết toán theo TL-14 thì lập bảng đề xuất ngay; ngoài hạn đổi trả và cửa sổ phản hồi đã công bố, không có lý do nào để giữ lại, vì giữ lại không tạo ra giá trị nào cho nhà đầu tư và làm tiền nằm lại lâu hơn mức thiết kế ở TL-02.
Không trả thù lao cho người nuôi trước khi hoàn đủ Chi phí chuẩn cho nhà đầu tư và chốt Revenue Pool. Đảo thứ tự này là chuyển rủi ro sang phía nhà đầu tư một cách âm thầm.
Không cho hệ thống tự động đổi mốc, dời hạn hay nới điều kiện, kể cả khi lý do trông hợp lý. Mốc là thoả thuận dân sự, chỉ con người mới đổi được.
Không chi bất kỳ đồng nào trước khi lô chốt vốn, tức vốn đã xác nhận đạt vốn tối thiểu khả thi và đạt tỷ lệ đặt trước tối thiểu theo phiếu v1.4. Chi trước khi đạt vốn tối thiểu khả thi nghĩa là đang dùng tiền của những nhà đầu tư đã góp để đặt cược vào việc sẽ có thêm người góp.
Không dùng tỷ lệ tròn thay cho tỷ lệ tính từ chi phí chuẩn vì thấy con số thật trông khó giải thích. Con số khó giải thích là dấu hiệu bảng chi phí chuẩn có vấn đề, và phải sửa ở đó chứ không sửa ở lịch chi.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Cơ cấu chi phí chuẩn dùng trong tài liệu này dựa trên mô tả của mô hình vỗ béo và cua lột nói chung, chưa hiệu chỉnh bằng số liệu thật của một trại cụ thể. Con số 55–65% cho đợt một là ước lượng, và sau khi loại giá mua thiết bị ra khỏi ngân sách thì tỷ trọng tiền giống nhiều khả năng còn cao hơn.
Ngưỡng 72 giờ cho giải trình và các ngưỡng đo lường ở mục 7 là đề xuất ban đầu, chưa có cơ sở thực nghiệm.
Chưa có con số về mức mất vốn khi thanh lý sớm. Việc này cần một mô phỏng Monte Carlo: cho máy chạy vài nghìn kịch bản với tỷ lệ hao hụt, giá bán, thời điểm bị dừng chi và khối lượng thu được dao động trong khoảng thực tế, mỗi lần ra một con số mất vốn, rồi đọc kết quả dưới dạng một dải chứ không phải một con số duy nhất.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Các câu hỏi thiết kế từng để ngỏ nay đã trả lời trong mục 6: xử lý vốn chưa chi khi thanh lý sớm ở 6.4, mẫu văn bản giải trình ở 6.4.1, người đánh giá giải trình ở 6.4.2, vị trí của khấu hao ở 6.1, và thứ tự có thuế ở 6.3.
Thu thập cơ cấu chi phí thật của ít nhất ba lô nuôi để hiệu chỉnh bảng chi phí chuẩn và tính lại tỷ lệ các đợt.
Chạy mô phỏng Monte Carlo cho kịch bản thanh lý sớm ở từng thời điểm của chu kỳ để đưa ra dải mất vốn, rồi công bố dải đó cho nhà đầu tư trước khi góp và bổ sung vào danh sách rủi ro ở TL-09.
Đưa lịch mốc, điều kiện mốc, luồng thanh lý sớm và biểu mẫu giải trình vào mẫu hợp đồng, để các con số hệ thống dùng có hiệu lực ràng buộc.
Viết kịch bản kiểm thử cho các tình huống biên: mốc đạt một phần, giải trình nộp muộn vài giờ, đổi mốc khi đợt đã mở, thanh lý sớm khi đã có doanh thu một phần.
