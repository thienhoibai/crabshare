# TL-06_Dinh_danh_nguoi_dung

TL-06
Định danh người dùng
Làm sao biết người góp vốn và người nuôi đúng là họ, khi nền tảng không có quyền truy cập cơ sở dữ liệu dân cư
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Cách xác lập danh tính của nhà đầu tư và người nuôi. Không bao gồm cách lưu trữ và bảo vệ dữ liệu đã thu (xem TL-08).
Căn cứ | TL-05 mục 6.2 — người nuôi phải là chủ thể có đăng ký kinh doanh
Trạng thái | Đã chốt hướng, chịu ảnh hưởng trực tiếp của mốc 31/12/2026
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4; 05/11/2026 – đánh dấu cần rà soát các kết luận về gian hàng theo Phiếu v1.4; sửa số lớp và số mức cho khớp trong tài liệu
1. Vấn đề cần giải quyết
Hợp đồng chỉ có giá trị nếu biết được ai đã ký. Khi tranh chấp xảy ra, câu hỏi đầu tiên là bên kia là ai và tìm ở đâu. Nhưng CrabShare là một sản phẩm phần mềm độc lập, không có quyền truy cập cơ sở dữ liệu quốc gia về dân cư, nên không thể tự kiểm tra một số căn cước có thật hay không, càng không thể kiểm tra ảnh chụp giấy tờ có bị chỉnh sửa hay không.
Có một ràng buộc thời gian mới làm câu hỏi này cấp bách hơn. Nghị định 320/2026/NĐ-CP có hiệu lực từ ngày 28 tháng 9 năm 2026, sửa đổi Nghị định 69/2024/NĐ-CP về định danh và xác thực điện tử, yêu cầu tài khoản giao dịch điện tử trong mười một lĩnh vực phải liên kết với tài khoản định danh điện tử. Tài khoản mở mới từ ngày hiệu lực phải liên kết ngay; tài khoản đã có phải hoàn tất trước ngày 31 tháng 12 năm 2026, riêng tài khoản ngân hàng được gia hạn tới ngày 30 tháng 6 năm 2027. Thương mại điện tử nằm trong danh sách, áp cho người bán, người livestream bán hàng và người tiếp thị liên kết.
Mốc đó rơi đúng vào thời gian triển khai đồ án, nên việc chọn cơ chế định danh không còn là lựa chọn thuần kỹ thuật.
Câu hỏi mà tài liệu này phải trả lời Nền tảng xác lập danh tính của hai bên bằng cách nào, khi không tự đối chiếu được với dữ liệu nhà nước, và mức độ chắc chắn đạt được là bao nhiêu?
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả
Nghị định 320/2026/NĐ-CP | Hiệu lực 28/9/2026, sửa đổi Nghị định 69/2024/NĐ-CP. Tài khoản giao dịch điện tử trong mười một lĩnh vực, gồm thương mại điện tử và chứng khoán, phải liên kết tài khoản định danh điện tử. Hạn hoàn tất với tài khoản cũ là 31/12/2026. | Phần gian hàng của CrabShare có người bán, nên khả năng cao thuộc phạm vi áp dụng. Thiết kế phải chừa sẵn đường nối VNeID. Cần rà soát lại theo Phiếu v1.4: gian hàng, niêm yết và bán lẻ đã bỏ; việc bán chuyển sang đặt trước sỉ có cọc theo từng lô (xem mục 6.5).
Không có quyền truy cập dữ liệu dân cư | Việc đối chiếu số định danh với cơ sở dữ liệu quốc gia đòi hỏi quyền truy cập mà một sản phẩm phần mềm độc lập không có. | Không thể tự kiểm chứng giấy tờ; phải đi qua một bên đã có quyền đó, hoặc thừa hưởng từ một lớp đã được định danh sẵn.
Luật Bảo vệ dữ liệu cá nhân 2025 | Luật số 91/2025/QH15 hiệu lực 01/01/2026, hướng dẫn bởi Nghị định 356/2025/NĐ-CP thay cho Nghị định 13/2023. Phạm vi dữ liệu nhạy cảm được mở rộng, mức phạt có thể lên tới 5% doanh thu năm. | Thu càng nhiều giấy tờ càng gánh nhiều nghĩa vụ. Thu ít mà đủ dùng là thiết kế tốt hơn thu nhiều cho chắc.
Tiền luôn đi qua tài khoản ngân hàng | Mọi khoản góp vốn, giải ngân và chia lại đều chạy qua tài khoản ngân hàng, mà tài khoản ngân hàng đã được chính ngân hàng định danh theo quy định. | Có sẵn một lớp định danh mạnh mà nền tảng thừa hưởng được mà không phải tự làm.
Yêu cầu tư cách người nuôi | Người nuôi phải là hộ kinh doanh, hợp tác xã hoặc doanh nghiệp có mã số thuế. | Với người nuôi có sẵn một nguồn kiểm chứng công khai là hệ thống đăng ký kinh doanh và thuế.
3. Các phương án đã cân nhắc
Phương án A — Không định danh, chỉ khai báo
Người dùng tự khai họ tên và số giấy tờ, hệ thống không yêu cầu bằng chứng gì.
Ưu: không thu dữ liệu nhạy cảm nên gánh nặng tuân thủ nhẹ nhất.
Ưu: đăng ký nhanh, không cản trở người dùng.
Nhược: hợp đồng ký với một cái tên không kiểm chứng được gần như vô giá trị khi tranh chấp.
Nhược: một người mở nhiều tài khoản để thao túng cơ cấu sở hữu của lô mà không ai phát hiện.
Phương án B — Thu và lưu ảnh giấy tờ, không đối chiếu
Người dùng tải lên ảnh giấy tờ tuỳ thân, hệ thống lưu lại để đưa vào hợp đồng và dùng khi tranh chấp, nhưng không kiểm chứng với bất kỳ nguồn nào.
Ưu: có tài liệu để đưa vào hợp đồng và để đối chiếu khi cần.
Ưu: không phụ thuộc bên thứ ba, triển khai được ngay.
Nhược: ảnh giấy tờ làm giả không khó, nên mức bảo đảm thấp hơn vẻ ngoài của nó nhiều.
Nhược: lưu ảnh giấy tờ là thu thập dữ liệu nhạy cảm, kéo theo toàn bộ nghĩa vụ của Luật Bảo vệ dữ liệu cá nhân 2025 và rủi ro phạt tới 5% doanh thu nếu để rò rỉ.
Nhược: tạo cho người dùng cảm giác an toàn không tương xứng với mức bảo đảm thật.
Phương án C — Đối chiếu qua VNeID hoặc dịch vụ định danh điện tử thương mại
Người dùng xác thực qua tài khoản định danh điện tử, hoặc qua một nhà cung cấp dịch vụ định danh đã có quyền đối chiếu với dữ liệu dân cư. Nền tảng nhận về kết quả đã xác thực chứ không tự lưu giấy tờ.
Ưu: mức bảo đảm cao nhất trong bốn phương án, và là hướng mà pháp luật đang bắt buộc theo Nghị định 320/2026/NĐ-CP.
Ưu: nền tảng có thể chỉ lưu kết quả xác thực thay vì lưu ảnh giấy tờ, giảm hẳn khối lượng dữ liệu nhạy cảm phải bảo vệ.
Nhược: cần thủ tục kết nối và thường cần pháp nhân, khó hoàn tất trong phạm vi đồ án.
Nhược: phát sinh chi phí theo lượt xác thực.
Nhược: người dùng chưa có tài khoản định danh mức độ phù hợp sẽ bị chặn ngay ở bước đăng ký.
Phương án D — Thừa hưởng định danh từ tài khoản ngân hàng
Không tự định danh, mà dựa vào việc mọi dòng tiền đều đi qua tài khoản ngân hàng đứng tên thật. Tên chủ tài khoản hiện trong dữ liệu giao dịch trở thành một xác nhận độc lập về danh tính bên chuyển và bên nhận.
Ưu: không tốn gì để xây, vì cơ chế đối soát giao dịch vốn đã có.
Ưu: nguồn xác nhận là ngân hàng, tức một bên đã định danh khách hàng theo quy định, độc lập với cả hai bên trong tranh chấp.
Ưu: không thu thêm dữ liệu nhạy cảm nào.
Nhược: chỉ có tác dụng sau khi tiền đã chuyển, nên không dùng được để kiểm soát ai được vào hệ thống.
Nhược: chỉ cho biết tên chủ tài khoản, không cho biết địa chỉ và số giấy tờ vốn cần để soạn hợp đồng.
Nhược: không xử lý được trường hợp một người dùng tài khoản của người khác.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | A. Không định danh | B. Lưu giấy tờ | C. VNeID / eKYC | D. Qua ngân hàng
Mức bảo đảm về danh tính | 30% | 1 | 2 | 5 | 4
Khả thi trong phạm vi đồ án | 25% | 5 | 5 | 2 | 5
Phù hợp lộ trình pháp lý tới 31/12/2026 | 20% | 1 | 2 | 5 | 3
Ít gánh nặng bảo vệ dữ liệu | 15% | 5 | 1 | 4 | 5
Đủ dữ liệu để soạn hợp đồng | 10% | 2 | 5 | 5 | 2
Điểm có trọng số | 100% | 2,70 | 2,90 | 4,10 | 4,00
Phương án B là phương án trực giác nhất và cũng là phương án tệ nhất về tỷ lệ giữa lợi ích và rủi ro: nó gánh trọn nghĩa vụ bảo vệ dữ liệu nhạy cảm mà chỉ đổi lại một mức bảo đảm thấp, vì ảnh giấy tờ không kiểm chứng được thì làm giả không khó. Phương án C và D không loại trừ nhau và mạnh ở những thời điểm khác nhau trong vòng đời người dùng.
5. Phương án được chọn và lý do
Quyết định Kết hợp D làm nền và C làm đích. Trong phạm vi đồ án, danh tính được xác lập bằng hai lớp chung cho cả hai vai: khai báo kèm giấy tờ ở mức tối thiểu để soạn hợp đồng (lớp 1), và xác nhận độc lập bằng tên chủ tài khoản ngân hàng trong dữ liệu giao dịch (lớp 3). Với người nuôi, thêm lớp mã số thuế và đăng ký kinh doanh (lớp 2). Lớp 4 là định danh điện tử, dùng khi có điều kiện kết nối. Kiến trúc chừa sẵn điểm nối để thay lớp khai báo bằng xác thực định danh điện tử khi có điều kiện.
Lý do chọn kết hợp thay vì chọn một nằm ở chỗ hai phương án mạnh ở hai thời điểm khác nhau. Trước khi có giao dịch, chỉ có khai báo — mức bảo đảm thấp, nhưng ở giai đoạn đó người dùng chưa làm được gì gây hại. Sau khi có giao dịch, tên chủ tài khoản ngân hàng xuất hiện và trở thành xác nhận mạnh, đúng vào lúc bắt đầu có tiền và có nghĩa vụ. Mức bảo đảm tăng dần theo mức rủi ro, thay vì dựng một cửa chặn nặng ngay từ bước đăng ký.
Cập nhật 25/09/2026. Nhóm đưa eKYC thương mại vào phạm vi đồ án ở mức nhẹ: người dùng chụp hai mặt CCCD và ảnh khuôn mặt; ảnh được gửi thẳng tới nhà cung cấp eKYC qua API (dùng khoá thử) để đọc giấy tờ và so khớp khuôn mặt; CrabShare chỉ lưu kết quả (thông tin đọc được, điểm khớp, thời điểm, nhà cung cấp) và không lưu ảnh. eKYC thay cho việc lưu ảnh giấy tờ ở lớp 1 và là nguồn danh tính mức cao hơn theo mục 6.4. VNeID, kiểm tra người thật (liveness) và đọc chip CCCD qua NFC vẫn ngoài phạm vi.
Những đánh đổi đã chấp nhận
Thứ nhất, hệ thống không phát hiện được người dùng tài khoản ngân hàng của người khác. Phần rủi ro đó nằm ngoài khả năng xử lý và được đẩy vào điều khoản hợp đồng. Thứ hai, ở giai đoạn đồ án, mức bảo đảm chưa đạt yêu cầu của Nghị định 320/2026/NĐ-CP nếu phần bán hàng (theo phiếu v1.4 là đặt trước sỉ có cọc) thuộc phạm vi áp dụng (cần rà soát lại theo Phiếu v1.4, xem mục 6.5); nhóm ghi nhận đây là khoảng trống tuân thủ đã biết chứ không phải điều bỏ sót. Thứ ba, nền tảng vẫn lưu thông tin định danh tối thiểu và kết quả eKYC, dù không lưu ảnh giấy tờ (cập nhật 25/09/2026), nên vẫn gánh nghĩa vụ bảo vệ dữ liệu nhạy cảm, chỉ ở mức thấp hơn phương án B.
6. Thiết kế chi tiết
6.1 Bốn lớp định danh và thời điểm áp dụng
Lớp | Áp dụng cho ai | Thời điểm | Nội dung | Mức bảo đảm
Lớp 1 — Khai báo | Cả hai vai | Khi đăng ký | Họ tên, ngày sinh, số giấy tờ, địa chỉ, số điện thoại đã xác thực bằng mã một lần. Xác minh bằng eKYC (đọc CCCD, so khớp khuôn mặt qua nhà cung cấp); CrabShare chỉ lưu kết quả, không lưu ảnh. | Trung bình (khi eKYC đạt); thấp nếu chỉ khai báo
Lớp 2 — Đăng ký kinh doanh | Người nuôi | Trước khi được mở lô | Mã số thuế và giấy đăng ký hộ kinh doanh, hợp tác xã hoặc doanh nghiệp, đối chiếu với thông tin công khai trên hệ thống đăng ký. | Cao
Lớp 3 — Tên chủ tài khoản | Cả hai vai | Khi có giao dịch đầu tiên | Tên chủ tài khoản trong dữ liệu giao dịch do tổ chức giữ tiền trả về, đối chiếu với tên đã khai ở lớp 1. | Cao
Lớp 4 — Định danh điện tử | Cả hai vai | Khi có điều kiện kết nối | Xác thực qua tài khoản định danh điện tử, thay thế phần lớn lớp 1. | Rất cao
6.2 Xử lý khi tên không khớp
Đây là ca quan trọng nhất và là chỗ cơ chế này thật sự có giá trị. Khi tên chủ tài khoản trong dữ liệu giao dịch không khớp tên đã khai, hệ thống không tự động từ chối, vì lệch nhẹ do dấu, do viết hoa hay do thiếu tên đệm là chuyện thường.
Chuẩn hoá trước khi so, tám bước
Áp cho cả hai vế. Bước ba là bước hay bị bỏ sót nhất và cũng là bước gây hỏng nhiều nhất: chữ Đ không phải là D có dấu mà là một chữ cái riêng trong bảng mã, nên hàm bỏ dấu tiêu chuẩn để nguyên nó. Thiếu bước này thì mọi cái tên có Đ, như Đào, Đức, Đặng, Đỗ, đều rơi xuống mức chặn.
Chuẩn hoá Unicode về dạng phân rã NFD, để hai lối gõ dấu khác nhau ra cùng một biểu diễn.
Xoá mọi ký tự dấu thanh và dấu phụ thuộc khối Combining Diacritical Marks.
Thay riêng Đ thành D và đ thành d.
Chuyển toàn bộ sang chữ hoa.
Xoá mọi ký tự không phải chữ cái A đến Z và khoảng trắng, tức bỏ dấu chấm, gạch nối, nháy đơn.
Gộp nhiều khoảng trắng thành một, cắt khoảng trắng đầu và cuối.
Xoá danh xưng và tiền tố loại hình: ONG, BA, MR, MRS, MS, và với bên là tổ chức thì thêm CTY, CONG TY, TNHH, CP, HTX, HKD, HO KINH DOANH.
Tách thành danh sách từ, giữ nguyên thứ tự. Từ cuối cùng là TÊN CHÍNH, từ đầu tiên là HỌ.
Ba mức khớp
Mức | Điều kiện | Hành động
A — Khớp | Hai danh sách từ giống hệt nhau về nội dung và thứ tự. | Chấp nhận tự động, ghi nhật ký, không làm phiền ai.
B — Lệch nhẹ | TÊN CHÍNH khớp tuyệt đối, và thoả ít nhất một điều: cùng tập từ nhưng khác thứ tự; chênh đúng một từ đệm; một từ bị viết tắt còn chữ cái đầu và chữ cái đó khớp; khoảng cách Levenshtein không quá 2 trên chuỗi ghép dài từ 12 ký tự trở lên; hoặc một chuỗi là tiền tố của chuỗi kia với phần chung từ 20 ký tự trở lên, để xử lý việc ngân hàng cắt tên theo giới hạn ký tự. | Chấp nhận nhưng gắn cờ, yêu cầu người dùng xác nhận lại thông tin khai báo, hiển thị cho bên còn lại của hợp đồng.
C — Khác hẳn | Không thoả A và B. Điển hình là tên chính khác nhau, chênh từ hai từ trở lên, hoặc Levenshtein lớn hơn 2. | Tạm dừng ghi nhận khoản tiền và yêu cầu giải trình. Nếu người góp thừa nhận dùng tài khoản của người khác thì phải bổ sung văn bản uỷ quyền, vì nếu không thì người đứng tên trong hợp đồng và người thực sự trả tiền là hai người khác nhau.
Điều kiện bắt buộc khớp tên chính ở mức B là chốt chặn quan trọng nhất của cả cơ chế: người Việt được gọi bằng tên chính, sai tên đệm là chuyện thường nhưng sai tên chính thì gần như chắc chắn là hai người khác nhau. Không được nới điều kiện này để cho dễ chấp nhận hơn.
Với bên là tổ chức, tên không phải căn cứ chính. Mã số thuế mới là căn cứ, vì nó duy nhất và tra cứu công khai được; tên chỉ đối chiếu phụ và ngưỡng nới rộng hơn, vì tên tổ chức trong dữ liệu ngân hàng thường bị cắt và bị viết tắt loại hình. Mã số thuế khớp mà tên lệch thì gắn cờ ở mức thông tin, không tạm dừng giao dịch.
Bộ ca kiểm thử bắt buộc và mã tham khảo nằm ở phụ lục PL-06 đi kèm tài liệu này.
6.3 Nguyên tắc thu dữ liệu
Chỉ thu những trường thật sự cần cho hợp đồng và cho đối chiếu khi tranh chấp. Không thu ảnh chân dung cầm giấy tờ, không thu video xác thực, không thu dữ liệu sinh trắc — đó là những thứ chỉ có ý nghĩa khi có đối chiếu với dữ liệu gốc, mà nền tảng thì không đối chiếu được, nên thu chúng chỉ làm tăng rủi ro rò rỉ mà không tăng mức bảo đảm. Cách lưu trữ và bảo vệ phần dữ liệu đã thu thuộc phạm vi TL-08.
Cập nhật 25/09/2026. Ngoại lệ duy nhất là bước eKYC. Ảnh CCCD và ảnh khuôn mặt chỉ đi thẳng tới nhà cung cấp để đối chiếu, không lưu trên CrabShare. Vì ảnh khuôn mặt là dữ liệu sinh trắc học, tức dữ liệu nhạy cảm theo Luật Bảo vệ dữ liệu cá nhân 2025, bước này cần sự đồng ý riêng và rõ ràng của người dùng trước khi chụp, thông báo rõ bên nhận dữ liệu là nhà cung cấp nào, và thoả thuận xử lý dữ liệu với nhà cung cấp. Người dùng từ chối eKYC thì dừng ở mức khai báo.
6.4 Điểm nối cho định danh điện tử
Lớp 1 được thiết kế như một trong nhiều nguồn danh tính, không phải nguồn duy nhất. Bản ghi danh tính của người dùng lưu kèm trường cho biết danh tính đó đến từ nguồn nào và ở mức bảo đảm nào. Khi nối được định danh điện tử, hệ thống thêm một nguồn mới ở mức cao hơn mà không phải sửa nghiệp vụ, và các quy tắc phụ thuộc mức bảo đảm — ví dụ ngưỡng số tiền được góp — chỉ cần đổi tham số.
6.5 Gian hàng CrabShare có phải sàn thương mại điện tử không, và hệ quả (cần rà soát lại theo Phiếu v1.4)
Câu hỏi này trước đây để ngỏ ở mục 9. Nay trả lời được, và câu trả lời tạo ra một nghĩa vụ có thời hạn nên phải nằm trong thân tài liệu chứ không nằm trong danh sách việc cần làm. Cần rà soát lại theo Phiếu v1.4: câu trả lời dưới đây viết cho gian hàng, mà phiếu v1.4 đã bỏ gian hàng.
Pháp luật thương mại điện tử phân biệt hai loại website: website thương mại điện tử bán hàng, nơi chủ website bán hàng của chính mình, và sàn giao dịch thương mại điện tử, nơi chủ website cho thương nhân khác tiến hành một phần hoặc toàn bộ quy trình bán hàng trên đó. Gian hàng CrabShare (đã bỏ ở phiếu v1.4; kết luận trong đoạn này cần rà soát lại theo Phiếu v1.4) rơi vào loại thứ hai, và điều đó suy ra được từ chính các quyết định đã chốt: CrabShare không sở hữu cua, không đặt giá, không giao hàng và không nhận khiếu nại hàng hoá; người nuôi mới là người bán. Ba quyết định ở TL-27 (người nuôi tự đặt giá), TL-31 (người nuôi tự giao hàng và chịu khiếu nại) và TL-01 (nền tảng không là một bên trong giao dịch) cùng chỉ về một kết luận: người nuôi là người bán trên sàn, không phải nhân viên bán hàng của CrabShare.
Cập nhật 04/11/2026. Cần rà soát lại theo Phiếu v1.4: phiếu đã bỏ gian hàng, niêm yết và bán lẻ. Khách mua sỉ (nhà hàng, tiểu thương) chọn trên bản đồ trại giao được tới chỗ mình, đặt trước theo số con có cọc khi lô đang gọi vốn và trả phần còn lại khi nhận hàng; người nuôi đặt giá mỗi kg và tự giao hàng trong bán kính của trại. Cần xác định lại luồng đặt trước sỉ này có làm CrabShare là sàn giao dịch thương mại điện tử hay không, và nghĩa vụ liên kết định danh điện tử của người bán ở khung dưới còn áp dụng thế nào.
Hệ quả tuân thủ có thời hạn Khoản 9 Điều 40 Nghị định 69/2024/NĐ-CP, bổ sung bởi Nghị định 320/2026/NĐ-CP có hiệu lực 28/9/2026, buộc tài khoản của người bán trên sàn thương mại điện tử phải liên kết tài khoản định danh điện tử; tài khoản đã có trước đó phải hoàn tất trước 31/12/2026. Vì người nuôi bắt buộc là hộ kinh doanh, hợp tác xã hoặc doanh nghiệp theo TL-05 mục 6.2 (lớp 2 ở mục 6.1), việc liên kết thực hiện qua tài khoản định danh điện tử của tổ chức hoặc của người đại diện. Đây là nghĩa vụ của người nuôi với tư cách người bán, không phải nghĩa vụ của nhà đầu tư; nhà đầu tư không bán gì trên gian hàng nên không rơi vào quy định này. Cần rà soát lại theo Phiếu v1.4: nghĩa vụ này được suy ra cho người bán trên gian hàng, mà gian hàng đã bỏ.
Trong phạm vi đồ án, nhóm chưa nối được dịch vụ xác thực định danh điện tử, nên chỗ này là một khoảng trống tuân thủ đã biết chứ không phải một chỗ bị bỏ sót. Cách xử lý: hồ sơ người nuôi có sẵn trường mã số định danh và trường trạng thái liên kết theo mục 6.4, mặc định là chưa liên kết; màn hình duyệt hồ sơ hiển thị trạng thái đó cho quản trị viên; và báo cáo đồ án ghi rõ khoảng trống này kèm điểm nối đã chừa sẵn. Làm như vậy thì khi có điều kiện nối dịch vụ thật, phần phải viết thêm là lớp tích hợp chứ không phải lớp nghiệp vụ.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn
Tỷ lệ tên chủ tài khoản khớp tên khai báo | Số giao dịch khớp sau chuẩn hoá chia tổng giao dịch vào | Trên 95%
Tỷ lệ người nuôi đã xác minh mã số thuế | Số người nuôi có đăng ký kinh doanh đã đối chiếu chia tổng số người nuôi | 100%
Số ca lệch tên phải giải trình | Đếm theo tháng các ca rơi vào mức C ở mục 6.2 | Theo dõi; tăng đột biến là dấu hiệu có người dùng tài khoản hộ
Khối lượng dữ liệu nhạy cảm đang lưu | Số bản ghi có chứa ảnh giấy tờ hoặc ảnh khuôn mặt | 0, vì eKYC chỉ lưu kết quả, không lưu ảnh (mục 6.3)
8. Điều không được làm
Không nói với người dùng rằng danh tính đã được xác minh, khi thực tế mới chỉ có khai báo. Nói quá mức bảo đảm là tạo cho người dùng một cảm giác an toàn sai, và đó là loại thiệt hại khó sửa nhất.
Không thu thêm dữ liệu nhạy cảm chỉ vì cho rằng thu nhiều thì an toàn hơn. Mỗi trường dữ liệu nhạy cảm thu vào là một nghĩa vụ bảo vệ mới theo Luật Bảo vệ dữ liệu cá nhân 2025, và mức phạt có thể tới 5% doanh thu năm.
Không tự động từ chối giao dịch chỉ vì tên lệch. Lệch dấu và thiếu tên đệm là chuyện thường ngày, chặn cứng sẽ chặn nhầm người thật.
Không dùng dữ liệu định danh vào bất kỳ việc gì ngoài soạn hợp đồng và đối chiếu khi tranh chấp. Không phân tích, không chia sẻ, không đưa vào công cụ bên ngoài. Cần rà soát lại theo Phiếu v1.4: phiếu cấm người nuôi của lô và bên liên quan đặt trước lô của mình, nên có thể phải đối chiếu dữ liệu định danh cho mục đích này.
Không coi việc có ảnh giấy tờ là đã hoàn thành nghĩa vụ định danh theo Nghị định 320/2026/NĐ-CP. Hai việc đó khác nhau, và nhầm lẫn này sẽ dẫn tới không tuân thủ mà vẫn tưởng là đã tuân thủ.
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Kết luận ở mục 6.5 rằng gian hàng CrabShare là sàn giao dịch thương mại điện tử dựa trên cấu trúc vận hành đã chốt, không dựa trên một văn bản xác nhận của cơ quan quản lý. Nhóm chưa đọc nguyên văn khoản 9 Điều 40 trên Công báo mà mới đối chiếu qua các bản tin pháp luật. Cần rà soát lại theo Phiếu v1.4: gian hàng đã bỏ, việc bán chuyển sang đặt trước sỉ có cọc.
Chưa khảo sát thủ tục và chi phí thực tế để kết nối dịch vụ xác thực định danh điện tử cho một nhóm chưa có pháp nhân.
Chưa có cơ chế phát hiện một người mở nhiều tài khoản bằng giấy tờ khác nhau.
Ngưỡng Levenshtein và ngưỡng độ dài ở mục 6.2 là đề xuất ban đầu, cần hiệu chỉnh bằng dữ liệu giao dịch thật từ môi trường thử nghiệm.
9.2 Việc cần làm tiếp — chỉ còn việc phụ thuộc bên ngoài
Bốn câu hỏi từng để ngỏ nay đã trả lời. Về việc thu ảnh giấy tờ: Điều 29 Luật Bảo vệ dữ liệu cá nhân 2025 cấm yêu cầu hình ảnh hoặc video chứa giấy tờ tuỳ thân làm yếu tố xác thực tài khoản, nhưng chỉ ràng buộc dịch vụ mạng xã hội và dịch vụ truyền thông trực tuyến, nên KHÔNG áp cho CrabShare — lớp 1 hiện tại không vi phạm, chỉ nên thu hẹp vì thận trọng. Về thang mức bảo đảm: Nghị định 69/2024/NĐ-CP đã có sẵn, cá nhân có mức 1 và mức 2, tổ chức không phân mức, nên không phải tự nghĩ ra thang đo. Về chuẩn hoá tên: quy tắc đầy đủ nằm ở mục 6.2 và phụ lục PL-06. Về phạm vi khoản 9 Điều 40: đã kết luận ở mục 6.5 rằng gian hàng là sàn thương mại điện tử và người nuôi là người bán, kèm mốc 31/12/2026. Kết luận này cần rà soát lại theo Phiếu v1.4 vì gian hàng đã bỏ.
Đối chiếu kết luận ở mục 6.5 với nguyên văn khoản 9 Điều 40 trên Công báo trước khi đưa vào báo cáo, vì hiện mới đối chiếu qua bản tin pháp luật.
Khảo sát thủ tục và chi phí kết nối dịch vụ xác thực định danh điện tử, và mức bảo đảm mà nhà cung cấp trả về.
Viết hàm chuẩn hoá và so khớp tên theo mục 6.2, chạy bộ ca kiểm thử ở PL-06, rồi bổ sung ca thật khi có dữ liệu giao dịch.
Ghi khoảng trống tuân thủ về định danh điện tử vào phần giới hạn của báo cáo đồ án, kèm lộ trình khắc phục: khoảng trống là gì, vì sao chưa làm được trong phạm vi đồ án, và kiến trúc đã chừa sẵn điểm nối nào.
Chọn nhà cung cấp eKYC, xin khoá API dùng thử, đọc kỹ điều khoản xử lý dữ liệu của nhà cung cấp và soạn nội dung màn hình xin đồng ý trước bước chụp ảnh.
