# TL-02_Mo_hinh_giu_tien

TL-02
Mô hình giữ tiền của lô cua
Tiền của nhà đầu tư nằm ở đâu từ lúc góp tới lúc chia, và vì sao không thể nằm ở CrabShare
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Dòng tiền góp vốn, dòng tiền bán hàng, dòng tiền chia lại. Không bao gồm quy tắc chia đợt chi (xem TL-03).
Căn cứ | TL-01 mục 6.2 — CrabShare không giữ tiền của người dùng
Trạng thái | Đã chốt phương án, chưa có hợp đồng với nhà cung cấp
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – áp dụng quyết định của nhóm về điều kiện mở Lô, mất cọc, tiền còn lại khi giao, đơn có hoá đơn và Standard Cost dùng không hết, kèm bước chi cho người nuôi phần Standard Cost chưa giải ngân (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Một lô cua cần một khoản vốn được góp từ nhiều nhà đầu tư trong một đợt mở ngắn, thường ba đến bảy ngày; cũng trong đợt đó, khách mua sỉ đặt trước và đặt cọc theo phiếu v1.4. Khoản vốn sau đó được chi dần cho người nuôi theo từng mốc. Khi cua được thu hoạch và giao, khách trả phần còn lại theo số kg cân thực tế; cua kém chất lượng và cua bán lại khi khách bỏ cọc bán qua đơn có hoá đơn, phần dư bán qua đơn hàng cuối; tiền hàng chảy ngược về rồi được chia lại cho nhà đầu tư khi quyết toán. Câu hỏi là trong suốt quãng đường đó, tiền nằm trên tài khoản của ai.
Hai câu trả lời trực giác nhất đều không dùng được. Nếu nhà đầu tư chuyển thẳng cho người nuôi thì kể từ giây phút tiền vào tài khoản cá nhân của người nuôi, không còn cơ chế nào ràng buộc việc sử dụng, và rủi ro lớn nhất của mô hình — người nuôi cầm tiền rồi biến mất — không được xử lý chút nào. Nếu CrabShare nhận tiền vào tài khoản của mình thì rủi ro đó được giải quyết, nhưng hành vi đó là dịch vụ trung gian thanh toán, cần giấy phép mà nhóm không có.
Ngoài ra còn hai yêu cầu nữa mà mọi phương án phải đáp ứng. Thứ nhất, tiền của mỗi lô phải tách bạch với tiền của lô khác, vì quyết toán là quyết toán theo lô và một đồng của lô này không được dùng cho lô kia. Thứ hai, mọi khoản thu và chi phải có chứng từ ngân hàng đối soát được, vì doanh thu quyết toán không thể dựa vào lời khai của bên có lợi ích trong con số đó.
Yêu cầu tối thiểu mà phương án được chọn phải thoả Một, tiền không nằm trên tài khoản của CrabShare. Hai, tiền không nằm trong tay người nuôi trước khi tới mốc. Ba, tiền của từng lô tách bạch nhau. Bốn, mọi giao dịch đối soát được bằng dữ liệu ngân hàng.
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Giấy phép trung gian thanh toán | Nghị định 52/2024/NĐ-CP quy định điều kiện cho ví điện tử, hỗ trợ thu hộ chi hộ và cổng thanh toán, gồm yêu cầu vốn điều lệ 50 tỷ đồng. | Loại bỏ mọi phương án CrabShare tự giữ tiền.
Quy định về tài khoản đảm bảo thanh toán | Thông tư 40/2024/TT-NHNN quy định tổ chức cung ứng dịch vụ phải mở tài khoản đảm bảo thanh toán tách biệt với tiền của chính mình. | Khẳng định mô hình giữ hộ chỉ hợp lệ khi do tổ chức được cấp phép thực hiện.
Chu kỳ nuôi ngắn, tiền cọc đến trước | Thả tới thu hoạch chỉ 2–4 tuần. Theo phiếu v1.4, khách đặt cọc ngay trong lúc lô gọi vốn và trả phần còn lại khi nhận hàng; phần dư bán qua đơn hàng cuối khi hết hạn bán, không còn cảnh cua cấp đông tồn kho nhiều tháng. | Tiền vốn và tiền cọc nằm lại vài tuần; tiền hàng về tập trung quanh ngày giao và hạn đổi trả.
Chưa có dữ liệu công bố về thời gian giữ tiền | Qua rà soát các nhà cung cấp trung gian thanh toán trong nước, không đơn vị nào công bố thời hạn giữ tiền tối đa trên tài khoản chuyên dùng. | Phải thiết kế sao cho thời gian tiền nằm lại càng ngắn càng tốt, và phải hỏi trực tiếp nhà cung cấp.
Phí giao dịch | Mỗi lệnh thu và mỗi lệnh chi đều phát sinh phí. | Số lệnh chi phải hữu hạn, và phải xác định rõ bên nào chịu phí.
3. Các phương án đã cân nhắc
Phương án A — Chuyển thẳng từ nhà đầu tư sang người nuôi
Nền tảng hiển thị số tài khoản của người nuôi, nhà đầu tư tự chuyển, nền tảng ghi nhận bằng ảnh chụp biên lai hoặc bằng lời khai. Đây là phương án đã được triển khai trong các bản PRD V6 đến V10.
Ưu: không cần giấy phép, không cần đối tác, triển khai gần như tức thì.
Ưu: không phát sinh phí trung gian.
Nhược: không giải quyết được rủi ro cốt lõi. Tiền vào tài khoản cá nhân là tiền ngoài tầm kiểm soát.
Nhược: không tách bạch được tiền theo lô khi một người nuôi vận hành nhiều lô cùng lúc.
Nhược: nếu lô không đạt vốn tối thiểu khả thi phải hoàn trả, việc hoàn trả phụ thuộc thiện chí của người nuôi.
Phương án B — CrabShare giữ tiền trên tài khoản công ty
Nhà đầu tư chuyển vào một tài khoản doanh nghiệp của CrabShare, nền tảng ghi sổ theo lô và chi ra khi tới mốc. Về mặt trải nghiệm đây là phương án gọn nhất.
Ưu: kiểm soát tuyệt đối, một nguồn dữ liệu duy nhất, đối soát đơn giản.
Nhược: đây chính là hành vi phải có giấy phép theo Nghị định 52/2024. Không có giấy phép thì không làm được, bất kể quy mô.
Nhược: ngay cả trong khuôn khổ thử nghiệm của Nghị định 94/2025, việc giải ngân vẫn phải qua tài khoản thanh toán chứ không qua tài khoản của nền tảng.
Nhược: tiền của người dùng nằm chung tài khoản với tiền của công ty là rủi ro pháp lý và rủi ro kế toán nghiêm trọng.
Phương án C — Tài khoản ảo gắn với tài khoản của chính chủ
Một số nhà cung cấp trong nước sinh tài khoản ảo trỏ về tài khoản ngân hàng của chính chủ sở hữu, kèm dịch vụ báo có giao dịch theo thời gian thực. Mỗi lô được cấp một tài khoản ảo riêng nên tiền vào lô nào biết ngay lô đó.
Ưu: giải quyết trọn vẹn bài toán đối soát và tách bạch theo lô.
Ưu: chi phí thấp, tích hợp nhanh, có môi trường thử nghiệm.
Nhược: tài khoản ảo trỏ về tài khoản của chính chủ, nên tiền vẫn rơi vào tài khoản của người nuôi hoặc của nền tảng. Nó giải bài toán biết tiền ở đâu, không giải bài toán ai giữ tiền.
Nhược: không có cơ chế chi tự động theo lệnh, chỉ có cơ chế thu.
Phương án D — Tổ chức trung gian thanh toán được cấp phép giữ tiền
Tiền vào tài khoản chuyên dùng do một tổ chức đã được Ngân hàng Nhà nước cấp phép quản lý, tách bạch với tài khoản của chính tổ chức đó theo Thông tư 40/2024. Mỗi lô có một tài khoản ảo riêng trong hệ thống của tổ chức này. CrabShare gọi API để phát lệnh chi, tổ chức đó thực hiện.
Ưu: là phương án duy nhất trong bốn phương án đặt được một bên trung lập, có giấy phép, giữa nhà đầu tư và người nuôi.
Ưu: có đủ cả kênh thu và kênh chi, chi tới nhiều tài khoản bằng một lệnh, phủ phần lớn ngân hàng trong nước.
Ưu: có môi trường thử nghiệm để chạy toàn bộ quy trình mà không cần tiền thật.
Nhược: phụ thuộc vào chính sách của một nhà cung cấp mà nhóm không kiểm soát.
Nhược: mở tính năng chi thật đòi hỏi định danh doanh nghiệp và nạp tiền thật, nằm ngoài phạm vi đồ án.
Nhược: không nhà cung cấp nào công bố thời gian giữ tiền tối đa, nên đây là rủi ro còn mở.
Phương án E — Bảo lãnh ngân hàng thay cho giữ tiền
Thay vì giữ tiền, yêu cầu người nuôi có bảo lãnh của một ngân hàng cho nghĩa vụ hoàn trả, theo cách Điều 26 Luật Kinh doanh bất động sản 2023 yêu cầu bảo lãnh cho nhà ở hình thành trong tương lai. Tiền vẫn chuyển thẳng, nhưng nhà đầu tư có bên bảo lãnh đứng sau.
Ưu: mô hình đã có tiền lệ pháp lý rõ ràng trong một lĩnh vực có cấu trúc rủi ro tương tự.
Ưu: không cần nền tảng đụng vào dòng tiền chút nào.
Nhược: ngân hàng chỉ cấp bảo lãnh cho bên có năng lực tài chính và tài sản bảo đảm; hộ nuôi nhỏ lẻ gần như không tiếp cận được.
Nhược: phí bảo lãnh làm đội giá vốn của lô, ăn vào phần chia của nhà đầu tư.
Nhược: hoàn toàn nằm ngoài khả năng thu xếp của một nhóm sinh viên trong một kỳ.
4. So sánh theo bộ tiêu chí chung
Bốn yêu cầu tối thiểu ở mục 1 được chuyển thành bốn tiêu chí đầu; hai tiêu chí còn lại đo tính khả thi. Thang điểm 1 đến 5, điểm cao là tốt.
Tiêu chí | Trọng số | A. Chuyển thẳng | B. Tự giữ | C. Tài khoản ảo chính chủ | D. Bên thứ ba cấp phép | E. Bảo lãnh
Hợp pháp khi vận hành thật | 30% | 5 | 1 | 5 | 5 | 5
Chặn được rủi ro ôm tiền | 25% | 1 | 4 | 2 | 5 | 4
Tách bạch tiền theo lô | 15% | 1 | 4 | 5 | 5 | 2
Đối soát được bằng dữ liệu ngân hàng | 15% | 2 | 5 | 5 | 5 | 2
Khả thi trong phạm vi đồ án | 10% | 5 | 2 | 5 | 4 | 1
Chi phí vận hành | 5% | 5 | 4 | 4 | 3 | 1
Điểm có trọng số | 100% | 2,95 | 3,05 | 4,20 | 4,80 | 3,25
Điểm đáng chú ý là phương án C — tài khoản ảo gắn tài khoản chính chủ — đạt điểm rất cao ở ba tiêu chí kỹ thuật và thường bị nhầm là lời giải. Nó thất bại ở đúng tiêu chí quan trọng thứ hai: tài khoản ảo cho biết tiền đến từ đâu và thuộc lô nào, nhưng tiền vẫn nằm trong tài khoản của một bên có lợi ích. Đây là phân biệt cốt lõi của tài liệu này: đối soát và giữ hộ là hai việc khác nhau.
5. Phương án được chọn và lý do
Quyết định Chọn phương án D. Tiền do một tổ chức trung gian thanh toán được cấp phép giữ trên tài khoản chuyên dùng, mỗi lô một tài khoản ảo riêng. CrabShare phát lệnh chi qua API, không chạm vào tiền. Trong phạm vi đồ án, toàn bộ luồng chạy trên môi trường thử nghiệm của nhà cung cấp.
Phương án D là phương án duy nhất đạt điểm cao ở cả bốn yêu cầu tối thiểu. Nó cũng là phương án duy nhất tương thích với ranh giới đã chốt ở TL-01: nền tảng nắm logic nghiệp vụ nhưng không nắm tiền. Phương án C được giữ làm phương án dự phòng cho phần thu — nếu không thu xếp được tài khoản chuyên dùng, hệ thống vẫn đối soát được dòng tiền vào, chỉ mất phần giữ hộ.
Những đánh đổi đã chấp nhận
Thứ nhất, hệ thống phụ thuộc vào một nhà cung cấp bên ngoài. Rủi ro này được giảm bớt bằng cách thiết kế lớp tích hợp theo giao diện chung để có thể đổi nhà cung cấp mà không phải sửa nghiệp vụ. Thứ hai, phí giao dịch do CrabShare chịu chứ không trừ vào tiền của nhà đầu tư, và được bù bằng khoản phí mở lô thu trên mỗi đợt huy động; điều này buộc số lệnh chi mỗi lô phải hữu hạn, và chính ràng buộc đó định hình cách chia đợt ở TL-03. Thứ ba, trong phạm vi đồ án không chứng minh được độ ổn định với tiền thật, chỉ chứng minh được tính đúng đắn của quy trình.
6. Thiết kế dòng tiền
6.1 Cấu trúc tài khoản
Mỗi lô cua được cấp một tài khoản ảo riêng trong hệ thống của tổ chức giữ tiền, gắn với mã lô. Đây không phải là mở một tài khoản ngân hàng thật cho mỗi lô — tài khoản ảo là một định danh nhận tiền trỏ về cùng một tài khoản chuyên dùng, nên việc một người nuôi vận hành một trăm lô không kéo theo một trăm thủ tục mở tài khoản. Tài khoản ảo được sinh bằng một lệnh API khi lô được duyệt mở, và đóng lại khi lô quyết toán xong.
6.2 Bốn dòng tiền
Dòng tiền | Từ đâu tới đâu | Cơ chế | Thời gian tiền nằm lại
Góp vốn | Nhà đầu tư → tài khoản ảo của lô | Mã VietQR động có sẵn số tiền và mã tham chiếu của nhà đầu tư; webhook báo về trong khoảng mười giây và hệ thống ghi nhận phần góp gắn với các hàng hộp đã chọn. | Từ lúc góp tới lúc khoá vốn, tối đa 7 ngày
Hoàn vốn và hoàn cọc khi lô không mở | Tài khoản ảo của lô → nhà đầu tư và khách đã đặt cọc | Hết hạn gọi vốn mà vốn đã xác nhận chưa đạt vốn tối thiểu khả thi hoặc chưa đạt tỷ lệ đặt trước tối thiểu (phiếu v1.4), hệ thống phát lệnh chi hoàn trả toàn bộ theo danh sách đã ghi nhận, cho cả nhà đầu tư lẫn khách đã đặt cọc, kể cả cọc của đơn đã huỷ. Lô mở với vốn ở mức giữa vốn tối thiểu khả thi và vốn mục tiêu thì phần vốn không quy đổi được thành hộp (nếu có) được hoàn theo cùng cách. | Hoàn trong 3 ngày làm việc
Giải ngân cho người nuôi | Tài khoản ảo của lô → tài khoản người nuôi | Chia thành các đợt theo mốc; mỗi mốc là một lệnh chi do hệ thống phát khi điều kiện mốc thoả. Quy tắc chia đợt xem TL-03. | Đợt cuối chậm nhất là ngày thu hoạch
Tiền hàng và chia lại | Khách mua → tài khoản ảo của lô → nhà đầu tư | Mỗi đơn có mã đơn riêng và mã VietQR trỏ về tài khoản ảo của đúng lô: phần còn lại của đơn đặt trước khi giao (số kg cua sống khách nhận × giá mỗi kg − tiền cọc; cua chết hoặc hỏng được loại trước khi cân nên không tính tiền, kết quả âm thì hoàn phần chênh cho khách), đơn có hoá đơn cho cua kém chất lượng và cua bán lại khi khách bỏ cọc, và đơn hàng cuối không dưới giá sàn. Tiền về được chia cho nhà đầu tư một lần khi quyết toán (TL-14). | Từ khi đơn qua hạn đổi trả tới khi quyết toán được duyệt và chi
Tiền cọc đặt trước sỉ | Khách mua sỉ (hoặc nhà đầu tư đặt như khách) → tài khoản ảo của lô | Khách đặt cọc qua VietQR trong lúc lô gọi vốn, theo số con hoặc số kg, từ số lượng tối thiểu mỗi đơn. Cọc nằm ở chính tài khoản ảo của lô, không ở tài khoản riêng và không ở nền tảng, vì về sau nó được trừ thẳng vào tiền hàng của chính lô đó. Nhận hàng thì trừ vào tiền phải trả; khách bỏ ngang (huỷ đơn sau khi đã cọc mà lô vẫn mở) hoặc không nhận hàng hay không trả phần còn lại khi giao thì mất cọc, khoản cọc được tính một lần vào doanh thu thực thu của lô và cua được bán tiếp qua đơn có hoá đơn; lô không mở thì hoàn đủ một trăm phần trăm mọi khoản cọc, kể cả cọc của đơn đã huỷ; huỷ đơn khi chưa trả cọc thì không mất gì. | Từ lúc đặt cọc trong thời gian gọi vốn tới ngày giao, tức thời gian gọi vốn cộng chu kỳ nuôi; sau đó nằm lại như tiền hàng
Hoàn tiền đơn hàng | Tài khoản ảo của lô → khách mua | Hệ thống phát lệnh hoàn, bên giữ tiền chi. Operator không tự hoàn và nền tảng không hoàn. Nguồn tiền theo thứ tự ở mục 6.4. | Trong hạn đổi trả đã công bố
6.3 Đối soát
Mọi khoản tiền vào đều được khớp tự động bằng mã tham chiếu nhét sẵn trong nội dung chuyển khoản, không dựa vào ảnh chụp biên lai và không dựa vào lời khai. Với góp vốn, mã tham chiếu gắn với nhà đầu tư và lô. Với đơn hàng, mã tham chiếu là mã đơn. Mỗi đơn, dù là đơn đặt trước, đơn có hoá đơn hay đơn hàng cuối, chỉ thuộc đúng một lô: theo phiếu v1.4 khách đặt trước theo từng lô đang gọi vốn, không có giỏ hàng gộp nhiều lô; và một khoản tiền chỉ vào được một tài khoản ảo, nên đơn gộp thì không có cách nào tách doanh thu về đúng lô một cách kiểm chứng được. Tiền cọc và phần còn lại của cùng một đơn là hai nghĩa vụ riêng, mỗi nghĩa vụ một mã đối chiếu, cùng gắn với mã đơn.
Trường hợp giao hàng thu tiền mặt, người nuôi phải nộp tiền vào tài khoản ảo của lô rồi khai báo đơn tương ứng. Khoản tiền mặt chưa nộp hiển thị công khai với nhà đầu tư của lô đó là doanh thu chưa đối soát, và không được tính vào quyết toán cho tới khi tiền thực về.
6.4 Thứ tự rút tiền khỏi tài khoản của lô
Một tài khoản có nhiều nghĩa vụ cùng nhắm vào nó, nên phải có thứ tự cố định. Thiếu thứ tự này thì sẽ gặp đúng một ca hỏng: chia hết cho nhà đầu tư rồi mới phát sinh nghĩa vụ phải trả, và lúc đó tài khoản đã cạn.
Thứ tự | Khoản | Ghi chú
1 | Hoàn tiền đơn hàng trong hạn đổi trả | Vì chỉ chia tiền của đơn đã qua hạn đổi trả nên nấc này gần như luôn đủ. Nếu vẫn thiếu thì trừ tiếp vào thù lao Operator chưa trả, rồi tới nghĩa vụ cá nhân của Operator, vì chất lượng hàng hoá thuộc trách nhiệm của họ.
2 | Trích thuế phát sinh từ hoạt động của lô | Người nuôi là bên kê khai nhưng không cầm tiền, nên phần thuế được trích tại đây bằng lệnh chi TaxPayment từ tài khoản chuyên dùng của lô, chi thẳng vào tài khoản thu ngân sách theo mã số thuế của người nuôi; người nuôi nộp lại chứng từ nộp thuế. Chi tiết ở TL-07 mục 6.5.
3 | Giải ngân theo mốc cho người nuôi | Chỉ áp trong giai đoạn nuôi, theo lịch mốc ở TL-03.
4 | Hoàn vốn chưa chi cho nhà đầu tư | Chỉ áp khi lô bị thanh lý sớm (TL-03 mục 6.4): phần vốn chưa bao giờ được chi ra thì trả lại nguyên vẹn theo tỷ lệ góp, không đi qua Revenue Pool. Lô chạy hết chu kỳ thì quyết toán trừ đủ Standard Cost đã khoá của số hộp được cấp vốn; phần tiết kiệm, kể cả dự phòng hao hụt chưa dùng, thuộc người nuôi và không cộng vào Revenue Pool (TL-12 mục 6.1).
5 | Chi cho người nuôi phần Chi phí chuẩn chưa giải ngân | Lô chạy hết chu kỳ: chi cho người nuôi phần Chi phí chuẩn đã khoá của số hộp được cấp vốn còn nằm trong tài khoản của lô, gồm khấu hao thiết bị và phần dự phòng hao hụt chưa dùng (TL-12 mục 6.1). Khoản này không thuộc Revenue Pool. Lô bị thanh lý sớm thì không có bước này; vốn chưa chi hoàn cho nhà đầu tư ở bước 4.
6 | Chia cho nhà đầu tư và trả thù lao Operator | Tính trên doanh thu thực thu còn lại sau các bước trên: hoàn vốn trước cho tới khi đủ Chi phí chuẩn đã khoá của số hộp được cấp vốn; phần vượt là Revenue Pool, từ đó trích thù lao Operator (giảm theo bậc khi tỷ lệ sống dưới ngưỡng) rồi chia phần còn lại theo tỷ lệ vốn. Ví dụ phiếu v1.4: A góp 15.000.000 đ nhận 15.000.000 + 27.000.000 = 42.000.000 đ.
6.5 Thời gian tiền nằm lại
Vì không có thông tin công bố về thời hạn giữ tiền tối đa, thiết kế chủ động rút ngắn thời gian nằm lại ở mọi khâu. Với chu kỳ nuôi 2–4 tuần, vốn góp nằm lại nhiều nhất khoảng ba tuần tính từ lúc khoá vốn tới đợt chi cuối. Tiền cọc của khách vào tài khoản sớm nhất, từ lúc đặt cọc trong thời gian gọi vốn, và từ ngày giao trở thành một phần tiền hàng. Tiền hàng nằm lại từ khi về tài khoản tới khi quyết toán được duyệt và chi, tức tới khi hết hạn bán và mọi đơn đã qua hạn đổi trả, cộng cửa sổ phản hồi ở TL-14. Theo phiếu v1.4 không còn giai đoạn bán cua cấp đông kéo dài nhiều tháng, nên không khoản nào phải nằm lại suốt một mùa bán.
Rủi ro còn mở Nếu nhà cung cấp đặt giới hạn thời gian giữ tiền ngắn hơn thiết kế, phần bị ảnh hưởng trước tiên là tiền cọc đặt trước, vì nó vào tài khoản từ lúc lô gọi vốn và chỉ ra khi quyết toán được chi. Phương án xử lý dự kiến là rút ngắn hạn chót gọi vốn và hạn bán để tổng thời gian tiền nằm lại không vượt giới hạn đó. Cần hỏi trực tiếp nhà cung cấp trước khi chốt.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ khớp giao dịch tự động | Số giao dịch khớp được bằng mã tham chiếu chia tổng giao dịch vào | Trên 98%
Độ trễ ghi nhận | Khoảng thời gian từ lúc webhook về tới lúc trạng thái thay đổi trên giao diện | Dưới 15 giây
Số ngày tiền nằm lại trung bình | Trung bình theo lô của khoảng thời gian từ khi tiền vào tới khi tiền ra | Dưới 21 ngày với vốn góp
Tỷ lệ lệnh chi thất bại | Số lệnh chi bị từ chối chia tổng số lệnh phát ra | Dưới 1%
Chi phí giao dịch trên mỗi lô | Tổng phí thu và phí chi chia số lô | Không vượt phí mở lô đã thu
8. Điều không được làm
Không mở tài khoản nhận tiền đứng tên CrabShare cho mục đích giữ hộ, kể cả tạm thời, kể cả khi nhà cung cấp gặp sự cố. Một lần ngoại lệ làm sụp toàn bộ lập luận pháp lý của tài liệu này.
Không dùng tiền của lô này để chi cho lô khác, kể cả khi lô kia đang thiếu và sẽ hoàn lại ngay. Quyết toán theo lô chỉ đúng khi tiền tách bạch theo lô.
Không ghi nhận doanh thu dựa trên lời khai hoặc ảnh chụp biên lai. Doanh thu chỉ được ghi nhận khi có dữ liệu giao dịch từ phía ngân hàng.
Không cho người nuôi rút tiền ngoài các lệnh chi do hệ thống phát theo mốc. Nếu cần chi ngoài mốc thì phải qua luồng yêu cầu có phê duyệt, không phải qua thao tác rút.
Không hứa với nhà đầu tư rằng tiền được ngân hàng bảo đảm. Bên giữ tiền là tổ chức trung gian thanh toán, không phải bên bảo lãnh nghĩa vụ; nói sai điểm này là cam kết vượt quá thực tế.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Chưa có xác nhận từ bất kỳ nhà cung cấp nào về việc chấp nhận mô hình một tài khoản ảo cho mỗi lô với vòng đời vài tháng.
Thời gian giữ tiền tối đa không được nhà cung cấp nào công bố; con số trong thiết kế là ước lượng của nhóm dựa trên chu kỳ nghiệp vụ, không phải cam kết của nhà cung cấp.
Biểu phí thực tế cho lệnh chi hàng loạt chưa được báo giá, nên bài toán phí mở lô có bù đủ phí giao dịch hay không mới ở mức ước tính.
Chưa kiểm chứng cách nhà cung cấp xử lý trường hợp khách chuyển sai số tiền hoặc sai nội dung, vốn là tình huống thường gặp nhất trong đối soát.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Các câu hỏi thiết kế từng để ngỏ nay đã trả lời trong mục 6: nơi giữ tiền cọc đặt trước và nguồn tiền hoàn đơn hàng ở 6.2, thứ tự rút tiền khỏi tài khoản của lô ở 6.4. Phần còn lại cần một bên ngoài nhóm.
Đăng ký môi trường thử nghiệm của ít nhất hai nhà cung cấp và chạy thử trọn vòng thu, chi, hoàn trả trên cùng một kịch bản để so sánh.
Gửi câu hỏi bằng văn bản cho nhà cung cấp về bốn điểm: thời hạn giữ tiền tối đa, số lượng tài khoản ảo tối đa, cách xử lý giao dịch sai nội dung, và khả năng nộp thuế điện tử thay cho người nuôi theo mã số thuế.
Lấy báo giá phí thu và phí chi hàng loạt để đối chiếu với khoản phí mở lô đang dự kiến.
