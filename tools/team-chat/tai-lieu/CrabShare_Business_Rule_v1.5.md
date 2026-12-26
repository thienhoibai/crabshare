# CrabShare_Business_Rule_v1.5

CrabShare
TÀI LIỆU BUSINESS RULE
Quy tắc nghiệp vụ theo vòng đời Lô — mạng lưới B2B theo Lô, kiểm phẩm GradeAI
Mục | Nội dung
Đề tài | CrabShare — FA26SE229 (SEP490), Trường Đại học FPT
Giảng viên hướng dẫn | Lâm Hữu Khánh Phương
Nhóm | Nguyễn Đạo Thiện (trưởng nhóm), Tạ Hiểu Nhân, Nguyễn Ngọc Viên, Võ Tuấn Khôi
Phiên bản | 1.5 — 09/11/2026: đưa góp ý hội đồng Review 2 và phần IoT làm thật của phiếu v1.7 vào bản 1.4 (06/11/2026); giữ ba chế độ lô P, T, A và công thức quyết toán; không bỏ quy tắc nào, sửa 9, thêm 12 (BR-223…BR-234), mã cũ giữ nguyên
Căn cứ | Phiếu đăng ký v1.7 (09/11/2026); góp ý hội đồng Review 2 (09/11/2026); Huang và cộng sự (2026), Fishes 11:388 (bố trí hộp chụp và các điểm mốc đo trên mai); T/SCFA 0014-2024 bản sửa đổi hiệu lực 01/08/2026; Phiếu đăng ký v1.5 và v1.6; Business Plan v2.0 và SOP v2.0 của thầy (05/11/2026); bảng “CrabShare GradeAI – Conceptual ERD BA Catalog” của thầy (06/11/2026), sheet 04_BA_Issues đã chốt; bảng phân loại size và hạng thầy gửi (T/SCFA 0014-2024); buổi gặp thầy 04/11/2026; các quyết định của nhóm; tài liệu làm rõ TL-01…TL-31; tài liệu “Quy trình xây dựng ERD” của thầy
Phạm vi | Mô hình theo hướng của thầy: mạng lưới B2B theo Lô với ba chế độ P, T, A. Đồ án làm trọn quy trình lô P; lô T và A làm ở mức dữ liệu, hợp đồng và quyết toán. Phần mở rộng của bảng BA (giới thiệu đối tác, chấm điểm, dự báo, sự cố chất lượng) ghi ở mục 8. Phần IoT: trạm đo GradeAI và cụm cảm biến nước làm thật, camera chạy dàn mẫu thử một dàn hoặc giả lập; thiết bị thật và giả lập cùng chuẩn API
Quy mô | 234 quy tắc nghiệp vụ theo 7 workflow (mỗi workflow là một nhóm SOP của thầy) và phần quy tắc chung; 67 thực thể tiềm năng trong 8 vùng; bảng thuộc tính 5Đ cho từng thực thể
0. Cách đọc tài liệu
Tài liệu đi theo các bước của tài liệu “Quy trình xây dựng ERD” của thầy: bối cảnh, actor và quy trình nghiệp vụ (mục 1–3, quy tắc có mã và loại nằm ngay trong từng quy trình), báo cáo đầu ra (mục 4), trích danh từ để tìm thực thể (mục 5), rồi thuộc tính của từng thực thể theo quy tắc 5Đ (mục 6). ERD ba mức (Conceptual, Logical, Physical) vẽ từ mục 5 và 6, dùng ký hiệu chân quạ.
Chữ in đậm là thực thể tiềm năng; lần đầu xuất hiện kèm tên tiếng Anh, ví dụ Lô (CommercialBatch).
Chữ in nghiêng là thuộc tính, ví dụ giá sàn, hạn gọi vốn.
Mỗi quy tắc có mã BR-xxx, đánh từ BR-001 theo thứ tự quy trình (tổng 234 quy tắc). Cột “Mã cũ” ghi mã trong PRD mà các TL đang dẫn.
Loại quy tắc theo tài liệu của thầy: Ràng buộc, Sự kiện, Tính toán, Quy trình, Suy diễn.
Cột “Nguồn”: P = Phiếu đăng ký; T = buổi gặp thầy 04/11; SOP = SOP v2.0 hoặc Business Plan v2.0; TC = bảng size và hạng thầy gửi; GA = bảng Conceptual ERD BA GradeAI của thầy, sheet 04_BA_Issues (C01–C30, đã chốt 06/11); Q = quyết định của nhóm; TL-xx = tài liệu làm rõ; ĐX = đề xuất của tài liệu, cần nhóm duyệt (mục 8); IoT = phiếu v1.7, mục 3.2 h) phần IoT (09/11); HĐ2 = góp ý hội đồng Review 2 (09/11).
Actor “Hệ thống” là việc nền tảng tự chạy (job nền), không phải người dùng.
Tên Việt giữ như các bản trước để nhóm quen: “Lô” là thương vụ (CommercialBatch), “người nuôi” là đơn vị thực hiện của lô P, “Chi phí chuẩn” là kế hoạch chi phí đã khoá. Mục 9.1 liệt kê quy tắc đã sửa hoặc thêm so với bản 1.4; mục 9.2 đối chiếu mã.
1. Bối cảnh
Cua Cà Mau hiện được mua bán lẻ tẻ. Nông dân thu hoạch xong bán ngay và bị thương lái ép giá; khi mọi người cùng bắt cua dịp lễ thì dư hàng, qua dịp đó giá bị dập. Người mua ở nơi khác, nếu chỉ mua vài con, phải trả phí giao quá cao so với giá trị đơn. Các cơ sở nuôi cua trong hộp theo hệ thống tuần hoàn nước (RAS) mua cua sắp trưởng thành rồi vỗ béo khoảng 4–5 tuần; chất lượng và giá bán tăng rõ, nhưng khó nhất là đầu ra và vốn cho từng vụ.
CrabShare là mạng lưới hợp tác kinh doanh theo Lô và phân phối cua B2B tại TP.HCM (Business Plan v2.0 của thầy). Khách là nhà hàng hải sản, vựa, đại lý, tiểu thương và bếp trung tâm; không có bán lẻ B2C. Mỗi thương vụ là một Lô (CommercialBatch) có chế độ cố định:
Lô P – hợp tác lô: người nuôi thực hiện (mua cua, nuôi hoặc lưu giữ ở trại RAS, giao hàng); các đối tác góp vốn theo %; cuối vụ chia Revenue Pool = doanh thu thực thu − phí nền tảng − chi phí trừ (Chi phí chuẩn đã khoá, hoặc chi phí thực tế hợp lệ nếu hợp đồng chọn). Đây là mô hình nhóm đã đăng ký trong phiếu và là phần đồ án làm trọn.
Lô T – CrabShare mua bán: CrabShare mua cua, sở hữu hàng, chịu rủi ro và hưởng chênh lệch.
Lô A – kết nối đại lý: nhà cung cấp bán thẳng cho khách, CrabShare thu hoa hồng trên giá trị đã giao và đã thu tiền.
Ở mọi chế độ, cua đi qua cùng một chuỗi: mua nguồn → nhận và kiểm đầu vào → (lưu nuôi nếu có) → đo, AI suy luận, QC duyệt hạng → phân bổ cho đơn → giao và nghiệm thu → thu tiền → quyết toán. Khách đặt trước theo quy cách (theo số con hoặc theo kg) và đặt cọc trước khi có hàng, nên Lô có đầu ra trước khi mua cua.
Nền tảng giải quyết bốn điểm yếu mà phiếu đã nêu: tranh chấp khi quyết toán (chi phí khoá trước, công thức công khai); không thấy quá trình nuôi (bằng chứng chụp trực tiếp, camera hộp hoặc camera chạy dàn, truy xuất từng con theo lô nguồn); doanh thu tự khai (tiền đi qua tài khoản riêng của Lô, đối soát từng giao dịch); thoả thuận và đầu ra manh mún (đặt trước có cọc, bên cam kết thu mua theo giá sàn).
Từ bảng Conceptual ERD BA GradeAI của thầy (06/11/2026, 30 vấn đề C01–C30 đều đã chốt), bản này áp dụng:
Tách Lô (thương vụ) khỏi lô nguồn (SupplyLot) là lô cua thật; một Lô có nhiều lô nguồn (C01, C04, C30).
Mọi bên là đối tác (Party) có nhiều vai trò; vai trò trong từng Lô và trong từng hợp đồng tách riêng (C02, C19).
Mỗi con cua có mã nội bộ (CrabUnit) để đo, phân hạng, phân bổ và truy xuất; hộp chỉ là vị trí khi có lưu nuôi (C03, C21).
Mỗi Lô cố định chế độ P, T hoặc A; chế độ quyết định bên bán pháp lý, bên chịu rủi ro và cách quyết toán (C05, C17).
Phân hạng: cân điện tử cho khối lượng; AI chỉ đo chiều dài mai (CL) và C; QC kiểm cảm quan rồi mới duyệt hạng cuối; tách size, mức C, hạng cuối, tình trạng sống và an toàn thực phẩm; quyết định có phiên bản Draft/Hold/Approved; cua dưới 200 g là ngoài quy cách (C06–C12, C16, C23, C29).
Khách đặt theo quy cách (SKU), theo số con hoặc theo kg; giá đặt theo quy cách; tiền hàng theo kg nghiệm thu; cua được phân bổ sau khi QC duyệt (C13, C15, C26).
Giao nhận: đơn lớn chia đợt giao, mỗi đợt một chuyến; người nuôi tổ chức giao, nền tảng ghi nhận và nghiệm thu, không quản lý xe và tuyến (C20, C25).
Tiền: giao dịch tiền có mục đích và được phân bổ vào từng nghĩa vụ; cọc, vốn và tiền hàng không cộng lẫn vào doanh thu (C24, C27).
Quyết toán: cơ sở trừ chi phí chọn theo hợp đồng trước khi mở Lô; lưu cả Chi phí chuẩn và chi phí thực tế (C18).
Nhóm giữ nguyên các phần đã đăng ký trong phiếu v1.5 mà bảng của thầy chưa có (trưởng nhóm đồng ý 06/11/2026): eKYC và tài khoản nhận tiền; bậc thù lao theo tỷ lệ sống; gợi ý giá; giải ngân theo mốc; tài khoản riêng của Lô, yêu cầu thanh toán và lệnh chi; thiết bị IoT (từ bản 1.5 làm thật), ảnh thiết bị, cảnh báo, yêu cầu chụp và thẩm định bằng chứng; phản hồi quyết toán; tham số nền tảng; nhật ký kiểm toán.
1.1. Ngoài phạm vi và các phần đã bỏ
Ngoài phạm vi:
chuyển tiền thật và tài khoản chính thức với nhà cung cấp; cấp phép trung gian tài chính; chào mời góp vốn đại chúng;
robot chạy dàn hoàn chỉnh cho cả trại (đồ án làm mẫu thử một dàn hoặc tool giả lập gửi đúng chuẩn API); tích hợp phần mềm riêng của từng trại; phân hạng phá huỷ bằng mặt cắt sau hấp cho cua gạch và cua gạch dầu; công thức suy độ chắc thịt từ độ trong cả mai (chỉ thí nghiệm);
lập tuyến, ghép chuyến, quản lý xe; công nợ và hạn mức tín dụng; kho và sổ kho đầy đủ (chỉ ghi sự kiện tồn của từng con);
bán lẻ, sàn, đấu giá; chứng nhận xuất khẩu; thu hồi hàng đã giao và báo cơ quan chức năng;
phần mở rộng trong bảng BA của thầy: giới thiệu đối tác (PartnerReferral), chấm điểm đối tác (PartnerScorecard), dự báo nhu cầu (DemandForecast, SOP-03), sự cố chất lượng (QualityIncident) — mục 8.
Nhóm đã bỏ: hàng hộp (BoxRow) và việc khách chọn hộp (nay đặt theo quy cách); một giá mỗi kg chung cho cả Lô; giá tham chiếu dùng để tính cọc (nay theo giá từng quy cách); niêm yết, giỏ hàng; ký quỹ của người nuôi; chia đợt góp vốn; ngưỡng và cảnh báo chất lượng nước.
2. Actor
Actor | Việc chính | Ghi chú
Quản trị viên nền tảng (Platform Administrator) | Duyệt đối tác và vai trò, Lô, chế độ lô, hợp đồng mẫu, kế hoạch chi phí, chào giá, giá sàn, bậc thù lao và mốc giải ngân; duyệt giải ngân; xem lại eKYC; cấu hình tham số và bộ quy tắc phân hạng; theo dõi đối soát; duyệt quyết toán; quyết khiếu nại được chuyển lên; xuất báo cáo và nhật ký kiểm toán. Ở lô T, Admin thao tác thay CrabShare là đơn vị thực hiện. | Quyền thẩm định bằng chứng và quyền kiểm phẩm là quyền riêng trên tài khoản.
Nhân viên kiểm phẩm (QC Inspector) | Kiểm đầu vào từng con (loài, giới tính, sống, khoẻ, an toàn thực phẩm); kiểm cảm quan tại trạm đo và duyệt hạng cuối (Approved, Hold, Rejected); xác nhận lần hai ca giữ lại của QC khác; thăm trại và lập biên bản ở mốc giữa vụ; kiểm khi xuất và khi có tranh chấp. | Pool của nền tảng, được phân ngẫu nhiên theo buổi; không kiểm Lô mà mình có quan hệ.
Người nuôi (Operator, đơn vị thực hiện lô P) | Đăng ký hồ sơ; khai trại, dàn, hộp, thiết bị; tạo Lô, kế hoạch chi phí, chào giá (có gợi ý giá); mua cua của nhà cung cấp, nhận hàng; vận hành trạm đo (mở lượt đo, đặt cua, bấm nút), nhập thước kẹp khi được yêu cầu, hiệu chuẩn cân; lưu nuôi (nhật ký chăm sóc, sự kiện); trả lời cảnh báo, chụp bằng chứng; tổ chức giao từng đợt, cân hai lần; ghi đơn có hoá đơn và đơn hàng cuối; xử lý khiếu nại. | Một tài khoản do người đại diện đứng tên. Được góp vốn như nhà đầu tư thường.
Nhà đầu tư (Investor, đối tác góp vốn lô P) | eKYC; góp vốn theo % (hoặc số tiền), giữ chỗ, VietQR, ký hợp đồng; theo dõi mọi con cua và hộp của Lô, bằng chứng, biên bản thăm trại, cảnh báo, đã góp, đã giải ngân, còn giữ; xem và phản hồi quyết toán; nhận chi trả; biểu quyết thanh lý sớm. | Được đặt trước như khách hàng, trừ người nuôi của Lô và bên liên quan.
Khách hàng (Customer, người mua sỉ) | Tìm Lô trong bán kính giao; đặt trước theo quy cách (số con hoặc kg), chia đợt giao, cọc VietQR; nhận hàng, cân lần hai, nghiệm thu, trả phần còn lại; khiếu nại kèm ảnh; đánh giá; quét QR truy xuất. | Nhà hàng, vựa, đại lý, tiểu thương, bếp trung tâm. Không có khách lẻ.
Đối tác được ghi nhận (không bắt buộc tài khoản) | Nhà cung cấp cua (nông dân, vựa, hợp tác xã); bên cam kết thu mua. | Người nuôi hoặc Admin khai; Admin xác minh.
Hệ thống ngoài | Tổ chức trung gian thanh toán (VietQR, tài khoản của Lô, lệnh chi, báo giao dịch); ký số Viettel; eKYC; Google Maps; mô hình AI tìm mốc và đo mai, đo dải xuyên sáng, nhận diện cua; thiết bị IoT của trại: trạm đo và cụm cảm biến nước (làm thật), camera chạy dàn (mẫu thử hoặc tool giả lập). | Sandbox hoặc giả lập; thiết bị thật và giả lập cùng chuẩn API.
Hệ thống (việc tự chạy) | Hết hạn giữ chỗ và giữ đơn; chốt gọi vốn; hoàn tiền; kiểm mốc giải ngân; cảnh báo; theo dõi thiết bị và hiệu chuẩn; kiểm ảnh; phân QC ngẫu nhiên; phân bổ cua cho đợt giao; nhắc đơn hàng cuối; kiểm điều kiện đóng Lô; tính quyết toán. | Job nền.
3. Quy trình nghiệp vụ theo vòng đời Lô
Mỗi workflow là một nhóm SOP của thầy. Vòng đời Lô gồm 7 workflow theo thứ tự chạy: WF-01 → WF-02 → (WF-03 ∥ WF-04) → WF-05 → WF-06 → WF-07. WF-03 chỉ có ở lô P; WF-04 chạy song song với WF-03 (lô P) hoặc sau khi Lô được duyệt (lô T, A).
Giai đoạn | Workflow | SOP của thầy | Bắt đầu | Kết thúc | Actor chính | Quy tắc (số lượng)
Trước Lô | WF-01 Đăng ký và xác minh đối tác | SOP-01, SOP-02 | Đối tác đăng ký hoặc được ghi nhận | Người nuôi được duyệt, nhà đầu tư đạt eKYC, khách có địa chỉ giao, nhà cung cấp được ghi nhận | Người nuôi, Nhà đầu tư, Khách hàng, Admin | BR-001–BR-017 (17)
Trước Lô | WF-02 Thiết lập Lô và thẩm định | SOP-04 | Người nuôi khai địa điểm và tạo Lô | Lô được duyệt (lô P mở gọi vốn), hoặc bị từ chối, hoặc bị huỷ | Người nuôi, Admin | BR-018–BR-055 (38)
Trước Lô | WF-03 Gọi vốn và hợp đồng (lô P) | SOP-05 | Lô P mở gọi vốn | Lô mở hoặc không mở | Nhà đầu tư, Người nuôi, Hệ thống | BR-056–BR-083 (28)
Trước Lô | WF-04 Đặt trước sỉ và đặt cọc | SOP-06 | Lô P đang gọi vốn, hoặc lô T, A đã được duyệt | Đơn đã cọc, đã huỷ, hoặc được xác nhận | Khách hàng, Hệ thống | BR-084–BR-097 (14)
Trong Lô | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | SOP-07, SOP-08, SOP-09, SOP-18 | Lô bắt đầu mua cua | Mọi con cua đã nhận sẵn sàng phân hạng | Người nuôi, Nhân viên kiểm phẩm, Admin (quyền thẩm định), Nhà đầu tư | BR-098–BR-149 (52)
Sau Lô | WF-06 Phân hạng, giao hàng và sau bán | SOP-10, SOP-11, SOP-12, SOP-13, SOP-17 | Thu hoạch (lô có lưu nuôi) hoặc nhận hàng xong (lô không lưu nuôi) | Mọi đơn ở trạng thái cuối | Người nuôi, Nhân viên kiểm phẩm, Khách hàng, Admin | BR-150–BR-182 (33)
Sau Lô | WF-07 Quyết toán và thanh lý sớm | SOP-14, SOP-15 | Lô chờ quyết toán, hoặc quyết định thanh lý sớm | Lô đóng | Hệ thống, Nhà đầu tư, Admin | BR-183–BR-211 (29)
Xuyên suốt | Quy tắc chung | SOP-18 | — | — | Mọi actor | BR-212–BR-234 (23)
Tổng cộng 234 quy tắc, gồm 136 Ràng buộc, 37 Sự kiện, 23 Tính toán, 22 Quy trình và 16 Suy diễn. 9 quy tắc có nguồn ĐX (mục 8.1).
Bảng 3.1. Ánh xạ 18 SOP của thầy vào workflow.
SOP | Tên SOP | Workflow | Phần đưa vào; phần ngoài phạm vi
SOP-01 | Tuyển chọn và xác minh đối tác | WF-01 | Đối tác, vai trò, hồ sơ người nuôi, nhà cung cấp, eKYC nhà đầu tư. Ngoài phạm vi: đánh giá lại định kỳ (chấm điểm đối tác).
SOP-02 | Onboard nhà hàng, đại lý và cơ chế giá | WF-01 | Khách hàng và địa điểm giao. Ngoài phạm vi: chiết khấu theo khách, công nợ.
SOP-03 | Thu forecast và điều phối cầu | — | Ngoài phạm vi (DemandForecast là phần mở rộng). Tỷ lệ đặt trước tối thiểu đóng vai kiểm cầu.
SOP-04 | Tạo lô và thẩm định thương vụ | WF-02 | Lô với chế độ P/T/A, hợp đồng, kế hoạch chi phí, chào giá theo quy cách, bộ quy tắc phân hạng, duyệt, khoá, huỷ.
SOP-05 | Ký hợp đồng hợp tác lô P và xác nhận vốn | WF-03 | Góp vốn, ký và thanh toán song song, mở hoặc không mở Lô. Ngoài phạm vi: xác minh nguồn tiền.
SOP-06 | Đơn mua sỉ, cọc và phân bổ hàng | WF-04, WF-06 | Đặt theo quy cách (số con hoặc kg), cọc, chống bán vượt (WF-04); phân bổ cua đã duyệt cho đơn (WF-06).
SOP-07 | Thu mua cua và chain-of-custody | WF-05 | Đơn mua nguồn, lô nguồn, phiếu nhận, truy xuất từng con theo lô nguồn.
SOP-08 | Kiểm phẩm đầu vào và nhập kho | WF-05 | Kiểm 100% từng con, cân điện tử, tạo con cua có mã nội bộ, sự kiện tồn.
SOP-09 | Nuôi dưỡng/RAS hoặc lưu giữ ngắn hạn | WF-05 | Đợt lưu nuôi, xếp hộp, nhật ký chăm sóc, thiết bị IoT (camera hộp hoặc camera chạy dàn, cụm cảm biến nước), cảnh báo, chết và thả bù. Ngoài phạm vi: ngưỡng cảnh báo nước.
SOP-10 | Quản trị tồn kho, hạ hạng và xử lý hàng dư | WF-06 | Phân hạng tại trạm đo GradeAI và QC, đổi hạng có phiên bản, cua dưới chuẩn, đơn hàng cuối.
SOP-11 | Lập tuyến, đóng gói và giao hàng | WF-06 | Đợt giao, chuyến giao, hai lần cân, biên bản nghiệm thu. Ngoài phạm vi: ghép chuyến, xe, tuyến.
SOP-12 | Thu tiền, công nợ và hóa đơn | WF-06 | Phần còn lại theo kg nghiệm thu, phân bổ tiền, hoá đơn theo bên bán pháp lý. Ngoài phạm vi: công nợ.
SOP-13 | Trả hàng, khiếu nại và tranh chấp | WF-06 | Khiếu nại (trả hàng hoặc khiếu nại) có ảnh, kiểm phẩm khi tranh chấp, Admin quyết định trên nền tảng.
SOP-14 | Đóng lô, quyết toán và phân chia kết quả | WF-07 | Điều kiện đóng, quyết toán theo chế độ lô, phản hồi, duyệt, lệnh chi.
SOP-15 | Thanh lý sớm và sự cố nghiêm trọng | WF-07, WF-05 | Cảnh báo khẩn (WF-05); thanh lý sớm, biểu quyết (WF-07).
SOP-16 | Phát triển cộng đồng kinh doanh | — | Ngoài phạm vi (PartnerReferral là phần mở rộng).
SOP-17 | An toàn thực phẩm và thu hồi/loại bỏ | WF-05, WF-06 | Tình trạng an toàn thực phẩm tách riêng; cua không an toàn không bán. Ngoài phạm vi: thu hồi hàng đã giao.
SOP-18 | Kiểm soát dữ liệu, quyền truy cập và bằng chứng | Chung, WF-05 | Phân quyền theo Lô và đơn, nhật ký kiểm toán, bằng chứng có nguồn và trạng thái xác thực.
3.1. Trước Lô
WF-01 — Đăng ký và xác minh đối tác (SOP-01, SOP-02)
Mỗi bên là một đối tác (Party) với tên pháp lý, loại đối tác, số đăng ký; đối tác có các vai trò đối tác (PartnerRole) và các địa điểm (PartySite) (trại, trạm kiểm phẩm, kho, địa chỉ giao). Người dùng đăng nhập bằng tài khoản (UserAccount) thuộc một đối tác.
Người nuôi nộp hồ sơ; Admin duyệt vai trò người nuôi hoặc từ chối kèm lý do. Người nuôi khai các bên liên quan (RelatedParty).
Nhà đầu tư cá nhân làm eKYC (kết quả eKYC (KycResult)); nhà đầu tư tổ chức được Admin xác minh hồ sơ pháp lý. Đối tác nhận tiền khai tài khoản nhận tiền (PayoutAccount) trùng tên pháp lý.
Khách hàng đăng ký, khai loại khách và địa chỉ giao trên Google Maps; không cần eKYC.
Nhà cung cấp cua và bên cam kết thu mua được người nuôi hoặc Admin ghi nhận là đối tác; Admin xác minh. Admin bật quyền kiểm phẩm cho nhân viên QC.
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-001 | Mọi bên giao dịch với nền tảng là một đối tác (Party), cá nhân hoặc tổ chức, có mã đối tác, tên pháp lý, loại đối tác, số đăng ký (nếu có) và trạng thái xác minh. Một đối tác có thể giữ nhiều vai trò đối tác (PartnerRole): người nuôi, nhà đầu tư, khách hàng, nhà cung cấp cua, bên cam kết thu mua; mỗi vai trò có trạng thái và hiệu lực từ, hiệu lực đến. | Ràng buộc | Hệ thống | GA | —
BR-002 | Vai trò của một đối tác trong một Lô cụ thể là một người tham gia Lô (BatchParticipant) (vai trò tham gia, ngày tham gia, phạm vi trách nhiệm, trạng thái duyệt). Vai trò trong Lô tách khỏi vai trò toàn hệ thống, nên một đối tác có thể góp vốn ở Lô này và mua hàng ở Lô khác. | Ràng buộc | Hệ thống | P, GA | —
BR-003 | Mỗi tài khoản (UserAccount) để đăng nhập thuộc đúng một đối tác; đối tác tổ chức dùng tài khoản do người đại diện đứng tên. Email và số điện thoại của tài khoản là duy nhất. | Ràng buộc | Hệ thống | Q, GA | —
BR-004 | Tài khoản bị khoá (Locked) không đăng nhập và không giao dịch được; các khoản đang chạy của tài khoản đó vẫn được quyết toán bình thường. | Ràng buộc | Admin | P, Q | —
BR-005 | Đối tác chỉ giữ vai trò người nuôi và tạo Lô (CommercialBatch) sau khi hồ sơ người nuôi được Admin duyệt; hồ sơ gồm tên pháp lý (tên cơ sở), số đăng ký (mã số doanh nghiệp hoặc hộ kinh doanh), người đại diện, số điện thoại. | Ràng buộc | Người nuôi, Admin | P, GA | BR-55
BR-006 | Hồ sơ người nuôi đi từ Submitted sang Approved, hoặc sang Rejected kèm lý do từ chối. Vai trò người nuôi bị tạm dừng (Suspended) không tạo được Lô mới; các Lô đang chạy vẫn đi tiếp tới quyết toán. | Sự kiện | Admin | P, Q | —
BR-007 | Mỗi người nuôi có một tài khoản do người đại diện của hộ nuôi đứng tên; không khai thành viên hay nhân viên của trại. | Ràng buộc | Người nuôi | Q | —
BR-008 | Người nuôi khai danh sách bên liên quan (RelatedParty) (họ tên, quan hệ, số giấy tờ). Danh sách dùng để chặn bên liên quan đặt trước Lô của người nuôi và loại họ khỏi biểu quyết có xung đột lợi ích. | Ràng buộc | Người nuôi | P, Q | —
BR-009 | Đối tác giữ vai trò nhà đầu tư phải có kết quả eKYC (KycResult) đạt (cá nhân), hoặc hồ sơ pháp lý được Admin xác minh (tổ chức), trước khi giữ chỗ góp vốn. | Ràng buộc | Nhà đầu tư | P, GA | —
BR-010 | Hệ thống chỉ lưu kết quả, thời điểm xác minh và mã tham chiếu của eKYC, không lưu ảnh giấy tờ; dữ liệu eKYC được mã hoá. | Ràng buộc | Hệ thống | P | —
BR-011 | eKYC không đạt hoặc cần xem lại thì Admin xem kết quả và lý do rồi quyết định; quyết định được ghi lại cùng người xem lại và thời điểm xem lại. | Quy trình | Admin | P | —
BR-012 | Đối tác nhận tiền (nhà đầu tư, người nuôi, nhà cung cấp ở lô A) khai tài khoản nhận tiền (PayoutAccount) (ngân hàng, số tài khoản, tên chủ tài khoản) trước khi nhận tiền; lệnh chi tới người chưa có tài khoản nhận tiền thì chờ. | Ràng buộc | Nhà đầu tư, Người nuôi | P | —
BR-013 | Tên chủ tài khoản nhận tiền phải trùng tên pháp lý của đối tác đã xác minh (họ tên eKYC với cá nhân, tên cơ sở hoặc doanh nghiệp với tổ chức). | Ràng buộc | Hệ thống | Q | —
BR-014 | Đối tác giữ vai trò khách hàng (nhà hàng, tiểu thương, vựa, đại lý, bếp trung tâm) không bắt buộc eKYC; khai tên pháp lý (tên cửa hàng hoặc doanh nghiệp) và loại khách. Đề tài chỉ phục vụ khách B2B, không có khách lẻ. | Ràng buộc | Khách hàng | P, SOP | —
BR-015 | Mỗi đối tác có các địa điểm (PartySite): mã địa điểm, loại địa điểm (trại, trạm kiểm phẩm, kho, địa chỉ giao), địa chỉ, vĩ độ, kinh độ, trạng thái. Địa chỉ giao chọn trên Google Maps; khách có nhiều địa chỉ giao và chọn một địa chỉ cho mỗi đơn. | Ràng buộc | Khách hàng | P, GA | —
BR-016 | Nhà cung cấp cua (nông dân, vựa, hợp tác xã) và bên cam kết thu mua là đối tác được ghi nhận, không bắt buộc có tài khoản; người nuôi hoặc Admin khai tên pháp lý, số điện thoại, số đăng ký (nếu có) và địa điểm; Admin xác minh trước khi đối tác được dùng trong Lô. | Ràng buộc | Người nuôi, Admin | GA, SOP | —
BR-017 | Nhân viên kiểm phẩm (QC) là tài khoản được Admin bật quyền kiểm phẩm, thuộc pool kiểm phẩm của nền tảng. Hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm cho từng buổi kiểm đầu vào và từng buổi đo; người nuôi, nhà đầu tư và khách không được chọn người kiểm. Nhân viên kiểm phẩm không kiểm Lô mà mình hoặc đối tác của mình là người nuôi, nhà cung cấp hay nhà đầu tư. Quyết định giữ lại (Hold) cần Nhân viên kiểm phẩm thứ hai xác nhận. Hệ thống thống kê theo từng Nhân viên kiểm phẩm số con đã duyệt và tỷ lệ khiếu nại được chấp nhận; Admin xem thống kê này khi xét lại quyền. | Ràng buộc | Admin | GA, Q, HĐ2 | —
WF-02 — Thiết lập Lô và thẩm định (SOP-04)
Người nuôi (lô P) hoặc Admin (lô T, A) tạo Lô (CommercialBatch), chọn chế độ lô và loại cua, khai sản lượng kế hoạch, có lưu nuôi hay không; nếu có lưu nuôi thì gắn trại và các hộp (vị trí lưu giữ (StorageLocation)).
Các bên của Lô là người tham gia Lô (BatchParticipant); các hợp đồng (Agreement) (hợp tác lô, cung ứng, bán hàng, đại lý) và bên hợp đồng (AgreementParty) được lập từ mẫu.
Người nuôi soạn kế hoạch chi phí (CostPlan) gồm các khoản chi phí (CostItem), có dự phòng hao hụt; hệ thống tính Chi phí chuẩn mỗi con, vốn mục tiêu (lô P) và số con đặt trước được. Lô P chọn cơ sở quyết toán trong hợp đồng.
Người nuôi xem gợi ý giá (PriceSuggestion) và đặt các chào giá (Offer): giá mỗi kg cho từng quy cách hàng (ProductSpecification), khối lượng quy đổi mỗi con, số lượng chào; đặt giá sàn, bên cam kết thu mua, bậc thù lao (lô P), bán kính giao, hạn gọi vốn hoặc hạn đặt trước. Lô dùng bộ quy tắc phân hạng (GradeRuleSet) có hiệu lực của chuẩn phân hạng (GradingStandard) (bảng 3.2 và 3.3).
Admin thẩm định: duyệt, yêu cầu sửa hoặc từ chối. Duyệt thì kế hoạch chi phí, chào giá, giá sàn bị khoá và hệ thống mở tài khoản của Lô (BatchAccount); lô P chuyển Funding, lô T và A chuyển Sourcing. Người nuôi huỷ được Lô trước khi Lô mở nếu chưa có khoản góp nào được xác nhận (Cancelled).
Bảng 3.2. Ngưỡng size theo loại cua (gram mỗi con, không tính dây trói; quy tắc phân hạng loại Size, giá trị ban đầu từ bảng thầy gửi, T/SCFA 0014-2024 bảng 1). Con nhỏ hơn ngưỡng M là ngoài quy cách.
Loại cua | M – Trung bình | L – Lớn | XL – Rất lớn
Cua thịt | 200 – dưới 300 g | 300 – dưới 350 g | từ 350 g
Cua gạch | 200 – dưới 250 g | 250 – dưới 350 g | từ 350 g
Cua cái non | 125 – dưới 150 g | 150 – dưới 200 g | từ 200 g
Cua gạch dầu | 150 – dưới 200 g | 200 – dưới 300 g | từ 300 g
Bảng 3.3. Mức C (quy tắc loại PhysicalFactor): C = khối lượng (g) ÷ chiều dài mai (cm)³, đơn vị g/cm³; là chỉ số hình thái, không phải tỷ lệ thịt. Hạng cuối do QC duyệt sau kiểm cảm quan.
Mức C | Chỉ số C | Ghi chú
Đặc cấp | từ 0,66 | Theo bảng thầy gửi
Cấp 1 | 0,62 – dưới 0,66 | Theo bảng thầy gửi
Dưới ngưỡng (Cấp 2 tạm) | dưới 0,62 | Dưới chuẩn; chờ bảng đầy đủ
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-018 | Mỗi Lô (CommercialBatch) là một thương vụ độc lập về nguồn hàng, tiền, chi phí và quyết toán, và chọn một chế độ lô trước khi giao dịch, không đổi hồi tố: P – hợp tác lô (người nuôi thực hiện, đối tác góp vốn hưởng hoặc chịu kết quả theo hợp đồng); T – CrabShare mua bán (CrabShare sở hữu hàng, chịu rủi ro hàng, hưởng chênh lệch); A – kết nối đại lý (nhà cung cấp bán trực tiếp cho khách, CrabShare thu hoa hồng). | Ràng buộc | Người nuôi, Admin | SOP, GA | —
BR-019 | Chế độ lô quyết định bên bán pháp lý (P: người nuôi; T: CrabShare; A: nhà cung cấp), bên chịu rủi ro hàng và cách quyết toán; hoá đơn bán hàng ghi bên bán pháp lý. | Suy diễn | Hệ thống | GA | —
BR-020 | Đồ án làm trọn quy trình lô P. Lô T và A dùng chung các bước nguồn hàng, kiểm phẩm, bán, giao và đối soát, nhưng không có gọi vốn, giải ngân theo mốc, thù lao người nuôi và biểu quyết của nhà đầu tư. | Ràng buộc | Hệ thống | Q | —
BR-021 | Trại là địa điểm loại trại, thuộc đúng một người nuôi (hộ nuôi hoặc doanh nghiệp có đăng ký kinh doanh) và có vĩ độ, kinh độ để tính khoảng cách giao hàng. | Ràng buộc | Người nuôi | P | —
BR-022 | Hộp, bể, khu trạm kiểm phẩm và kho là các vị trí lưu giữ (StorageLocation) của một địa điểm (mã vị trí, loại vị trí, sức chứa, trạng thái). Hộp có mã hàng và số hộp; bộ (trại, mã hàng, số hộp) là duy nhất. | Ràng buộc | Người nuôi | P, GA | —
BR-023 | Hộp đang bảo trì (Maintenance), hoặc đang thuộc một Lô chưa đóng, không được xếp cua của Lô khác. | Ràng buộc | Hệ thống | P, Q | —
BR-024 | Mỗi hộp chứa tối đa một con cua (CrabUnit) còn sống tại một thời điểm. | Ràng buộc | Hệ thống | P | —
BR-025 | Mỗi Lô có đúng một đơn vị thực hiện (người nuôi ở lô P, CrabShare ở lô T, nhà cung cấp được kết nối ở lô A), do người đại diện đứng tên. Lô có nuôi hoặc lưu giữ ở trại RAS gắn đúng một trại; nguồn cua của Lô có thể từ nhiều nhà cung cấp. | Ràng buộc | Người nuôi | P, GA | —
BR-026 | Lô khai sản lượng kế hoạch (số con). Lô có lưu nuôi thì sản lượng kế hoạch không vượt số hộp trống của trại, vì mỗi hộp nuôi một con. | Suy diễn | Hệ thống | P | —
BR-027 | Mã lô do hệ thống cấp khi tạo Lô và là duy nhất trên nền tảng. | Ràng buộc | Hệ thống | Q | —
BR-028 | Mỗi Lô khai đúng một loại cua theo bảng phân loại thầy gửi (tiêu chuẩn T/SCFA 0014-2024, bảng 1): cua thịt, cua gạch, cua cái non hoặc cua gạch dầu; mọi con trong Lô cùng loại. Loài, giới tính và độ trưởng thành và loại hàng là các thuộc tính tách riêng; nhân viên kiểm phẩm xác nhận chúng cho từng con khi nhận (C29). Loại cua quyết định ngưỡng size (BR-038). Lột xác là sự kiện có thể xảy ra với bất kỳ con nào. | Ràng buộc | Người nuôi | TC, Q, GA | —
BR-029 | Hợp đồng (Agreement) có số hợp đồng, loại hợp đồng (hợp tác lô, cung ứng, bán hàng, đại lý), phiên bản, hiệu lực từ, hiệu lực đến, điều khoản thương mại và trạng thái. Các bên ký là bên hợp đồng (AgreementParty) (tư cách ký, trách nhiệm, quyền lợi, thứ tự ký, trạng thái ký); một hợp đồng có ít nhất hai bên. Vai trò trong hợp đồng xác định riêng, không suy từ vai trò toàn hệ thống. | Ràng buộc | Người nuôi, Admin | GA | —
BR-030 | Chi phí chuẩn của Lô là một kế hoạch chi phí (CostPlan) có phiên bản, gồm các khoản chi phí (CostItem) (hạng mục, số lượng, đơn giá, số tiền kế hoạch, căn cứ, bên chịu chi phí) cho cả Lô. | Ràng buộc | Người nuôi | P, GA | —
BR-031 | Kế hoạch chi phí bắt buộc có khoản dự phòng hao hụt và ghi sản lượng đã khoá. | Ràng buộc | Người nuôi | P | —
BR-032 | Tổng Chi phí chuẩn = tổng số tiền kế hoạch các khoản, kể cả dự phòng hao hụt; Chi phí chuẩn mỗi con = tổng Chi phí chuẩn ÷ sản lượng kế hoạch. | Tính toán | Hệ thống | P, Q | BR-57
BR-033 | Khi tổng Chi phí chuẩn không chia hết cho sản lượng kế hoạch, Chi phí chuẩn mỗi con làm tròn lên tới đồng; Chi phí chuẩn đã khoá của Lô bằng Chi phí chuẩn mỗi con × sản lượng kế hoạch, chênh dưới 1 đồng mỗi con so với tổng các khoản. | Tính toán | Hệ thống | ĐX | —
BR-034 | Vốn mục tiêu của lô P = tổng Chi phí chuẩn. Vốn tối thiểu khả thi do người nuôi khai kèm căn cứ (phần chi phí cố định), không lớn hơn vốn mục tiêu, và được Admin duyệt cùng Lô. | Ràng buộc | Người nuôi, Admin | P, Q, TL-17 | —
BR-035 | Khi tạo Lô, người nuôi khai sản lượng kế hoạch và soạn kế hoạch chi phí; hệ thống tự tính Chi phí chuẩn mỗi con, vốn mục tiêu (lô P) và số con đặt trước được. Người nuôi không nhập riêng các con số này, nên số tiền và số cua bán trước luôn khớp nhau. Admin kiểm và duyệt các con số này cùng Lô (BR-051). | Suy diễn | Người nuôi, Hệ thống | Q | —
BR-036 | Mỗi Lô có tối đa một phiên bản kế hoạch chi phí được duyệt. Sửa sau khi bị yêu cầu sửa thì tạo phiên bản mới; phiên bản cũ chuyển Superseded. | Sự kiện | Người nuôi, Admin | P | —
BR-037 | Mỗi khoản chi phí ghi thêm số tiền thực tế kèm chứng từ khi phát sinh. Hợp đồng lô P chọn cơ sở quyết toán trước khi mở gọi vốn: Chi phí chuẩn đã khoá (mặc định) hoặc chi phí thực tế hợp lệ có chứng từ. Quyết toán lưu cả hai số để so sánh và không trừ trùng một khoản phí. | Ràng buộc | Người nuôi, Admin | GA, Q | —
BR-038 | Chuẩn phân hạng (GradingStandard) là nguồn chuẩn tham chiếu (mã chuẩn, phiên bản, cơ quan ban hành, phạm vi, hiệu lực), hiện là T/SCFA 0014-2024 của Hiệp hội Thuỷ sản Trung Quốc, bản sửa đổi hiệu lực 01/08/2026. Admin diễn giải chuẩn thành các bộ quy tắc phân hạng (GradeRuleSet) có phiên bản, phạm vi loài, ngày hiệu lực, người duyệt; mỗi bộ gồm các quy tắc phân hạng (GradeRule): ngưỡng size theo khối lượng (bảng 3.2), ngưỡng chỉ số C (bảng 3.3), điều kiện cảm quan (gồm dải xuyên sáng viền mai, BR-227) và điều kiện loại trừ, mỗi quy tắc có chỉ số, cận dưới, cận trên, đơn vị, nhãn kết quả và cách xử lý giá trị đúng ngưỡng. Hạng áp dụng theo từng con (tiêu chuẩn gốc lấy trung bình 5 con); cua gạch và cua gạch dầu chỉ xếp size và cảm quan vì tiêu chuẩn phân hạng chúng bằng mặt cắt sau hấp. Lô dùng bộ quy tắc có hiệu lực lúc Lô được duyệt cho tới khi Lô đóng. Nhãn bán ghi rõ đây là chuẩn nội bộ tham chiếu, không phải chứng nhận. | Ràng buộc | Admin | TC, GA, P | —
BR-039 | Khi đặt bảng giá, người nuôi xem gợi ý giá (PriceSuggestion) cho từng quy cách của Lô: một khoảng giá mỗi kg theo mùa và các dịp lễ, Tết, tính từ dữ liệu giá (PriceObservation), kèm cảnh báo và sai số MAPE. Gợi ý có thể sai, chỉ để tham khảo, và không bao giờ hiển thị thành lợi nhuận hay lợi suất. | Suy diễn | Người nuôi, Hệ thống | P, T | BR-49
BR-040 | Gợi ý giá dùng dữ liệu giá 2–3 năm gần nhất; sai số MAPE tính bằng kiểm tra lùi trên năm gần nhất của bộ dữ liệu; năm này giữ riêng, không dùng để dựng mô hình. | Tính toán | Hệ thống | P | —
BR-041 | Hệ thống lưu lại gợi ý giá người nuôi đã xem lúc đặt giá, để truy vết giá đã khoá. | Ràng buộc | Hệ thống | Q | —
BR-042 | Dữ liệu giá do Admin nạp; mỗi dòng có nguồn (trại phỏng vấn, bài báo có ngày, dữ liệu mô phỏng), ngày giá, loại cua, size và hạng (nếu nguồn có ghi) và giá mỗi kg. | Ràng buộc | Admin | P, Q | —
BR-043 | Quy cách hàng (ProductSpecification) là quy cách chào bán (SKU: loài, loại hàng, size, hạng, tình trạng), khác với kết quả phân hạng của từng con. Mỗi Lô có các chào giá (Offer): giá mỗi kg cho từng quy cách, khối lượng quy đổi mỗi con, số lượng chào và hiệu lực. Trong cùng size, hạng cao hơn không rẻ hơn; trong cùng hạng, size lớn hơn không rẻ hơn. | Ràng buộc | Người nuôi | TC, GA | —
BR-044 | Lô công bố giá sàn và bên cam kết thu mua trước khi gọi vốn (lô P) hoặc trước khi mở bán (lô T, A). Bên cam kết thu mua là đối tác do người nuôi chỉ định, tham gia Lô với vai trò này; nền tảng không bảo lãnh giá sàn. | Ràng buộc | Người nuôi | P, T, Q | BR-32, BR-33
BR-045 | Mọi giá trong các chào giá và giá sàn là số nguyên dương VND; giá sàn không cao hơn giá thấp nhất trong các chào giá. | Ràng buộc | Hệ thống | P | —
BR-046 | Lô P có ngưỡng tỷ lệ sống, tỷ lệ thù lao cơ sở và các bậc thù lao (RemunerationTier) (tỷ lệ sống từ, tỷ lệ sống đến, tỷ lệ thù lao); bậc có tỷ lệ sống thấp hơn không có tỷ lệ thù lao cao hơn. | Ràng buộc | Người nuôi | P | BR-30
BR-047 | Các bậc thù lao phủ liên tục từ 0% tới 100% tỷ lệ sống, không chồng lấn; bậc từ ngưỡng tỷ lệ sống trở lên có tỷ lệ thù lao cơ sở. | Ràng buộc | Hệ thống | P | —
BR-048 | Người nuôi đặt bán kính giao hàng (km) cho Lô; giá trong bảng giá đã gồm giao tận nơi trong bán kính, khách không trả phí giao riêng. | Ràng buộc | Người nuôi | P, T, Q | —
BR-049 | Lô khai số ngày nuôi (lô có lưu nuôi, khoảng 4–5 tuần), khối lượng bình quân dự kiến mỗi con, hạng dự kiến và số ngày bán. Trang gọi vốn và trang đặt trước hiển thị giá của từng quy cách. | Ràng buộc | Người nuôi | P, Q | BR-25
BR-050 | Hạn gọi vốn phải trước ngày nhận hàng dự kiến. | Ràng buộc | Hệ thống | P | —
BR-051 | Admin duyệt Lô, chế độ lô, các hợp đồng mẫu, kế hoạch chi phí, vốn tối thiểu khả thi, các chào giá, giá sàn, bậc thù lao và các mốc giải ngân trước khi Lô mở gọi vốn (lô P) hoặc mở bán (lô T, A); nếu chưa đạt thì yêu cầu sửa hoặc từ chối, kèm lý do. | Quy trình | Admin | P | —
BR-052 | Lô bị yêu cầu sửa chuyển NeedsRevision; người nuôi sửa rồi gửi lại thành PendingApproval. Lô bị từ chối (Rejected) không mở lại được; người nuôi tạo Lô mới. | Sự kiện | Người nuôi, Admin | P, Q | —
BR-053 | Khi Lô được duyệt: kế hoạch chi phí, sản lượng kế hoạch, các chào giá và giá sàn bị khoá; hệ thống mở tài khoản của Lô (BatchAccount) tại tổ chức trung gian thanh toán. | Sự kiện | Hệ thống | P | BR-01
BR-054 | Sau khi khoá, không sửa được Chi phí chuẩn, chào giá, giá sàn và bậc thù lao. Muốn đổi thì người nuôi huỷ Lô và tạo Lô mới. Người nuôi huỷ được Lô bất kỳ lúc nào trước khi Lô mở, miễn là chưa có khoản góp nào được xác nhận. Lô bị huỷ chuyển Cancelled: hệ thống tự hoàn mọi khoản nhà đầu tư đã trả và mọi khoản cọc, huỷ mọi đơn mua nguồn chưa nhận hàng. | Sự kiện | Người nuôi | P, Q | —
BR-055 | Số con đặt trước được tại mỗi thời điểm: lô P bằng số con đã có vốn, tức phần nguyên của vốn đã xác nhận chia cho Chi phí chuẩn mỗi con; lô T và A bằng sản lượng kế hoạch; không vượt sản lượng kế hoạch. Khách chỉ cọc trong số này, nên mọi số lượng khách đã cọc đều có nguồn. | Tính toán | Hệ thống | Q, TL-28 | —
WF-03 — Gọi vốn và hợp đồng, lô P (SOP-05)
Nhà đầu tư xem Lô P đang gọi vốn: Chi phí chuẩn, chào giá, giá sàn, bên cam kết, tỷ lệ phí nền tảng (thu trên doanh thu khi quyết toán), vốn còn góp được, vốn đã xác nhận, tỷ lệ đặt trước; không có lợi nhuận hay lợi suất kỳ vọng.
Nhà đầu tư chọn % vốn mục tiêu hoặc nhập số tiền góp; hệ thống lập khoản góp vốn (CapitalContribution) và giữ phần vốn trong thời gian giữ chỗ.
Nhà đầu tư trả một lần qua yêu cầu thanh toán (PaymentRequest) VietQR; tổ chức trung gian báo giao dịch tiền (PaymentTransaction), hệ thống ghi một lần và phân bổ tiền (PaymentApplication) vào khoản góp.
Song song, hệ thống lập hợp đồng hợp tác lô từ mẫu; các bên hợp đồng ký tuần tự qua Viettel. Đủ tiền và đủ chữ ký thì khoản góp được xác nhận.
Hết hạn gọi vốn, hệ thống kiểm điều kiện mở. Đạt thì số con được cấp vốn = phần nguyên của vốn đã xác nhận ÷ Chi phí chuẩn mỗi con, phần vốn lẻ được hoàn, hợp đồng có hiệu lực, đơn đã cọc chuyển Confirmed, Lô chuyển Sourcing. Không đạt thì Lô NotOpened và hệ thống tự hoàn mọi khoản.
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-056 | Trang gọi vốn của lô P hiển thị Chi phí chuẩn, các chào giá, giá sàn, bên cam kết thu mua, tỷ lệ phí nền tảng (thu trên doanh thu khi quyết toán, BR-188), phần vốn còn có thể góp, vốn đã xác nhận và tỷ lệ đặt trước hiện tại; không có lợi nhuận hay lợi suất kỳ vọng (BR-219). | Ràng buộc | Hệ thống | P | BR-49, BR-50
BR-057 | Nhà đầu tư góp theo tỷ lệ % của vốn mục tiêu hoặc nhập số tiền góp; hệ thống quy đổi qua lại (số tiền góp = tỷ lệ × vốn mục tiêu, làm tròn tới đồng). Nhà đầu tư không chọn hàng hay hộp; khách mua đặt theo quy cách. | Ràng buộc | Nhà đầu tư | Q | —
BR-058 | Mỗi nhà đầu tư có tối đa một lượt giữ chỗ đang chờ thanh toán trong một Lô. | Ràng buộc | Hệ thống | Q | —
BR-059 | Số tiền góp của khoản góp vốn (CapitalContribution) không dưới mức góp tối thiểu (Admin cấu hình). Giữ chỗ giữ đúng số tiền đó; tổng vốn đã xác nhận cộng phần đang giữ không vượt vốn mục tiêu, nên Lô không bao giờ nhận thừa vốn. | Ràng buộc | Nhà đầu tư, Hệ thống | P, Q, TL-17 | BR-27, BR-57
BR-060 | Giữ chỗ hết hạn sau thời gian giữ chỗ (mặc định 30 phút, Admin cấu hình) nếu chưa thanh toán; phần vốn đang giữ được nhả cho người khác góp. | Sự kiện | Hệ thống | P, Q | BR-13
BR-061 | Nhà đầu tư được tự huỷ giữ chỗ trước khi thanh toán; phần vốn đang giữ được nhả ngay. | Sự kiện | Nhà đầu tư | P | —
BR-062 | Vốn góp trả một lần, đủ số tiền góp, qua yêu cầu thanh toán (PaymentRequest) VietQR vào tài khoản của Lô; không chia đợt. | Quy trình | Nhà đầu tư | P, Q | —
BR-063 | Yêu cầu thanh toán vốn góp hết hạn cùng lúc với giữ chỗ. | Ràng buộc | Hệ thống | Q | —
BR-064 | Mỗi yêu cầu thanh toán có nội dung chuyển khoản duy nhất để khớp với giao dịch. | Ràng buộc | Hệ thống | P | —
BR-065 | Tiền chuyển phải đúng số tiền và đúng nội dung chuyển khoản; sai thì giao dịch không khớp; Admin đối soát, sau đó hệ thống hoàn lại khoản đó. | Quy trình | Admin | P, TL-10 | —
BR-066 | Tiền đến sau khi giữ chỗ đã hết hạn, mà phần vốn còn có thể góp không đủ nhận khoản đó, thì hệ thống hoàn lại khoản đó. | Sự kiện | Hệ thống | TL-10 | —
BR-067 | Mỗi tiền vào hoặc ra tài khoản của Lô là một giao dịch tiền (PaymentTransaction) (mã giao dịch, chiều, mục đích, số tiền, thời điểm, trạng thái đối soát), chỉ được ghi một lần dù tổ chức trung gian báo lặp; giao dịch không khớp nghĩa vụ nào được giữ lại để Admin đối soát. | Ràng buộc | Hệ thống, Admin | P | BR-14, BR-66
BR-068 | Giao dịch tiền được gắn vào nghĩa vụ cụ thể (khoản góp, đơn cọc, phần còn lại, hoá đơn, khoản hoàn, lệnh chi) bằng các phân bổ tiền (PaymentApplication) (số tiền phân bổ, loại đối tượng, mã đối tượng, thời điểm, trạng thái). Một giao dịch có thể phân bổ vào nhiều nghĩa vụ; tổng phân bổ không vượt số tiền giao dịch. Vốn, cọc và tiền hàng không bao giờ cộng lẫn vào doanh thu. | Ràng buộc | Hệ thống | GA | —
BR-069 | Mỗi Lô có một tài khoản riêng tại tổ chức trung gian; tiền của các Lô không trộn lẫn. | Ràng buộc | Hệ thống | P, TL-02 | —
BR-070 | Mỗi khoản góp có một hợp đồng loại hợp tác lô P, lập từ mẫu hợp đồng (ghi mẫu hợp đồng và phiên bản), gồm số tiền góp và tỷ lệ vốn; các bên của hợp đồng là người nuôi và nhà đầu tư. | Ràng buộc | Hệ thống | P, TL-16 | —
BR-071 | Hợp đồng ký tuần tự qua dịch vụ ký số Viettel; mỗi bên hợp đồng có thứ tự ký, tư cách ký, trạng thái ký và thời điểm ký. Ký và thanh toán làm song song. | Quy trình | Nhà đầu tư, Người nuôi | P, Q | —
BR-072 | Khoản góp được xác nhận khi đã nhận đủ tiền và đủ chữ ký. | Sự kiện | Hệ thống | P, Q | —
BR-073 | Hết hạn gọi vốn mà khoản góp chưa đủ tiền hoặc chưa đủ chữ ký thì khoản đó không tính vào vốn đã xác nhận và phần đã trả được hoàn. | Sự kiện | Hệ thống | P, Q | —
BR-074 | Sau khi khoản góp được xác nhận, nhà đầu tư không rút vốn; vốn chỉ được hoàn khi Lô không mở hoặc khi thanh lý sớm. | Ràng buộc | Nhà đầu tư | P | —
BR-075 | Tỷ lệ vốn của nhà đầu tư = số tiền góp ÷ vốn đã xác nhận của Lô, chốt lúc đóng gọi vốn và ghi vào hợp đồng. | Tính toán | Hệ thống | P | BR-10
BR-076 | Người nuôi được góp vốn như nhà đầu tư thông thường; không có trần tỷ lệ vốn của người nuôi. | Ràng buộc | Người nuôi | P, Q | —
BR-077 | Hết hạn gọi vốn, Lô mở khi vốn đã xác nhận ≥ vốn tối thiểu khả thi và tỷ lệ đặt trước ≥ tỷ lệ đặt trước tối thiểu (Admin cấu hình). Tỷ lệ đặt trước = số con quy đổi của các đơn đặt trước đã cọc ÷ số con được cấp vốn. | Suy diễn | Hệ thống | P, Q | BR-19
BR-078 | Chỉ đơn đặt trước đã cọc và chưa huỷ mới được tính vào tỷ lệ đặt trước. | Suy diễn | Hệ thống | P, Q | —
BR-079 | Lô không mở thì hệ thống tự hoàn 100% vốn góp cho nhà đầu tư và mọi khoản cọc cho khách, kể cả đơn đã huỷ; Admin không phải phát lệnh; hợp đồng chuyển Cancelled. | Sự kiện | Hệ thống | P, Q | BR-06, BR-54
BR-080 | Số con được cấp vốn = phần nguyên của vốn đã xác nhận ÷ Chi phí chuẩn mỗi con. Phần vốn lẻ không đủ một con được hoàn cho các nhà đầu tư theo tỷ lệ vốn, làm tròn theo phần dư lớn nhất. Lô mở thì chỉ mua và nuôi số con này. | Tính toán | Hệ thống | Q, TL-17 | BR-57, BR-59
BR-081 | Quyết toán chỉ trừ Chi phí chuẩn của số con được cấp vốn. Phần chi phí cố định không giảm theo số con (điện, lọc nước, nhân công) do người nuôi tự chịu, nên người nuôi đặt vốn tối thiểu khả thi ở số con thấp nhất mà mình vẫn chấp nhận được phần tự chịu đó. | Ràng buộc | Người nuôi | Q, TL-17 | —
BR-082 | Khi Lô mở, phần sản lượng không được cấp vốn bị bỏ khỏi kế hoạch; với lô có lưu nuôi, các hộp không dùng được trả về trạng thái trống để dùng cho Lô khác. | Sự kiện | Hệ thống | Q | —
BR-083 | Khi Lô mở, hợp đồng có hiệu lực từ ngày hiệu lực và các đơn đặt trước đã cọc chuyển Confirmed; Lô chuyển Sourcing để mua và nhận cua. | Sự kiện | Hệ thống | P, Q | —
WF-04 — Đặt trước sỉ và đặt cọc (SOP-06)
Khách chọn trên bản đồ một Lô có bán kính giao phủ địa chỉ; xem chào giá theo quy cách.
Khách lập đơn hàng (SalesOrder) gồm các dòng đơn (SalesOrderLine): mỗi dòng một quy cách, đặt theo số con hoặc theo kg, có hạng tối thiểu. Hệ thống quy đổi ra số con, kiểm hạn mức (không vượt số con đặt trước được và số lượng chào của từng quy cách) và giữ đơn trong thời gian giữ đơn.
Khách đặt cọc qua VietQR; tiền cọc tính từ kg ước tính × giá của từng quy cách. Cọc nằm trong tài khoản của Lô, chưa phải doanh thu.
Khách có thể huỷ đơn; kết quả tuỳ đơn đã cọc chưa và Lô có mở không. Đơn chưa gắn con cua cụ thể; cua được phân bổ sau khi QC duyệt hạng (WF-06).
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-084 | Khoảng cách giao = khoảng cách từ địa điểm xuất hàng của Lô (trại hoặc kho) tới địa chỉ giao; bản đồ chỉ hiện các Lô đang nhận đặt trước có bán kính giao hàng phủ địa chỉ của khách. | Suy diễn | Hệ thống | P | —
BR-085 | Khách chỉ đặt trước khi lô P đang gọi vốn, hoặc lô T, A đã được duyệt và chưa tới hạn đặt trước, và địa chỉ nằm trong bán kính; mỗi đơn hàng (SalesOrder) chỉ chứa cua của một Lô. | Ràng buộc | Khách hàng | P | BR-67
BR-086 | Sau khi Lô mở, không nhận đặt trước mới; cua dư bán qua đơn có hoá đơn hoặc đơn hàng cuối. | Ràng buộc | Hệ thống | P | —
BR-087 | Đơn gồm các dòng đơn (SalesOrderLine), mỗi dòng một quy cách, ghi hình thức đặt (theo số con hoặc theo kg) và số con đặt hoặc kg đặt, cùng hạng tối thiểu. Số con quy đổi của dòng đặt theo kg = kg đặt ÷ khối lượng quy đổi mỗi con của chào giá, làm tròn lên. Tổng số con quy đổi của đơn không dưới số lượng đặt tối thiểu (Admin cấu hình). Tiền hàng tính theo kg nghiệm thu lúc giao (BR-166). | Ràng buộc | Khách hàng | P, GA, Q | —
BR-088 | Đơn dùng chào giá của Lô đã khoá khi Lô được duyệt; giá không đổi về sau. | Ràng buộc | Hệ thống | P, SOP | —
BR-089 | Không bán vượt: tổng số con quy đổi đang giữ và đã cọc không vượt số con đặt trước được tại thời điểm đặt (BR-055), và tổng của từng quy cách không vượt số lượng chào của quy cách đó, kể cả khi có 50 lượt đặt cọc cùng lúc. | Ràng buộc | Hệ thống | P, Q | BR-13
BR-090 | Đơn mới giữ chỗ số lượng trong thời gian giữ đơn (mặc định 15 phút) tới khi cọc; hết hạn mà chưa cọc thì đơn huỷ và số lượng được nhả. Lúc đặt, đơn chưa gắn con cua cụ thể; cua được phân bổ cho đơn sau khi phân hạng được duyệt (WF-06). | Sự kiện | Hệ thống | P, Q | BR-13
BR-091 | Yêu cầu thanh toán cọc hết hạn cùng lúc với việc giữ đơn; cọc đến sau khi đơn đã huỷ thì hệ thống hoàn lại. | Sự kiện | Hệ thống | Q, TL-28 | —
BR-092 | Tiền cọc = tỷ lệ cọc (Admin cấu hình) × giá trị ước tính; giá trị ước tính = tổng theo các dòng đơn của kg ước tính × giá mỗi kg của quy cách; kg ước tính = kg đặt, hoặc số con đặt × khối lượng quy đổi mỗi con. | Tính toán | Hệ thống | P, TL-28 | —
BR-093 | Cọc là tiền đang giữ trong tài khoản của Lô: chưa phải doanh thu và không dùng cho chi phí nuôi. | Ràng buộc | Hệ thống | TL-28 | —
BR-094 | Người nuôi của Lô và bên liên quan không được đặt trước Lô của mình; nhà đầu tư được đặt trước như khách hàng. | Ràng buộc | Hệ thống | P | —
BR-095 | Khi nhà đầu tư đặt trước, tiền cọc tách riêng khỏi vốn góp; đơn đó theo đúng quy tắc của khách hàng. | Ràng buộc | Nhà đầu tư | P | —
BR-096 | Huỷ đơn: chưa cọc thì không mất gì; đã cọc mà Lô mở thì mất cọc (cọc thành doanh thu của Lô); đã cọc mà Lô không mở thì được hoàn cọc. | Sự kiện | Khách hàng, Hệ thống | P, Q | —
BR-097 | Đơn huỷ sau khi cọc trong lúc Lô còn gọi vốn thì cọc được giữ tới khi đóng gọi vốn, rồi xử lý theo việc Lô có mở hay không. | Sự kiện | Hệ thống | Q | —
3.2. Trong Lô
WF-05 — Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng (SOP-07, SOP-08, SOP-09, SOP-18)
Người nuôi lập đơn mua nguồn (ProcurementOrder) với nhà cung cấp (lô P chỉ sau khi Lô mở, trong số con được cấp vốn).
Mỗi lần giao là một lô nguồn (SupplyLot), nhận bằng phiếu nhận hàng (GoodsReceipt). Nhân viên kiểm phẩm kiểm từng con và cân điện tử; con đạt được ghi là con cua (CrabUnit) có mã cua nội bộ; con không đạt bị trả hoặc huỷ. Mọi thay đổi của con cua ghi thành sự kiện tồn (InventoryEvent).
Lô có lưu nuôi mở một đợt lưu nuôi (HoldingOperation): xếp mỗi con vào một hộp bằng xếp hộp (BoxAssignment), chụp ảnh thả cua; Lô chuyển InProduction. Mỗi ngày người nuôi nhập nhật ký chăm sóc (CareLog); camera hộp hoặc camera chạy dàn gửi ảnh thiết bị (DeviceImage) kèm mã hộp, cụm cảm biến nước gửi chỉ số nước (WaterReading).
Hệ thống phát cảnh báo (Alert) khi ảnh không thấy cua, thiết bị mất kết nối, chết nhiều, thiếu nhật ký hoặc yêu cầu chụp quá hạn; cảnh báo theo hộp tạo yêu cầu chụp (CaptureRequest) có mã ngẫu nhiên. Cua chết thì ghi kèm ảnh; chết ít thì thả bù từ dự phòng hao hụt.
Mọi ảnh, ảnh cân, chứng từ là bằng chứng (EvidenceAsset) có nguồn, mã băm và trạng thái xác thực; bằng chứng bị gắn cờ thì người nuôi giải trình và Người thẩm định quyết định trong thẩm định bằng chứng (EvidenceReview).
Ở lô P, Chi phí chuẩn giải ngân theo mốc giải ngân (DisbursementMilestone): mốc 1 khi nhận cua xong, mốc 2 giữa vụ khi nhật ký và ảnh đầy đủ, phần còn lại khi quyết toán. Nhà đầu tư xem mọi con cua và hộp của Lô.
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-098 | Đơn mua nguồn (ProcurementOrder) ghi việc Lô mua cua của một nhà cung cấp: số đơn mua, ngày đặt, quy cách thoả thuận, số lượng, đơn giá, trạng thái. Một Lô có thể mua nhiều lần từ một hay nhiều nhà cung cấp; lô P chỉ mua sau khi Lô mở, trong số con được cấp vốn cộng phần thả bù từ dự phòng hao hụt. | Ràng buộc | Người nuôi | SOP, GA | —
BR-099 | Mỗi lần nhà cung cấp giao cua là một lô nguồn (SupplyLot) (mã lô nguồn, vùng xuất xứ, ngày thu, loài khai báo, số con khai báo, khối lượng khai báo, trạng thái truy xuất). Lô nguồn được nhận bằng một phiếu nhận hàng (GoodsReceipt) (số phiếu, thời điểm nhận, số con nhận, khối lượng nhận, số con chết khi nhận, tình trạng, người nhận); một phiếu nhận có thể nhận nhiều lô nguồn, mỗi lô nguồn được nhận một lần. Lô phải có ít nhất một lô nguồn đã nhận trước khi giao hàng. | Ràng buộc | Người nuôi | GA | —
BR-100 | Mỗi con cua đạt kiểm đầu vào được ghi là một con cua (CrabUnit) có mã cua nội bộ duy nhất (gắn trên dây buộc hoặc thẻ), lô nguồn gốc, loài xác nhận, giới tính và độ trưởng thành, tình trạng hiện tại và trạng thái tồn. Mã chỉ dùng nội bộ để đo, phân hạng, phân bổ và truy xuất; không in mã từng con cho khách. | Ràng buộc | Hệ thống | GA | —
BR-101 | Kiểm đầu vào từng con (100% trong thử nghiệm): nhân viên kiểm phẩm xác nhận đúng loài, giới tính và độ trưởng thành theo loại cua của Lô; còn sống, khoẻ, đủ hai càng; không có dấu hiệu mất an toàn thực phẩm; cân khối lượng nhận bằng cân điện tử. Con không đạt không được nhận vào tồn: trả nhà cung cấp hoặc huỷ theo hợp đồng cung ứng, và ghi vào phiếu nhận. | Ràng buộc | Người nuôi | SOP, TC, GA | —
BR-102 | Mọi thay đổi của con cua là một sự kiện tồn (InventoryEvent) không sửa, không xoá được: nhận, xếp hộp, chuyển chỗ, cho ăn khác thường, kiểm tra, chết, lột xác, hạ hạng, xuất, huỷ. Mỗi sự kiện có loại sự kiện, thời điểm xảy ra, số lượng, khối lượng, lý do, nguồn (ứng dụng hoặc API), người thực hiện và vị trí lưu giữ nơi xảy ra. | Ràng buộc | Người nuôi | P | —
BR-103 | Hao hụt ghi theo thời điểm (khi nhận, trong lưu giữ, khi vận chuyển), kèm nguyên nhân và bên chịu rủi ro: khi nhận do nhà cung cấp theo hợp đồng cung ứng, trong lưu giữ do Lô (dự phòng hao hụt), khi vận chuyển do bên giao. | Ràng buộc | Hệ thống | GA | —
BR-104 | Lô P chuyển Sourcing khi Lô mở; lô T, A chuyển Sourcing khi được duyệt. Lô có lưu nuôi chuyển InProduction khi thả con đầu tiên; lô không lưu nuôi chuyển Selling khi con cua đầu tiên có quyết định phân hạng được duyệt. | Sự kiện | Hệ thống | GA, Q | —
BR-105 | Lô có nuôi hoặc lưu giữ ngắn hạn ở trại RAS có một đợt lưu nuôi (HoldingOperation) (mã đợt, cách lưu giữ, ngày thả, ngày kết thúc dự kiến, ngày kết thúc thực tế, người phụ trách, trạng thái). Lô không lưu nuôi (mua về, kiểm phẩm rồi giao) không có đợt lưu nuôi, hộp, nhật ký chăm sóc, thiết bị hay chỉ số nước. | Ràng buộc | Người nuôi | GA | —
BR-106 | Lô có lưu nuôi: mỗi con cua nhận được xếp vào một hộp trống bằng một xếp hộp (BoxAssignment) (thời điểm xếp, thời điểm rời, lý do, người thực hiện); một con không ở hai hộp cùng lúc. Tổng số con thả ban đầu không vượt số con được cấp vốn (lô P). | Ràng buộc | Người nuôi | P | —
BR-107 | Thả bù là xếp một con cua mới, lấy từ lô nguồn của Lô, vào hộp có cua chết; con mới ghi thay cho con đã chết. Lịch sử xếp hộp cho biết con nào chết, con nào thả bù, để tính tỷ lệ sống. | Sự kiện | Hệ thống | P, Q | —
BR-108 | Khi thả cua vào hộp, người nuôi chụp ảnh hộp (đã có cua) bằng app; ảnh này là bằng chứng thả cua của hộp đó. | Ràng buộc | Người nuôi | P, TL-04 | —
BR-109 | Lô có lưu nuôi chuyển InProduction khi thả con đầu tiên; ngày thả cua là ngày đó và số ngày nuôi tính từ ngày đó. | Sự kiện | Hệ thống | P, Q | —
BR-110 | Sự kiện chỉ ghi được cho hộp thuộc Lô đang nuôi; dữ liệu cho hộp không thuộc Lô đang nuôi bị từ chối. | Ràng buộc | Hệ thống | P | —
BR-111 | Mỗi đợt lưu nuôi mỗi ngày có một nhật ký chăm sóc (CareLog) (ngày, tổng lượng thức ăn, quan sát sức khoẻ, ghi chú sự cố, nguồn); người nuôi nhập thức ăn một lần cho cả đợt, không nhập từng con; con nào ăn khác thường thì ghi sự kiện tồn cho con đó. Nhập thêm trong cùng ngày thì cập nhật vào nhật ký đã có, lần sửa lưu trong nhật ký kiểm toán; hết ngày chưa có nhật ký thì hệ thống cảnh báo người nuôi. | Ràng buộc | Người nuôi | P, Q | —
BR-112 | CrabShare công bố một chuẩn API nhận dữ liệu (định dạng bản tin, mã thiết bị, hộp hoặc Lô, thời điểm đo). Thiết bị hay phần mềm của trại muốn gửi dữ liệu phải theo chuẩn này; nền tảng không tích hợp riêng phần mềm của từng trại. Trong đồ án chưa có thiết bị thật, nên tool giả lập gửi dữ liệu theo đúng chuẩn đó. Thiết bị thật gửi đúng chuẩn này có thể thay tool giả lập mà không phải sửa hệ thống. | Ràng buộc | Hệ thống | P, T | —
BR-113 | Mỗi lần thiết bị gửi dữ liệu lên là một bản tin, có mã bản tin riêng do thiết bị đặt. Nếu mạng chập chờn làm cùng một bản tin bị gửi lại, hệ thống chỉ ghi một lần. | Ràng buộc | Hệ thống | Q | —
BR-114 | Mỗi hộp đang dùng được chụp bởi một thiết bị (Device): camera cố định của hộp (Camera) hoặc camera chạy dàn phục vụ cả dàn (RailCamera, BR-228); thiết bị tự chụp mỗi ngày một hoặc vài lần và gửi ảnh thiết bị (DeviceImage) về hệ thống kèm mã hộp và thời điểm chụp, người nuôi không phải chụp. Thiết bị thật và tool giả lập gửi cùng một chuẩn bản tin (BR-230); tool giả lập in số hộp và giờ lên ảnh như camera thật. | Ràng buộc | Hệ thống | P, T, Q, IoT | —
BR-115 | Cảm biến nước đặt theo hệ thống nước của đợt lưu nuôi, không theo hộp, vì các hộp dùng chung nước tuần hoàn. Mỗi chỉ số nước (WaterReading) gồm nhiệt độ, độ mặn, pH và thời điểm đo, gửi vài lần mỗi ngày. Chỉ số nước chỉ hiện thành biểu đồ; chưa đặt ngưỡng và không cảnh báo theo ngưỡng. | Ràng buộc | Hệ thống | Q | —
BR-116 | Mỗi thiết bị có mã thiết bị duy nhất và một loại thiết bị: camera hộp (Camera), camera chạy dàn (RailCamera), cụm cảm biến nước (WaterSensor) hoặc trạm đo (Station); gắn với đúng một phạm vi: một hộp, một dàn, một đợt lưu nuôi hoặc một trạm kiểm phẩm; có trạng thái (đang hoạt động, mất kết nối, đã gỡ), lần gửi cuối, ngày hiệu chuẩn gần nhất và kỳ hiệu chuẩn. Admin đăng ký thiết bị và gắn phạm vi (BR-230). | Ràng buộc | Hệ thống | Q, IoT | —
BR-117 | Ảnh thiết bị không phải bằng chứng. Ảnh thiết bị dùng để xem chi tiết hộp và mô hình 3D, và để mô-đun nhận diện kiểm hộp còn cua hay không; ảnh thiết bị không qua bước kiểm tra ảnh dùng lại. | Ràng buộc | Hệ thống | Q, TL-04 | —
BR-118 | Thiết bị không gửi bản tin quá thời gian mất kết nối (Admin cấu hình) thì hệ thống phát cảnh báo cho người nuôi; nhiều thiết bị của Lô cùng mất kết nối (ví dụ cúp điện) thì phát cảnh báo khẩn. | Sự kiện | Hệ thống | Q, ĐX | —
BR-119 | Ảnh thiết bị mà mô-đun nhận diện không thấy cua, trong khi hộp đang ghi có cua sống, thì hệ thống phát cảnh báo để người nuôi tới kiểm tra hộp đó. | Sự kiện | Hệ thống | P, Q | —
BR-120 | Cua chết thì hộp trống: người nuôi ghi sự kiện chết kèm ảnh hộp chụp trong app (BR-127). Chết ít thì thả bù: con mới ghi thay cho con đã chết, cũng kèm ảnh; chi phí thả bù lấy từ dự phòng hao hụt; hết dự phòng thì không thả bù nữa. | Sự kiện | Người nuôi | P, T | BR-21, BR-23
BR-121 | Số con thả bù tối đa của Lô = dự phòng hao hụt ÷ đơn giá cua đầu vào trong Chi phí chuẩn. | Tính toán | Hệ thống | TL-11, TL-21 | —
BR-122 | Chết hàng loạt (ví dụ cúp điện làm chết nhiều cua cùng lúc): khi số cua chết vượt số con còn thả bù được từ dự phòng hao hụt, hoặc vượt ngưỡng chết hàng loạt (Admin cấu hình, ví dụ 30% số hộp trong 24 giờ), hệ thống phát cảnh báo khẩn cho người nuôi, Admin và các nhà đầu tư của Lô. | Sự kiện | Hệ thống | T, ĐX | —
BR-123 | Sau sự cố chết hàng loạt, các nhà đầu tư quyết định tập thể (BR-211) nuôi tiếp với số cua còn lại hay thanh lý sớm (BR-210). Thiệt hại chia theo quy tắc quyết toán: nhà đầu tư chịu phần Pool âm theo tỷ lệ vốn, tối đa bằng vốn góp (BR-196); người nuôi không có thù lao. Đây là cách “tính thiệt hại rồi chia rủi ro theo tỉ lệ” mà thầy nêu. | Quy trình | Nhà đầu tư, Admin | T, ĐX | —
BR-124 | Khi duyệt Lô, người nuôi cam kết có nguồn điện dự phòng và thời gian phản hồi cảnh báo khẩn (ví dụ 30 phút); hai cam kết này ghi vào hợp đồng. | Ràng buộc | Người nuôi, Admin | ĐX | —
BR-125 | Sau sự cố, Admin xác định người nuôi có lỗi hay không dựa trên nhật ký hệ thống (lúc thiết bị mất kết nối, lúc phát và lúc xác nhận cảnh báo khẩn, nguồn điện dự phòng đã khai) và giải trình của người nuôi; kết luận được ghi vào nhật ký kiểm toán. | Quy trình | Admin, Người nuôi | ĐX | —
BR-126 | Không có lỗi (thiên tai, máy phát hỏng dù đã bảo trì, người nuôi đã phản hồi đúng hạn) thì thiệt hại là rủi ro đầu tư, chia theo quy tắc quyết toán (BR-196). Có lỗi (không có điện dự phòng như đã cam kết, hoặc bỏ qua cảnh báo khẩn) thì Chi phí chuẩn của các hộp chết vì lỗi đó không được tính vào Chi phí chuẩn trừ, các mốc chưa giải ngân của các hộp đó bị giữ lại, và phần đã giải ngân vượt số được tính thì người nuôi hoàn lại theo hợp đồng. | Suy diễn | Hệ thống, Admin | ĐX | —
BR-127 | Sự kiện chết và thả bù phải kèm ảnh chụp trực tiếp của hộp. | Ràng buộc | Người nuôi | TL-21 | BR-21
BR-128 | Một con cua chỉ ở một hộp tại một thời điểm; chuyển hộp giữ nguyên con cua; không chuyển cua giữa các Lô. | Ràng buộc | Người nuôi | P | BR-63
BR-129 | Bằng chứng (EvidenceAsset) là ảnh chụp trực tiếp trong ứng dụng, ảnh cân, chứng từ hoặc biên bản thăm trại của Nhân viên kiểm phẩm (BR-233), có nguồn, người chụp, giờ máy chủ, vị trí, số hộp hoặc mã cua nhìn thấy trong ảnh, mã băm SHA-256 và trạng thái xác thực; ảnh trùng hoặc gần giống ảnh cũ (so mã băm cảm nhận) bị gắn cờ dùng lại. Ảnh từ camera hộp và camera chạy dàn, thật hay giả lập, không phải bằng chứng; ảnh của trạm đo thuộc lượt đo (BR-223). | Ràng buộc | Người nuôi, Hệ thống | P, HĐ2 | BR-48
BR-130 | Ảnh bằng chứng không được chọn từ thư viện máy; chỉ nhận ảnh chụp bằng camera trong ứng dụng. | Ràng buộc | Hệ thống | P, TL-04 | —
BR-131 | Người nuôi chụp bằng camera điện thoại trong app, và ảnh đó là bằng chứng, khi: thả cua, cua chết, thả bù, đi kiểm tra theo cảnh báo, trả lời yêu cầu chụp, và chụp lại khi ảnh trước bị gắn cờ hoặc không rõ. | Ràng buộc | Người nuôi | Q | —
BR-132 | Số hộp nhìn thấy trong ảnh phải trùng hộp gắn với bằng chứng; lệch thì gắn cờ. Màn chụp bằng chứng trong app luôn nhắc người nuôi để số hộp, và mã ngẫu nhiên nếu đang trả lời yêu cầu chụp, lọt vào khung hình. | Ràng buộc | Hệ thống | P | —
BR-133 | Giờ máy chủ là thời điểm máy chủ CrabShare nhận ảnh, lưu theo giờ quốc tế (UTC) và hiển thị theo giờ Việt Nam (UTC+7); đây là giờ hợp lệ của ảnh. Giờ trên máy (giờ điện thoại lúc chụp) chỉ dùng để đối chiếu, lệch nhiều thì gắn cờ. | Ràng buộc | Hệ thống | P | —
BR-134 | Hệ thống phát yêu cầu chụp (CaptureRequest) cho một hộp cụ thể khi có cảnh báo về hộp đó (ví dụ ảnh thiết bị không thấy cua) hoặc khi Người thẩm định cần ảnh mới. Người nuôi tới chụp hộp bằng app trước hạn trả lời, có mã ngẫu nhiên hệ thống vừa cấp trong khung hình (ví dụ viết lên giấy đặt cạnh hộp); ảnh cũ không thể chứa mã vừa cấp. Quá hạn thì phát cảnh báo (Alert). | Sự kiện | Hệ thống, Người nuôi | P, TL-04, Q | —
BR-135 | Không có yêu cầu chụp chọn hộp ngẫu nhiên: ảnh hằng ngày của mọi hộp do camera gửi về, người nuôi chỉ chụp các hộp có yêu cầu hoặc có việc (BR-131). | Ràng buộc | Hệ thống | Q | —
BR-136 | Mô-đun nhận diện chỉ kiểm tra trong ảnh (bằng chứng hoặc ảnh thiết bị) hộp có cua hay không; kết quả nhận diện không tự loại bằng chứng. | Ràng buộc | Hệ thống | P, Q | —
BR-137 | Kết quả nhận diện chỉ là tín hiệu yếu nếu mô hình chưa đạt precision ≥ 0,85 và recall ≥ 0,80 trên tập kiểm tra riêng. | Suy diễn | Hệ thống | P | —
BR-138 | Điểm rủi ro của bằng chứng tính từ: ảnh dùng lại (trùng hoặc gần giống ảnh bằng chứng đã nộp), lệch giờ hoặc vị trí, lệch số hộp, không nhận diện thấy cua, trả lời yêu cầu chụp trễ. Vượt ngưỡng rủi ro thì chuyển cho Người thẩm định. | Suy diễn | Hệ thống | P | —
BR-139 | Bằng chứng bị gắn cờ thì người nuôi gửi giải trình; Người thẩm định ra quyết định (chấp nhận hoặc giữ cờ) trong một thẩm định bằng chứng (EvidenceReview). | Quy trình | Người nuôi, Người thẩm định | P | —
BR-140 | Người thẩm định là Admin được bật quyền thẩm định (quyền riêng trên tài khoản Admin, theo phiếu); không thẩm định Lô mà mình có góp vốn. | Ràng buộc | Admin | P | —
BR-141 | Mỗi kết luận của Người thẩm định về một ảnh bằng chứng (chấp nhận, hoặc giữ cờ vì ảnh đáng ngờ thật) đều được lưu vào nhật ký kiểm toán. Kết luận giữ cờ thì hệ thống báo cho các nhà đầu tư của Lô biết. | Sự kiện | Hệ thống | P, ĐX | —
BR-142 | Nhà đầu tư của Lô xem chi tiết mọi con cua và hộp của Lô (ảnh thiết bị, ảnh bằng chứng đã chấp nhận, sự kiện); khách hàng xem các con cua đã phân bổ cho đơn của mình tới khi giao xong; người nuôi và Admin xem mọi hộp. | Ràng buộc | Hệ thống | P, T, Q | —
BR-143 | Người không tham gia Lô (không góp vốn, không có đơn) chỉ thấy số cua đang nuôi và số ngày đã nuôi. Số cua chết và số con thả bù chỉ hiện cho người tham gia Lô. | Ràng buộc | Hệ thống | P, T | —
BR-144 | Ở lô P, Chi phí chuẩn được giải ngân cho người nuôi theo mốc trong vụ: tới mỗi mốc, hệ thống kiểm bằng chứng của mốc đó; đủ thì Admin duyệt và hệ thống phát lệnh giải ngân phần tiền của mốc vào tài khoản nhận tiền của người nuôi; thiếu bằng chứng thì mốc đó chờ. | Quy trình | Hệ thống, Admin | P, Q, TL-03 | TL-03
BR-145 | Hệ thống tạo sẵn các mốc giải ngân (DisbursementMilestone) mặc định khi tạo Lô: mốc 1 khi nhận cua xong (đủ phiếu nhận hàng, và với lô có lưu nuôi đủ ảnh thả cua của mọi con được cấp vốn) giải ngân tiền cua đầu vào và chi phí ban đầu; mốc 2 giữa vụ (nhật ký chăm sóc và ảnh thiết bị đầy đủ tới mốc) giải ngân tiền thức ăn, điện nước; phần còn lại, gồm dự phòng hao hụt, giải ngân khi quyết toán. Người nuôi được chỉnh số mốc và tỷ lệ của mốc; Admin duyệt cùng Lô. | Quy trình | Người nuôi, Admin, Hệ thống | Q | —
BR-146 | Số tiền mốc = tỷ lệ của mốc × Chi phí chuẩn mỗi con × số con được cấp vốn; tổng tỷ lệ của mốc của một Lô bằng 100%. | Tính toán | Hệ thống | Q | —
BR-147 | Tiền đã giải ngân không bị lấy lại theo kết quả vụ, trừ khi người nuôi có lỗi (BR-126): vụ lỗ thì nhà đầu tư chịu phần Pool âm theo quy tắc quyết toán (BR-196); thanh lý sớm thì các mốc chưa giải ngân dừng lại và phần vốn chưa giải ngân được hoàn cho nhà đầu tư (BR-210). | Ràng buộc | Hệ thống | P, Q | —
BR-148 | Hệ thống phát cảnh báo cho người nuôi, và cho nhà đầu tư của Lô với các cảnh báo về cua, khi: ảnh thiết bị không thấy cua, thiết bị mất kết nối, cua chết nhiều, thiếu nhật ký ngày, hoặc yêu cầu chụp quá hạn. | Sự kiện | Hệ thống | P, Q | —
BR-149 | Cảnh báo đi qua Open → Acknowledged → Resolved: người nuôi xác nhận, tới kiểm tra (cảnh báo về một hộp thì chụp ảnh hộp đó trong app) rồi ghi cách xử lý. | Quy trình | Người nuôi | P, Q | —
3.3. Sau Lô
WF-06 — Phân hạng, giao hàng và sau bán (SOP-10, SOP-11, SOP-12, SOP-13, SOP-17)
Lô có lưu nuôi chuyển Harvesting khi bắt đầu thu hoạch; lô không lưu nuôi phân hạng ngay sau khi nhận.
Mỗi con qua một lượt đo (MeasurementSession) tại trạm đo: cân load cell cho số đo (MeasurementValue) khối lượng; AI suy luận (AIInference) tìm điểm mốc trên ảnh đèn trắng để tính chiều dài, chiều rộng và diện tích mai, và đo dải xuyên sáng viền mai trên ảnh soi đỏ (thước kẹp khi trạm lỗi hoặc AI không chắc). Hệ thống xếp size, tính C, đề xuất quyết định phân hạng (GradeDecision) ở trạng thái Draft hoặc Hold.
Nhân viên kiểm phẩm lập kiểm phẩm QC (QCInspection) (cảm quan, sống, an toàn thực phẩm) rồi duyệt hạng cuối (Approved) hoặc loại bỏ (Rejected). Cua dưới chuẩn bán qua đơn có hoá đơn; cua không an toàn bị huỷ, không bán.
Hệ thống phân bổ hàng (InventoryAllocation) từng con đã duyệt cho đợt giao (DeliveryTranche) đến hạn sớm nhất của dòng đơn đúng quy cách; thiếu thì giao hạng cao hơn với giá của dòng đơn, hoặc hoàn phần cọc.
Người nuôi tổ chức giao: một chuyến giao (Shipment) mỗi đợt giao, mỗi dòng đơn một dòng giao (ShipmentLine) với lần cân thứ nhất; hệ thống phát mã QR truy xuất lô nguồn.
Khi nhận, hai bên cân lần hai và lập biên bản nghiệm thu (DeliveryAcceptance); tiền hàng = Σ kg nghiệm thu × giá của quy cách; khách trả phần còn lại qua VietQR (âm thì hệ thống hoàn); hoá đơn (Invoice) ghi bên bán pháp lý; phần còn lại và hoá đơn tính theo từng đợt.
Trong hạn đổi trả 72 giờ, khách gửi khiếu nại (Claim) kèm loại vấn đề và ảnh; người nuôi xử lý trong 48 giờ, quá hạn hoặc khách không đồng ý thì Admin quyết định. Hết hạn thì đơn hoàn tất và ghi doanh thu.
Hết số ngày bán, người nuôi lập đơn hàng cuối cho bên cam kết thu mua, không dưới giá sàn.
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-150 | Lô có lưu nuôi chuyển Harvesting khi người nuôi bắt đầu thu hoạch; từ lúc này từng con được đưa qua trạm đo (BR-223). | Sự kiện | Người nuôi | P, IoT | —
BR-151 | Mỗi con cua được phân hạng qua một lượt đo (MeasurementSession) (số lượt đo, thời điểm chụp, trạm, thiết bị, trạng thái hiệu chuẩn của cân và camera, quy trình đo, trạng thái lượt đo, ảnh đèn trắng, ảnh soi đỏ), gồm các số đo (MeasurementValue) (loại chỉ số, giá trị, đơn vị, phương pháp, độ tin cậy, trạng thái đối chứng). Khối lượng và hai ảnh của lượt đo lấy từ bản tin của trạm đo qua API (BR-223); chiều dài mai, chiều rộng mai, diện tích mai và dải xuyên sáng viền mai do AI tính từ ảnh (BR-226); thước kẹp và cân tay là dự phòng khi trạm lỗi hoặc độ tin cậy thấp. Một con có thể được đo lại nhiều lần; lô có lưu nuôi đo khi thu hoạch, lô không lưu nuôi đo sau khi nhận. | Ràng buộc | Người nuôi | P, T, IoT | BR-60
BR-152 | Mọi con cua đã nhận phải có quyết định phân hạng được duyệt, hoặc sự kiện chết hay huỷ, trước khi Lô chuyển Selling; con vừa được duyệt được phân bổ ngay cho đợt giao đến hạn sớm nhất của cùng quy cách (BR-234). | Ràng buộc | Hệ thống | P, HĐ2 | —
BR-153 | Khối lượng (gram) lấy từ cân điện tử đã hiệu chuẩn; ảnh không thay cho cân. Chiều dài mai (CL, cm, theo phụ lục A.3, không dùng chiều rộng mai) do AI suy luận (AIInference) từ ảnh chụp chuẩn (phiên bản mô hình, chất lượng ảnh, điểm mốc, CL ước tính, độ tin cậy, lý do lỗi), hoặc đo bằng thước kẹp khi ảnh lỗi hay độ tin cậy dưới ngưỡng tin cậy (Admin cấu hình). Hệ thống xếp size theo bộ quy tắc của Lô (BR-038: M, L, XL; nhỏ hơn M là ngoài quy cách) và tính C = khối lượng ÷ CL³ để xếp mức C (Đặc cấp, Cấp 1 hoặc dưới ngưỡng). C là chỉ số hình thái, không phải tỷ lệ thịt. | Tính toán | Người nuôi, Hệ thống | TC, GA | —
BR-154 | Kết quả kiểm phẩm tách năm thuộc tính, không gộp vào một chữ “hạng”: size, mức C, hạng cuối do QC duyệt, tình trạng sống và tình trạng an toàn thực phẩm. Mỗi lần kiểm là một kiểm phẩm QC (QCInspection) (số phiếu kiểm, thời điểm, loài, tình trạng sức khoẻ, kết quả cảm quan, kết luận, người kiểm): khi nhận, khi xuất và khi có tranh chấp. | Ràng buộc | Nhân viên kiểm phẩm | GA | —
BR-155 | Quyết định phân hạng (GradeDecision) của một con gắn đúng một lượt đo và một phiên bản bộ quy tắc; đi qua Draft (hệ thống đề xuất từ số đo) → Hold (cận ngưỡng, ảnh lỗi, AI không chắc, hoặc chờ QC) → Approved (nhân viên kiểm phẩm duyệt hạng cuối sau kiểm cảm quan) hoặc Rejected. AI không tự duyệt hạng. Chỉ cua có quyết định Approved mới được phân bổ và bán; mỗi con có một quyết định hiện hành. | Quy trình | Nhân viên kiểm phẩm, Hệ thống | GA | —
BR-156 | Con cua đã chết (kể cả đã cấp đông), yếu nặng, hoặc nghi không bảo đảm an toàn thực phẩm thì có quyết định phân hạng Rejected và tình trạng an toàn không đạt: không bán ở bất kỳ giá nào, kể cả giảm giá; nhân viên kiểm phẩm hoặc người nuôi chụp ảnh trong app, ghi lý do và tiêu huỷ. Ốp, ngộp hay đông lạnh không tự động được gom vào một hạng bán rẻ. | Ràng buộc | Người nuôi | SOP | —
BR-157 | Đổi size hoặc hạng cuối tạo một quyết định phân hạng mới (phiên bản sau), kèm ảnh và lý do, ghi vào nhật ký kiểm toán; quyết định cũ được giữ. Không đổi hạng của cua thuộc một đơn đang có khiếu nại. | Ràng buộc | Người nuôi, Hệ thống | SOP | —
BR-158 | Cua nhỏ hơn ngưỡng size M là ngoài quy cách: hệ thống không tự đặt thêm size nhỏ hơn. Cua ngoài quy cách và cua có mức C dưới ngưỡng là dưới chuẩn, chỉ bán qua đơn có hoá đơn (BR-177), và cua ngoài quy cách chỉ được bán khi hợp đồng của Lô có chào giá cho quy cách này. | Ràng buộc | Hệ thống | TC, GA | —
BR-159 | Chỉ cua có quyết định phân hạng Approved, đạt quy cách và an toàn thực phẩm mới giao cho đơn đặt trước; cua dưới chuẩn bán qua đơn có hoá đơn (BR-177); cua bị loại bỏ không bán (BR-156). | Ràng buộc | Người nuôi | P | —
BR-160 | Sau khi phân hạng được duyệt, hệ thống phân bổ hàng (InventoryAllocation) từng con cua cho các dòng đơn đặt trước đúng quy cách, ưu tiên đơn cọc trước; mỗi con có tối đa một phân bổ còn hiệu lực. Thiếu cua đúng quy cách thì giao cua cùng size, hạng cao hơn, với giá của dòng đơn; không còn thì hoàn phần cọc của phần thiếu. Đổi cua đã phân bổ (cua chết, đổi hạng) thì nhả phân bổ cũ và phân bổ lại, kèm lý do. | Quy trình | Hệ thống, Người nuôi | GA, ĐX | —
BR-161 | Cua đạt cỡ không cùng lúc, nên phân hạng tới đâu thì giao và bán tới đó, miễn là đủ cua đã phân bổ cho đơn, kể cả khi Lô còn đang thu hoạch. Lô có lưu nuôi chuyển Selling khi đã thu hoạch xong; số ngày bán tính từ ngày đó. | Sự kiện | Hệ thống | P, Q | —
BR-162 | Khi lập chuyến giao, hệ thống phát một mã QR cho đơn; quét mã hiển thị Lô, vùng xuất xứ và ngày thu của các lô nguồn, và quy cách đã duyệt của từng dòng; không in mã từng con cho khách. | Ràng buộc | Người nuôi, Khách hàng | Q (lệch P) | BR-60
BR-163 | Ai có mã QR đều xem được trại và Lô của đơn; trang truy xuất không hiển thị thông tin cá nhân của khách hay nhà đầu tư. | Ràng buộc | Hệ thống | Q | —
BR-164 | Đơn vị thực hiện tổ chức giao; nền tảng ghi nhận và xác nhận kết quả, không quản lý xe và tuyến. Một đơn có một hoặc nhiều đợt giao (DeliveryTranche) (BR-234); mỗi đợt giao một lần bằng một chuyến giao (Shipment) (số chuyến, lịch giao, thời điểm xuất, thời điểm giao, điều kiện vận chuyển, trạng thái); mỗi dòng đơn trong đợt có một dòng giao (ShipmentLine) ghi lần cân thứ nhất (số con xuất, kg xuất). Cân hai lần, biên bản nghiệm thu, hoá đơn và phần còn lại tính theo từng đợt; cọc tính trên cả đơn. Đơn chuyển Delivering khi đợt đầu xuất và Delivered khi đợt cuối nghiệm thu xong. | Ràng buộc | Người nuôi | P, T, SOP, HĐ2 | —
BR-165 | Khi nhận, hai bên cân lần hai theo từng dòng giao (số con nhận, kg nhận) và cùng xác nhận một biên bản nghiệm thu (DeliveryAcceptance) (thời điểm, số con chấp nhận, kg chấp nhận, số con bị từ chối, lý do chênh lệch, trạng thái). Kg nghiệm thu của từng dòng đơn là căn cứ tính tiền; hao hụt vận chuyển = kg xuất − kg nhận, chỉ ghi lại. | Quy trình | Khách hàng, Người nuôi | TL-31, SOP | —
BR-166 | Tiền hàng = tổng theo các dòng đơn của kg nghiệm thu × giá mỗi kg của quy cách đó; phần còn lại = tiền hàng − tiền cọc. Ví dụ minh hoạ: nhận 10 kg size L Cấp 1 giá 450.000 đ/kg và 5 kg size M Cấp 1 giá 380.000 đ/kg → tiền hàng 4.500.000 + 1.900.000 = 6.400.000 đ. | Tính toán | Hệ thống | P, Q | —
BR-167 | Phần còn lại âm thì hệ thống tự phát lệnh hoàn phần chênh cho khách. | Sự kiện | Hệ thống | Q | —
BR-168 | Phần còn lại trả qua VietQR khi nhận hàng; quá hạn trả phần còn lại (Admin cấu hình) thì coi như không trả. | Ràng buộc | Khách hàng | P, Q | —
BR-169 | Khách từ chối nhận hoặc không trả phần còn lại thì mất cọc; cọc tính đúng một lần vào doanh thu; cua của đơn bán tiếp qua đơn có hoá đơn với lý do bán là bán lại do mất cọc (ForfeitResale). | Sự kiện | Khách hàng, Người nuôi | P, Q | —
BR-170 | Mỗi đơn đã giao có đúng một hoá đơn (Invoice) đang hiệu lực, ghi bên bán pháp lý theo chế độ lô; hoá đơn bị huỷ được giữ làm lịch sử; đơn có hoá đơn và đơn hàng cuối cũng có hoá đơn; số hoá đơn là duy nhất. | Ràng buộc | Hệ thống | Q | —
BR-171 | Hoá đơn của đơn đã giao có thành tiền = tiền hàng, tức tổng các dòng đơn hàng. | Tính toán | Hệ thống | Q | —
BR-172 | Hạn đổi trả là 72 giờ sau khi giao (Admin cấu hình). Trong hạn, khách gửi một khiếu nại (Claim) với loại là trả hàng hoặc khiếu nại, loại vấn đề (chết, yếu, sai size, sai khối lượng, giao trễ, an toàn thực phẩm), số con bị ảnh hưởng hoặc kg bị ảnh hưởng và ảnh bằng chứng chụp trong app; không có ảnh thì không gửi được. Người nuôi xử lý trong 48 giờ; quá hạn hoặc khách không đồng ý thì Admin quyết định. | Quy trình | Khách hàng, Người nuôi, Admin | Q, TL-31, SOP | —
BR-173 | Trả hàng hoặc khiếu nại được chấp nhận thì hoàn tiền theo khối lượng bị ảnh hưởng × giá mỗi kg của quy cách tương ứng. | Tính toán | Hệ thống | TL-31 | —
BR-174 | Quyết định của Admin về khiếu nại là quyết định cuối trên nền tảng. | Ràng buộc | Admin | Q | —
BR-175 | Hết hạn đổi trả mà không có yêu cầu nào thì đơn hoàn tất; chỉ khi đó tiền hàng mới được ghi vào doanh thu. | Sự kiện | Hệ thống | P | BR-04
BR-176 | Khách đánh giá đơn đã giao; mỗi đơn một đánh giá đơn hàng (OrderRating) (số sao từ 1 tới 5, nhận xét). | Ràng buộc | Khách hàng | P | —
BR-177 | Cua dưới chuẩn (cua có mức C dưới ngưỡng, và cua ngoài quy cách khi hợp đồng cho bán) bán qua đơn có hoá đơn (InvoicedSale) với lý do bán là dưới chuẩn (LowGrade); người nuôi ghi người mua, kg, đơn giá; tiền vào tài khoản của Lô. Cua bị loại bỏ không được bán qua đơn này (BR-156). | Ràng buộc | Người nuôi | P, T, Q | —
BR-178 | Đơn có hoá đơn và đơn hàng cuối ở PendingPayment tới khi tiền vào tài khoản của Lô thì chuyển Completed. | Sự kiện | Hệ thống | Q | —
BR-179 | Hết số ngày bán, hệ thống nhắc người nuôi lập đơn hàng cuối. | Sự kiện | Hệ thống | P | —
BR-180 | Số cua của đơn hàng cuối = số cua còn lại chưa bán khi hết số ngày bán. | Suy diễn | Hệ thống | P | —
BR-181 | Mỗi Lô có tối đa một đơn hàng cuối (FinalOrder), bán cho bên cam kết thu mua với đơn giá không dưới giá sàn; nền tảng không bù chênh lệch. | Ràng buộc | Người nuôi | P, T | BR-33
BR-182 | Bên cam kết không mua thì phần dư bán qua đơn có hoá đơn khác sau quyết định tập thể của nhà đầu tư (BR-211); nền tảng không bù. | Quy trình | Người nuôi, Nhà đầu tư | TL-30 | —
WF-07 — Quyết toán và thanh lý sớm (SOP-14, SOP-15)
Hệ thống kiểm sáu điều kiện đóng bán (BR-183); đủ thì Lô chuyển AwaitingSettlement.
Hệ thống tính quyết toán Lô (BatchSettlement) theo chế độ lô. Lô P: các dòng doanh thu (RevenueLine), doanh thu thực thu, phí nền tảng = tỷ lệ phí × doanh thu thực thu, chi phí trừ theo cơ sở quyết toán, Revenue Pool, tỷ lệ sống, thù lao, phần chia hoặc phần lỗ của từng nhà đầu tư (dòng quyết toán (SettlementLine)). Lô T: kết quả thương vụ nội bộ. Lô A: hoa hồng và phần chi cho nhà cung cấp.
Hệ thống công bố; nhà đầu tư gửi phản hồi quyết toán (SettlementFeedback) trong 7 ngày; sai số liệu thì tính lại và công bố lại.
Admin duyệt khi số dư tài khoản của Lô theo đối soát khớp tổng cần chi; bảng đã duyệt không sửa được.
Hệ thống phát lệnh chi (PaymentInstruction); mọi lệnh thành công thì Lô và tài khoản của Lô đóng.
Thanh lý sớm (dịch bệnh, thiên tai, chết hàng loạt): sau quyết định tập thể (CollectiveDecision) bằng phiếu biểu quyết (Vote) theo tỷ lệ vốn, các mốc chưa giải ngân dừng, vốn chưa giải ngân được hoàn, cua còn lại bán qua đơn có hoá đơn, rồi Lô đi qua cùng bước kiểm điều kiện đóng và quyết toán.
Ví dụ minh hoạ lô P (tỷ lệ phí 2% chỉ để minh hoạ cơ chế, không phải số đã chốt; cơ sở quyết toán là Chi phí chuẩn). Vụ lời: Chi phí chuẩn 100.000.000 đ do A (15%), B (15%) và C (người nuôi góp như nhà đầu tư, 70%) góp đủ; đã giải ngân hai mốc 85.000.000 đ, còn 15.000.000 đ. Doanh thu thực thu 300.000.000 đ; phí 2% = 6.000.000 đ; Pool = 300.000.000 − 6.000.000 − 100.000.000 = 194.000.000 đ; tỷ lệ sống 90% (ngưỡng 85%) nên thù lao 10% = 19.400.000 đ. Tài khoản của Lô còn 315.000.000 đ, chi: 15.000.000 đ Chi phí chuẩn còn lại và 19.400.000 đ thù lao cho người nuôi; 6.000.000 đ phí; A nhận 41.190.000 đ, B 41.190.000 đ, C 192.220.000 đ. Tổng chi đúng 315.000.000 đ.
Vụ lỗ: doanh thu thực thu 70.000.000 đ, góp vốn A 50%, B 30%, C 20%. Phí 2% = 1.400.000 đ; Pool = 70.000.000 − 1.400.000 − 100.000.000 = −31.400.000 đ. Tài khoản còn 85.000.000 đ: 15.000.000 đ Chi phí chuẩn còn lại cho người nuôi và 1.400.000 đ phí; A lỗ 15.700.000 đ, nhận 34.300.000 đ; B lỗ 9.420.000 đ, nhận 20.580.000 đ; C lỗ 6.280.000 đ, nhận 13.720.000 đ. Người nuôi không có thù lao. Tổng chi đúng 85.000.000 đ.
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-183 | Lô chuyển sang chờ quyết toán khi đủ cả sáu điều kiện: (1) mọi con cua đã nhận đã được giao, bán, ghi chết hoặc huỷ; (2) mọi đơn đặt trước ở trạng thái cuối: hoàn tất, mất cọc, đã hoàn hoặc đã trả hàng; (3) đơn có hoá đơn và đơn hàng cuối đã thu đủ tiền; (4) mọi lệnh hoàn tiền cho khách đã thành công theo xác nhận của tổ chức trung gian; (5) mọi hạn đổi trả đã qua và không còn khiếu nại nào đang mở; (6) không còn giao dịch tiền chưa khớp của Lô chờ Admin đối soát. Hệ thống tự kiểm mỗi ngày và hiện điều kiện nào còn thiếu. | Suy diễn | Hệ thống | P, TL-14 | BR-19
BR-184 | Dòng doanh thu (RevenueLine) tự sinh khi đơn đặt trước hoàn tất, khi đơn có hoá đơn hoặc đơn hàng cuối thu đủ tiền, và khi một khoản cọc bị mất. | Sự kiện | Hệ thống | P, Q | —
BR-185 | Doanh thu thực thu chỉ gồm tiền đã vào tài khoản của Lô và đã đối soát, từ bốn loại dòng doanh thu: đơn đã giao và qua hạn đổi trả, đơn có hoá đơn, tiền cọc bị mất, đơn hàng cuối. Mỗi khoản cọc bị mất tính đúng một lần. | Ràng buộc | Hệ thống | P, Q | BR-04
BR-186 | Hoàn tiền cho khách (trả hàng, phần còn lại âm, đơn không giao được) xong trước khi tính Revenue Pool. | Ràng buộc | Hệ thống | P | —
BR-187 | Chi phí chuẩn trừ = Chi phí chuẩn mỗi con × số con được cấp vốn; không giảm theo số cua chết, trừ các con chết vì lỗi người nuôi (BR-126). | Tính toán | Hệ thống | P, Q | —
BR-188 | Ở lô P, phí nền tảng = tỷ lệ phí nền tảng (Admin cấu hình, cố định theo Lô từ lúc Lô mở gọi vốn) × doanh thu thực thu của Lô, tính một lần khi quyết toán. Phí được trừ trước khi tính Revenue Pool (BR-189) và chuyển từ tài khoản của Lô cho nền tảng bằng lệnh chi loại PlatformFee. Phí không trừ vào vốn của nhà đầu tư; vụ lỗ vẫn tính phí trên doanh thu thực thu. | Tính toán | Hệ thống | P, SOP, Q | —
BR-189 | Ở lô P, Revenue Pool = doanh thu thực thu − phí nền tảng − chi phí trừ; chi phí trừ là Chi phí chuẩn trừ, hoặc chi phí thực tế hợp lệ có chứng từ, theo cơ sở quyết toán đã chọn trong hợp đồng (BR-037); tính bằng số thập phân cố định. | Tính toán | Hệ thống | P, SOP, Q | BR-03
BR-190 | Với cơ sở Chi phí chuẩn, quyết toán trừ đủ Chi phí chuẩn đã khoá (trừ phần bị loại vì lỗi người nuôi, BR-126); phần tiết kiệm (kể cả dự phòng hao hụt chưa dùng) thuộc người nuôi, không vào Pool; chi vượt Chi phí chuẩn do người nuôi tự trả. | Ràng buộc | Hệ thống | P, Q | —
BR-191 | Tỷ lệ sống = 1 − số con chết trong vụ ÷ số con nhận đạt kiểm đầu vào trong số con được cấp vốn. Con thả bù mà chết vẫn tính là chết; cua chết khi vận chuyển không tính vào tỷ lệ sống nhưng làm giảm doanh thu. | Tính toán | Hệ thống | Q | —
BR-192 | Thù lao người nuôi = tỷ lệ thù lao của bậc ứng với tỷ lệ sống × Revenue Pool, chỉ khi Pool dương, làm tròn xuống tới đồng. Ví dụ: Pool 200.000.000 đ, sống 90% (ngưỡng 85%) → 10% = 20.000.000 đ; sống 80% → 5% = 10.000.000 đ. | Tính toán | Hệ thống | P, T | BR-30
BR-193 | Với cùng Pool, tỷ lệ sống thấp hơn không bao giờ cho thù lao cao hơn. | Suy diễn | Hệ thống | P | —
BR-194 | Pool không âm: khoản chi trả của nhà đầu tư = vốn góp + tỷ lệ vốn × (Revenue Pool − thù lao người nuôi), làm tròn theo phần dư lớn nhất để tổng đúng tới đồng. | Tính toán | Hệ thống | P, T | BR-10, BR-17
BR-195 | Kết quả chia không phụ thuộc thứ tự nhà đầu tư; nhân mọi khoản vốn và doanh thu với cùng một hệ số thì phần chia nhân theo đúng hệ số đó, chỉ lệch do làm tròn. | Suy diễn | Hệ thống | P | —
BR-196 | Pool âm: phần lỗ của nhà đầu tư = tỷ lệ vốn × |Pool|, tối đa bằng vốn góp; khoản chi trả = vốn góp − phần lỗ. Người nuôi không có thù lao và chịu phần lỗ còn lại (nếu có); nền tảng không chịu; không gọi thêm vốn. | Tính toán | Hệ thống | P | BR-39
BR-197 | Mỗi Lô quyết toán độc lập; không chuyển lãi hay lỗ sang Lô khác. | Ràng buộc | Hệ thống | P | —
BR-198 | Người nuôi góp vốn như nhà đầu tư thì nhận phần chia hoặc phần lỗ như nhà đầu tư, tách khỏi thù lao và Chi phí chuẩn. | Ràng buộc | Người nuôi | P | —
BR-199 | Tổng các khoản chi trả cho nhà đầu tư, thù lao, phí nền tảng và phần Chi phí chuẩn chưa giải ngân trả người nuôi bằng đúng số tiền còn trong tài khoản của Lô sau khi đã hoàn tiền cho khách. | Ràng buộc | Hệ thống | P, Q | —
BR-200 | Lô T quyết toán nội bộ: kết quả thương vụ = doanh thu thực thu − giá vốn mua cua − chi phí trực tiếp thực tế có chứng từ; CrabShare hưởng lãi và chịu lỗ; không có nhà đầu tư, thù lao người nuôi hay giải ngân theo mốc. | Tính toán | Hệ thống | SOP, GA | —
BR-201 | Lô A: hoa hồng = tỷ lệ hoa hồng (theo hợp đồng đại lý) × giá trị hàng đã giao, đã nghiệm thu và đã thu tiền; quyết toán chi cho nhà cung cấp phần tiền hàng đã thu trừ hoa hồng và trừ các khoản đã hoàn cho khách. | Tính toán | Hệ thống | SOP, GA | —
BR-202 | Hệ thống công bố bảng quyết toán Lô (BatchSettlement) đề xuất kèm dòng quyết toán (SettlementLine) của từng nhà đầu tư; nhà đầu tư gửi phản hồi quyết toán (SettlementFeedback) trong 7 ngày; hết hạn và không còn phản hồi chưa xử lý thì Admin duyệt. | Quy trình | Hệ thống, Nhà đầu tư, Admin | Q, TL-14 | BR-46
BR-203 | Trong hạn phản hồi, nếu phát hiện sai số liệu thì hệ thống tính lại và công bố lại; hạn 7 ngày tính lại từ lần công bố mới. | Quy trình | Hệ thống, Admin | Q | —
BR-204 | Nhà đầu tư chỉ thấy dòng quyết toán của mình và các số tổng của Lô; người nuôi và Admin thấy cả bảng. | Ràng buộc | Hệ thống | Q | —
BR-205 | Admin chỉ duyệt khi số dư tài khoản của Lô theo đối soát khớp với tổng số tiền cần chi. | Suy diễn | Admin | P | —
BR-206 | Bảng quyết toán đã duyệt không sửa được. | Ràng buộc | Admin | P | —
BR-207 | Sau khi duyệt, hệ thống phát lệnh chi (PaymentInstruction): phần Chi phí chuẩn chưa giải ngân (mốc cuối) và thù lao cho người nuôi, khoản chi trả cho từng nhà đầu tư vào tài khoản nhận tiền, và phí nền tảng cho nền tảng; tổ chức trung gian thực hiện, kết quả được đối soát. | Quy trình | Hệ thống | P, Q | —
BR-208 | Lệnh chi thất bại được gửi lại sau khi sửa thông tin tài khoản nhận; không phát lệnh mới cho cùng một khoản. | Sự kiện | Hệ thống, Admin | Q | —
BR-209 | Lô đóng khi mọi lệnh chi đã thành công; tài khoản của Lô đóng theo. | Suy diễn | Hệ thống | TL-14 | BR-19
BR-210 | Thanh lý sớm (dịch bệnh, thiên tai, chết hàng loạt): cua còn lại bán qua đơn có hoá đơn; các mốc chưa giải ngân dừng lại và phần vốn chưa giải ngân được hoàn cho nhà đầu tư trước khi tính Pool; người nuôi chỉ được giải ngân thêm phần Chi phí chuẩn đã phát sinh có chứng từ (cách tính còn mở, mục 8). | Quy trình | Hệ thống, Admin | P, Q | —
BR-211 | Quyết định tập thể (CollectiveDecision) của nhà đầu tư (ví dụ thanh lý sớm, xử lý phần dư khi bên cam kết không mua) tính theo vốn: mỗi phiếu biểu quyết (Vote) có trọng số bằng tỷ lệ vốn của người bỏ phiếu; vốn của người nuôi và bên liên quan không được biểu quyết ở quyết định có xung đột lợi ích. | Ràng buộc | Nhà đầu tư | Q | —
3.4. Quy tắc chung
Mã | Quy tắc nghiệp vụ | Loại | Actor | Nguồn | Mã cũ
BR-212 | Tiền lưu bằng số nguyên VND; tính toán bằng số thập phân cố định. | Ràng buộc | Hệ thống | P | —
BR-213 | Nền tảng không giữ tiền của các bên: vốn góp, tiền cọc, tiền hàng, tiền hoàn và tiền chi trả của Lô đều đi qua tài khoản riêng của Lô tại tổ chức trung gian thanh toán; CrabShare chỉ ra lệnh và đối soát. Phí nền tảng (lô P) và hoa hồng (lô A) được chuyển từ tài khoản của Lô cho nền tảng (BR-188). Ở lô T, CrabShare là bên bán và chủ hàng; tiền của lô T vẫn đi qua tài khoản riêng của Lô để đối soát. | Ràng buộc | Hệ thống | P | —
BR-214 | Mọi thay đổi về tiền, hợp đồng và Chi phí chuẩn được ghi vào nhật ký kiểm toán (AuditLogEntry) chỉ ghi thêm; mỗi dòng giữ mã băm của dòng trước; Admin xuất được nhật ký. | Ràng buộc | Hệ thống, Admin | P | BR-48
BR-215 | Mọi lần đổi trạng thái của Lô, khoản góp, đơn hàng và quyết toán cũng được ghi vào nhật ký kiểm toán, kèm người thực hiện và thời điểm. | Ràng buộc | Hệ thống | P | —
BR-216 | Mật khẩu được băm, dữ liệu eKYC được mã hoá, hệ thống chỉ chạy qua HTTPS. | Ràng buộc | Hệ thống | P | —
BR-217 | Admin cấu hình tham số nền tảng (PlatformParameter): tỷ lệ phí nền tảng, mức góp tối thiểu (số tiền nhỏ nhất của một khoản góp, BR-059), thời gian giữ chỗ, thời gian giữ đơn, tỷ lệ cọc, số lượng đặt tối thiểu, tỷ lệ đặt trước tối thiểu, hạn đổi trả, hạn trả phần còn lại, hạn phản hồi quyết toán, ngưỡng rủi ro, thời gian mất kết nối của thiết bị, ngưỡng chết hàng loạt, ngưỡng tin cậy của AI đo chiều dài mai; mỗi giá trị có ngày hiệu lực. | Ràng buộc | Admin | P, Q | —
BR-218 | Thay đổi tham số chỉ áp cho Lô mở gọi vốn sau ngày hiệu lực; Lô đang chạy giữ giá trị lúc mở gọi vốn. | Ràng buộc | Hệ thống | P | —
BR-219 | Không hiển thị lợi nhuận, lợi suất hay ROI kỳ vọng ở bất kỳ màn hình hay báo cáo nào; chỉ hiển thị số đã phát sinh, giá và rủi ro. | Ràng buộc | Hệ thống | P | BR-49, BR-50
BR-220 | Số liệu cấp Lô hiển thị công khai chỉ gồm số tổng, không gồm thông tin cá nhân của nhà đầu tư hay khách hàng. | Ràng buộc | Hệ thống | P, T | —
BR-221 | Mọi hạn (giữ chỗ, giữ đơn, yêu cầu chụp, đổi trả, phản hồi quyết toán) do hệ thống tự xử lý theo giờ máy chủ. | Ràng buộc | Hệ thống | P | —
BR-222 | Báo cáo và bảng điều khiển theo vai trò, xuất được; báo cáo là kết quả truy vấn, không lưu thành thực thể riêng. | Ràng buộc | Mọi actor | P | —
BR-223 | Trạm đo là thiết bị (Device) loại Station đặt tại trạm kiểm phẩm: hộp kín, camera gắn giữa nóc chụp thẳng xuống, khay mica có vạch chuẩn ArUco đặt trên cân load cell, dải đèn trắng ở nóc, hai đèn đỏ soi từ dưới khay, nút bấm và đèn báo ngoài hộp, công tắc cửa, bộ điều khiển có Wi-Fi. Một lần bấm nút, trạm cân, chụp ảnh đèn trắng rồi ảnh soi đỏ và gửi một bản tin theo chuẩn API gồm mã thiết bị, số lượt đo, khối lượng, ảnh đèn trắng, ảnh soi đỏ, thời điểm chụp, ngày hiệu chuẩn gần nhất; mỗi bản tin có mã bản tin duy nhất, gửi lặp chỉ ghi một lần. | Ràng buộc | Hệ thống | IoT | —
BR-224 | Người nuôi mở lượt đo trong ứng dụng với mã cua nội bộ trước khi đặt cua vào trạm; trạm gắn bản tin vào lượt đo đang mở của chính thiết bị đó; mỗi lượt đo nhận đúng một bản tin trạm đo, bản tin tiếp theo tạo lượt đo mới. Không có lượt đo đang mở thì bản tin bị giữ lại và trạm báo lỗi. | Quy trình | Người nuôi | IoT | —
BR-225 | Cân của trạm đo được hiệu chuẩn bằng quả cân chuẩn 200 g và 500 g, sai số cho phép ≤ 0,5 g; pH và độ mặn của cụm cảm biến nước hiệu chuẩn bằng dung dịch chuẩn. Quá kỳ hiệu chuẩn (mặc định 30 ngày, Admin cấu hình) hoặc cửa trạm chưa đóng thì trạm từ chối đo. Mỗi lần hiệu chuẩn cập nhật ngày hiệu chuẩn gần nhất của thiết bị và được ghi vào nhật ký kiểm toán. | Ràng buộc | Người nuôi, Admin | IoT | —
BR-226 | Từ ảnh đèn trắng, AI suy luận (AIInference) tìm các điểm mốc trên mai (điểm giữa trán, gai bên thứ 1, 5 và 9 ở hai bên, đỉnh sau mai) theo cách đặt mốc của Huang và cộng sự (2026) và tính chiều dài mai (từ chỗ lõm giữa trán tới mép sau mai), chiều rộng mai (giữa hai gai bên thứ 9) và diện tích mai, quy đổi pixel ra cm theo vạch chuẩn ArUco trên khay; từ ảnh soi đỏ tính dải xuyên sáng viền mai (mm). Độ tin cậy dưới ngưỡng tin cậy hoặc ảnh lỗi thì hệ thống yêu cầu đo bằng thước kẹp và ghi phương pháp Caliper. | Tính toán | Hệ thống | IoT, GA | —
BR-227 | Dải xuyên sáng viền mai là chỉ tiêu cảm quan của tiêu chuẩn được đo tự động: cua thịt đặc cấp không xuyên sáng, cấp 1 xuyên sáng một phần; cua gạch đặc cấp dưới 2 mm, cấp 1 từ 2 đến 4 mm. Ngưỡng quy ra mm cho cua thịt do Admin đặt trong quy tắc phân hạng (GradeRule) loại cảm quan của bộ quy tắc; kết quả đo chỉ là đề xuất, Nhân viên kiểm phẩm kiểm cảm quan rồi mới duyệt. | Ràng buộc | Hệ thống | TC, IoT | —
BR-228 | Camera chạy dàn là thiết bị (Device) loại RailCamera phục vụ một dàn: xe chạy trên ray dọc kệ, cột nâng, đầu chụp mang đèn hồng ngoại và camera hồng ngoại đưa vào hai lỗ của hộp vì hộp kín và cua tránh ánh sáng; mỗi ảnh thiết bị (DeviceImage) kèm mã hộp suy từ vị trí trên ray đối chiếu bản đồ hộp của dàn và thời điểm chụp. Đồ án làm mẫu thử một dàn; chưa có thì tool giả lập gửi đúng chuẩn (BR-230). Ảnh thiết bị không phải bằng chứng (BR-129). | Ràng buộc | Hệ thống | IoT | —
BR-229 | Cụm cảm biến nước là thiết bị (Device) loại WaterSensor gắn với một đợt lưu nuôi, gồm đầu dò nhiệt độ, pH và độ mặn (EC), gửi chỉ số nước (WaterReading) mỗi 5 phút. Quá kỳ hiệu chuẩn thì số đo mang chất lượng dữ liệu chưa hiệu chuẩn: vẫn hiển thị nhưng không dùng để kết luận lỗi của người nuôi. Lô có lưu nuôi phải có ít nhất một cụm cảm biến đang hoạt động. | Ràng buộc | Hệ thống | IoT | —
BR-230 | Thiết bị thật và tool giả lập dùng cùng một API nhận dữ liệu và cùng chuẩn bản tin; hệ thống không phân biệt hai nguồn ngoài cờ nguồn của thiết bị. Bản tin từ mã thiết bị chưa đăng ký, đã gỡ hoặc sai phạm vi bị từ chối và ghi nhật ký; Admin đăng ký thiết bị, gắn phạm vi và theo dõi hiệu chuẩn. | Ràng buộc | Hệ thống, Admin | IoT | —
BR-231 | Trạm đo, camera hoặc cụm cảm biến không gửi quá thời gian mất kết nối thì hệ thống phát cảnh báo (Alert) mất kết nối cho người nuôi; trạm đo đọc cân không ổn định (10 lần đọc lệch quá 0,2 g) thì báo lỗi tại chỗ và không gửi bản tin; mất mạng thì thiết bị lưu tạm và gửi lại, không mất bản tin. | Sự kiện | Hệ thống | IoT | —
BR-232 | Trang Lô của nhà đầu tư hiển thị ba số của chính mình và của cả Lô: đã góp, đã giải ngân theo mốc và còn giữ trong tài khoản của Lô; ba số dẫn xuất từ giao dịch tiền đã đối soát, không nhập tay. | Ràng buộc | Hệ thống | P, HĐ2 | —
BR-233 | Mốc giải ngân giữa vụ (BR-144) chỉ sẵn sàng khi có biên bản thăm trại là bằng chứng (EvidenceAsset) loại biên bản thăm trại, do Nhân viên kiểm phẩm được phân ngẫu nhiên lập tại trại trong ứng dụng, kèm ảnh có vị trí, giờ máy chủ và số hộp; Admin duyệt giải ngân sau khi biên bản được ghi nhận. | Quy trình | Nhân viên kiểm phẩm, Admin | P, HĐ2 | —
BR-234 | Khách chia đơn lớn thành các đợt giao (DeliveryTranche) (thứ tự đợt, số lượng đợt, ngày đến hạn, trạng thái đợt) khi đặt hoặc trước khi Lô chuyển Selling, vì cua lớn không đều; tổng số lượng đợt của một dòng đơn bằng đúng số lượng của dòng đơn; đơn không chia có một đợt duy nhất. Hệ thống phân bổ con đã duyệt hạng cho đợt đến hạn sớm nhất của cùng quy cách. | Ràng buộc | Khách hàng, Hệ thống | SOP, HĐ2 | —
4. Báo cáo đầu ra
Báo cáo không phải thực thể: mọi báo cáo dưới đây phải truy vấn được từ các thực thể ở mục 5 và 6.
Báo cáo | Người xem | Nội dung | Truy vấn từ
Bảng quyết toán của Lô | Nhà đầu tư (dòng của mình), người nuôi, Admin | Doanh thu theo nguồn, phí hoặc hoa hồng, chi phí trừ (chuẩn và thực tế), Revenue Pool, tỷ lệ sống, thù lao, phần chia hoặc lỗ, khoản chi trả | BatchSettlement, RevenueLine, SettlementLine
Phiếu phân hạng từng con (Grade Card) | Người nuôi, nhà đầu tư của Lô, QC, Admin | Mã cua, lô nguồn, khối lượng, CL, C, size, mức C, hạng cuối, tình trạng sống, an toàn thực phẩm, phiên bản quy tắc, người duyệt | CrabUnit, MeasurementSession, MeasurementValue, AIInference, QCInspection, GradeDecision, GradeRuleSet
Tổng hợp phân hạng | Người nuôi, nhà đầu tư của Lô, Admin | Số con và kg theo size và hạng cuối; số con dưới chuẩn, ngoài quy cách, bị loại bỏ | GradeDecision, CrabUnit, CommercialBatch
Truy xuất lô nguồn | Người nuôi, Admin, khách (qua QR) | Nhà cung cấp, vùng xuất xứ, ngày thu, phiếu nhận, số con nhận và không đạt | SupplyLot, GoodsReceipt, ProcurementOrder, CrabUnit
Biên bản giao và hai lần cân | Khách (đơn của mình), người nuôi, Admin | Từng dòng: số con, kg xuất, kg nhận, kg nghiệm thu, hao hụt, giá, thành tiền | Shipment, ShipmentLine, DeliveryAcceptance, SalesOrderLine
Danh mục đầu tư | Nhà đầu tư | Các khoản góp, trạng thái Lô, khoản chi trả | CapitalContribution, CommercialBatch, SettlementLine, PaymentInstruction
Chi tiết hộp và con cua | Nhà đầu tư của Lô, khách (cua của đơn mình), người nuôi, Admin | Ảnh thiết bị, sự kiện tồn, ảnh bằng chứng đã chấp nhận, cảnh báo, phân hạng | StorageLocation, BoxAssignment, CrabUnit, DeviceImage, InventoryEvent, EvidenceAsset, Alert, GradeDecision
Tiến độ giải ngân | Nhà đầu tư, người nuôi, Admin | Các mốc, điều kiện, bằng chứng, số tiền đã giải ngân | DisbursementMilestone, PaymentInstruction
Biểu đồ chỉ số nước | Người nuôi, nhà đầu tư của Lô, Admin | Nhiệt độ, độ mặn, pH theo thời gian | WaterReading, Device, HoldingOperation
Sổ đặt trước và phân bổ | Người nuôi | Các đơn, dòng theo quy cách, cọc, cua đã phân bổ, trạng thái | SalesOrder, SalesOrderLine, InventoryAllocation, PartySite
Báo cáo đối soát | Admin | Giao dịch tiền khớp và chưa khớp, phân bổ, yêu cầu thanh toán, lệnh chi | PaymentTransaction, PaymentApplication, PaymentRequest, PaymentInstruction
Báo cáo vận hành nền tảng | Admin | Số Lô theo chế độ và trạng thái, vốn, doanh thu, tỷ lệ sống, tỷ lệ AI phải đo lại | CommercialBatch, CapitalContribution, SalesOrder, BatchSettlement, AIInference
Trích xuất nhật ký kiểm toán | Admin | Thay đổi về tiền, hợp đồng, chi phí, phân hạng theo thời gian | AuditLogEntry
5. Trích danh từ (Noun Extraction)
Áp dụng bốn câu hỏi lọc của tài liệu thầy: có cần lưu không, có nhiều bản ghi không, có thuộc tính riêng không, có tham gia quan hệ không. Danh từ chỉ là thuộc tính, vai trò trên tài khoản hoặc báo cáo thì không thành thực thể.
Danh từ trong quy trình | Quyết định | Lý do | Thực thể
Nền tảng CrabShare | Loại | Chính là hệ thống | —
Bên giao dịch (cá nhân, hộ, doanh nghiệp, hợp tác xã) | Giữ | Nhiều đối tác, có tên pháp lý và trạng thái xác minh | Party
Người nuôi, nhà đầu tư, khách hàng, nhà cung cấp, bên cam kết thu mua | Giữ (vai trò) | Một đối tác giữ nhiều vai trò, mỗi vai trò có trạng thái và hiệu lực (C02) | PartnerRole
Vai trò của đối tác trong một Lô | Giữ | Khác vai trò toàn hệ thống; có trạng thái duyệt | BatchParticipant
Tài khoản đăng nhập | Giữ | Thuộc một đối tác; có quyền hệ thống | UserAccount
Quản trị viên, Người thẩm định, Nhân viên kiểm phẩm | Loại | Vai trò và quyền trên tài khoản | —
eKYC | Giữ (kết quả) | Chỉ lưu kết quả, có mã tham chiếu | KycResult
Tài khoản nhận tiền | Giữ | Một đối tác đổi được theo thời gian | PayoutAccount
Bên liên quan của người nuôi | Giữ | Dùng để chặn đặt trước và biểu quyết có xung đột | RelatedParty
Trại, trạm kiểm phẩm, kho, địa chỉ giao | Giữ (gộp) | Cùng là địa điểm của đối tác, khác loại | PartySite
Hộp, bể, khu trạm, kho | Giữ (gộp) | Cùng là vị trí lưu giữ; hộp chỉ dùng khi có lưu nuôi (C03) | StorageLocation
Hàng hộp | Loại | Lô không còn tạo trên hàng hộp; mã hàng là thuộc tính của hộp | —
Lô, vụ, thương vụ, campaign | Giữ | Đơn vị quyết toán độc lập, có chế độ P/T/A (C01) | CommercialBatch
Chế độ lô P, T, A | Loại (thuộc tính) | Một giá trị của Lô, không đổi hồi tố | —
Hợp đồng hợp tác lô, cung ứng, bán hàng, đại lý | Giữ | Có phiên bản, hiệu lực, nhiều bên (C19) | Agreement
Bên ký hợp đồng, chữ ký | Giữ | Quan hệ nhiều–nhiều giữa hợp đồng và đối tác, có thứ tự và trạng thái ký | AgreementParty
Chi phí chuẩn, ngân sách, dự toán | Giữ | Có phiên bản, duyệt, khoá | CostPlan
Khoản chi phí | Giữ | Nhiều khoản, có số kế hoạch và số thực tế | CostItem
Dự phòng hao hụt, tổng Chi phí chuẩn, Chi phí chuẩn mỗi con | Loại (thuộc tính) | Thuộc tính hoặc dẫn xuất của kế hoạch chi phí | —
Bậc thù lao | Giữ | Nhiều bậc mỗi lô P | RemunerationTier
Quy cách, SKU | Giữ | Quy cách chào bán, khác kết quả phân hạng từng con (C26) | ProductSpecification
Bảng giá, chào giá | Giữ | Giá mỗi kg của từng quy cách trong một Lô (C15) | Offer
Dữ liệu giá, gợi ý giá | Giữ | Nguồn và kết quả của module gợi ý giá | PriceObservation, PriceSuggestion
Giá sàn, bán kính giao, sản lượng kế hoạch | Loại (thuộc tính) | Thuộc tính của Lô | —
Khoản góp vốn | Giữ | Chỉ có ở lô P (C02) | CapitalContribution
Tài khoản của Lô | Giữ | Mỗi Lô một tài khoản tại tổ chức trung gian | BatchAccount
Yêu cầu thanh toán, mã VietQR | Giữ | Có nội dung chuyển khoản riêng, hết hạn | PaymentRequest
Giao dịch ngân hàng, tiền vào, tiền ra | Giữ | Có mục đích, ghi một lần (C24) | PaymentTransaction
Gạch nợ, phân bổ tiền vào nghĩa vụ | Giữ | Một giao dịch trả nhiều nghĩa vụ (C27) | PaymentApplication
Lệnh chi, hoàn tiền, giải ngân, chi trả | Giữ | Có loại, người nhận, kết quả | PaymentInstruction
Mốc giải ngân | Giữ | Nhiều mốc mỗi lô P, có điều kiện | DisbursementMilestone
Đơn mua cua của nhà cung cấp | Giữ | Một Lô mua nhiều lần (SOP-07) | ProcurementOrder
Lô cua thật, lô nguồn | Giữ | Có xuất xứ, ngày thu, dùng để truy xuất (C01, C04) | SupplyLot
Phiếu nhận hàng, biên bản nhận | Giữ | Ghi số nhận, chết khi nhận, không đạt (C30) | GoodsReceipt
Con cua | Giữ | Có mã nội bộ để đo, phân hạng, phân bổ (C03) | CrabUnit
Sự kiện nhận, xếp hộp, chết, lột xác, hạ hạng, xuất, huỷ | Giữ | Lịch sử bất biến của con cua (C21) | InventoryEvent
Tiêu chuẩn T/SCFA 0014-2024 | Giữ | Nguồn chuẩn có phiên bản và phạm vi (C11) | GradingStandard
Bộ ngưỡng, bảng size, bảng hạng | Giữ | Bộ quy tắc có phiên bản, gồm nhiều quy tắc | GradeRuleSet, GradeRule
Lượt cân và chụp | Giữ | Một con đo nhiều lần | MeasurementSession
Khối lượng, chiều dài, chiều rộng, diện tích mai, dải xuyên sáng viền mai | Giữ | Mỗi số đo có đơn vị, phương pháp, độ tin cậy (C08, C09); khối lượng và ảnh từ trạm đo | MeasurementValue
Kết quả AI đo mai | Giữ | Có phiên bản mô hình và độ tin cậy; không phải quyết định (C07) | AIInference
Kiểm cảm quan, kiểm loài, an toàn thực phẩm | Giữ | Kết quả QC nhiều lần cho một con (C16) | QCInspection
Hạng, phân hạng, Grade Card | Giữ | Quyết định có phiên bản và trạng thái duyệt (C06, C12) | GradeDecision
Chỉ số độ chắc C, size, mức C | Loại (thuộc tính) | Thuộc tính của quyết định phân hạng | —
Đợt nuôi, vỗ béo, lưu giữ ở trại RAS | Giữ | Chỉ khi Lô có lưu nuôi | HoldingOperation
Xếp cua vào hộp, chuyển hộp | Giữ | Lịch sử con cua ở hộp, tránh đồng nhất cua với hộp | BoxAssignment
Nhật ký ngày, thức ăn | Giữ | Một bản mỗi đợt mỗi ngày | CareLog
Camera hộp, camera chạy dàn, cụm cảm biến nước, trạm đo | Giữ | Có mã, loại, phạm vi, hiệu chuẩn, lần gửi cuối; thật hoặc giả lập cùng chuẩn API | Device
Ảnh camera hằng ngày | Giữ | Không phải bằng chứng | DeviceImage
Nhiệt độ, độ mặn, pH | Giữ | Theo hệ thống nước của đợt lưu nuôi | WaterReading
Ảnh bằng chứng, ảnh cân, chứng từ | Giữ | Có nguồn, mã băm, trạng thái xác thực (C22) | EvidenceAsset
Yêu cầu chụp | Giữ | Có mã ngẫu nhiên và hạn | CaptureRequest
Thẩm định bằng chứng | Giữ | Có giải trình và quyết định | EvidenceReview
Cảnh báo | Giữ | Có loại, mức độ, trạng thái | Alert
Đơn đặt trước, đơn có hoá đơn, đơn hàng cuối | Giữ (một thực thể) | Cùng thuộc tính cốt lõi, phân biệt bằng loại đơn | SalesOrder
Dòng đơn theo quy cách, số con hoặc kg | Giữ | Một đơn nhiều quy cách (C13) | SalesOrderLine
Giữ cua cho đơn, phân bổ | Giữ | Gắn con cua đã duyệt với dòng đơn (C26) | InventoryAllocation
Đợt giao của đơn lớn | Giữ (mới) | Một đơn nhiều đợt có ngày đến hạn (Review 2) | DeliveryTranche
Chuyến giao, phiếu giao | Giữ | Mỗi đợt giao một chuyến (C20, Review 2) | Shipment
Cân lần một, cân lần hai | Giữ | Theo từng dòng đơn trong chuyến giao | ShipmentLine
Biên bản giao nhận, nghiệm thu | Giữ | Kg nghiệm thu là căn cứ tính tiền | DeliveryAcceptance
Hoá đơn | Giữ | Có bên bán pháp lý theo chế độ lô (C17) | Invoice
Trả hàng, khiếu nại, tranh chấp | Giữ (gộp) | Cùng quy trình, phân biệt bằng loại khiếu nại | Claim
Đánh giá đơn | Giữ | Mỗi đơn một đánh giá | OrderRating
Mã QR của đơn | Loại (thuộc tính) | Thuộc tính của đơn hàng | —
Quyết toán | Giữ | Có phiên bản, công bố, phản hồi, duyệt | BatchSettlement
Doanh thu theo nguồn | Giữ | Mỗi nguồn ghi một dòng, đúng một lần | RevenueLine
Phần chia của từng bên | Giữ | Mỗi bên nhận một dòng | SettlementLine
Phản hồi quyết toán | Giữ | Nhà đầu tư gửi trong 7 ngày | SettlementFeedback
Biểu quyết thanh lý sớm | Giữ (tiềm năng) | Chưa chốt thủ tục | CollectiveDecision, Vote
Tham số cấu hình | Giữ | Có ngày hiệu lực | PlatformParameter
Nhật ký kiểm toán | Giữ | Chỉ ghi thêm, có chuỗi băm | AuditLogEntry
Giới thiệu đối tác, chấm điểm đối tác, dự báo nhu cầu, sự cố chất lượng | Loại (ngoài phạm vi) | Có trong bảng BA của thầy ở phần mở rộng; ngoài phiếu (mục 8) | —
Báo cáo, bảng điều khiển | Loại | Là kết quả truy vấn (mục 4) | —
6. Thuộc tính theo quy tắc 5Đ
Mỗi thực thể trả lời năm câu hỏi của tài liệu thầy: Định danh, Định tính, Định thời, Định trạng (giá trị lấy từ State Diagram) và Định lượng (ghi rõ thuộc tính dẫn xuất). Thuộc tính in nghiêng, kèm tên tiếng Anh dự kiến. Mọi thực thể có thêm mã (Id) không mang nghĩa. Tổng 67 thực thể trong 8 vùng.
Thực thể | Định danh | Định tính | Định thời | Định trạng | Định lượng
A. Đối tác và tài khoản
Party Đối tác | mã đối tác (PartyCode, duy nhất); số đăng ký (RegistrationNo, duy nhất nếu có) | tên pháp lý (LegalName); loại đối tác (PartyType: Individual, Household, Company, Cooperative); người đại diện (Representative); số điện thoại (Phone); lý do từ chối (RejectReason) | ngày đăng ký (RegisteredAt); ngày xác minh (VerifiedAt) | trạng thái xác minh (VerificationStatus: Pending, Verified, Rejected) | —
PartnerRole Vai trò đối tác | bộ (Party, loại vai trò RoleType, hiệu lực từ ValidFrom) duy nhất | loại vai trò (RoleType: Operator, Investor, Customer, Supplier, CommittedBuyer); loại khách (CustomerType: Restaurant, Trader, Wholesaler, Agent, CentralKitchen — vai trò khách hàng); điều kiện (Eligibility) | hiệu lực từ (ValidFrom); hiệu lực đến (ValidTo); ngày nộp hồ sơ (SubmittedAt); ngày duyệt (ApprovedAt) | trạng thái vai trò (RoleStatus: Submitted, Approved, Rejected, Suspended, Inactive) | —
PartySite Địa điểm | mã địa điểm (SiteCode, duy nhất) | loại địa điểm (SiteType: Farm, QCStation, Warehouse, DeliveryAddress); tên (Name); địa chỉ (Address); người nhận (Recipient) và số điện thoại nhận (RecipientPhone) — địa chỉ giao | — | trạng thái (Status: Active, Inactive) | vĩ độ (Latitude); kinh độ (Longitude); sức chứa (Capacity — trại, kho)
RelatedParty Bên liên quan | số giấy tờ (IdNumber) | họ tên hoặc tên tổ chức (Name); quan hệ (Relationship) | ngày khai (DeclaredAt) | — | —
UserAccount Tài khoản | email (Email, duy nhất); số điện thoại (Phone, duy nhất) | họ tên (FullName); ngôn ngữ (Language); vai trò hệ thống (SystemRole: User, Admin); quyền thẩm định (IsEvidenceReviewer); quyền kiểm phẩm (IsQcInspector) | ngày tạo (CreatedAt); lần đăng nhập cuối (LastLoginAt) | trạng thái (Status: Active, Locked) | Dẫn xuất (Nhân viên kiểm phẩm): số con đã duyệt (ApprovedCount); tỷ lệ khiếu nại được chấp nhận (UpheldClaimRate)
KycResult Kết quả eKYC | mã tham chiếu (ProviderRef, duy nhất) | nhà cung cấp (Provider); lý do (Reason); người xem lại (ReviewedBy) | thời điểm xác minh (VerifiedAt); thời điểm xem lại (ReviewedAt) | kết quả (Result: Passed, Failed, NeedsReview, ApprovedByAdmin) | —
PayoutAccount Tài khoản nhận tiền | bộ (Party, ngân hàng, số tài khoản) duy nhất | ngân hàng (BankName); số tài khoản (AccountNo); tên chủ tài khoản (HolderName) | ngày khai (CreatedAt) | trạng thái (Status: Active, Inactive) | —
B. Lô, hợp đồng, chi phí và giá
CommercialBatch Lô (thương vụ) | mã lô (Code, duy nhất) | tên lô (Name); chế độ lô (BatchMode: P, T, A); loại cua (CrabCategory: MeatCrab, RoeCrab, YoungFemaleCrab, YellowOilCrab); hạng dự kiến (ExpectedGrade); có lưu nuôi (HasHolding); cơ sở quyết toán (SettlementBasis: StandardCost, ActualCost — lô P); có điện dự phòng (HasBackupPower); lý do từ chối (RejectReason) | ngày tạo (CreatedAt); ngày duyệt (ApprovedAt); ngày mở gọi vốn (FundingOpenedAt) và hạn gọi vốn (FundingDeadline) — lô P; hạn đặt trước (PreOrderDeadline); ngày nhận hàng dự kiến (PlannedReceiptDate); ngày thả cua (StockedAt); ngày thu hoạch (HarvestedAt); ngày huỷ (CancelledAt); ngày đóng (ClosedAt) | trạng thái (Status: Draft, PendingApproval, NeedsRevision, Rejected, Cancelled, Funding, NotOpened, Sourcing, InProduction, Harvesting, Selling, Liquidating, AwaitingSettlement, Settling, Closed) | sản lượng kế hoạch (PlannedQuantity); khối lượng bình quân dự kiến (ExpectedWeightG); giá sàn (FloorPricePerKg); bán kính giao hàng (DeliveryRadiusKm); ngưỡng tỷ lệ sống (SurvivalThresholdPct); tỷ lệ thù lao cơ sở (BaseRemunerationPct); vốn tối thiểu khả thi (MinViableCapital); số ngày nuôi (CycleDays); số ngày bán (SalesWindowDays); thời gian phản hồi cảnh báo khẩn (UrgentResponseMinutes); tỷ lệ phí áp dụng (AppliedFeePct); tỷ lệ hoa hồng (CommissionPct — lô A). Dẫn xuất: vốn mục tiêu, vốn đã xác nhận, số con được cấp vốn, số con đặt trước được, tỷ lệ đặt trước
BatchParticipant Người tham gia Lô | bộ (CommercialBatch, Party, vai trò tham gia) duy nhất | vai trò tham gia (ParticipationRole: Operator, Investor, Customer, Supplier, CommittedBuyer); phạm vi trách nhiệm (ResponsibilityScope); chính sách quyền lợi (EntitlementPolicy) | ngày tham gia (JoinedAt) | trạng thái duyệt (ApprovalStatus: Pending, Approved, Rejected) | —
Agreement Hợp đồng | số hợp đồng (AgreementNo, duy nhất) | loại hợp đồng (AgreementType: Partnership, Supply, Sales, Agency, Service); mẫu hợp đồng (TemplateVersion); điều khoản thương mại (CommercialTerms); tệp hợp đồng (DocumentRef) | ngày tạo (CreatedAt); hiệu lực từ (EffectiveFrom); hiệu lực đến (EffectiveTo) | trạng thái (Status: Draft, Signing, Signed, Effective, Cancelled, Expired) | số tiền góp (Amount) và tỷ lệ vốn (CapitalShare) — hợp đồng hợp tác lô
AgreementParty Bên hợp đồng | bộ (Agreement, Party, tư cách ký) duy nhất; bộ (Agreement, thứ tự ký) duy nhất | tư cách ký (SignatoryRole); trách nhiệm (LiabilityRole); quyền lợi (ShareTerms); mã giao dịch ký số (SigningRef) | thời điểm ký (SignedAt) | trạng thái ký (SignatureStatus: Pending, Signed, Declined) | thứ tự ký (SignOrder)
CostPlan Kế hoạch chi phí (Chi phí chuẩn) | bộ (CommercialBatch, số phiên bản VersionNo) duy nhất | căn cứ (Basis); ghi chú (Note); lý do sửa (RevisionReason) | ngày nộp (SubmittedAt); ngày duyệt (ApprovedAt); ngày khoá (LockedAt) | trạng thái (Status: Draft, Submitted, Approved, Locked, Superseded) | dự phòng hao hụt (MortalityReserve); sản lượng đã khoá (LockedQuantity). Dẫn xuất: tổng Chi phí chuẩn (TotalCost), Chi phí chuẩn mỗi con (CostPerUnit), tổng chi phí thực tế (ActualTotal)
CostItem Khoản chi phí | mã | hạng mục (Category: cua đầu vào, thức ăn, điện nước, nhân công, vận chuyển, kiểm phẩm, khấu hao, dự phòng hao hụt, khác); mô tả (Description); căn cứ (CostBasis); bên chịu chi phí (ResponsibleParty) | ngày phát sinh (IncurredOn) | — | số lượng (Quantity); đơn giá (UnitPrice); số tiền kế hoạch (PlannedAmount); số tiền thực tế (ActualAmount, kèm chứng từ)
RemunerationTier Bậc thù lao (lô P) | bộ (CommercialBatch, thứ tự bậc TierNo) duy nhất | — | — | — | tỷ lệ sống từ (SurvivalFromPct); tỷ lệ sống đến (SurvivalToPct); tỷ lệ thù lao (RemunerationPct)
ProductSpecification Quy cách hàng (SKU) | mã quy cách (SkuCode, duy nhất) | tên quy cách (Name); loài (Species); loại hàng (ProductType); size (SizeBand: M, L, XL, Outside); hạng (QualityGrade: Special, Grade1, Grade2); tình trạng (ConditionClass: Live) | — | trạng thái (SpecStatus: Active, Retired) | —
Offer Chào giá | bộ (CommercialBatch, ProductSpecification) duy nhất | — | hiệu lực từ (ValidFrom); hiệu lực đến (ValidTo) | trạng thái (Status: Draft, Locked) | giá mỗi kg (PricePerKg); khối lượng quy đổi mỗi con (UnitWeightG); số lượng chào (OfferedQuantity)
PriceObservation Dữ liệu giá | mã | nguồn (Source: FarmInterview, Press, Simulated); dịp (Occasion: thường, lễ, Tết); loại cua (CrabCategory); size và hạng (nếu nguồn có ghi) | ngày giá (ObservedOn) | — | giá mỗi kg (PricePerKg)
PriceSuggestion Gợi ý giá | mã | quy cách (ProductSpecification); cảnh báo (Warning) | thời điểm gợi ý (SuggestedAt); kỳ bán dự kiến (SalePeriod) | — | giá thấp (LowPerKg); giá cao (HighPerKg); sai số MAPE (MapePct)
C. Vốn và tiền
CapitalContribution Khoản góp vốn (lô P) | mã khoản góp | — | thời điểm giữ chỗ (ReservedAt); hết hạn giữ chỗ (HoldExpiresAt); thời điểm thanh toán (PaidAt); thời điểm xác nhận (ConfirmedAt) | trạng thái (Status: Reserved, Paid, Confirmed, Cancelled, Expired, Refunded) | số tiền góp (Amount); tỷ lệ đã chọn (PledgedPct). Dẫn xuất: tỷ lệ vốn (CapitalShare)
BatchAccount Tài khoản của Lô | số tài khoản (AccountNo, duy nhất) | tên tài khoản (AccountName); tổ chức trung gian (Provider) | ngày mở (OpenedAt); ngày đóng (ClosedAt) | trạng thái (Status: Active, Closed) | Dẫn xuất: số dư (Balance, theo đối soát); đã góp (ContributedTotal); đã giải ngân (DisbursedTotal); còn giữ (HeldBalance)
PaymentRequest Yêu cầu thanh toán | nội dung chuyển khoản (TransferRef, duy nhất) | mục đích (Purpose: Contribution, Deposit, Balance, InvoicedSale, FinalOrder); mã QR (QrPayload) | thời điểm tạo (CreatedAt); hạn thanh toán (ExpiresAt) | trạng thái (Status: Pending, Paid, Expired, Cancelled) | số tiền (Amount)
PaymentTransaction Giao dịch tiền | mã giao dịch (TransactionRef, duy nhất) | chiều (Direction: In, Out); mục đích (Purpose: Contribution, Deposit, Balance, Sale, Refund, Disbursement, Payout, Fee, Commission, SupplierPayment); nội dung (Description); tài khoản đối ứng (CounterpartyAccount) | thời điểm giao dịch (TransactedAt); thời điểm nhận thông báo (ReceivedAt) | trạng thái đối soát (ReconciliationStatus: Matched, Unmatched, Resolved) | số tiền (Amount)
PaymentApplication Phân bổ tiền | mã phân bổ (ApplicationNo) | loại đối tượng (TargetType: CapitalContribution, SalesOrder, Invoice, PaymentInstruction, Claim); mã đối tượng (TargetRef) | thời điểm phân bổ (AppliedAt) | trạng thái (Status: Applied, Reversed) | số tiền phân bổ (AppliedAmount)
PaymentInstruction Lệnh chi | mã lệnh | loại (Type: CapitalRefund, DepositRefund, BalanceRefund, Disbursement, PlatformFee, Commission, Remuneration, InvestorPayout, SupplierPayout); người nhận (Payee) | thời điểm phát (IssuedAt); thời điểm hoàn tất (CompletedAt) | trạng thái (Status: Created, Sent, Succeeded, Failed) | số tiền (Amount); số lần gửi (AttemptCount)
DisbursementMilestone Mốc giải ngân (lô P) | bộ (CommercialBatch, thứ tự mốc MilestoneNo) duy nhất | điều kiện mốc (Condition: ReceiptComplete, MidCycle, Settlement) | thời điểm đủ điều kiện (ReadyAt); thời điểm duyệt (ApprovedAt); thời điểm giải ngân (PaidAt) | trạng thái (Status: Pending, Ready, Approved, Paid, Withheld) | tỷ lệ của mốc (SharePct); số tiền mốc (Amount)
D. Nguồn hàng và tồn
ProcurementOrder Đơn mua nguồn | số đơn mua (ProcurementNo, duy nhất) | quy cách thoả thuận (AgreedSpecs); đơn vị giá (PriceUnit: PerUnit, PerKg); ghi chú (Note) | ngày đặt (OrderDate); ngày giao dự kiến (ExpectedDate) | trạng thái (Status: Draft, Ordered, PartiallyReceived, Received, Cancelled) | số lượng đặt (OrderedQuantity); đơn giá (UnitPrice)
SupplyLot Lô nguồn | mã lô nguồn (SupplyLotCode, duy nhất) | vùng xuất xứ (OriginArea); loài khai báo (DeclaredSpecies) | ngày thu (HarvestDate) | trạng thái truy xuất (TraceStatus: Declared, Received, Verified, Rejected) | số con khai báo (DeclaredCount); khối lượng khai báo (DeclaredWeightKg)
GoodsReceipt Phiếu nhận hàng | số phiếu nhận (ReceiptNo, duy nhất) | tình trạng (ConditionStatus); người nhận (ReceivedBy); ghi chú (Note) | thời điểm nhận (ReceivedAt) | trạng thái (Status: Draft, Confirmed) | số con nhận (ReceivedCount); khối lượng nhận (ReceivedWeightKg); số con chết khi nhận (InitialMortality); số con không đạt (RejectedCount)
CrabUnit Con cua | mã cua nội bộ (CrabTag, duy nhất) | loài xác nhận (SpeciesConfirmed); giới tính và độ trưởng thành (SexMaturity); tình trạng hiện tại (CurrentCondition: Healthy, Weak, Dead); thay cho (ReplacesUnit — con thả bù) | thời điểm nhận (ReceivedAt); thời điểm chết (DiedAt) | trạng thái tồn (StockState: Received, InHolding, Graded, Allocated, Shipped, Sold, Dead, Destroyed) | khối lượng nhận (ReceivedWeightG)
StorageLocation Vị trí lưu giữ | mã vị trí (LocationCode, duy nhất); với hộp: bộ (PartySite, mã hàng RowCode, số hộp BoxNo) duy nhất | loại vị trí (LocationType: Box, Tank, QCArea, Warehouse); quy tắc bảo quản (HandlingRules) | ngày đăng ký (RegisteredAt) | trạng thái (OperatingStatus: Available, Occupied, Maintenance, Inactive) | sức chứa (Capacity)
InventoryEvent Sự kiện tồn | mã sự kiện | loại sự kiện (EventType: Receive, Assign, Move, FeedingException, Inspection, Mortality, Molting, Downgrade, Dispatch, Destroy); lý do (EventReason); nguồn (Source: App, Api); người thực hiện (PerformedBy); nguyên nhân hao hụt (LossCause); bên chịu rủi ro (RiskOwner) | thời điểm xảy ra (OccurredAt); thời điểm ghi (RecordedAt) | — (sự kiện không đổi trạng thái) | số lượng (QuantityCount); khối lượng (WeightKg); lượng thức ăn (FeedGrams)
E. Kiểm phẩm GradeAI
GradingStandard Chuẩn phân hạng | bộ (mã chuẩn StandardCode, phiên bản StandardVersion) duy nhất | cơ quan ban hành (IssuingBody); phạm vi (Scope); đường dẫn (ReferenceUrl) | hiệu lực từ (ValidFrom) | — | —
GradeRuleSet Bộ quy tắc phân hạng | bộ (mã bộ RuleSetCode, phiên bản RuleSetVersion) duy nhất | phạm vi loài (SpeciesScope); người duyệt (ApprovedBy); nhãn nội bộ (InternalLabel) | ngày hiệu lực (EffectiveFrom) | trạng thái (RuleStatus: Draft, Approved, Retired) | —
GradeRule Quy tắc phân hạng | mã | loại quy tắc (RuleType: Size, PhysicalFactor, Sensory, Exclusion); chỉ số (Metric); loại cua (CrabCategory — quy tắc size); nhãn kết quả (ResultLabel: M, L, XL, Outside, Special, Grade1, BelowThreshold); cách xử lý giá trị đúng ngưỡng (BoundaryPolicy) | — | — | cận dưới (LowerBound); cận trên (UpperBound); đơn vị (Unit: g, g/cm³)
MeasurementSession Lượt đo | số lượt đo (SessionNo, duy nhất) | dịp đo (Purpose: Intake, Harvest, Dispatch, Dispute); trạm (Station); quy trình đo (MeasurementProtocol); người đo (MeasuredBy); thiết bị (Device — trạm đo); mã bản tin (MessageId, duy nhất nếu có); ảnh đèn trắng (WhiteImageRef); ảnh soi đỏ (RedImageRef) | thời điểm chụp (CapturedAt) | trạng thái hiệu chuẩn (CalibrationStatus: Valid, Expired); trạng thái lượt đo (MeasurementStatus: Open, Completed, Invalid) | —
MeasurementValue Số đo | bộ (MeasurementSession, loại chỉ số MetricType) duy nhất | loại chỉ số (MetricType: WEIGHT_G — khối lượng, CARAPACE_LENGTH_CM — chiều dài mai, CARAPACE_WIDTH_CM — chiều rộng mai, CARAPACE_AREA_CM2 — diện tích mai, EDGE_BAND_MM — dải xuyên sáng viền mai); phương pháp (MeasurementMethod: Station, AI, Caliper, ManualScale) | — | trạng thái đối chứng (ValidationStatus: Pending, Validated, Rejected) | giá trị (NumericValue); đơn vị (Unit); độ tin cậy (Confidence)
AIInference AI suy luận | mã suy luận (InferenceNo) | phiên bản mô hình (ModelVersion); chất lượng ảnh (InputQualityStatus: Ok, Blurry, Occluded, NoLandmark); điểm mốc (LandmarkResult); lý do lỗi (FailureReason) | thời điểm suy luận (InferredAt) | — | CL ước tính (EstimatedLengthCm); CW ước tính (EstimatedWidthCm); diện tích mai ước tính (EstimatedAreaCm2); dải xuyên sáng ước tính (EdgeBandMm); độ tin cậy (Confidence)
QCInspection Kiểm phẩm QC | số phiếu kiểm (InspectionNo) | dịp kiểm (Purpose: Intake, Dispatch, Dispute); loài (SpeciesCheck); giới tính và độ trưởng thành (SexMaturity); tình trạng sức khoẻ (HealthStatus); kết quả cảm quan (AppearanceResult); tình trạng an toàn thực phẩm (FoodSafetyStatus: Pass, Suspect, Fail); người kiểm (Inspector) | thời điểm kiểm (InspectedAt) | kết luận (InspectionOutcome: Pass, Hold, Fail) | —
GradeDecision Quyết định phân hạng | mã quyết định (DecisionNo); bộ (CrabUnit, phiên bản DecisionVersion) duy nhất | size (SizeResult: M, L, XL, Outside); mức C (FactorBand: Special, Grade1, BelowThreshold); hạng cuối (FinalGrade); tình trạng sống (LiveCondition); tình trạng xử lý (Disposition: Sellable, Substandard, Rejected); lý do (Reason); người duyệt (ApprovedBy) | thời điểm quyết định (DecidedAt); thời điểm duyệt (ApprovedAt) | trạng thái (DecisionStatus: Draft, Hold, Approved, Rejected, Superseded) | Dẫn xuất: chỉ số C (PhysicalFactorC, g/cm³)
F. Lưu nuôi RAS và bằng chứng
HoldingOperation Đợt lưu nuôi | mã đợt (OperationCode, duy nhất) | cách lưu giữ (HoldingMethod: Fattening, ShortHolding); người phụ trách (ResponsibleOperator) | ngày thả (StockedAt); ngày kết thúc dự kiến (ExpectedEndAt); ngày kết thúc thực tế (ActualEndAt) | trạng thái (Status: Planned, Active, Ended) | —
BoxAssignment Xếp hộp | bộ (CrabUnit, StorageLocation, thời điểm xếp) duy nhất; mỗi con và mỗi hộp tối đa một xếp hộp đang hiệu lực | lý do (AssignmentReason: Stocking, Restocking, Relocation); người thực hiện (PerformedBy) | thời điểm xếp (AssignedAt); thời điểm rời (ReleasedAt) | trạng thái (AssignmentStatus: Active, Released) | —
CareLog Nhật ký chăm sóc | bộ (HoldingOperation, ngày LogDate) duy nhất | quan sát sức khoẻ (HealthObservation); ghi chú sự cố (IncidentNote); nguồn (Source) | ngày (LogDate) | — | tổng lượng thức ăn (TotalFeedKg)
Device Thiết bị | mã thiết bị (DeviceCode, duy nhất) | loại thiết bị (DeviceType: Camera, RailCamera, WaterSensor, Station); phạm vi (Scope: Box, Rack, HoldingOperation, QCStation — một hộp, một dàn, một đợt lưu nuôi hoặc một trạm kiểm phẩm); nguồn (Source: Real, Simulator) | ngày gắn (InstalledAt); lần gửi cuối (LastSeenAt); ngày hiệu chuẩn gần nhất (LastCalibratedAt) | trạng thái (Status: Active, Offline, Removed) | kỳ hiệu chuẩn (CalibrationPeriodDays)
DeviceImage Ảnh thiết bị | mã bản tin (MessageId, duy nhất) | tệp ảnh (ImageRef); mã hộp (BoxLocationRef); có cua (CrabDetected) | thời điểm chụp (CapturedAt); thời điểm nhận (ReceivedAt) | — | độ tin cậy nhận diện (DetectionConfidence)
WaterReading Chỉ số nước | mã bản tin (MessageId, duy nhất) | chất lượng dữ liệu (QualityFlag: Ok, Uncalibrated, Suspect) | thời điểm đo (MeasuredAt); thời điểm nhận (ReceivedAt) | — | nhiệt độ (TemperatureC); độ mặn (SalinityPpt); pH (Ph)
EvidenceAsset Bằng chứng | mã bằng chứng (EvidenceCode) | loại tệp (MediaType: Photo, ScalePhoto, Document, SiteVisitReport); nguồn (Source: AppCapture, Scale, Upload, QCVisit); người chụp (CapturedBy); mã băm SHA-256 (Sha256, không đặt duy nhất vì ảnh trùng vẫn lưu và bị gắn cờ); mã băm cảm nhận (PerceptualHash); số hộp hoặc mã cua nhìn thấy (VisibleRef); có cua (CrabDetected); tham chiếu tệp (StorageReference) | giờ máy chủ (ServerTime); giờ trên máy (DeviceTime) | trạng thái xác thực (AuthenticityStatus: Pending, Accepted, Flagged, Rejected) | vĩ độ, kinh độ; điểm rủi ro (RiskScore); độ tin cậy nhận diện (DetectionConfidence)
CaptureRequest Yêu cầu chụp | mã ngẫu nhiên (ChallengeCode) | lý do yêu cầu (Reason: Alert, ReviewerRequest) | thời điểm phát (IssuedAt); hạn trả lời (DueAt); thời điểm trả lời (AnsweredAt) | trạng thái (Status: Open, Answered, Expired) | —
EvidenceReview Thẩm định bằng chứng | mã | giải trình (Explanation); quyết định (Decision: Accept, KeepFlag); lý do (Reason) | thời điểm gắn cờ (FlaggedAt); thời điểm giải trình (ExplainedAt); thời điểm quyết định (DecidedAt) | trạng thái (Status: AwaitingExplanation, UnderReview, Closed) | —
Alert Cảnh báo | mã | loại (Type: NoCrabDetected, DeviceOffline, HighMortality, MassMortality, MissingCareLog, CaptureOverdue, EvidenceFlagged); mức độ (Severity: Info, Warning, Critical); nội dung (Message); cách xử lý (Resolution) | thời điểm phát (RaisedAt); thời điểm xác nhận (AcknowledgedAt); thời điểm xử lý (ResolvedAt) | trạng thái (Status: Open, Acknowledged, Resolved) | —
G. Bán và giao hàng
SalesOrder Đơn hàng | mã đơn; mã QR đơn (OrderQr, duy nhất, phát khi lập chuyến giao) | loại đơn (OrderType: BulkPreOrder, InvoicedSale, FinalOrder); lý do bán (SaleReason: LowGrade, ForfeitResale — đơn có hoá đơn); tên người mua (BuyerName — khi người mua chưa là đối tác); điều khoản giá (PricingTerms) | thời điểm đặt (PlacedAt); thời điểm cọc (DepositPaidAt); hạn trả phần còn lại (BalanceDueAt); hạn đổi trả (ReturnDeadline); thời điểm hoàn tất (CompletedAt) | trạng thái (Status). BulkPreOrder: PendingPayment, DepositPaid, Confirmed, Delivering, Delivered, Completed, Cancelled, Forfeited, Refunded, Returned. InvoicedSale, FinalOrder: PendingPayment, Completed | giá trị ước tính (EstimatedValue); tiền cọc (DepositAmount). Dẫn xuất: số con quy đổi, tiền hàng (GoodsAmount), phần còn lại (BalanceAmount)
SalesOrderLine Dòng đơn | bộ (SalesOrder, số dòng LineNo) duy nhất | hình thức đặt (OrderUnit: Count, Kg); hạng tối thiểu (MinimumGrade) | — | trạng thái dòng (LineStatus: Open, Allocated, Shipped, Accepted, Cancelled) | số con đặt (OrderedCount); kg đặt (OrderedWeightKg); giá mỗi kg (UnitPricePerKg); kg nghiệm thu (AcceptedWeightKg); thành tiền (Amount). Dẫn xuất: số con quy đổi, kg ước tính
DeliveryTranche Đợt giao | bộ (SalesOrder, thứ tự đợt TrancheNo) duy nhất | ghi chú giao (DeliveryNote) | ngày đến hạn (DueDate); thời điểm giao xong (DeliveredAt) | trạng thái đợt (TrancheStatus: Planned, Allocated, Shipped, Accepted, Cancelled) | số lượng đợt (TrancheQuantity — số con hoặc kg theo hình thức đặt của dòng đơn)
InventoryAllocation Phân bổ hàng | mã phân bổ (AllocationNo); mỗi con cua tối đa một phân bổ còn hiệu lực | nguồn phân bổ (AllocationSource: Exact, Upgrade); lý do thay (SubstitutionReason) | thời điểm phân bổ (AllocatedAt); thời điểm nhả (ReleasedAt) | trạng thái (AllocationStatus: Allocated, Released, Shipped) | —
Shipment Chuyến giao | số chuyến (ShipmentNo, duy nhất); mỗi đợt giao tối đa một chuyến giao | điều kiện vận chuyển (TransportCondition); điều khoản giao (CarrierTerms) | lịch giao (ScheduledAt); thời điểm xuất (DispatchedAt); thời điểm giao (DeliveredAt) | trạng thái (ShipmentStatus: Planned, Dispatched, Delivered, Cancelled) | —
ShipmentLine Dòng giao | bộ (Shipment, SalesOrderLine) duy nhất | — | — | — | số con xuất (ShippedCount); kg xuất (ShippedWeightKg, cân lần 1); số con nhận (ReceivedCount); kg nhận (ReceivedWeightKg, cân lần 2). Dẫn xuất: hao hụt vận chuyển (TransportLossKg)
DeliveryAcceptance Biên bản nghiệm thu | số biên bản (AcceptanceNo, duy nhất) | lý do chênh lệch (DiscrepancyReason); ghi chú kiểm hàng (InspectionNote) | thời điểm nghiệm thu (AcceptedAt) | trạng thái (AcceptanceStatus: Pending, Accepted, PartiallyAccepted, Rejected) | số con chấp nhận (AcceptedCount); kg chấp nhận (AcceptedWeightKg); số con bị từ chối (RejectedCount)
Invoice Hoá đơn | số hoá đơn (InvoiceNo, duy nhất) | loại hoá đơn (InvoiceType: Sale, Commission, Adjustment); bên bán pháp lý (SellerOfRecord); tên người mua (BuyerName); mã số thuế người mua (BuyerTaxCode); xử lý thuế (TaxTreatment); mô tả hàng (Description) | ngày lập (IssuedOn) | trạng thái (Status: Issued, Cancelled) | thành tiền (Amount)
Claim Khiếu nại | mã khiếu nại (ClaimNo) | loại (ClaimType: Return, Complaint); loại vấn đề (IssueType: Dead, Weak, WrongSize, WrongWeight, Late, FoodSafety); nội dung (Content); phản hồi của người nuôi (OperatorResponse); quyết định của Admin (AdminDecision); cách xử lý (Resolution). Ảnh bằng chứng là các bằng chứng gắn với khiếu nại | thời điểm gửi (OpenedAt); hạn phản hồi (ResponseDueAt, 48 giờ); thời điểm giải quyết (ResolvedAt) | trạng thái (Status: Open, OperatorResponded, Accepted, Rejected, Escalated, Resolved) | số con bị ảnh hưởng (AffectedQuantity); kg bị ảnh hưởng (AffectedKg); tiền điều chỉnh (AdjustmentAmount)
OrderRating Đánh giá đơn hàng | bộ (SalesOrder) duy nhất | nhận xét (Comment) | thời điểm đánh giá (RatedAt) | — | số sao (Stars: 1–5)
H. Quyết toán và nền tảng
BatchSettlement Quyết toán Lô | bộ (CommercialBatch, phiên bản SettlementVersion) duy nhất; mỗi Lô một phiên bản được duyệt | chế độ lô (BatchMode); cơ sở quyết toán (SettlementBasis); ghi chú duyệt (ApprovalNote) | thời điểm tính (ComputedAt); thời điểm công bố (PublishedAt); hạn phản hồi (FeedbackDeadline); thời điểm duyệt (ApprovedAt) | trạng thái (Status: Draft, Published, Approved, Paying, Closed, Superseded) | doanh thu thực thu (Revenue); tỷ lệ phí áp dụng (AppliedFeePct); phí nền tảng (PlatformFee); hoa hồng (Commission — lô A); Chi phí chuẩn trừ (StandardCostDeducted); chi phí thực tế (ActualCost); chi phí trừ (CostDeducted); Revenue Pool (RevenuePool — lô P); kết quả thương vụ (TradingResult — lô T); tỷ lệ sống (SurvivalRatePct); tỷ lệ thù lao áp dụng; thù lao người nuôi (Remuneration); số con nhận (ReceivedCount); số con chết trong vụ (DeathCount)
RevenueLine Dòng doanh thu | mã | loại (LineType: DeliveredOrder, InvoicedSale, ForfeitedDeposit, FinalOrder) | ngày ghi nhận (RecognizedOn) | — | số tiền (Amount)
SettlementLine Dòng quyết toán | bộ (BatchSettlement, Party, vai trò nhận) duy nhất | vai trò nhận (RecipientRole: Investor, Operator, Supplier, Platform) | — | trạng thái chi (PaymentStatus: Pending, Paid) | vốn góp (Capital); tỷ lệ vốn (CapitalShare); hoàn vốn (CapitalReturn); phần chia hoặc phần lỗ (ProfitLossShare); phí dịch vụ (ServiceFee); khoản chi trả ròng (NetPayout)
SettlementFeedback Phản hồi quyết toán | mã | nội dung (Content); trả lời (Answer) | thời điểm gửi (SubmittedAt); thời điểm trả lời (AnsweredAt) | trạng thái (Status: Open, Answered, Closed) | —
CollectiveDecision Quyết định tập thể (tiềm năng) | mã | nội dung (Subject); kết quả (Outcome) | thời điểm mở (OpenedAt); hạn biểu quyết (Deadline) | trạng thái (Status: Open, Passed, Rejected) | Dẫn xuất: tỷ lệ đồng ý (ApprovalPct)
Vote Phiếu biểu quyết (tiềm năng) | bộ (CollectiveDecision, Party nhà đầu tư) duy nhất | lựa chọn (Choice: Agree, Disagree) | thời điểm biểu quyết (VotedAt) | — | tỷ lệ vốn tính phiếu (WeightPct)
PlatformParameter Tham số nền tảng | bộ (tên tham số Key, ngày hiệu lực EffectiveFrom) duy nhất | tên tham số (Key: tỷ lệ phí nền tảng, mức góp tối thiểu, thời gian giữ chỗ, thời gian giữ đơn, tỷ lệ cọc, số lượng đặt tối thiểu, tỷ lệ đặt trước tối thiểu, hạn đổi trả, hạn trả phần còn lại, hạn phản hồi quyết toán, ngưỡng rủi ro, thời gian mất kết nối, ngưỡng chết hàng loạt, ngưỡng tin cậy AI, kỳ hiệu chuẩn thiết bị, ngưỡng dải xuyên sáng); mô tả (Description) | ngày hiệu lực (EffectiveFrom) | — | giá trị (Value)
AuditLogEntry Nhật ký kiểm toán | số thứ tự (Seq); mã băm (Hash, duy nhất); mã băm dòng trước (PrevHash) | hành động (Action); đối tượng (EntityRef); người thực hiện (ActorRef) | thời điểm (OccurredAt) | — | —
7. Thay đổi đã đưa vào Phiếu v1.7
Phiếu v1.7 (09/11/2026) đã ghi các điểm dưới đây (mục 3.2 a–h và mục 4); bản này là danh mục quy tắc tương ứng. Các điểm của bản 1.3 và 1.4 đã vào phiếu v1.6 (06/11/2026).
Nhân viên kiểm phẩm là pool của nền tảng, phân ngẫu nhiên theo buổi, QC thứ hai cho ca giữ lại, thống kê uy tín (BR-017).
Đợt giao: đơn lớn chia đợt có số lượng và ngày đến hạn, mỗi đợt một chuyến, nghiệm thu và hoá đơn theo đợt, cọc trên cả đơn (BR-234, BR-164).
Giải ngân theo mốc có kiểm chứng: biên bản thăm trại của Nhân viên kiểm phẩm ở mốc giữa vụ (BR-233); nhà đầu tư thấy đã góp, đã giải ngân, còn giữ (BR-232).
Trạm đo GradeAI làm thật: camera gắn nóc, cân load cell, đèn trắng và hai đèn đỏ, nút bấm, công tắc cửa; chu trình một lần đo; hiệu chuẩn và từ chối đo (BR-223, BR-224, BR-225).
Số đo theo Huang và cộng sự (2026): chiều dài, chiều rộng, diện tích mai và dải xuyên sáng viền mai; chuẩn T/SCFA 0014-2024 bản sửa đổi 08/2026, hạng theo từng con (BR-226, BR-227, BR-038, BR-151).
Camera chạy dàn hai đầu dò (mẫu thử hoặc giả lập) và cụm cảm biến nước làm thật; thiết bị thật và giả lập cùng chuẩn API; cảnh báo mất kết nối (BR-228, BR-229, BR-230, BR-231).
Công thức quyết toán, ba chế độ lô và các câu hỏi nghiên cứu không đổi so với bản 1.4.
8. Điểm còn mở
Cần hỏi thầy:
Phiếu v1.7 mở rộng sang phần cứng IoT (trạm đo, cụm cảm biến nước, camera chạy dàn): có cần duyệt lại như một bản baseline mới không; Nhân viên kiểm phẩm thuộc nền tảng hay bên thứ ba.
Pool có trừ thêm thuế không (bản 1.4 cho chọn Chi phí chuẩn hoặc chi phí thực tế, chưa trừ thuế); duyệt hai cấp khi chi tiền; QA độc lập.
Bảng hạng đầy đủ (Cấp 2 đang tạm); các loại cua khác có ngưỡng C riêng không; tỷ lệ phí nền tảng và tỷ lệ hoa hồng lô A cụ thể; ngưỡng tin cậy của AI đo mai; ngưỡng dải xuyên sáng quy ra mm; mục tiêu sai số của trạm đo (đề xuất: sai số tương đối ≤ 2%, ≥ 90% con cùng mức C, cân ≤ 0,5 g).
Phần mở rộng của bảng BA (giới thiệu đối tác, chấm điểm đối tác, dự báo nhu cầu, sự cố chất lượng và thu hồi) có thuộc đồ án không.
Cần nhóm chốt (đã ghi trên sơ đồ dưới dạng đề xuất):
Phí nền tảng làm tròn thế nào (BR-188); đề xuất làm tròn xuống tới đồng.
Tỷ lệ sống có thể âm khi cua thả bù cũng chết; đề xuất không xuống dưới 0%.
Doanh thu của đơn sau khi khiếu nại được hoàn một phần; đề xuất tiền hàng − các khoản hoàn đã chấp nhận.
Mốc đã duyệt nhưng tiền chưa ra khi thanh lý sớm; cách tính Chi phí chuẩn đã phát sinh khi thanh lý (BR-210); thủ tục biểu quyết (BR-211).
Các quy tắc ĐX (9 quy tắc, bảng dưới): giữ, sửa hoặc bỏ.
8.1. Các quy tắc đề xuất (ĐX) cần nhóm duyệt
Mã | Workflow | Quy tắc đề xuất | Nhóm duyệt
BR-033 | WF-02 Thiết lập Lô và thẩm định | Khi tổng Chi phí chuẩn không chia hết cho sản lượng kế hoạch, Chi phí chuẩn mỗi con làm tròn lên tới đồng; Chi phí chuẩn đã khoá của Lô bằng Chi phí chuẩn mỗi con × sản lượng kế hoạch, chênh dưới 1 đồng mỗi con so với tổng các khoản. | 
BR-118 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Thiết bị không gửi bản tin quá thời gian mất kết nối (Admin cấu hình) thì hệ thống phát cảnh báo cho người nuôi; nhiều thiết bị của Lô cùng mất kết nối (ví dụ cúp điện) thì phát cảnh báo khẩn. | 
BR-122 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Chết hàng loạt (ví dụ cúp điện làm chết nhiều cua cùng lúc): khi số cua chết vượt số con còn thả bù được từ dự phòng hao hụt, hoặc vượt ngưỡng chết hàng loạt (Admin cấu hình, ví dụ 30% số hộp trong 24 giờ), hệ thống phát cảnh báo khẩn cho người nuôi, Admin và các nhà đầu tư của Lô. | 
BR-123 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Sau sự cố chết hàng loạt, các nhà đầu tư quyết định tập thể (BR-211) nuôi tiếp với số cua còn lại hay thanh lý sớm (BR-210). Thiệt hại chia theo quy tắc quyết toán: nhà đầu tư chịu phần Pool âm theo tỷ lệ vốn, tối đa bằng vốn góp (BR-196); người nuôi không có thù lao. Đây là cách “tính thiệt hại rồi chia rủi ro theo tỉ lệ” mà thầy nêu. | 
BR-124 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Khi duyệt Lô, người nuôi cam kết có nguồn điện dự phòng và thời gian phản hồi cảnh báo khẩn (ví dụ 30 phút); hai cam kết này ghi vào hợp đồng. | 
BR-125 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Sau sự cố, Admin xác định người nuôi có lỗi hay không dựa trên nhật ký hệ thống (lúc thiết bị mất kết nối, lúc phát và lúc xác nhận cảnh báo khẩn, nguồn điện dự phòng đã khai) và giải trình của người nuôi; kết luận được ghi vào nhật ký kiểm toán. | 
BR-126 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Không có lỗi (thiên tai, máy phát hỏng dù đã bảo trì, người nuôi đã phản hồi đúng hạn) thì thiệt hại là rủi ro đầu tư, chia theo quy tắc quyết toán (BR-196). Có lỗi (không có điện dự phòng như đã cam kết, hoặc bỏ qua cảnh báo khẩn) thì Chi phí chuẩn của các hộp chết vì lỗi đó không được tính vào Chi phí chuẩn trừ, các mốc chưa giải ngân của các hộp đó bị giữ lại, và phần đã giải ngân vượt số được tính thì người nuôi hoàn lại theo hợp đồng. | 
BR-141 | WF-05 Nguồn hàng, kiểm phẩm đầu vào, lưu nuôi và bằng chứng | Mỗi kết luận của Người thẩm định về một ảnh bằng chứng (chấp nhận, hoặc giữ cờ vì ảnh đáng ngờ thật) đều được lưu vào nhật ký kiểm toán. Kết luận giữ cờ thì hệ thống báo cho các nhà đầu tư của Lô biết. | 
BR-160 | WF-06 Phân hạng, giao hàng và sau bán | Sau khi phân hạng được duyệt, hệ thống phân bổ hàng (InventoryAllocation) từng con cua cho các dòng đơn đặt trước đúng quy cách, ưu tiên đơn cọc trước; mỗi con có tối đa một phân bổ còn hiệu lực. Thiếu cua đúng quy cách thì giao cua cùng size, hạng cao hơn, với giá của dòng đơn; không còn thì hoàn phần cọc của phần thiếu. Đổi cua đã phân bổ (cua chết, đổi hạng) thì nhả phân bổ cũ và phân bổ lại, kèm lý do. | 
9. Thay đổi so với bản 1.4
Bản 1.5 đưa góp ý hội đồng Review 2 (09/11/2026) và mục 3.2 h) của phiếu v1.7 vào bản 1.4: pool Nhân viên kiểm phẩm phân ngẫu nhiên; đợt giao cho đơn lớn; biên bản thăm trại ở mốc giữa vụ; màn hình đã góp, đã giải ngân, còn giữ; trạm đo GradeAI với camera gắn nóc, cân load cell, đèn trắng và hai đèn đỏ; camera chạy dàn hai đầu dò; cụm cảm biến nước; cùng chuẩn API cho thiết bị thật và giả lập; chiều rộng, diện tích mai và dải xuyên sáng viền mai; tiêu chuẩn bản sửa đổi 08/2026. Giữ nguyên ba chế độ lô, công thức quyết toán và các câu hỏi nghiên cứu. Mã quy tắc cũ giữ nguyên; 9 quy tắc sửa, 12 quy tắc mới nhận mã từ BR-223; thêm thực thể đợt giao (DeliveryTranche).
9.1. Các quy tắc đã sửa, thêm hoặc bỏ
Quy tắc không có trong bảng này giữ nguyên nội dung; mã của chúng đổi theo thứ tự mới (bảng 9.2).
Mã bản 1.5 | Mã bản 1.4 | Sửa gì, theo góp ý nào
BR-017 | BR-017 | Góp ý hội đồng Review 2 (QC có thể thiên vị): pool kiểm phẩm phân ngẫu nhiên, QC thứ hai cho ca giữ lại, thống kê uy tín
BR-038 | BR-038 | Phiếu v1.7, mục 4: bản sửa đổi 08/2026 của tiêu chuẩn; hạng theo từng con; cua gạch và gạch dầu chỉ xếp size và cảm quan; dải xuyên sáng là điều kiện cảm quan
BR-114 | BR-114 | Phiếu v1.7, mục 3.2 h): camera hộp hoặc camera chạy dàn; ảnh kèm mã hộp; thiết bị thật thay giả lập
BR-116 | BR-116 | Phiếu v1.7, mục 3.2 h): bốn loại thiết bị, phạm vi, hiệu chuẩn
BR-129 | BR-129 | Góp ý hội đồng Review 2 (giải ngân theo mốc): biên bản thăm trại là bằng chứng; ảnh thiết bị thật cũng không phải bằng chứng
BR-150 | BR-150 | Phiếu v1.7, mục 3.2 h): đo tại trạm đo
BR-151 | BR-151 | Phiếu v1.7, mục 3.2 h): khối lượng và ảnh từ trạm đo; thêm chiều rộng, diện tích mai và dải xuyên sáng viền mai
BR-152 | BR-152 | Góp ý hội đồng Review 2: phân bổ theo đợt giao
BR-164 | BR-164 | Góp ý hội đồng Review 2 (đơn 3 tấn không giao một lần): đợt giao
BR-223 | mới | Mới: Phiếu v1.7, mục 3.2 h) (trạm đo GradeAI theo bố trí của Huang và cộng sự, 2026, thay điện thoại bằng camera gắn nóc)
BR-224 | mới | Mới: Phiếu v1.7, mục 3.2 h) (chu trình một lần đo)
BR-225 | mới | Mới: Phiếu v1.7, mục 3.2 d) và h) (hiệu chuẩn, từ chối đo)
BR-226 | mới | Mới: Phiếu v1.7, mục 3.2 b) và h) (các số đo theo Huang và cộng sự, 2026)
BR-227 | mới | Mới: T/SCFA 0014-2024 (chỉ tiêu xuyên sáng ở viền răng cưa của mai) và phiếu v1.7, mục 3.2 h)
BR-228 | mới | Mới: Phiếu v1.7, mục 3.2 h) (camera chạy dàn hai đầu dò)
BR-229 | mới | Mới: Phiếu v1.7, mục 3.2 h) (cụm cảm biến nước ESP32)
BR-230 | mới | Mới: Phiếu v1.7, mục 3.2 h) (chuẩn chung cho thiết bị)
BR-231 | mới | Mới: Phiếu v1.7, mục 3.2 d) và h)
BR-232 | mới | Mới: góp ý hội đồng Review 2 (nhà đầu tư lo giải ngân một lần)
BR-233 | mới | Mới: góp ý hội đồng Review 2 (giải ngân theo mốc có kiểm chứng)
BR-234 | mới | Mới: góp ý hội đồng Review 2 (đơn lớn giao nhiều đợt)
9.2. Bảng đối chiếu mã bản 1.4 → bản 1.5
Mã 1.4 | Mã 1.5 | Mã 1.4 | Mã 1.5 | Mã 1.4 | Mã 1.5 | Mã 1.4 | Mã 1.5
BR-001 | BR-001 | BR-060 | BR-060 | BR-119 | BR-119 | BR-178 | BR-178
BR-002 | BR-002 | BR-061 | BR-061 | BR-120 | BR-120 | BR-179 | BR-179
BR-003 | BR-003 | BR-062 | BR-062 | BR-121 | BR-121 | BR-180 | BR-180
BR-004 | BR-004 | BR-063 | BR-063 | BR-122 | BR-122 | BR-181 | BR-181
BR-005 | BR-005 | BR-064 | BR-064 | BR-123 | BR-123 | BR-182 | BR-182
BR-006 | BR-006 | BR-065 | BR-065 | BR-124 | BR-124 | BR-183 | BR-183
BR-007 | BR-007 | BR-066 | BR-066 | BR-125 | BR-125 | BR-184 | BR-184
BR-008 | BR-008 | BR-067 | BR-067 | BR-126 | BR-126 | BR-185 | BR-185
BR-009 | BR-009 | BR-068 | BR-068 | BR-127 | BR-127 | BR-186 | BR-186
BR-010 | BR-010 | BR-069 | BR-069 | BR-128 | BR-128 | BR-187 | BR-187
BR-011 | BR-011 | BR-070 | BR-070 | BR-129 | BR-129 | BR-188 | BR-188
BR-012 | BR-012 | BR-071 | BR-071 | BR-130 | BR-130 | BR-189 | BR-189
BR-013 | BR-013 | BR-072 | BR-072 | BR-131 | BR-131 | BR-190 | BR-190
BR-014 | BR-014 | BR-073 | BR-073 | BR-132 | BR-132 | BR-191 | BR-191
BR-015 | BR-015 | BR-074 | BR-074 | BR-133 | BR-133 | BR-192 | BR-192
BR-016 | BR-016 | BR-075 | BR-075 | BR-134 | BR-134 | BR-193 | BR-193
BR-017 | BR-017 | BR-076 | BR-076 | BR-135 | BR-135 | BR-194 | BR-194
BR-018 | BR-018 | BR-077 | BR-077 | BR-136 | BR-136 | BR-195 | BR-195
BR-019 | BR-019 | BR-078 | BR-078 | BR-137 | BR-137 | BR-196 | BR-196
BR-020 | BR-020 | BR-079 | BR-079 | BR-138 | BR-138 | BR-197 | BR-197
BR-021 | BR-021 | BR-080 | BR-080 | BR-139 | BR-139 | BR-198 | BR-198
BR-022 | BR-022 | BR-081 | BR-081 | BR-140 | BR-140 | BR-199 | BR-199
BR-023 | BR-023 | BR-082 | BR-082 | BR-141 | BR-141 | BR-200 | BR-200
BR-024 | BR-024 | BR-083 | BR-083 | BR-142 | BR-142 | BR-201 | BR-201
BR-025 | BR-025 | BR-084 | BR-084 | BR-143 | BR-143 | BR-202 | BR-202
BR-026 | BR-026 | BR-085 | BR-085 | BR-144 | BR-144 | BR-203 | BR-203
BR-027 | BR-027 | BR-086 | BR-086 | BR-145 | BR-145 | BR-204 | BR-204
BR-028 | BR-028 | BR-087 | BR-087 | BR-146 | BR-146 | BR-205 | BR-205
BR-029 | BR-029 | BR-088 | BR-088 | BR-147 | BR-147 | BR-206 | BR-206
BR-030 | BR-030 | BR-089 | BR-089 | BR-148 | BR-148 | BR-207 | BR-207
BR-031 | BR-031 | BR-090 | BR-090 | BR-149 | BR-149 | BR-208 | BR-208
BR-032 | BR-032 | BR-091 | BR-091 | BR-150 | BR-150 | BR-209 | BR-209
BR-033 | BR-033 | BR-092 | BR-092 | BR-151 | BR-151 | BR-210 | BR-210
BR-034 | BR-034 | BR-093 | BR-093 | BR-152 | BR-152 | BR-211 | BR-211
BR-035 | BR-035 | BR-094 | BR-094 | BR-153 | BR-153 | BR-212 | BR-212
BR-036 | BR-036 | BR-095 | BR-095 | BR-154 | BR-154 | BR-213 | BR-213
BR-037 | BR-037 | BR-096 | BR-096 | BR-155 | BR-155 | BR-214 | BR-214
BR-038 | BR-038 | BR-097 | BR-097 | BR-156 | BR-156 | BR-215 | BR-215
BR-039 | BR-039 | BR-098 | BR-098 | BR-157 | BR-157 | BR-216 | BR-216
BR-040 | BR-040 | BR-099 | BR-099 | BR-158 | BR-158 | BR-217 | BR-217
BR-041 | BR-041 | BR-100 | BR-100 | BR-159 | BR-159 | BR-218 | BR-218
BR-042 | BR-042 | BR-101 | BR-101 | BR-160 | BR-160 | BR-219 | BR-219
BR-043 | BR-043 | BR-102 | BR-102 | BR-161 | BR-161 | BR-220 | BR-220
BR-044 | BR-044 | BR-103 | BR-103 | BR-162 | BR-162 | BR-221 | BR-221
BR-045 | BR-045 | BR-104 | BR-104 | BR-163 | BR-163 | BR-222 | BR-222
BR-046 | BR-046 | BR-105 | BR-105 | BR-164 | BR-164 | mới | BR-223
BR-047 | BR-047 | BR-106 | BR-106 | BR-165 | BR-165 | mới | BR-224
BR-048 | BR-048 | BR-107 | BR-107 | BR-166 | BR-166 | mới | BR-225
BR-049 | BR-049 | BR-108 | BR-108 | BR-167 | BR-167 | mới | BR-226
BR-050 | BR-050 | BR-109 | BR-109 | BR-168 | BR-168 | mới | BR-227
BR-051 | BR-051 | BR-110 | BR-110 | BR-169 | BR-169 | mới | BR-228
BR-052 | BR-052 | BR-111 | BR-111 | BR-170 | BR-170 | mới | BR-229
BR-053 | BR-053 | BR-112 | BR-112 | BR-171 | BR-171 | mới | BR-230
BR-054 | BR-054 | BR-113 | BR-113 | BR-172 | BR-172 | mới | BR-231
BR-055 | BR-055 | BR-114 | BR-114 | BR-173 | BR-173 | mới | BR-232
BR-056 | BR-056 | BR-115 | BR-115 | BR-174 | BR-174 | mới | BR-233
BR-057 | BR-057 | BR-116 | BR-116 | BR-175 | BR-175 | mới | BR-234
BR-058 | BR-058 | BR-117 | BR-117 | BR-176 | BR-176 |  | 
BR-059 | BR-059 | BR-118 | BR-118 | BR-177 | BR-177 |  | 
Bước tiếp theo: cập nhật sơ đồ theo bản này (bản 6.1): thêm đợt giao (DeliveryTranche) và các loại thiết bị vào Conceptual, Logical và Physical ERD (67 thực thể), trạm đo và camera chạy dàn vào Activity WF-05 và WF-06, biên bản thăm trại vào WF-03; cập nhật slide Review 2.
