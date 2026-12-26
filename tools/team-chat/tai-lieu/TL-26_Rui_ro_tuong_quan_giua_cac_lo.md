# TL-26_Rui_ro_tuong_quan_giua_cac_lo

TL-26
Rủi ro tương quan giữa các lô
Vì sao rải vốn qua nhiều lô của cùng một trại không phân tán được rủi ro, và hệ thống cảnh báo thế nào
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế nghiệp vụ (Design Decision Record)
Căn cứ pháp lý & học thuật | Phiếu đăng ký v1.4 (04/11/2026); PHIEU V1.0.docx (Mục 3.2.c Operator/System, Mục 3.2.e RAS, Mục 3.3.a TSK-03), Tài Liệu.docx (BR-11, BR-65), Lý thuyết Danh mục Hiện đại (Harry Markowitz - MPT), Bộ luật Dân sự 2015. Mã TSK-03 là mã công việc của Phiếu v1.0; theo Phiếu v1.4 (mục 3.2 g) phần việc này thuộc TP2
Trạng thái | Đã chốt; điều chỉnh 05/10/2026: bỏ Phân hệ nước (Water Loop), nhóm rủi ro tương quan theo trại (xem mục 0). Căn cứ cho BR-11, BR-65; phần việc TP2 (hộp, hàng hộp, Lô) và TP1 (giữ chỗ, góp vốn)
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4 05/11/2026 – sửa theo kết quả rà soát nội bộ: dựng lại bảng, trích đúng DDL của code (physical_slot, slot_allocation), chú thích DDL theo cú pháp SQL Server; ghi đúng tên đề tài đã đăng ký
0. Điều chỉnh ngày 05/10/2026
CrabShare không quản lý hệ thống nước của trại. Người nuôi chỉ nhập nhật ký hằng ngày (lượng thức ăn, sự kiện hộp) và ảnh trong ứng dụng, hoặc dữ liệu được gửi qua API nhận dữ liệu từ tool giả lập thiết bị và camera; theo Phiếu v1.4 hệ thống không thu nhiệt độ, độ mặn; phần mềm không biết ô nào nối với vòng nước nào. Vì vậy tài liệu bỏ khái niệm Phân hệ nước (Water Loop, bảng water_system) và chỉ số E_water. Mục 5, 6, 8 và 9 bên dưới đã sửa theo điều chỉnh này; mục 1–4 giữ nguyên làm bối cảnh: lây bệnh qua nước là một lý do khiến các lô cùng trại tương quan, không phải chức năng của hệ thống.
BR-11 giữ nguyên: một ô chỉ thuộc một lô đang chạy, tổng ô gọi vốn không vượt công suất đã duyệt. Ô nuôi thuộc thẳng người nuôi (physical_slot.operator_id).
BR-65 đổi đơn vị nhóm từ vòng nước sang trại. Các lô của cùng một trại chung người vận hành, địa điểm, nguồn điện và nguồn dịch bệnh nên vẫn tương quan với nhau. Trang lô liệt kê các lô khác đang chạy của cùng trại; khi nhà đầu tư góp, hệ thống tính E_farm và cảnh báo nếu vượt ngưỡng (mục 6.2). Không khoá giao dịch.
Điều chỉnh ngày 04/11/2026 (Phiếu v1.4): nhà đầu tư chọn hàng hộp khi giữ chỗ. Chọn nhiều hàng khác nhau trong cùng một Lô không phân tán rủi ro, vì doanh thu và lỗ vẫn chia theo tỷ lệ vốn trên toàn Lô và cua chết nhiều thì mọi nhà đầu tư chịu theo tỷ lệ vốn. E_farm vì thế tính theo vốn chứ không theo số hàng; các khoản góp vào nhiều hàng của cùng Lô cộng chung vào V_same_farm.
1. Vấn đề cần giải quyết
Mô hình nuôi cua biển trong nhà ứng dụng công nghệ tuần hoàn nước (Recirculating Aquaculture Systems - RAS) là giải pháp công nghệ cốt lõi được định vị tại Mục 3.1 và Mục 3.2.e của Phiếu đăng ký đề tài (PHIEU V1.0.docx). Trong hệ thống này, mỗi con cua được nuôi biệt lập trong một hộp nhựa riêng biệt (Slot/Box) để ngăn chặn hoàn toàn tập tính ăn thịt lẫn nhau (cannibalism). Tuy nhiên, về mặt hạ tầng thủy lực và sinh học, các hộp nuôi không vận hành độc lập mà được kết nối thành từng cụm, dùng chung một phân hệ lọc nước tuần hoàn (Water Loop) bao gồm bể lọc cơ học (drum filter), bể lọc sinh học (biofilter), hệ thống khử trùng (UV/Ozone) và đường ống bơm hồi lưu.
Đặc tính hạ tầng dùng chung này đặt ra hai thách thức sống còn đối với mô hình gọi vốn đầu tư chia sẻ doanh thu của CrabShare:
Rủi ro bán khống năng lực nuôi (Capacity Overselling / Double-booking): Nếu không quản lý chặt chẽ ở cấp độ từng slot vật lý, một Operator có thể mở nhiều Lô nuôi (Batch) danh nghĩa để huy động vốn vượt quá công suất thực tế của trại nuôi. Ví dụ: Cơ sở chỉ có 1.000 hộp nuôi thật nhưng mở 3 Batch khác nhau để huy động vốn cho 3.000 hộp, lấy tiền của nhà đầu tư sau nuôi bù cho nhà đầu tư trước theo kiểu Ponzi.
Rủi ro tương quan sinh học ngụy tạo sự đa dạng hóa (Correlation Risk): Theo Lý thuyết Danh mục Hiện đại (Modern Portfolio Theory - Harry Markowitz), nhà đầu tư thường rải vốn vào nhiều Batch khác nhau để phân tán rủi ro ('không bỏ tất cả trứng vào một giỏ'). Tuy nhiên, nếu một nhà đầu tư chia 100 triệu đồng vào 3 Batch khác nhau nhưng cả 3 Batch này đều dùng chung một đường ống nước tuần hoàn, thì hệ số tương quan rủi ro dịch bệnh giữa các lô này tiệm cận mức tuyệt đối (rho ~ 1.0). Khi có mầm bệnh nguy hiểm (như virus đốm trắng WSSV, vi khuẩn Vibrio) hoặc sự cố sụp đổ hệ vi sinh (ammonia/nitrite tăng vọt), nước tuần hoàn sẽ truyền mầm bệnh tới 100% các hộp trong vòng vài giờ. Toàn bộ các lô sẽ cùng chết đồng loạt. Sự 'đa dạng hóa' của nhà đầu tư khi đó chỉ là một ảo ảnh tâm lý đầy nguy hiểm.
Câu hỏi duy nhất tài liệu phải trả lời: Làm thế nào để thiết kế cơ chế quản lý không gian vật lý và cảnh báo danh mục đầu tư nhằm ngăn chặn tuyệt đối hành vi bán khống năng lực nuôi của Operator, đồng thời bóc trần sự thật về rủi ro tương quan sinh học giữa các lô dùng chung hệ thống nước tuần hoàn mà không can thiệp thô bạo vào quyền tự do định đoạt vốn của nhà đầu tư?
2. Ràng buộc chi phối lựa chọn
Mã | Ràng buộc bên ngoài | Bản chất của ràng buộc | Hệ quả bắt buộc đối với thiết kế
RB-01 | Cơ chế lây truyền dịch bệnh trong hệ thống RAS (Giáo trình Nuôi RAS & PHIEU V1.0 Mục 3.2.e) | Dòng nước tuần hoàn mang theo mầm bệnh (WSSV, Vibrio) và độc chất luân chuyển liên tục qua toàn bộ các hộp nuôi trong cùng một phân hệ (chu kỳ 30–60 phút/vòng). | Các Batch dùng chung một phân hệ nước tuần hoàn (Water Loop) có hệ số tương quan rủi ro dịch bệnh 100%. Không thể coi các lô này là độc lập về mặt quản trị rủi ro sinh học.
RB-02 | Bất biến không gian vật lý và tính duy nhất của Slot (PHIEU V1.0 Mục 3.2.c Operator; phần việc TP2) | Mỗi hộp nuôi (Slot) tại trại là tài sản vật lý duy nhất, có tọa độ cố định và chỉ nuôi được 01 con cua tại một thời điểm. | Một Slot vật lý tuyệt đối không được gán đồng thời cho hai Batch đang chạy. Tổng số slot của mọi Batch đang hoạt động không được vượt quá năng lực vật lý đã duyệt (BR-11).
RB-03 | Quyền tự do định đoạt tài sản của Nhà đầu tư (Bộ luật Dân sự 2015 Điều 3 & TL-01) | Nhà đầu tư cá nhân có quyền tự do góp vốn và tự chịu trách nhiệm về quyết định của mình; nền tảng chỉ là hạ tầng thông tin, không phải cơ quan giám hộ tài chính. | Hệ thống không được áp đặt lệnh cấm cứng (Hard Cap) tước quyền góp vốn của người dùng, mà chỉ cung cấp cảnh báo minh bạch rủi ro (Soft Warning) để họ tự quyết định (BR-65).
RB-04 | Hiệu quả kinh tế của chu kỳ nuôi cuốn chiếu (Thực tiễn vận hành trại cua công nghệ cao) | Trại nuôi RAS quy mô lớn phải thả giống và thu hoạch gối đầu liên tục theo tuần để tối ưu chi phí vận hành và cung cấp hàng tươi sống thường xuyên ra thị trường. | Hệ thống bắt buộc phải cho phép một Operator vận hành nhiều Batch song song cùng lúc trong giới hạn công suất thực tế của trại, không được ép chỉ nuôi đơn lô.
3. Các phương án đã cân nhắc
3.1. Phương án 1: Không cảnh báo gì (Mặc định thị trường tự do)
Mô tả: Hệ thống chỉ quản lý các Batch theo mã định danh độc lập. Trang chi tiết Batch và trang danh mục đầu tư không hiển thị thông tin về việc các lô có dùng chung hệ thống nước hay không, và không đưa ra bất kỳ cảnh báo nào về mức độ tập trung vốn của nhà đầu tư.
Ưu điểm: Thiết kế kiến trúc phần mềm cực kỳ đơn giản; không tốn chi phí phát triển module quản lý phân hệ nước (Water Loop); tỷ lệ chuyển đổi góp vốn của nhà đầu tư không bị gián đoạn bởi các màn hình cảnh báo.
Nhược điểm: Che giấu sự thật kỹ thuật nghiêm trọng. Nhà đầu tư rơi vào cái bẫy 'đa dạng hóa ảo tưởng'. Khi xảy ra sự cố sốc nước hoặc bùng phát dịch bệnh làm chết chùm toàn bộ các lô, nhà đầu tư sẽ bức xúc và cáo buộc nền tảng thông đồng với chủ trại lừa dối khách hàng, dẫn đến khủng hoảng niềm tin và tranh chấp pháp lý gay gắt.
3.2. Phương án 2: Cấm một Operator vận hành nhiều lô cùng lúc (Quy tắc độc quyền đơn lô)
Mô tả: Mỗi cơ sở nuôi (Operator) tại một thời điểm chỉ được phép mở và vận hành duy nhất 01 Batch. Chỉ khi Batch hiện tại hoàn thành thu hoạch, quyết toán và đóng lô hoàn toàn thì Operator mới được phép mở Batch tiếp theo.
Ưu điểm: Triệt tiêu hoàn toàn rủi ro bán khống năng lực nuôi và loại bỏ hoàn toàn rủi ro tương quan giữa các lô của cùng một chủ trại; giảm nhẹ tối đa độ phức tạp trong việc kiểm toán và giám sát vận hành.
Nhược điểm: Phá vỡ hoàn toàn hiệu quả kinh tế của mô hình nuôi RAS công nghiệp. Một cơ sở quy mô 5.000 – 10.000 hộp không thể gom tất cả vào một vụ nuôi duy nhất vì nguồn cung con giống không đủ và nhu cầu thị trường đòi hỏi phải có cua bán cuốn chiếu quanh năm. Bắt buộc nuôi đơn lô sẽ gây lãng phí công suất chuồng trại, đẩy chi phí khấu hao lên cao và khiến Operator rời bỏ nền tảng.
3.3. Phương án 3: Công khai lô dùng chung hệ thống nước (điều chỉnh 05/10/2026: nhóm theo trại, xem mục 0) + Cảnh báo tập trung vốn danh mục (Phương án chọn - BR-11 & BR-65)
Mô tả: Hệ thống thiết lập cơ chế kiểm soát kép:
Lớp kiểm soát vật lý (BR-11): Quản lý định danh duy nhất từng hộp nuôi (Slot). Ràng buộc cứng ở tầng cơ sở dữ liệu ngăn chặn 1 slot bị gán trùng cho 2 Batch đang chạy; tổng số slot gọi vốn bị chặn trần bởi công suất vật lý đã được Admin duyệt.
Lớp cảnh báo danh mục (BR-65): Khai báo liên kết giữa Slot và Phân hệ nước tuần hoàn (Water Loop). Trang chi tiết Batch công khai minh bạch các lô đang dùng chung nguồn nước. Trên trang Quản lý danh mục của Nhà đầu tư, hệ thống tự động tính toán Chỉ số Phơi nhiễm Nguồn nước (E_water); nếu vượt ngưỡng an toàn (> 40%), hệ thống hiển thị cảnh báo rủi ro tương quan và bắt buộc tick xác nhận nhận thức rủi ro trước khi chuyển tiền.
Ưu điểm: Chặn đứng 100% gian lận bán khống hạ tầng vật lý bằng kiểm soát kỹ thuật bất biến. Tôn trọng quyền tự do dân sự và tính trung lập của nền tảng theo TL-01: minh bạch toàn bộ rủi ro sinh học thật của công nghệ RAS để nhà đầu tư tự quyết định. Phù hợp tuyệt đối với thực tiễn sản xuất cuốn chiếu.
Nhược điểm: Tăng độ phức tạp của mô hình dữ liệu (phân cấp Facility -> WaterSystem -> Slot -> BatchAllocation); có thể làm chậm nhẹ quá trình chốt lệnh góp vốn do người dùng phải đọc và xác nhận cảnh báo.
3.4. Phương án 4: Áp trần cứng (Hard Cap) giới hạn tỷ lệ vốn rót vào các lô tương quan
Mô tả: Hệ thống tự động khóa nút góp vốn và từ chối giao dịch nếu một nhà đầu tư dồn vốn vào các Batch dùng chung một hệ thống nước vượt quá một tỷ lệ cố định (ví dụ tối đa 30% tổng tài sản của nhà đầu tư hoặc tối đa 20% quy mô của Water Loop đó).
Ưu điểm: Cưỡng chế bảo vệ tuyệt đối nhà đầu tư khỏi rủi ro 'cháy tài khoản' khi dịch bệnh bùng phát trên diện rộng.
Nhược điểm: Vi phạm nghiêm trọng quyền tự do định đoạt tài sản trong giao dịch dân sự theo Bộ luật Dân sự 2015. Gây ức chế trải nghiệm cho các nhà đầu tư lớn muốn góp phần lớn vốn vào trại họ tin tưởng (bao tiêu của nhà đầu tư đã bỏ theo Phiếu v1.4). Thúc đẩy hành vi lách luật bằng cách tạo nhiều tài khoản ảo (Sybil accounts) để lách trần góp vốn.
4. So sánh theo bộ tiêu chí chung
Tiêu chí đánh giá | Trọng số | Phương án 1 (Không cảnh báo) | Phương án 2 (Cấm nhiều lô) | Phương án 3 (Công khai & Cảnh báo) | Phương án 4 (Trần cứng - Hard Cap)
Khả năng ngăn chặn bán khống slot (BR-11) | 25% | 1.0 (0.25) | 5.0 (1.25) | 5.0 (1.25) | 3.5 (0.875)
Hiệu quả cảnh báo rủi ro sinh học (BR-65) | 25% | 1.0 (0.25) | 5.0 (1.25) | 4.8 (1.20) | 4.5 (1.125)
Tôn trọng quyền tự do hợp đồng (TL-01) | 20% | 5.0 (1.00) | 1.0 (0.20) | 4.9 (0.98) | 1.5 (0.300)
Phù hợp thực tiễn kinh tế nuôi RAS cuốn chiếu | 15% | 5.0 (0.75) | 1.0 (0.15) | 4.7 (0.705) | 2.5 (0.375)
Trải nghiệm người dùng & Khả thi kỹ thuật | 15% | 5.0 (0.75) | 4.5 (0.675) | 4.0 (0.60) | 2.5 (0.375)
TỔNG ĐIỂM CÓ TRỌNG SỐ | 100% | 3.000 | 3.525 | 4.735 | 3.050
Giải thích vì sao các phương án thua lại thua ở đúng tiêu chí đó:
Phương án 1 (3.000 điểm) thất bại nặng nề ở khả năng ngăn chặn bán khống (1.0) và cảnh báo rủi ro sinh học (1.0). Việc buông lỏng quản lý trong mô hình kỹ thuật dùng chung nguồn nước đồng nghĩa với việc đẩy toàn bộ rủi ro cho nhà đầu tư gánh chịu.
Phương án 2 (3.525 điểm) bị loại vì bóp chết mô hình sản xuất cuốn chiếu (1.0 ở tính thực tiễn kinh tế) và tước đoạt quyền mở rộng kinh doanh của Operator.
Phương án 4 (3.050 điểm) bị đánh tụt điểm ở 'Tôn trọng quyền tự do hợp đồng' (1.5) do sự áp đặt hành chính thô bạo, gây cản trở các khoản góp vốn lớn hợp pháp và thúc đẩy người dùng tạo tài khoản ảo để gian lận.
5. Phương án được chọn và lý do
QUYẾT ĐỊNH THIẾT KẾ: Hệ thống CrabShare áp dụng Phương án 3:
Ràng buộc cứng về Năng lực nuôi (BR-11): Khóa kỹ thuật ở cấp độ Slot vật lý, bảo đảm một slot không bao giờ bị phân bổ đồng thời cho hai Batch đang hoạt động; tổng slot gọi vốn không vượt quá công suất được duyệt.
Ràng buộc mềm về Rủi ro tương quan (BR-65): bắt buộc công khai danh sách các Batch đang chạy của cùng trại; tự động tính Chỉ số tập trung theo trại (E_farm) trên danh mục của từng nhà đầu tư và hiện cảnh báo rủi ro tương quan khi vượt ngưỡng (điều chỉnh 05/10/2026, trước đây nhóm theo Phân hệ nước).
Lý do lựa chọn cốt lõi:
Chặn đứng hoàn toàn gian lận bán khống hộp nuôi: Khóa bất biến ở tầng cơ sở dữ liệu bảo đảm tính toàn vẹn 100% giữa thế giới thực và thế giới số. Một cơ sở nuôi có 1.000 hộp thì tuyệt đối không thể huy động vốn cho hộp thứ 1.001 khi các hộp cũ chưa giải phóng.
Nói rõ các lô cùng trại không phải là đa dạng hoá: nhà đầu tư thấy các lô của cùng một trại cùng chịu chung biến cố (mất điện, dịch bệnh, người nuôi bỏ trại) để không rơi vào cái bẫy "tưởng rải vốn là an toàn".
Bảo toàn tính trung lập pháp lý của nền tảng: Hệ thống thực hiện đúng chức năng của một hạ tầng công nghệ thông minh: Minh bạch dữ liệu — Cảnh báo đúng lúc — Trao quyền quyết định cuối cùng cho người sở hữu vốn.
Những đánh đổi đã chấp nhận:
Mô hình dữ liệu chỉ 3 cấp: Cơ sở nuôi -> Hộp nuôi vật lý -> Phân bổ lô (điều chỉnh 05/10/2026; trước đây có thêm cấp Phân hệ nước).
Quản trị viên chỉ thẩm định công suất ô của trại trong quy trình duyệt người nuôi; không thẩm định đường ống hay bể lọc vì hệ thống không quản lý hạ tầng nước (điều chỉnh 05/10/2026).
Chấp nhận tỷ lệ hủy lệnh nhất định: Khi cảnh báo rủi ro tương quan xuất hiện, một tỷ lệ nhà đầu tư thận trọng sẽ dừng lại hoặc giảm tiền, làm chậm tiến độ gọi vốn của một số lô nhưng đổi lại là sự an toàn và bền vững của toàn bộ hệ sinh thái.
6. Cách làm chi tiết (Implementation Specification)
6.1. Mô hình dữ liệu cơ sở dữ liệu quan hệ (SQL Server DDL)
Để thực thi BR-11, cơ sở dữ liệu dùng hai bảng đã có trong crabshare_sqlserver.sql: physical_slot và slot_allocation (điều chỉnh 05/10/2026: bỏ bảng water_systems). Đoạn dưới trích các cột liên quan, đúng tên và cú pháp SQL Server của script. BR-65 không cần bảng riêng: E_farm (planned, chưa có trong code) được tính lúc giữ chỗ từ các khoản góp của nhà đầu tư (contribution) và batch.operator_id.
-- (Đã bỏ 05/10/2026) Bảng water_systems: hệ thống không quản lý hệ nước của trại; ô nuôi tham chiếu thẳng người nuôi.
/* 1. Hộp nuôi vật lý (trích crabshare_sqlserver.sql, phần V001; rút gọn cột) */ CREATE TABLE dbo.physical_slot ( slot_id BIGINT IDENTITY(1,1) NOT NULL, operator_id BIGINT NOT NULL, slot_code VARCHAR(30) NOT NULL, /* ví dụ 'BOX-A1-001' */ row_code VARCHAR(10) NULL, /* mã hàng hộp; BoxRow của Phiếu v1.4 (planned) gom các hộp được cấp cho Lô theo row_code */ status VARCHAR(20) NOT NULL CONSTRAINT df_physical_slot_status DEFAULT ('Available'), CONSTRAINT pk_physical_slot PRIMARY KEY (slot_id), CONSTRAINT ux_slot_code UNIQUE (operator_id, slot_code), CONSTRAINT ck_physical_slot_status CHECK (status IN ('Available', 'Occupied', 'Maintenance')) ); ALTER TABLE dbo.physical_slot ADD CONSTRAINT fk_physical_slot_operator_id FOREIGN KEY (operator_id) REFERENCES dbo.operator (operator_id);
/* 2. Phân bổ ô cho Lô, chống double-booking theo BR-11 (trích crabshare_sqlserver.sql, phần V001) */ CREATE TABLE dbo.slot_allocation ( slot_allocation_id BIGINT IDENTITY(1,1) NOT NULL, batch_id BIGINT NOT NULL, slot_id BIGINT NOT NULL, allocated_at DATETIMEOFFSET(3) NOT NULL CONSTRAINT df_slot_allocation_allocated_at DEFAULT (SYSDATETIMEOFFSET()), released_at DATETIMEOFFSET(3) NULL, /* NULL khi Lô còn giữ ô */ CONSTRAINT pk_slot_allocation PRIMARY KEY (slot_allocation_id) ); ALTER TABLE dbo.slot_allocation ADD CONSTRAINT fk_slot_allocation_batch_id FOREIGN KEY (batch_id) REFERENCES dbo.batch (batch_id); ALTER TABLE dbo.slot_allocation ADD CONSTRAINT fk_slot_allocation_slot_id FOREIGN KEY (slot_id) REFERENCES dbo.physical_slot (slot_id); CREATE UNIQUE INDEX ux_slot_active ON dbo.slot_allocation (slot_id) WHERE released_at IS NULL;
Ghi chú kỹ thuật: index có điều kiện ux_slot_active (duy nhất trên slot_id với điều kiện released_at IS NULL) bảo đảm mỗi ô chỉ có tối đa 01 bản ghi phân bổ còn hiệu lực. Mọi hành vi phân bổ một ô đang nuôi cho một Lô khác bị cơ sở dữ liệu chặn ngay với lỗi vi phạm khoá duy nhất. Script dùng index có điều kiện này thay cho ràng buộc UNIQUE (physical_slot_id, released_at) của bản trước.
6.2. Thuật toán tính toán và cảnh báo Rủi ro tương quan (BR-65)
Khi Nhà đầu tư chọn hàng hộp và giữ chỗ trong một Batch mục tiêu (B_target):
Bước 1: Hệ thống xác định trại (operator_id) của B_target.
Bước 2: Truy vấn danh mục đầu tư đang hoạt động của Nhà đầu tư để tính hai đại lượng:
V_total: Tổng vốn đang đầu tư trên toàn hệ thống (bao gồm khoản dự kiến góp mới).
V_same_farm: Tổng vốn đang nằm trong các Batch của cùng trại với B_target (bao gồm khoản dự kiến góp mới).
Bước 3: Tính Chỉ số tập trung theo trại: E_farm = (V_same_farm / V_total) * 100%.
Bước 4: Xử lý ngưỡng cảnh báo:
Nếu E_farm <= 40%: Chuyển sang bước thanh toán bình thường.
Nếu E_farm > 40%: Hiện hộp cảnh báo rủi ro tương quan (màu cam): "Khoản góp này nâng tỷ lệ vốn của bạn vào các lô của trại [tên trại] lên [E_farm]%. Các lô cùng trại chịu chung biến cố như mất điện, dịch bệnh hay sự cố vận hành, nên rải vốn vào chúng không giúp phân tán rủi ro." Nhà đầu tư phải tick xác nhận đã đọc mới đi tiếp; hệ thống không chặn giao dịch.
6.3. Hiển thị công khai trên giao diện Lô nuôi (Batch Detail UI)
Trên trang thông tin Lô nuôi (Batch Detail), hệ thống bổ sung mục bắt buộc "Các lô khác của cùng trại":
Hiển thị số hộp của lô này trên tổng công suất hộp đã duyệt của trại. Ví dụ: 400 / 1.200 hộp.
Hiển thị danh sách các Batch đang chạy song song của cùng trại để nhà đầu tư tự đánh giá mức tập trung.
7. Đo lường
Tên chỉ số đo lường | Cách tính toán | Ngưỡng mong muốn | Ngưỡng cảnh báo / Xử lý
Tỷ lệ phân bổ trùng Slot (R_double) | Số trường hợp 1 slot vật lý bị gán cho >= 2 Batch đang chạy / Tổng số lần phân bổ slot | 0.0% tuyệt đối | > 0.0% (Lỗi vi phạm bất biến BR-11, kích hoạt dừng hệ thống khẩn cấp)
Tỷ lệ nhận thức cảnh báo tương quan (R_ack) | Số lần nhà đầu tư đọc cảnh báo và tick xác nhận / Tổng số lần cảnh báo được kích hoạt | 100.0% | < 100% (Lỗi giao diện UI/UX cho phép lách qua cảnh báo)
Tỷ lệ hủy lệnh sau cảnh báo (R_drop) | Số giao dịch nhà đầu tư dừng lại hoặc giảm tiền sau khi thấy cảnh báo tương quan / Tổng số cảnh báo | 15% - 30% | < 5.0% (Cảnh báo mờ nhạt, người dùng bấm bỏ qua như phản xạ)
Độ tập trung vốn trung bình (E_avg) | Giá trị E_farm trung bình của toàn bộ các nhà đầu tư trên nền tảng | < 35.0% | >= 50.0% (Thị trường đang tích tụ rủi ro tập trung theo trại quá mức)
8. Điều không được làm
1. Tuyệt đối không cho phép tạo Batch vượt quá tổng năng lực slot vật lý khả dụng: Tổng số slot của các Batch ở trạng thái Funding, Stocked, In-Production không bao giờ được lớn hơn tổng số hộp nuôi vật lý đã được Admin duyệt tại cơ sở.
2. Tuyệt đối không áp đặt lệnh cấm cứng (Hard Cap) tước quyền góp vốn của Nhà đầu tư: Nền tảng chỉ cảnh báo minh bạch dữ liệu, không được đơn phương khóa giao dịch chỉ vì nhà đầu tư muốn dồn vốn vào trại họ tin tưởng.
3. Tuyệt đối không cho phép Operator chuyển ô đang nuôi sang lô khác khi Batch đang chạy: phân bổ ô bị khoá trong suốt chu kỳ nuôi để chống tráo ô sau lưng nhà đầu tư.
4. Tuyệt đối không ẩn các lô đang chạy song song của cùng trại khỏi trang lô.
5. Tuyệt đối không cho phép Operator xoá lịch sử sự cố của trại (hao hụt hàng loạt, dịch bệnh): dữ liệu đó công khai trên hồ sơ người nuôi (TL-25) và nằm trong nhật ký kiểm toán.
9. Giới hạn và việc cần làm tiếp
9.1. Những điều chưa được kiểm chứng (Unverified Assumptions)
Giả định các lô cùng trại có mức tương quan đủ cao để cần cảnh báo; phần mềm không đo được mức tương quan thật vì không có dữ liệu hạ tầng của trại.
Ngưỡng cảnh báo 40% là con số dựa trên lý thuyết phân bổ danh mục thận trọng, cần được kiểm chứng và tinh chỉnh thêm qua dữ liệu hành vi thực tế của người dùng trong pha chạy thử nghiệm (Pilot).
9.2. Danh sách việc cần làm tiếp (Next Steps)
1. (Bỏ ngày 05/10/2026) Thẩm định hạ tầng nước không thuộc phạm vi phần mềm.
(Bỏ ngày 05/10/2026) Tích hợp cảm biến: Phiếu loại phần cứng IoT khỏi phạm vi; từ Phiếu v1.4, tool giả lập thiết bị và camera thay phần cứng, gửi ảnh, thức ăn, sự kiện hộp và nhật ký qua API nhận dữ liệu, không gửi nhiệt độ hay độ mặn.
Phát triển biểu đồ nhiệt tương quan danh mục (Portfolio Correlation Heatmap): Xây dựng giao diện trực quan trên ứng dụng Flutter để nhà đầu tư nhìn thấy mức độ phụ thuộc giữa các khoản đầu tư của mình theo từng trại nuôi.
