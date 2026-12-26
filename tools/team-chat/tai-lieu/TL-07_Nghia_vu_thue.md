# TL-07_Nghia_vu_thue

TL-07
Nghĩa vụ thuế trong quyết toán
Ai kê khai, ai nộp, và vì sao bảng quyết toán phải tách bạch số trước thuế với số sau thuế
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Nghĩa vụ thuế phát sinh từ quan hệ góp vốn và cách hiển thị trên bảng quyết toán. Không bao gồm thuế của hoạt động bán hàng (đơn đặt trước sỉ, đơn có hoá đơn và đơn hàng cuối theo phiếu v1.4).
Căn cứ | TL-01 mục 6.2 — nền tảng không là bên chi trả; TL-05 — quan hệ là hợp đồng hợp tác kinh doanh
Trạng thái | Đã chốt hướng, cần kiểm chứng với cơ quan thuế trước khi vận hành thật
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – đơn có hoá đơn gồm cả cua bán lại khi khách bỏ cọc, theo quyết định của nhóm (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Khi một lô cua quyết toán có lãi, mỗi nhà đầu tư nhận về một khoản tiền. Khoản đó là thu nhập, và thu nhập thì phát sinh nghĩa vụ thuế. Câu hỏi là ai kê khai, ai nộp, và hệ thống hiển thị con số nào cho nhà đầu tư nhìn thấy.
Nếu bảng quyết toán chỉ hiện một con số trần trụi, phần lớn nhà đầu tư sẽ hiểu đó là số họ được nhận và không nghĩ gì thêm. Hệ quả là cả một nhóm người dùng không tuân thủ nghĩa vụ thuế mà không hề biết mình đang không tuân thủ — và họ không biết vì hệ thống đã trình bày theo cách khiến họ không biết. Đây là thiệt hại do thiết kế gây ra, không phải do người dùng cẩu thả.
Ở chiều ngược lại, nếu nền tảng tự khấu trừ thuế rồi nộp thay thì nó đã trở thành bên chi trả, mâu thuẫn trực tiếp với ranh giới đã chốt ở TL-01. Câu hỏi vì vậy nằm đúng giữa hai cái sai.
Câu hỏi mà tài liệu này phải trả lời Nghĩa vụ thuế của khoản chia cho nhà đầu tư thuộc về ai, và nền tảng phải hiển thị những con số nào để người dùng biết mình còn nghĩa vụ gì mà không biến nền tảng thành bên chi trả?
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Nghĩa vụ khai thay, nộp thay | Theo điểm c khoản 5 Điều 7 Nghị định 126/2020/NĐ-CP, tổ chức hợp tác kinh doanh với cá nhân có trách nhiệm khai thuế giá trị gia tăng trên toàn bộ doanh thu của hoạt động hợp tác và khai thay, nộp thay thuế thu nhập cá nhân cho cá nhân hợp tác, bất kể cách phân chia kết quả. | Nghĩa vụ này thuộc về người nuôi với tư cách tổ chức, không thuộc về nền tảng và cũng không thuộc về từng nhà đầu tư.
Tư cách của người nuôi | Theo TL-05, người nuôi phải là hộ kinh doanh, hợp tác xã hoặc doanh nghiệp có mã số thuế. | Chính tư cách này kích hoạt nghĩa vụ khai thay nộp thay ở dòng trên. Nếu người nuôi là cá nhân thuần tuý thì cơ chế này không áp dụng được.
Ranh giới vai trò nền tảng | Nền tảng không nhận, không giữ, không chuyển tiền và không là một bên trong hợp đồng. | Nền tảng không phải bên chi trả nên không có tư cách khấu trừ tại nguồn.
Quản lý thuế với hộ và cá nhân kinh doanh | Thông tư 18/2026/TT-BTC, hiệu lực 05/03/2026, hướng dẫn hồ sơ và thủ tục quản lý thuế với hộ kinh doanh, cá nhân kinh doanh. Văn bản này THAY THẾ Thông tư 40/2021/TT-BTC, vốn đã hết hiệu lực cùng ngày. | Có sẵn khung tính và mẫu biểu cho hoạt động hợp tác kinh doanh, không phải sáng tạo cách tính mới.
Nguồn lực đồ án | Nhóm không có chuyên môn thuế và không có pháp nhân để hỏi cơ quan thuế bằng văn bản. | Thiết kế phải đúng về nguyên tắc và minh bạch về giới hạn, thay vì cố tỏ ra chắc chắn.
3. Các phương án đã cân nhắc
Phương án A — Không đề cập gì tới thuế
Bảng quyết toán hiển thị một con số duy nhất là khoản được chia, hệ thống không nhắc gì tới nghĩa vụ thuế.
Ưu: đơn giản nhất, không phải xử lý gì.
Ưu: giao diện gọn, người dùng không bị rối bởi con số họ không hiểu.
Nhược: khiến cả nhóm người dùng không tuân thủ mà không biết, và hệ thống là nguyên nhân trực tiếp.
Nhược: khi nhà đầu tư bị cơ quan thuế truy thu về sau, họ sẽ quy trách nhiệm cho nền tảng vì nền tảng là nơi họ nhìn thấy con số.
Nhược: người nuôi cũng không được nhắc về nghĩa vụ khai thay nộp thay của chính mình.
Phương án B — Nền tảng khấu trừ tại nguồn và nộp thay
Nền tảng tính phần thuế, trừ ra khỏi khoản chia, rồi nộp vào ngân sách thay cho nhà đầu tư.
Ưu: bảo đảm nghĩa vụ thuế được thực hiện, người dùng không phải làm gì.
Ưu: số liệu tập trung, dễ đối chiếu.
Nhược: khấu trừ tại nguồn là hành vi của bên chi trả. Nền tảng không chi trả và không giữ tiền nên không có tư cách làm việc này.
Nhược: mâu thuẫn trực tiếp với ranh giới ở TL-01, và làm sụp lập luận không phải trung gian tài chính.
Nhược: nhận tiền thuế của người khác rồi nộp hộ là hành vi kéo theo nghĩa vụ và rủi ro riêng.
Phương án C — Người nuôi khai thay và nộp thay, nền tảng hiển thị tách bạch
Người nuôi, với tư cách tổ chức trong hợp đồng hợp tác kinh doanh, thực hiện nghĩa vụ khai thay và nộp thay theo Nghị định 126/2020/NĐ-CP. Nền tảng không khấu trừ gì, nhưng bảng quyết toán hiển thị tách bạch số trước thuế, khoản khấu trừ nếu có và số sau thuế, kèm ghi chú về nghĩa vụ của từng bên.
Ưu: đặt nghĩa vụ vào đúng chủ thể mà pháp luật đã chỉ định, không sáng tạo gì mới.
Ưu: giữ nguyên ranh giới của nền tảng — nền tảng tính và hiển thị, không thu và không nộp.
Ưu: người dùng nhìn thấy đủ thông tin để biết mình còn nghĩa vụ gì.
Nhược: phụ thuộc vào việc người nuôi thực sự thực hiện nghĩa vụ; nền tảng không cưỡng chế được.
Nhược: giao diện phức tạp hơn, phải giải thích thêm cho người dùng.
Nhược: nền tảng hiển thị con số thuế mà không phải bên tính thuế chính thức, nên phải cẩn thận về cách diễn đạt.
Phương án D — Mỗi nhà đầu tư tự kê khai
Nền tảng cung cấp bảng kê thu nhập, mỗi nhà đầu tư tự kê khai và nộp thuế của mình.
Ưu: đúng nguyên tắc mỗi người chịu trách nhiệm về nghĩa vụ của mình.
Nhược: mâu thuẫn với Nghị định 126/2020/NĐ-CP, vốn đặt nghĩa vụ khai thay nộp thay lên tổ chức hợp tác chứ không để cá nhân tự khai.
Nhược: chi phí tuân thủ cho một khoản chia nhỏ là quá lớn, phần lớn sẽ bỏ qua.
Nhược: nhà đầu tư nhỏ lẻ không biết áp tỷ lệ nào cho loại thu nhập này.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Không đề cập | B. Nền tảng khấu trừ | C. Người nuôi khai thay | D. Tự kê khai
Đúng quy định hiện hành | 35% | 2 | 1 | 5 | 2
Giữ được ranh giới vai trò nền tảng | 25% | 5 | 1 | 5 | 5
Người dùng biết nghĩa vụ của mình | 20% | 1 | 4 | 5 | 4
Khả năng nghĩa vụ thật sự được thực hiện | 15% | 1 | 5 | 4 | 2
Đơn giản khi triển khai | 5% | 5 | 2 | 3 | 4
Điểm có trọng số | 100% | 2,55 | 2,25 | 4,75 | 3,25
Phương án B là phương án trông có trách nhiệm nhất và bị loại vì đúng lý do đó: sự sốt sắng làm thay nghĩa vụ của người khác chính là thứ kéo nền tảng vào vai trò nó đã tuyên bố không nhận. Phương án A giữ được ranh giới nhưng đẩy hậu quả sang người dùng bằng cách im lặng, mà im lặng ở đây không phải là trung lập.
5. Phương án được chọn và lý do
Quyết định Chọn phương án C. Người nuôi, với tư cách tổ chức trong hợp đồng hợp tác kinh doanh, khai thay và nộp thay theo điểm c khoản 5 Điều 7 Nghị định 126/2020/NĐ-CP. CrabShare không khấu trừ và không nộp bất kỳ khoản nào, nhưng bảng quyết toán bắt buộc hiển thị tách bạch số trước thuế, khoản khấu trừ và số sau thuế, và mẫu hợp đồng bắt buộc có điều khoản xác định bên nào khấu trừ và kê khai.
Điểm mấu chốt của lựa chọn này là nó không sáng tạo gì. Pháp luật đã chỉ định sẵn ai gánh nghĩa vụ trong quan hệ hợp tác kinh doanh giữa tổ chức và cá nhân, và thiết kế chỉ việc làm cho cơ chế đó chạy được: bảo đảm người nuôi luôn là tổ chức có mã số thuế, và bảo đảm con số cần thiết hiện ra đúng chỗ.
Những đánh đổi đã chấp nhận
Nền tảng không có cách nào cưỡng chế người nuôi thực hiện nghĩa vụ khai thay nộp thay. Nếu người nuôi không làm, nhà đầu tư vẫn nhận tiền và vẫn có rủi ro bị truy thu. Nhóm chấp nhận điều này vì việc cưỡng chế nằm ngoài ranh giới đã chốt, và bù lại bằng ba biện pháp gián tiếp: điều khoản bắt buộc trong hợp đồng, hiển thị công khai cho nhà đầu tư biết ai chịu nghĩa vụ, và đưa việc chậm thực hiện vào hồ sơ uy tín của người nuôi.
Đánh đổi thứ hai: nền tảng hiển thị con số thuế nhưng không phải bên tính thuế chính thức. Cách diễn đạt trên giao diện vì vậy phải là con số tham khảo để người dùng nắm tình hình, kèm nói rõ số chính thức do bên có nghĩa vụ kê khai xác định.
6. Thiết kế chi tiết
6.1 Ba con số bắt buộc trên bảng quyết toán
Dòng | Nội dung | Nguồn
Số trước thuế | Phần được chia từ Revenue Pool theo tỷ lệ góp, tính theo thuật toán phân bổ đã chốt, chính xác tới đồng. | Hệ thống tính
Khoản khấu trừ | Phần thuế mà bên có nghĩa vụ đã hoặc sẽ khấu trừ, nếu có. Để trống và ghi rõ là chưa xác định khi người nuôi chưa khai báo. | Người nuôi khai báo
Số sau thuế | Số trước thuế trừ khoản khấu trừ. Đây là số nhà đầu tư thực nhận. | Hệ thống tính
Ghi chú nghĩa vụ | Một dòng nêu rõ bên nào có nghĩa vụ kê khai và nộp, dẫn chiếu điều khoản tương ứng trong hợp đồng của chính lô đó. | Từ hợp đồng
Khi người nuôi chưa khai báo phần khấu trừ, hệ thống không được tự đoán và không được để trống im lặng. Nó hiển thị rõ rằng khoản khấu trừ chưa được xác định và nhà đầu tư cần liên hệ bên có nghĩa vụ. Một ô trống không có chú thích sẽ bị hiểu là không phải nộp gì.
6.2 Điều khoản bắt buộc trong hợp đồng
Mẫu hợp đồng không được phát hành nếu thiếu điều khoản thuế. Điều khoản này phải nêu tối thiểu bốn nội dung: bên nào có nghĩa vụ khai thay và nộp thay; cách xác định phần khấu trừ; thời hạn bên đó phải cung cấp chứng từ khấu trừ cho nhà đầu tư; và hậu quả nếu bên đó không thực hiện. Hệ thống kiểm tra sự hiện diện của điều khoản này khi quản trị viên duyệt phiên bản mẫu.
6.3 Hai loại thuế và hai chủ thể
Cần phân biệt rõ, vì nhầm lẫn ở đây dẫn tới tính trùng. Thuế giá trị gia tăng phát sinh trên doanh thu bán cua của hoạt động hợp tác, và người nuôi kê khai trên toàn bộ doanh thu đó — nó nằm ở tầng hoạt động, trước khi có Revenue Pool. Thuế thu nhập cá nhân phát sinh trên phần kết quả chia cho từng nhà đầu tư cá nhân, và người nuôi khai thay nộp thay cho họ — nó nằm ở tầng phân chia, sau khi có Revenue Pool. Hai khoản này không được cộng dồn vào cùng một dòng trên bảng quyết toán. Cần rà soát lại theo Phiếu v1.4: doanh thu thực thu của lô gồm bốn dòng là đơn đặt trước đã giao và qua hạn đổi trả, đơn có hoá đơn cho cua kém chất lượng và cua bán lại khi khách bỏ cọc, tiền cọc bị mất và đơn hàng cuối; tiền cọc bị mất không phải tiền bán cua, nên cần xác định nghĩa vụ thuế của dòng này, cùng bên lập hoá đơn cho đơn có hoá đơn và đơn hàng cuối.
6.4 Ba yếu tố có thể làm cho thuế bằng không
Trước khi tính tỷ lệ, phải kiểm tra ba điều kiện dưới đây, vì với quy mô điển hình của một lô cua thì nhiều khả năng khoản thuế phát sinh bằng không. Bảng quyết toán vẫn phải hiển thị đủ ba dòng, nhưng dòng khấu trừ khi đó ghi rõ là không phát sinh kèm lý do, chứ không để trống.
Yếu tố | Nội dung | Hệ quả
Thuỷ sản tự nuôi bán ra không chịu thuế giá trị gia tăng | Khoản 1 Điều 5 Luật Thuế giá trị gia tăng số 48/2024/QH15: thuỷ sản nuôi trồng chưa chế biến thành sản phẩm khác hoặc chỉ qua sơ chế thông thường, do tổ chức hoặc cá nhân TỰ SẢN XUẤT bán ra thì không chịu thuế. Qua khâu thương mại thì chịu 5%. | Người nuôi bán cua của chính mình qua đơn đặt trước sỉ, đơn có hoá đơn và đơn hàng cuối là tự sản xuất bán ra, nên nhiều khả năng không phát sinh thuế giá trị gia tăng. Điểm phải xác minh: cấp đông có được coi là sơ chế thông thường hay không. Cần rà soát lại theo Phiếu v1.4: trại mua cua sắp trưởng thành của nông dân rồi vỗ béo vài tuần trong RAS, nên cần xác nhận cua vỗ béo ngắn ngày như vậy còn được coi là tự sản xuất bán ra hay không.
Ngưỡng doanh thu miễn thuế | Nghị định 141/2026/NĐ-CP ngày 29/4/2026, áp dụng từ 01/01/2026, nâng ngưỡng doanh thu chịu thuế của hộ và cá nhân kinh doanh lên 1 tỷ đồng một năm, miễn cả thuế giá trị gia tăng lẫn thuế thu nhập cá nhân dưới ngưỡng. | Phần lớn lô cua quy mô vừa nằm dưới ngưỡng này. Cảnh báo: con số đã đi qua 100 triệu, 200 triệu, 500 triệu rồi mới tới 1 tỷ trong hai năm, nên phải rà lại trước mỗi lần nộp báo cáo.
Tỷ lệ theo nhóm ngành nghề | Cách chia bốn nhóm vẫn được giữ: phân phối cung cấp hàng hoá 1% và 0,5%; dịch vụ xây dựng không bao thầu 5% và 2%; sản xuất, vận tải, dịch vụ có gắn với hàng hoá 3% và 1,5%; hoạt động kinh doanh khác 2% và 1%. | Nuôi trồng thuộc nhóm sản xuất, tức 3% giá trị gia tăng và 1,5% thu nhập cá nhân. Nếu hàng hoá không chịu thuế giá trị gia tăng thì chỉ còn phần thu nhập cá nhân.
6.5 Người nuôi không cầm tiền thì lấy đâu ra tiền nộp thuế
Đây là câu hỏi hiển nhiên mà bản trước của tài liệu này bỏ sót. Nghĩa vụ kê khai và nguồn tiền để nộp là hai thứ khác nhau. Người nuôi vẫn là bên kê khai vì đó là nghĩa vụ hành chính gắn với tư cách của họ, không phụ thuộc tiền đang nằm ở đâu. Nhưng tiền để nộp phải lấy từ chính tài khoản của lô.
Cơ chế: hệ thống tính phần phải nộp và phát lệnh chi TaxPayment từ tài khoản chuyên dùng của lô ở bước thứ hai trong thứ tự rút tiền, tức TRƯỚC khi chia cho nhà đầu tư. Bên giữ tiền chi thẳng khoản đó vào tài khoản thu ngân sách nhà nước tại Kho bạc theo mã số thuế của người nuôi, không qua tay ai; người nuôi vẫn là bên kê khai và phải nộp lại chứng từ nộp thuế trong thời hạn quy định, không nộp thì trừ điểm uy tín và khoá quyền mở lô mới. Đây là luồng duy nhất cho tiền thuế, dùng chung với TL-02 mục 6.4 và TL-14 mục 6.2. Khả năng nộp thuế điện tử theo mã số thuế của tổ chức trung gian thanh toán chưa được xác nhận (TL-02 mục 9.2); khi số thuế chưa khai xong hoặc lệnh chi chưa thực hiện được, lệnh chi TaxPayment ở trạng thái chờ nộp và tiền nằm nguyên trong tài khoản chuyên dùng của lô (TL-14 mục 6.2), không chuyển sang tài khoản của người nuôi.
Không làm bước này thì ca hỏng giống hệt ca hoàn tiền đơn hàng: chia hết cho nhà đầu tư rồi mới phát sinh nghĩa vụ phải trả, và lúc đó tài khoản của lô đã cạn. Thứ tự đầy đủ nằm ở mục 6.4 của TL-02.
6.6 Khi nhà đầu tư là tổ chức
Cơ chế khai thay nộp thay chỉ áp cho cá nhân hợp tác kinh doanh. Khi bên góp vốn là một doanh nghiệp, phần kết quả được chia là thu nhập của doanh nghiệp đó và doanh nghiệp tự kê khai theo pháp luật thuế thu nhập doanh nghiệp. Hệ thống vì vậy phải ghi nhận nhà đầu tư là cá nhân hay tổ chức ngay từ khi đăng ký, và hiển thị ghi chú nghĩa vụ khác nhau cho hai nhóm.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ bảng quyết toán có đủ ba con số | Số bảng có đủ trước thuế, khấu trừ, sau thuế chia tổng số bảng đã chốt | 100%
Tỷ lệ lô có khoản khấu trừ được khai báo | Số lô người nuôi đã khai phần khấu trừ chia tổng số lô có lãi | Trên 90%
Thời gian cung cấp chứng từ khấu trừ | Trung bình số ngày từ khi chốt bảng tới khi nhà đầu tư nhận được chứng từ | Dưới 30 ngày
Tỷ lệ mẫu hợp đồng có điều khoản thuế | Số phiên bản mẫu được duyệt có điều khoản thuế chia tổng số phiên bản | 100%
8. Điều không được làm
Không khấu trừ thuế với tư cách bên chi trả. Nền tảng không giữ tiền và không chi trả nên không có tư cách khấu trừ; làm việc đó là tự nhận vai bên chi trả và phá ranh giới ở TL-01. Việc hệ thống phát lệnh chi TaxPayment (mục 6.5) trong thứ tự rút tiền ở mục 6.4 của TL-02 KHÔNG phải là khấu trừ: đó là nghĩa vụ khai thay nộp thay của người nuôi, được chi theo uỷ quyền trong hợp đồng, tiền đi thẳng sang Kho bạc Nhà nước theo mã số thuế của người nuôi và nền tảng không giữ lại đồng nào.
Không hiển thị một con số duy nhất trên bảng quyết toán. Một con số trần trụi sẽ được hiểu là số thực nhận đã xong nghĩa vụ, và đó là hiểu sai do thiết kế gây ra.
Không tự ước tính phần thuế rồi hiển thị như số chính thức. Nền tảng có thể hiển thị con số tham khảo, nhưng phải nói rõ số chính thức do bên có nghĩa vụ kê khai xác định.
Không tư vấn thuế cho người dùng. Hệ thống nêu nghĩa vụ thuộc về ai và dẫn chiếu quy định, không trả lời câu hỏi phải nộp bao nhiêu trong trường hợp cụ thể.
Không cho phép phát hành mẫu hợp đồng thiếu điều khoản thuế, kể cả bản dùng thử. Một mẫu thiếu điều khoản này sẽ đẻ ra một lô không biết ai chịu nghĩa vụ.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Chưa xác định được cấp đông có được coi là sơ chế thông thường theo khoản 1 Điều 5 Luật số 48/2024/QH15 hay không. Đây là câu hỏi quyết định cả cột thuế trên bảng quyết toán và nên gửi cơ quan thuế bằng văn bản.
Ngưỡng 1 tỷ đồng theo Nghị định 141/2026/NĐ-CP áp cho doanh thu của hộ hoặc cá nhân kinh doanh; chưa xác minh được trong quan hệ hợp tác kinh doanh thì ngưỡng tính trên doanh thu của lô hay của từng cá nhân.
Điểm c khoản 5 Điều 7 Nghị định 126/2020/NĐ-CP có ngoại lệ: nếu cá nhân hợp tác kinh doanh là cá nhân kinh doanh cùng ngành nghề thì hai bên tự khai. Nhà đầu tư của CrabShare không kinh doanh nuôi cua nên không rơi vào ngoại lệ, nhưng cần xác nhận.
Chưa xác minh được hộ kinh doanh có được coi là "tổ chức" theo điểm c khoản 5 Điều 7 hay không. Nếu không thì cơ chế khai thay nộp thay không chạy và phải yêu cầu người nuôi là doanh nghiệp hoặc hợp tác xã.
Chính sách thuế với hộ kinh doanh đang thay đổi rất nhanh: ngưỡng doanh thu đã đổi nhiều lần trong hai năm và Thông tư 40/2021 vừa bị thay bởi Thông tư 18/2026. Mọi con số trong tài liệu này ghi theo thời điểm tra cứu 22/09/2026.
Chưa rà soát các ưu đãi thuế có thể áp dụng cho hoạt động nuôi trồng thuỷ sản, vốn là lĩnh vực thường có chính sách riêng.
Toàn bộ nội dung tài liệu này do nhóm tự tra cứu, chưa có ý kiến của người có chuyên môn thuế và chưa hỏi cơ quan thuế bằng văn bản.
9.2 Việc cần làm tiếp
Gửi cơ quan thuế câu hỏi bằng văn bản về việc cấp đông có phải sơ chế thông thường hay không, và về việc ngưỡng 1 tỷ đồng tính trên doanh thu của lô hay của từng cá nhân trong quan hệ hợp tác kinh doanh.
Xin ý kiến người có chuyên môn thuế về việc hộ kinh doanh có được coi là "tổ chức" theo điểm c khoản 5 Điều 7 Nghị định 126/2020/NĐ-CP hay không, vì kết quả quyết định có chấp nhận hộ kinh doanh làm người nuôi hay không.
Rà soát chính sách ưu đãi thuế với nuôi trồng thuỷ sản và ghi kết quả vào tài liệu này.
Bổ sung trường phân loại nhà đầu tư là cá nhân hay tổ chức vào hồ sơ đăng ký, vì nghĩa vụ hai nhóm khác nhau.
Soạn điều khoản thuế cho mẫu hợp đồng và đưa rà soát cùng với toàn bộ mẫu ở TL-19.
