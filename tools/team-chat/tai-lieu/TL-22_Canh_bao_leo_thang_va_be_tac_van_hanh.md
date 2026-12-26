# TL-22_Canh_bao_leo_thang_va_be_tac_van_hanh

TL-22
Cảnh báo, leo thang và bế tắc vận hành
Cảnh báo bất thường được xử lý ra sao để không có cảnh báo nào rơi vào im lặng
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế nghiệp vụ (Design Decision Record)
Căn cứ pháp lý & kỹ thuật | Phiếu đăng ký v1.4 (04/11/2026): mục 3.2 b (theo dõi sản xuất, tool giả lập, quyền xem theo hàng hộp), 3.2 c (job nền: cảnh báo), 3.2 d; PHIEU V1.0.docx (Mục 3.2.b, 3.2.c, Mục 4; phần việc theo Phiếu v1.4: TP4 cảnh báo và thông báo, TP2 nhật ký và sự kiện hộp, TP1 nhật ký kiểm toán) và TL-01 (Ranh giới vai trò)
Trạng thái | Đã chốt (Chứng minh quy tắc BR-20 và BR-31, làm căn cứ cho SRS)
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4 05/11/2026 – sửa theo kết quả rà soát nội bộ: chỉ số nước chỉ còn là bối cảnh, nhật ký và sự kiện hộp thay cho đo đạc, câu sở hữu theo TL-18, tính lại bảng điểm, dựng lại bảng ràng buộc; ghi đúng tên đề tài đã đăng ký
1. Vấn đề cần giải quyết
Nuôi cua trong hệ thống tuần hoàn kín (RAS) là mô hình nuôi mật độ cao với sự phụ thuộc sống còn vào chất lượng nước và thiết bị phụ trợ (sục khí oxy, vi sinh xử lý nitơ, bơm tuần hoàn). Khi các chỉ số sinh thái bị lệch chuẩn (oxy hòa tan DO sụt giảm, nồng độ khí độc NH3/NO2 vượt ngưỡng) hoặc xuất hiện dịch bệnh lây lan, thời gian vàng để can thiệp cứu đàn cua chỉ tính bằng giờ. Trong bối cảnh nền tảng CrabShare, nhà đầu tư là những người góp vốn từ xa thông qua ứng dụng di động, không hiện diện trực tiếp tại trại; người nắm quyền vận hành duy nhất ngoài thực địa là Operator. Các chỉ số nước nêu ở đây chỉ là bối cảnh sinh học: CrabShare không đo chúng (code còn cảnh báo chất lượng nước, v1.4 không dùng).
Theo Phiếu v1.4, CrabShare không có phần cứng đo nước. Dữ liệu sản xuất đến từ nhật ký ngày và sự kiện từng hộp nhập trong ứng dụng, hoặc từ tool giả lập thiết bị và camera gửi qua một API nhận dữ liệu; tool chỉ gửi thông tin có ý nghĩa (ảnh, thức ăn, sự kiện hộp, nhật ký), không gửi nhiệt độ hay độ mặn. Vì vậy cảnh báo của hệ thống dựa trên hao hụt, thiếu dữ liệu, yêu cầu chụp quá hạn và bằng chứng bị gắn cờ, không dựa trên chỉ số nước đo tự động.
Thực tế quản trị trang trại thủy sản chỉ ra hai nguy cơ đặc thù: Thứ nhất, khi có sự cố kỹ thuật xảy ra, Operator có xu hướng che giấu hoặc lơ là không xử lý kịp thời, khiến rủi ro tích tụ âm thầm cho tới khi đàn cua chết hàng loạt. Thứ hai, nguy cơ bế tắc vận hành (Operational Deadlock), khi Operator bỏ rơi trang trại (không cập nhật nhật ký, không đo thông số, cắt đứt liên lạc) do thiếu hụt dòng tiền hoặc tranh chấp nội bộ.
Tuy nhiên, việc thiết kế phản ứng của hệ thống đối mặt với một xung đột ranh giới gay gắt. Nếu hệ thống chỉ phát cảnh báo thụ động, nhà đầu tư sẽ hoàn toàn bị 'mù' thông tin. Ngược lại, nếu hệ thống tự động can thiệp cơ học (như tự động ngắt điện nước, khóa tài khoản ngay lập tức) hoặc cử người của nền tảng đến tiếp quản trang trại để nuôi hộ/bán thanh lý, nền tảng sẽ vi phạm nghiêm trọng ranh giới vai trò quy định tại TL-01 và Mục 4 của PHIEU V1.0 (CrabShare là công cụ điều phối phần mềm, không phải doanh nghiệp nuôi trồng thủy sản, không có năng lực và thẩm quyền pháp lý để điều hành trại hay phân xử thay cơ quan tài phán).
Câu hỏi duy nhất tài liệu này phải trả lời: Khi xuất hiện dấu hiệu bất thường (cua chết tăng vọt, tỷ lệ sống tụt dưới ngưỡng, thiếu nhật ký hoặc sự kiện hộp, yêu cầu chụp quá hạn, bằng chứng bị gắn cờ) hoặc khi Operator ngừng cập nhật nhật ký sản xuất, hệ thống CrabShare thiết kế cơ chế cảnh báo, leo thang và xử lý bế tắc vận hành như thế nào để bảo đảm không có sự cố nào bị rơi vào im lặng, bảo vệ tối đa quyền được biết của nhà đầu tư mà tuyệt đối không vượt quá ranh giới vai trò nền tảng đã quy định tại Phiếu đăng ký và TL-01?
2. Ràng buộc chi phối lựa chọn (Căn cứ Phiếu v1.4, PHIEU V1.0 & TL-01)
Mọi cơ chế cảnh báo và xử lý tranh chấp vận hành đều phải chịu sự chi phối tuyệt đối của 5 ràng buộc pháp lý và kỹ thuật dưới đây:
Ràng buộc căn cứ | Nội dung quy định từ PHIEU V1.0 & TL-01 | Hệ quả bắt buộc đối với thiết kế
Ranh giới vai trò nền tảng (TL-01 & Mục 4 PHIEU V1.0) | CrabShare KHÔNG trực tiếp nuôi cua, KHÔNG điều hành trang trại, KHÔNG tiếp quản tài sản và KHÔNG phân xử tranh chấp thay tòa án. Tiền do tổ chức trung gian thanh toán giữ. | Nền tảng tuyệt đối không được thiết kế cơ chế 'cử người tiếp quản trại' (takeover) hay 'tự ý bán thanh lý đàn cua'. Hệ thống chỉ cung cấp dữ liệu, phát cảnh báo và đóng băng lệnh giải ngân.
Cơ chế cảnh báo tự động (Mục 3.2.c → Dòng của System (automated processes) PHIEU V1.0) | Hệ thống tự động: 'Raise alerts on mortality rate, water quality, milestone slippage and low stock' (Phát cảnh báo về tỷ lệ hao hụt, chất lượng nước, chậm tiến độ mốc và tồn kho thấp). Phiếu v1.4 vẫn giữ cảnh báo trong job nền nhưng bỏ phần cứng đo nước và bỏ niêm yết, nên cảnh báo chất lượng nước và tồn kho thấp không còn nguồn dữ liệu (code còn hai loại cảnh báo này, v1.4 không dùng). | Cảnh báo (Alert) phải sinh ra tự động từ nhật ký và sự kiện hộp (TP2, nhập trong ứng dụng hoặc qua API nhận dữ liệu), được phân loại mức độ nghiêm trọng và gắn với hạn ngạch thời gian phản hồi bắt buộc (SLA).
Quyền giám sát của NĐT (Mục 3.2.c → Dòng của Financial Investor PHIEU V1.0) | Nhà đầu tư có quyền: 'Follow the production timeline and evidence for Batches held... receive notifications' (Theo dõi dòng thời gian sản xuất, bằng chứng và nhận thông báo). | Cảnh báo nghiêm trọng chưa được xử lý bắt buộc phải công khai trên Progress Timeline của Batch cho toàn bộ NĐT cùng biết; theo Phiếu v1.4, chi tiết theo hộp (ảnh, thức ăn, sức khoẻ) chỉ hiện cho nhà đầu tư của hàng chứa hộp đó, người khác thấy số liệu cấp Lô. Nghiêm cấm hành vi ẩn thông tin sự cố.
Nhật ký kiểm toán bất biến (Mục 3.2.d → Dòng Auditability PHIEU V1.0; phần việc TP1) | Mọi sự kiện, biến động dữ liệu và cảnh báo phải ghi vào 'an append-only log with actor, timestamp and prior value' (Sổ cái bất biến chỉ thêm mới kèm định danh, dấu thời gian). | Thao tác xác nhận cảnh báo (Acknowledge), nội dung giải trình và việc leo thang cảnh báo phải được lưu vết vĩnh viễn, làm căn cứ pháp lý số khi NĐT thực hiện quyền khởi kiện.
Thời gian sống còn RAS (Mục 3.2.a PHIEU V1.0) | Hệ thống nuôi hộp tuần hoàn RAS mật độ cao rất nhạy cảm với biến động môi trường; chu kỳ nuôi ngắn (14–30 ngày). | Thời hạn phản hồi cảnh báo phải tính theo khung giờ ngắn (12h – 24h). Tình trạng im lặng dữ liệu quá 48h phải bị kích hoạt là sự cố Bế tắc vận hành khẩn cấp (BR-31).
3. Các phương án đã cân nhắc
Bốn phương án dưới đây thể hiện các mức độ can thiệp khác nhau của phần mềm vào công tác vận hành trang trại thực tế:
Phương án 1: Chỉ hiển thị cảnh báo thụ động, không bắt buộc phản hồi (Alert-only / Passive)
Nội dung: Khi tỷ lệ chết tăng hoặc thiếu nhật ký, hệ thống đổi màu biểu tượng trạng thái trên màn hình Dashboard của Operator sang màu vàng hoặc đỏ. Hệ thống không đặt thời hạn phản hồi, không gửi thông báo leo thang và không có chế tài.
Ưu điểm: Triển khai kỹ thuật cực kỳ đơn giản; không can thiệp hay gây phiền hà cho công việc hằng ngày của cơ sở nuôi.
Nhược điểm: Hoàn toàn bất lực trước Operator vô trách nhiệm hoặc cố tình che giấu sự cố. Cảnh báo sẽ bị bỏ quên, sự cố tích tụ âm thầm và chỉ bị vỡ lở khi cua chết hàng loạt, vi phạm cam kết minh bạch tại PHIEU V1.0.
Phương án 2: Bắt xác nhận có thời hạn (Acknowledge) kèm leo thang minh bạch (Escalation) — PHƯƠNG ÁN CHỌN
Nội dung: Hệ thống tự động phân loại cảnh báo. Khi phát hiện chỉ số nguy hiểm (Critical Alert), hệ thống kích hoạt đồng hồ đếm ngược SLA (12h – 24h). Operator bắt buộc phải bấm nút 'Xác nhận đã đọc' (Acknowledge) kèm nhập ghi chú hành động khắc phục cụ thể. Nếu quá hạn mà không ai xác nhận, cảnh báo tự động LEO THANG (Escalate): (1) Báo cáo khẩn cấp lên Admin; (2) Công khai cờ cảnh báo đỏ trên Timeline của toàn bộ NĐT trong Batch; (3) Tự động phong tỏa điều kiện giải ngân đợt vốn tiếp theo. Nếu quá 48h không có dữ liệu (BR-31), kích hoạt tình trạng Bế tắc vận hành: đình chỉ tài khoản Operator và xuất Gói bằng chứng kiểm toán cho NĐT.
Ưu điểm: Hiện thực hóa nguyên tắc cốt lõi: 'Không có cảnh báo nào rơi vào im lặng — hoặc được xử lý, hoặc mọi người đều biết là chưa ai xử lý'. Bảo đảm quyền giám sát của NĐT từ xa mà vẫn tôn trọng tuyệt đối ranh giới pháp lý tại TL-01 (nền tảng không đi nuôi thay).
Nhược điểm: Operator có thể bấm xác nhận đối phó trên App mà không khắc phục thực địa. Nền tảng chấp nhận giới hạn này và kiểm chứng lại qua nhật ký, sự kiện hộp và ảnh ở các lần ghi nhận tiếp theo (Phiếu v1.4 không đo chỉ số nước).
Phương án 3: Tự động đình chỉ lô nuôi khi cảnh báo quá hạn (Automatic Suspension / Kill-switch)
Nội dung: Khi có cảnh báo hao hụt hoặc thiếu dữ liệu mà quá 24h không có phản hồi, phần mềm tự động khóa quyền truy cập của Operator, đóng băng Batch ngay lập tức trên hệ thống.
Ưu điểm: Thể hiện tính kỷ luật công nghệ cực đoan, bảo vệ số dư tài khoản ngân hàng tức thì.
Nhược điểm: Phản tác dụng nghiêm trọng. Việc khóa tài khoản giữa chu kỳ làm gián đoạn kênh báo cáo duy nhất giữa trại và NĐT, gây hoảng loạn tâm lý không cần thiết khi sự cố ngoài thực tế có thể chỉ là do mất kết nối mạng internet tạm thời tại địa phương.
Phương án 4: Nền tảng tiếp quản vận hành và thanh lý tài sản thay các bên (Platform Takeover / Bailout)
Nội dung: Khi Operator bỏ rơi trại quá 48h, CrabShare cử đội ngũ kỹ thuật của nền tảng đến tiếp quản trang trại, thay mặt chăm sóc đàn cua và tổ chức bán thanh lý để thu hồi vốn cho nhà đầu tư.
Ưu điểm: Bảo vệ trực tiếp tài sản vật chất sống của nhà đầu tư tại trại.
Nhược điểm: Bất khả thi và vi phạm pháp luật nghiêm trọng: Vi phạm trắng trợn ranh giới tại TL-01 và Mục 4 PHIEU V1.0; CrabShare không có chức năng kinh doanh nuôi trồng thủy sản; việc tự ý xâm nhập trại nuôi tư nhân tiềm ẩn rủi ro hình sự; và nếu đàn cua tiếp quản bị chết, nền tảng phải gánh toàn bộ trách nhiệm bồi thường thiệt hại.
4. So sánh theo bộ tiêu chí chung
Năm tiêu chí đánh giá dưới đây được thiết lập trực tiếp từ các yêu cầu tại PHIEU V1.0 và TL-01 (thang điểm 1 đến 5):
Tiêu chí đánh giá | Trọng số | PA 1 (Thụ động) | PA 2 (Acknowledge & Leo thang) | PA 3 (Tự động đình chỉ) | PA 4 (Tiếp quản trại)
Tuân thủ ranh giới nền tảng (TL-01 & Mục 4) | 30% | 5 | 5 | 3 | 1
Bảo đảm quyền giám sát của NĐT (TP2, TP4) | 25% | 1 | 5 | 3 | 4
Bảo vệ tài sản sống của đàn cua RAS | 20% | 2 | 4 | 1 | 4
Tránh rủi ro tranh chấp & trách nhiệm dân sự | 15% | 3 | 5 | 2 | 1
Khả thi triển khai trong đồ án (TP4) | 10% | 5 | 4 | 3 | 1
Điểm tổng có trọng số | 100% | 3.10 | 4.70 | 2.45 | 2.35
Phân tích kết quả so sánh: Phương án 4 nhận điểm liệt (2.35) vì vi phạm nguyên tắc sống còn về ranh giới nền tảng tại TL-01. Phương án 3 (2.45) có nguy cơ gây thiệt hại cho đàn cua sống. Phương án 1 (3.10) thất bại vì che giấu sự cố. Phương án 2 đạt điểm số áp đảo (4.70) nhờ dung hòa hoàn hảo giữa cảnh báo sớm, minh bạch hóa cộng đồng và tuân thủ ranh giới công nghệ.
5. Phương án được chọn và lý do
QUYẾT ĐỊNH THIẾT KẾ: Chọn Phương án 2. Thiết lập cơ chế cảnh báo chủ động kết hợp quy tắc xác nhận bắt buộc (Acknowledge) có thời hạn SLA (12h – 24h) và tự động leo thang minh bạch (Automatic Escalation) lên Admin và Timeline của NĐT (BR-20), hiển thị theo quyền xem hàng hộp của Phiếu v1.4. Khi xảy ra bế tắc vận hành (quá 48h im lặng dữ liệu theo BR-31), Admin kích hoạt tình trạng bế tắc, đình chỉ tài khoản Operator, xuất Gói bằng chứng kiểm toán độc lập (Audit Package kèm hash SHA-256) để các bên tự thực thi quyền dân sự; nền tảng tuyệt đối không tiếp quản trang trại hay tự ý thanh lý tài sản.
Những đánh đổi đã chấp nhận
Chấp nhận giới hạn nền tảng không có tay chân thực địa: Nếu Operator cố tình bỏ rơi trang trại, nền tảng không thể cử người đến cứu hộ đàn cua. Đánh đổi này là bắt buộc để giữ vững định vị công cụ điều phối phần mềm (TL-01) và không làm phát sinh trách nhiệm bồi thường thiệt hại sản xuất.
Chấp nhận rủi ro xác nhận đối phó: Operator có thể bấm Acknowledge trên App nhưng không khắc phục ngoài đời. Hệ thống bù đắp bằng việc theo dõi hao hụt, nhật ký và sự kiện hộp ở các lần ghi nhận tiếp theo và trừ điểm uy tín Operator (TL-25, BR-47).
6. Cách làm (Thiết kế chi tiết luồng xử lý)
6.1 Ma trận phân cấp Cảnh báo (Alert Classification Matrix)
Loại cảnh báo | Điều kiện kích hoạt tự động (Triggers) | Thời hạn Acknowledge (SLA) | Hành động khi quá hạn (Escalation)
Mức 1: Cảnh báo Nhẹ (Info/Warning) | Thiếu nhật ký ngày hoặc ghi nhận thức ăn 01 ngày; sự kiện hộp từ ứng dụng hoặc API nhận dữ liệu thiếu hay lệch số hộp đang nuôi (Phiếu v1.4 bỏ đo nhiệt độ, độ mặn). | 24 giờ | Nhắc nhở lần 2 trên App Operator. Chưa hiển thị ra NĐT.
Mức 2: Cảnh báo Nghiêm trọng (Critical) | Tỷ lệ cua chết tăng vọt >5% trong 24 giờ; tỷ lệ sống dự kiến xuống dưới ngưỡng thù lao của Lô; yêu cầu chụp ngẫu nhiên quá hạn; hoặc bằng chứng bị gắn cờ đang chờ Người thẩm định. | 12 giờ | Bắn notification khẩn cấp. Quá 12h: Hiển thị Banner đỏ trên Batch Timeline của NĐT (chi tiết theo hộp chỉ hiện cho nhà đầu tư của hàng đó), trừ điểm uy tín Operator.
Mức 3: Bế tắc vận hành (Operational Deadlock) | Không có bất kỳ nhật ký, sự kiện hộp hoặc ảnh nào được ghi nhận trong 48 giờ liên tục (BR-31). | 24 giờ để giải trình | Kích hoạt quy trình Bế tắc: Đình chỉ tài khoản Operator; Đóng băng giải ngân; Xuất Gói bằng chứng kiểm toán cho NĐT.
6.2 Quy trình xác nhận cảnh báo (Acknowledge Flow)
1. Khi Alert Mức 2 hoặc 3 được sinh ra, hệ thống gửi Notification qua App/SMS tới Operator.
2. Operator truy cập màn hình Chi tiết Cảnh báo, đọc thông số vượt ngưỡng.
3. Operator chọn hành động khắc phục từ danh mục (ví dụ: Thay nước, Bổ sung oxy, Cách ly ô bệnh, Thả bù giống) và nhập ghi chú thực tế.
4. Bấm 'Xác nhận xử lý': Trạng thái Alert chuyển sang ACKNOWLEDGED. Lưu vết: OperatorId, Timestamp, ActionTaken vào Audit Log bất biến.
6.3 Quy trình xử lý Bế tắc vận hành (BR-31 Flow)
1. Sau 48 giờ không có dữ liệu: Hệ thống kích hoạt trạng thái DEADLOCK_WARNING, gửi thông báo tối hậu thư yêu cầu giải trình trong 24 giờ.
2. Nếu hết 24 giờ vẫn im lặng: Admin can thiệp chuyển Batch sang DISPUTED_DEADLOCK, tạm đình chỉ tài khoản Operator.
3. Hệ thống phát lệnh đóng băng đợt giải ngân tiếp theo từ tài khoản phong tỏa (TL-02/TL-03).
4. Hệ thống tự động đóng gói toàn bộ Audit Log + ảnh bằng chứng thành Gói bằng chứng số (Audit Package) gắn mã băm SHA-256.
5. Gửi thông báo khẩn cấp tới toàn bộ NĐT kèm liên kết tải Gói bằng chứng để các bên tự thỏa thuận dân sự hoặc khởi kiện theo quy định pháp luật.
6. Thông báo cho khách đã đặt trước của Lô rằng lịch giao có thể bị ảnh hưởng; nếu Lô dừng giữa chừng, đơn đặt trước được hoàn đủ cọc theo TL-28 (đề xuất, cần xác nhận).
7. Đo lường (Bảng chỉ số nghiệp vụ)
Tên chỉ số | Công thức tính toán | Ngưỡng mong muốn | Ý nghĩa cảnh báo khi lệch
Tỷ lệ phản hồi đúng hạn (SLA Compliance) | (Số Alert được Acknowledge trong hạn / Tổng Alert sinh ra) x 100% | ≥ 90% | Dưới 80%: Operator thiếu tập trung, lơ là quản lý; tự động hạ bậc điểm uy tín.
Thời gian phản hồi trung bình (MTTA) | Tổng thời gian từ lúc sinh Alert đến lúc bấm Acknowledge chia tổng số Alert | ≤ 6 giờ | MTTA càng nhỏ chứng tỏ cơ sở nuôi túc trực hệ thống RAS càng chặt chẽ.
Tỷ lệ bế tắc vận hành (Deadlock Rate) | (Số Batch bị kích hoạt BR-31 / Tổng số Batch đã mở) x 100% | = 0% | Nếu > 0%: Quy trình thẩm định năng lực Operator đầu vào (KYC - BR-55) có vấn đề.
8. Điều không được làm
Tuyệt đối không để cảnh báo rơi vào im lặng: Bất kỳ cảnh báo nghiêm trọng nào quá hạn mà không được xử lý đều bắt buộc phải hiển thị công khai cho toàn bộ nhà đầu tư của Batch nhìn thấy.
Không cử nhân sự nền tảng đi tiếp quản trại nuôi: Nghiêm cấm nhận chìa khóa trại hoặc đứng ra chăm sóc thay; không làm phát sinh trách nhiệm dân sự đối với sự sống chết của đàn cua.
Không tự ý ra quyết định bán thanh lý đàn cua: Nền tảng không phải là chủ sở hữu đàn cua (theo TL-18, đàn cua là tài sản chung theo phần của các bên đã góp vốn; Operator nuôi giữ và chỉ định đoạt trong phạm vi uỷ quyền vận hành bình thường), không có quyền định đoạt tài sản thay các bên.
Không cho phép xóa hoặc sửa đổi lịch sử Alert: Mọi cảnh báo dù là báo động giả cũng chỉ được chuyển trạng thái sang RESOLVED kèm lý do, không được xóa khỏi Audit Log.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
1. Khung thời gian SLA (12h cho Critical, 48h cho Bế tắc) cần được kiểm chứng thực tế xem có phù hợp với nhịp sinh hoạt và điều kiện kết nối internet tại các vùng nuôi ven biển hay không.
Khả năng tích hợp kênh viễn thông (SMS Gateway / Cuộc gọi tự động) trong trường hợp khẩn cấp chưa được đánh giá chi phí vận hành thực tế.
Code hiện còn loại cảnh báo WaterQuality và LowStock cùng ngưỡng pH, nhiệt độ nước, độ mặn trong cấu hình Alerts:Thresholds. Theo Phiếu v1.4 các loại này không còn nguồn dữ liệu (không phần cứng, không niêm yết), cần gỡ khỏi luồng nghiệp vụ hoặc ghi rõ là dữ liệu cũ.
9.2 Danh sách việc cần làm tiếp
1. Xây dựng module Notification Service (tích hợp Firebase Cloud Messaging cho App Flutter và SMS Gateway cho tình huống khẩn cấp).
Định nghĩa cấu trúc dữ liệu AlertEvent và tích hợp hàm hash SHA-256 để phục vụ việc xuất gói bằng chứng (Audit Package) cho nhật ký kiểm toán (TP1) và truy xuất (TP2).
Hoàn thiện giao diện Banner cảnh báo đỏ trên ứng dụng di động Flutter để nhà đầu tư nhận diện tức thì khi có sự cố leo thang.
Chốt định dạng sự kiện của API nhận dữ liệu (tool giả lập thiết bị và camera) để job DataSilence tính cả dữ liệu đến qua API, và thêm cảnh báo khi tỷ lệ sống dự kiến xuống dưới ngưỡng thù lao của Lô.
