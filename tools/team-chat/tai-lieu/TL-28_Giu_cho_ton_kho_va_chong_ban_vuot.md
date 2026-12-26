# TL-28_Giu_cho_ton_kho_va_chong_ban_vuot

TL-28
Giữ suất đặt trước trên hạn mức của Lô và chống bán vượt
Hai khách đặt cọc cùng lúc thì làm sao để không cùng giữ được một con cua của Lô, khi tiền cọc phải vài phút sau mới về
Mục | Nội dung
Dự án | CrabShare – Nền tảng đầu tư chia sẻ doanh thu kết hợp thương mại điện tử cho mô hình nuôi cua trong hệ thống RAS (FA26SE229)
Loại tài liệu | Tài liệu quyết định thiết kế (Decision Record)
Phạm vi | Cơ chế giữ số cua đặt trước của Lô khi khách đặt cọc lúc Lô đang gọi vốn, bất biến chống bán vượt, và vòng đời đơn đặt trước sỉ có cọc (mục 6.6). Không bao gồm định giá (TL-27), đối soát đơn (TL-29) hay giao hàng (TL-31).
Căn cứ | Phiếu đăng ký v1.4 (NFR toàn vẹn: không bán vượt khi có 50 lượt đặt cọc đồng thời trên số cua đặt trước được của một Lô; job nền giữ số cua đặt trước); BR-13 — giữ chỗ và đặt trước; BR-67 và TL-29 — mỗi đơn chỉ chứa hàng của một lô; TL-17 — cơ chế giữ chỗ góp vốn; TL-30 — đơn hàng cuối theo giá sàn; Điều 328 Bộ luật Dân sự 2015 — đặt cọc
Trạng thái | Đã chốt hướng, chờ prototype và bộ kiểm thử đồng thời
Cập nhật | 04/11/2026 – cập nhật theo Phiếu đăng ký v1.4 05/11/2026 – áp các quyết định chốt 05/11 (đã được trưởng nhóm xác nhận)
1. Vấn đề cần giải quyết
Lô số 12 đang gọi vốn và chỉ còn 10 con cua có thể đặt trước. Hai nhà hàng cùng mở trang Lô, cùng thấy con số 10, và cùng đặt cọc cho 8 con trong vòng một giây. Nếu hệ thống xử lý hai yêu cầu đó độc lập thì cả hai đều thấy còn đủ, cả hai đơn đều được giữ, và nền tảng vừa bán trước 16 con từ một Lô chỉ còn 10 con đặt trước được. Đây là lỗi bán vượt, lỗi kinh điển của mọi hệ thống thương mại điện tử, và Phiếu v1.4 đặt nó thành yêu cầu đo được: không bán vượt khi có 50 lượt đặt cọc đồng thời trên số cua đặt trước được của một Lô.
Ở phần lớn các sàn, bán vượt là chuyện khó chịu nhưng chữa được: xin lỗi khách, nhập thêm hàng, giao chậm vài ngày. Ở CrabShare thì không. Cua của Lô số 12 là một tập đóng — số con giống đã khoá khi mở gọi vốn, không có nguồn nào để nhập thêm, vì BR-63 cấm lấy cua của Lô khác bù sang. Bán vượt ở đây bắt buộc phải kết thúc bằng một khoản hoàn cọc và một nhà hàng mất niềm tin.
Có một đặc điểm riêng làm bài toán khó hơn sàn thường. Theo BR-66, khách đặt cọc bằng chuyển khoản qua mã VietQR động rồi hệ thống đối soát bằng thông báo biến động số dư. Quẹt thẻ thì khoảng cách giữa lúc đặt và lúc biết có tiền chỉ vài giây. Chuyển khoản thì khách phải mở ứng dụng ngân hàng, quét mã, xác thực sinh trắc, chờ thông báo về — mất vài phút, và một tỷ lệ khách sẽ bỏ dở giữa chừng. Khoảng thời gian phải giữ số con vì thế dài hơn hẳn, và số lượt bỏ dở cũng nhiều hơn hẳn.
Câu hỏi mà tài liệu này phải trả lời Làm thế nào để hai lượt đặt cọc đồng thời không bao giờ cùng thành công trên cùng số cua đặt trước được của một Lô, trong khi vẫn phải giữ số con đủ lâu cho khách hoàn tất chuyển khoản, và không để lượt bỏ dở khoá số con vô thời hạn?
1.1 Một quyết định trước đó làm bài toán này nhỏ đi nhiều
BR-67 và TL-29 đã chốt rằng mỗi đơn chỉ chứa hàng của đúng một lô; Phiếu v1.4 còn bỏ giỏ hàng, nên mỗi đơn đặt trước được tạo ngay từ trang của một Lô. Hệ quả là mỗi lần giữ chỗ chỉ đụng tới đúng một dòng hạn mức đặt trước của đúng một Lô. Không có giao dịch phân tán, không phải khoá nhiều bảng cùng lúc, không cần cơ chế xác nhận hai pha. Toàn bộ bài toán thu về một thao tác trên một dòng dữ liệu — và đó là dạng bài mà cơ sở dữ liệu quan hệ đã giải sẵn từ lâu.
2. Ràng buộc chi phối lựa chọn
Ràng buộc | Nội dung | Hệ quả bắt buộc đối với thiết kế
Tập hàng đóng, không nhập thêm được | Số cua đặt trước được của một Lô cố định từ khi khoá (theo số con giống đã khoá); không lấy cua của Lô khác bù (BR-63). Hết là hết. | Mức chấp nhận bán vượt là KHÔNG. Không được chọn phương án đánh đổi kiểu bán vượt rồi xin lỗi.
Khoảng trễ thanh toán dài | Cọc trả bằng chuyển khoản và đối soát qua thông báo ngân hàng (BR-66), mất vài phút chứ không vài giây. | Phải giữ số con trong một cửa sổ có thời hạn, không thể chỉ kiểm tra hạn mức tại thời điểm tiền về.
Tỷ lệ bỏ dở cao | Khách mở ứng dụng ngân hàng rồi đổi ý là chuyện thường. | Phải có cơ chế nhả tự động. Nếu không, vài chục lượt bỏ dở là khoá sạch số cua đặt trước của một Lô.
Mỗi đơn một lô | BR-67 và TL-29. | Giữ chỗ chỉ đụng một dòng hạn mức. Cho phép dùng khoá dòng thay vì cơ chế phân tán phức tạp.
Hàng là sinh vật hoặc thực phẩm | Cua có thể chết trong lúc nuôi hoặc khi vận chuyển (TL-21, TL-31); chết nhiều thì không đủ cua cho mọi đơn đặt trước. | Phải có quy tắc chia khi thu hoạch thiếu (mục 6.6) và hoàn cọc phần không giao được; giữ chỗ phải huỷ được từ phía hệ thống, không chỉ hết hạn theo đồng hồ.
Phiếu đăng ký đề tài yêu cầu chứng minh | Phiếu v1.4 (NFR toàn vẹn): không bán vượt khi có 50 lượt đặt cọc đồng thời trên số cua đặt trước được của một Lô. | Thiết kế phải kiểm chứng được bằng một bài kiểm thử chạy được, không chỉ bằng lập luận.
3. Các phương án đã cân nhắc
3.1 Trừ thẳng hạn mức khi tạo đơn
Đơn đặt trước được tạo thì trừ ngay số con khỏi hạn mức đặt trước của Lô. Khách không trả cọc thì cộng ngược lại khi huỷ đơn.
Ưu: dễ hiểu nhất, ít khái niệm nhất, chỉ có một con số hạn mức duy nhất trong hệ thống.
Nhược: mọi thao tác huỷ đều phải cộng ngược, và cộng ngược sót một lần là hạn mức sai vĩnh viễn mà không ai phát hiện. Với tỷ lệ bỏ dở cao của thanh toán chuyển khoản, số lần cộng ngược rất nhiều.
Nhược: con số hạn mức không còn phản ánh số con đã có cọc, mà trộn lẫn giữa số đã cọc và số đang bị giữ. Khi đối chiếu với tiền cọc thực nhận thì không biết lệch do đâu.
3.2 Khoá lạc quan, kiểm tra hạn mức tại thời điểm tiền cọc về
Không giữ gì cả. Khách cứ đặt đơn, và chỉ tới lúc thông báo tiền cọc về thì hệ thống mới kiểm tra còn suất hay không, dùng cột phiên bản để chặn hai lần cập nhật đồng thời.
Ưu: không khoá hàng chút nào nên không bao giờ có chuyện hàng bị giữ oan, và cài đặt rất nhẹ.
Nhược chí mạng: khách đã chuyển cọc xong mới bị báo hết suất. Với thẻ tín dụng thì huỷ giao dịch là xong, nhưng với chuyển khoản thì tiền đã nằm trong tài khoản của lô và phải sinh một nghĩa vụ hoàn tiền, tức là tạo ra đúng loại rắc rối mà cả TL-10 đang cố tránh.
Nhược: trải nghiệm tệ nhất trong bốn phương án, và tệ đúng vào lúc khách đã bỏ công nhiều nhất.
3.3 Giữ chỗ có thời hạn, hạn mức gốc không đụng tới
Khi khách đặt trước, hệ thống ghi một bản ghi giữ chỗ có hạn. Số con còn đặt được bằng hạn mức trừ đi số con đã có cọc và tổng các giữ chỗ còn hiệu lực. Tiền cọc về thì giữ chỗ chuyển thành đã cọc; hết hạn thì nhả ra.
Ưu: hạn mức gốc không đổi và số con đã cọc luôn khớp với tiền cọc thực nhận, nên đối chiếu lúc nào cũng khớp.
Ưu: không cần thao tác cộng ngược. Giữ chỗ hết hạn thì tự hết hiệu lực, không phải sửa con số nào.
Ưu: cùng một cơ chế với giữ chỗ góp vốn ở TL-17, nên nhóm dùng lại thiết kế đã có thay vì nghĩ ra cái thứ hai.
Nhược: thêm một bảng và một khái niệm. Phải có tác vụ nền quét giữ chỗ quá hạn.
3.4 Xếp hàng tuần tự mọi lượt đặt cọc theo từng Lô
Mọi lượt đặt cọc vào một Lô được đẩy vào một hàng đợi và xử lý lần lượt, nên về bản chất không tồn tại yêu cầu đồng thời.
Ưu: đúng tuyệt đối, và là cách các hệ thống bán vé quy mô rất lớn xử lý các đợt mở bán cao điểm.
Nhược: thêm hẳn một thành phần hạ tầng là hàng đợi thông điệp, kèm theo việc phải xử lý thông điệp trùng, thông điệp chết và thứ tự. Chi phí vận hành lớn.
Nhược: không tương xứng với quy mô. Một lô có vài chục tới vài trăm con cua, không phải vài vạn vé bán trong mười giây.
4. So sánh theo bộ tiêu chí chung
Tiêu chí | Trọng số | 3.1 Trừ thẳng | 3.2 Khoá lạc quan | 3.3 Giữ chỗ có hạn | 3.4 Hàng đợi
Không thể bán vượt hạn mức | 30% | 3 | 4 | 5 | 5
Trải nghiệm khách khi hết suất | 20% | 4 | 1 | 5 | 4
Số đã cọc khớp tiền cọc thực nhận | 20% | 2 | 4 | 5 | 4
Chi phí cài đặt và vận hành | 15% | 5 | 5 | 4 | 1
Dùng lại được cơ chế đã có | 15% | 2 | 2 | 5 | 1
Điểm có trọng số | 100% | 3,15 | 3,25 | 4,85 | 3,40
5. Phương án được chọn và lý do
Quyết định Chọn phương án 3.3 — giữ chỗ có thời hạn trên hạn mức số cua đặt trước của Lô, hạn mức gốc không bị đụng tới. Cửa sổ giữ suất đề xuất 15 phút, bằng mặc định giữ tồn của đơn hàng trong code hiện tại (Orders:ReservationMinutes), Admin cấu hình qua UC41; giữ chỗ góp vốn có mặc định riêng là 30 phút (Funding:ReservationMinutes, TL-17). An toàn do một ràng buộc ở tầng cơ sở dữ liệu bảo đảm; sự thông thoáng của hạn mức do một tác vụ nền bảo đảm. Hai việc đó tách rời nhau. (Cập nhật 04/11/2026 theo Phiếu v1.4: đối tượng giữ là số cua đặt trước được của Lô khi Lô đang gọi vốn, không còn là tồn kho sau thu hoạch.)
Lý do quan trọng nhất không phải là điểm số mà là việc dùng lại. Giữ chỗ đặt trước và giữ chỗ góp vốn là cùng một bài toán — nhiều người tranh một lượng hữu hạn trong lúc chưa ai trả tiền xong — và theo Phiếu v1.4 chúng còn diễn ra cùng lúc, trong thời gian Lô gọi vốn. TL-17 đã thiết kế xong cho phía góp vốn, gồm cả cách dùng khoá dòng trên cơ sở dữ liệu và bộ kiểm thử đồng thời. Tài liệu này dùng lại đúng thiết kế đó và chỉ đổi đối tượng từ phần vốn còn nhận được sang số cua còn đặt trước được. Một cơ chế cho hai chỗ thì ít mã nguồn hơn, ít lỗi hơn, và dễ giải thích hơn hẳn hai cơ chế gần giống nhau.
5.1 Vì sao không chọn cách của các sàn lớn
Nhiều sàn thương mại điện tử lớn CỐ Ý cho phép bán vượt trong một biên độ nhất định, rồi xử lý bằng cách xin lỗi và giao chậm. Với họ đó là lựa chọn kinh tế hợp lý: khoá kho làm mất doanh số của những đơn lẽ ra bán được, trong khi hàng thì nhập thêm được nên hậu quả của bán vượt chỉ là chậm vài ngày.
Lập luận đó không áp được ở đây, và lý do nằm ở bản chất hàng hoá chứ không ở quy mô. Cua của một Lô là một tập đóng, số con giống đã khoá từ khi mở gọi vốn; không có kho nào để nhập thêm, và BR-63 cấm lấy cua của Lô khác bù sang. Bán vượt một con nghĩa là chắc chắn có một khách phải nhận hoàn cọc. Vì vậy mức chấp nhận ở đây là không, và thiết kế phải chặt hơn một sàn thông thường.
5.2 Những đánh đổi đã chấp nhận
Thứ nhất, suất có thể bị giữ oan. Một khách bấm đặt rồi bỏ đi sẽ khoá số con đó trong 15 phút, và trong lúc ấy một khách thật sự muốn đặt có thể thấy hết suất rồi rời đi. Nhóm chấp nhận vì thiệt hại của việc mất một lượt đặt nhỏ hơn thiệt hại của việc bán vượt, và vì 15 phút là ngắn so với thời gian gọi vốn của một Lô.
Thứ hai, con số 15 phút chưa có cơ sở dữ liệu thật. Nó lấy theo mặc định giữ tồn của đơn hàng trong code để nhất quán (Orders:ReservationMinutes = 15; giữ chỗ góp vốn dùng Funding:ReservationMinutes = 30), nhưng thời gian một khách sỉ hoàn tất chuyển cọc có thể khác thời gian một nhà đầu tư góp vốn. Đây là tham số cấu hình, không phải hằng số, và phải hiệu chỉnh khi có số liệu.
Thứ ba, hệ thống thêm một bảng và một tác vụ chạy nền. Đây là cái giá phải trả để hạn mức gốc và số con đã cọc luôn khớp với tiền cọc thực nhận, và nhóm cho rằng đáng, vì một con số không đối chiếu được với thực tế sẽ làm hỏng cả chuỗi bằng chứng mà TL-04 và TL-08 đang dựng.
6. Cách làm
6.1 Hai lớp bảo vệ, tách bạch trách nhiệm
Lớp | Bảo đảm điều gì | Thực hiện bằng | Hỏng thì hậu quả là gì
Lớp an toàn | Số con đang giữ cộng số con đã cọc không bao giờ vượt số cua đặt trước được của Lô. Bán vượt là bất khả thi. | Một ràng buộc CHECK ở tầng cơ sở dữ liệu, cộng khoá dòng khi tạo giữ chỗ. | Không hỏng được. Ràng buộc nằm ở cơ sở dữ liệu nên mã nguồn viết sai vẫn bị từ chối.
Lớp thông thoáng | Số con bị giữ bởi lượt bỏ dở được trả về hạn mức. | Một tác vụ chạy nền quét các giữ chỗ quá hạn theo chu kỳ ngắn. | Suất bị giữ lâu hơn cần thiết. Khó chịu nhưng KHÔNG dẫn tới bán vượt.
Việc tách hai lớp là điểm thiết kế quan trọng nhất của tài liệu này. Nếu gộp chung, một lỗi trong tác vụ nền có thể kéo theo bán vượt. Tách ra thì tính đúng đắn không phụ thuộc vào bất kỳ tiến trình nền nào, mà chỉ phụ thuộc vào một ràng buộc mà cơ sở dữ liệu tự thi hành.
6.2 Mô hình dữ liệu tối thiểu
Bảng | Trường | Ghi chú
batch_preorder_quota «planned» (PreOrderQuota) | batch_id (khoá chính, FK → batch), max_crab_count, held_crab_count, deposited_crab_count, updated_at | max_crab_count là số cua đặt trước được của Lô, khai khi tạo Lô, Admin duyệt và khoá khi mở gọi vốn (giả định: tính từ số con giống đã khoá). held_crab_count là tổng các giữ chỗ còn hiệu lực; deposited_crab_count là tổng số con của các đơn đã nhận cọc.
preorder_hold «planned» (PreOrderHold) | preorder_hold_id, batch_id, order_id (FK → sales_order), crab_count, status, expires_at, created_at | status nhận ba giá trị: Active (đang giữ), Deposited (đã cọc), Released (đã nhả). Một đơn đặt trước có đúng một giữ chỗ vì mỗi đơn chỉ thuộc một Lô theo BR-67. Đơn đặt theo kg được quy ra số con theo khối lượng bình quân dự kiến của Lô (giả định, cần xác nhận).
Hai bảng trên là planned, chưa có trong crabshare_sqlserver.sql (V001–V017); code hiện giữ tồn bằng stock_reservation trên product_listing (removed in v1.4). Tên và kiểu theo quy ước của script: snake_case, tên bảng số ít, khoá BIGINT, mốc thời gian DATETIMEOFFSET(3), trạng thái VARCHAR kèm CHECK. Bất biến bắt buộc, được cơ sở dữ liệu thi hành chứ không phải mã nguồn tự giữ:
ALTER TABLE dbo.batch_preorder_quota  -- planned ADD CONSTRAINT ck_batch_preorder_quota_no_oversell CHECK (held_crab_count >= 0 AND deposited_crab_count >= 0 AND held_crab_count + deposited_crab_count <= max_crab_count);
Một dòng này là toàn bộ phần bảo đảm an toàn. Kể cả khi mã nguồn tính sai, kể cả khi hai tiến trình chạy song song, cơ sở dữ liệu vẫn từ chối mọi thao tác làm số con đang giữ cộng số con đã cọc vượt số cua đặt trước được của Lô.
6.3 Luồng tạo giữ chỗ
Toàn bộ nằm trong một giao dịch (T-SQL của SQL Server, trên hai bảng planned ở mục 6.2). Câu lệnh khoá dòng bắt hai yêu cầu đồng thời phải xếp hàng, nên không tồn tại khoảnh khắc nào mà cả hai cùng đọc thấy còn đủ hàng.
BEGIN TRANSACTION; -- khoá đúng dòng hạn mức của Lô; yêu cầu thứ hai phải chờ ở đây SELECT max_crab_count, held_crab_count, deposited_crab_count FROM dbo.batch_preorder_quota WITH (UPDLOCK, ROWLOCK) WHERE batch_id = @batch_id; -- nếu max_crab_count - deposited_crab_count - held_crab_count < @crab_count  =>  ROLLBACK, trả về "không đủ suất" UPDATE dbo.batch_preorder_quota SET held_crab_count = held_crab_count + @crab_count, updated_at = SYSDATETIMEOFFSET() WHERE batch_id = @batch_id; INSERT INTO dbo.preorder_hold (batch_id, order_id, crab_count, status, expires_at) VALUES (@batch_id, @order_id, @crab_count, 'Active', DATEADD(MINUTE, @hold_minutes, SYSDATETIMEOFFSET()));  -- @hold_minutes: Admin cấu hình (UC41), mặc định 15 COMMIT TRANSACTION;
Số con hiển thị cho khách trên trang Lô là max_crab_count trừ deposited_crab_count trừ held_crab_count. Nhờ vậy khách thấy đúng số con thật sự đặt được ngay tại thời điểm đó. Mỗi đơn phải từ số lượng tối thiểu do Admin cấu hình trở lên (UC41).
6.4 Ba đường ra của một giữ chỗ
Sự kiện | Việc hệ thống làm | Kết quả
Tiền cọc về đúng mã đơn, đúng số tiền | Giữ chỗ chuyển sang Deposited. held_crab_count giảm và deposited_crab_count tăng đúng số con đó. | Suất của khách được chốt. Đơn chuyển sang Đã đặt cọc theo BR-66; cọc nằm trong tài khoản của Lô và chưa là doanh thu.
Hết hạn mà cọc chưa về | Tác vụ nền chuyển giữ chỗ sang Released và trừ held_crab_count. max_crab_count và deposited_crab_count không đổi. | Suất quay lại hạn mức. Đơn chuyển sang Đã huỷ và mã VietQR cọc của đơn hết hiệu lực.
Khách tự huỷ trước khi trả cọc | Y như trên nhưng thực hiện ngay, không chờ tác vụ nền. | Suất quay lại hạn mức ngay lập tức.
6.5 Các ca lệch phải xử lý
Tiền cọc về sau khi giữ chỗ đã hết hạn. Suất đã quay lại hạn mức và có thể đã được người khác giữ. Hệ thống KHÔNG được tự khôi phục giữ chỗ. Khoản tiền đó sinh một nghĩa vụ hoàn trả, đối soát bằng giao dịch chiều ra đúng như BR-59 và luồng hoàn tiền thừa ở TL-10. Đây là lý do mã VietQR phải hết hiệu lực cùng lúc với giữ chỗ chứ không sống lâu hơn.
Cua chết nhiều trong lúc nuôi nên thu hoạch không đủ cho mọi đơn đã cọc. Hạn mức không đổi, nhưng khi thu hoạch, các đơn đặt trước được chia theo thứ tự thời điểm cọc được xác nhận; đơn không được chia hoặc chia thiếu được hoàn phần cọc tương ứng, không có khoản bù (mục 6.6). Doanh thu giảm và nhà đầu tư chịu theo tỷ lệ vốn (TL-21).
Khách chuyển thiếu hoặc chuyển thừa. Giữ chỗ vẫn nguyên trạng cho tới khi hết hạn; khoản tiền đi vào trạng thái Cần xác nhận thủ công theo mục 6.5 của TL-10. Không tự động chuyển giữ chỗ sang Deposited khi số tiền không khớp.
Thông báo ngân hàng gửi trùng. Bước khử trùng lặp bằng khoá idempotency ở TL-10 chạy TRƯỚC khi đụng tới giữ chỗ, nên một giữ chỗ không thể bị chuyển sang Deposited hai lần.
Lô không mở (chưa đạt vốn tối thiểu khả thi hoặc chưa đạt tỷ lệ đặt trước tối thiểu) khi còn giữ chỗ đang treo. Mọi giữ chỗ bị nhả, mọi khoản cọc, kể cả cọc của đơn khách đã huỷ, được hoàn 100% qua trung gian trước khi đóng Lô (TL-17, BR-06 viết lại).
Tác vụ nền chết trong nhiều giờ. Suất bị giữ oan lâu hơn dự kiến nhưng KHÔNG bán vượt. Khi tác vụ chạy lại, mọi giữ chỗ quá hạn được nhả cùng lúc. Cần một cảnh báo khi số giữ chỗ quá hạn chưa xử lý vượt ngưỡng, vì đó là dấu hiệu tác vụ nền đang không chạy.
6.6 Đặt trước sỉ có cọc khi Lô đang gọi vốn
Theo Phiếu v1.4, đặt trước sỉ có cọc là kênh bán chính của CrabShare: khách (nhà hàng, tiểu thương) chọn trên bản đồ trại giao được tới địa chỉ của mình, đặt trước theo số con (hoặc theo kg) từ số lượng tối thiểu mỗi đơn và đặt cọc qua VietQR khi Lô đang gọi vốn. Thiết kế dùng lại nguyên cơ chế giữ chỗ ở các mục trên nên không sinh cơ chế tiền mới nào. Bán lẻ, gian hàng, giỏ hàng và bao tiêu của nhà đầu tư đã bỏ.
Điểm mấu chốt: khác bản trước (đặt trước chỉ là lời hứa xếp hàng tới khi nhập kho), nay đặt trước GIỮ số con trên hạn mức của Lô ngay lúc đặt cọc, vì Phiếu v1.4 đòi không bán vượt khi có 50 lượt đặt cọc đồng thời. Ràng buộc ck_batch_preorder_quota_no_oversell ở mục 6.2 vì thế là lớp bảo vệ duy nhất, và đặt trước không thể làm bán vượt. Tỷ lệ số con đã cọc trên hạn mức là tỷ lệ đặt trước dùng để quyết định Lô có được mở hay không (TL-17).
Quy tắc | Nội dung đã chốt
Mở và đóng | Mở khi Lô vào gọi vốn (Standard Cost, giá mỗi kg và giá sàn đã khoá). Đóng khi Lô chốt vốn hoặc hết hạn gọi vốn; sau đó không nhận đơn đặt trước mới (Phiếu v1.4).
Giá | Giá mỗi kg chốt trước của Lô (TL-27), đã gồm giao trong bán kính do trại đặt. Tiền hàng = kg cua sống khách nhận lúc giao (weighed_kg, đã loại cua chết và hỏng) × giá mỗi kg; ví dụ 23 con cân được 15 kg × 420.000 đ = 6.300.000 đ.
Cọc | Theo tỷ lệ cọc do Admin cấu hình (UC41, ví dụ 15%) trên giá trị ước tính của đơn (số con × khối lượng bình quân dự kiến × giá mỗi kg). Cọc vào tài khoản của Lô, ghi riêng là cọc đang giữ. Cọc KHÔNG phải doanh thu và KHÔNG được giải ngân cho chi phí nuôi.
Trần | Tổng số con đã giữ và đã cọc không vượt số cua đặt trước được của Lô (max_crab_count). Bỏ trần chung 60% với bao tiêu và bỏ phần để dành bán lẻ (Phiếu v1.4 bỏ cả hai); phần không được đặt trước đi qua đơn có hoá đơn InvoicedSale hoặc đơn hàng cuối.
Số lượng tối thiểu | Mỗi đơn từ số lượng tối thiểu do Admin cấu hình (UC41); đặt theo số con, hoặc theo kg quy ra số con theo khối lượng bình quân dự kiến của Lô (giả định).
Ai không được đặt | Operator của Lô và các bên liên quan không được đặt trước Lô của mình (Phiếu v1.4). Nhà đầu tư của Lô được đặt như Customer.
Thiếu hàng khi thu hoạch | Đơn đặt trước được chia theo thứ tự thời điểm cọc được xác nhận. Đơn không được chia thì hoàn đủ cọc, chia thiếu thì hoàn phần cọc tương ứng; không có khoản bù, vì hao hụt là rủi ro tự nhiên đã công bố.
Thanh toán phần còn lại | Khi giao: khách kiểm hàng, tách cua chết hoặc hỏng khi vận chuyển, rồi hai bên cân phần cua sống khách nhận (weighed_kg). Phần còn lại = weighed_kg × giá mỗi kg − cọc, trả qua VietQR vào tài khoản của Lô (TL-29); nếu kết quả âm thì Lô hoàn phần chênh cho khách. transit_loss_kg chỉ ghi lại, không trừ thêm lần nữa (TL-31; chốt 05/11/2026, đã được trưởng nhóm xác nhận).
Hai lần trả tiền | Một đơn đặt trước có hai nghĩa vụ thanh toán, mỗi nghĩa vụ một mã đối chiếu và một mã VietQR riêng: cọc lúc đặt (mã hết hiệu lực cùng giữ chỗ, đúng nguyên tắc ở mục 8) và phần còn lại lúc giao (mã sinh sau khi cân).
Khách từ chối nhận hàng hoặc không trả phần còn lại | Khách từ chối nhận hàng hoặc không trả phần còn lại khi giao thì mất cọc (Phiếu v1.4); cọc mất được tính đúng một lần vào doanh thu thực thu (RevenueLine ForfeitedDeposit); cua được bán tiếp qua đơn có hoá đơn InvoicedSale, lý do ForfeitResale (TL-29).
Khách huỷ | Huỷ khi chưa trả cọc (PendingPayment): không mất gì, giữ suất được nhả. Huỷ sau khi đã đặt cọc: nếu sau đó Lô mở thì khách mất cọc và cọc thành doanh thu của Lô (ForfeitedDeposit); nếu Lô không mở thì cọc được hoàn như mọi khoản cọc khác (chốt 05/11/2026, đã được trưởng nhóm xác nhận).
Lô dừng giữa chừng | Dịch bệnh hoặc thanh lý sớm thì mọi đơn đặt trước được hoàn đủ cọc.
Lô không mở | Chưa đạt vốn tối thiểu khả thi hoặc chưa đạt tỷ lệ đặt trước tối thiểu tại hạn gọi vốn: hoàn đủ mọi khoản cọc qua trung gian trước khi đóng Lô, kể cả cọc của đơn khách đã huỷ (TL-17).
Lỗi phía bán (giao trễ quá khung giao Operator đã công bố, hoặc giao sai loại hay sai cỡ đã cam kết). Bản trước cho khách thêm một khoản bằng đúng tiền cọc, chi từ tài khoản của Lô rồi trừ vào thù lao của Operator. Mức này lấy theo khoản 2 Điều 328 Bộ luật Dân sự 2015: bên nhận cọc không thực hiện cam kết thì trả lại cọc và một khoản tương đương. Khoản bù này đã bỏ (chốt 05/11/2026, đã được trưởng nhóm xác nhận) vì Phiếu v1.4 không có nó: thù lao người nuôi chỉ giảm theo bậc tỷ lệ sống, và khoản bù làm lệch đẳng thức trong ví dụ của Phiếu (tổng chi trả cộng thù lao bằng đúng doanh thu). Nay giao trễ hoặc giao sai loại, sai cỡ đi theo luồng khiếu nại hay trả hàng ở TL-31 và chỉ hoàn tiền của phần kg bị ảnh hưởng: lúc giao, khách chỉ nhận và trả theo kg cân của phần đúng cam kết (phần còn lại âm thì Lô hoàn phần chênh); phát hiện sau khi nhận thì khách khiếu nại hoặc trả hàng trong hạn đổi trả và được hoàn từ tài khoản của Lô (bảng complaint của code, cách giải quyết Refund). Khi lỗi phía bán đã được xác nhận, việc khách không nhận phần hàng đó không tính là ca mất cọc. Cần rà soát lại theo Phiếu v1.4: khi bỏ khoản bù, mẫu hợp đồng đặt trước phải ghi rõ cách xử lý tiền cọc khi phía bán giao trễ hoặc giao sai; người có chuyên môn pháp luật cần xác nhận.
Ai chịu: tiền hoàn cho khách chi từ tài khoản của Lô và làm giảm doanh thu của đơn đó; không có dòng “bồi thường do lỗi vận hành” và không trừ gì vào thù lao Operator ngoài bậc giảm theo tỷ lệ sống (Phiếu v1.4). Phần doanh thu mất đi do mọi bên chịu theo công thức chung; chế tài riêng với Operator là điểm uy tín (TL-25). Nếu lỗi do bên vận chuyển thì Operator tự đòi lại theo hợp đồng riêng của họ (BR-52), nằm ngoài hệ thống.
Bằng chứng sai cỡ: số con và số kg được cân và ghi vào biên bản giao ngay lúc nhận (TL-31); sai loại hay sai cỡ phát hiện sau đó thì khách gửi ảnh trong hạn đổi trả. Operator không đồng ý thì vụ việc đi theo luồng khiếu nại ở TL-31.
Bất khả kháng (thiên tai, lệnh phong toả), khách sai địa chỉ hoặc vắng nhà không tính là lỗi phía bán. Những trường hợp đó chỉ hoàn theo quy tắc thường.
Nền tảng không bỏ tiền bù và không phát voucher. Mỗi vụ giao trễ hoặc giao sai được xác nhận làm lô đó không còn được tính là lô sạch trong chỉ số M5 của điểm uy tín (TL-25). Đây là đòn bẩy của nền tảng, thay cho khoản bù đã bỏ.
Dữ liệu không thêm bảng mà thêm cột planned cho sales_order, cùng một bất biến mới cho bộ kiểm thử quyết toán:
-- planned: đơn đặt trước sỉ là dbo.sales_order với order_type = 'BulkPreOrder' (code hiện chỉ có Retail, PreOrder, Offtake); deposit_amount, placed_at, status đã có ALTER TABLE dbo.sales_order ADD crab_count INT NULL, estimated_kg DECIMAL(12,3) NULL, weighed_kg DECIMAL(12,3) NULL, transit_loss_kg DECIMAL(12,3) NULL, balance_vnd DECIMAL(18,0) NULL;  -- planned -- status của BulkPreOrder theo State Machine Figure 4.17 (cùng danh sách ở TL-29): PendingPayment | DepositPaid | Confirmed (planned) | Packed | Shipping | Delivered | Completed; kết thúc khác: Cancelled | Refunded (planned) | Forfeited (planned) | Returned; giá mỗi kg lấy từ batch.price_per_kg_vnd (planned), khoá khi mở gọi vốn -- bất biến: doanh thu vào quyết toán --   = đơn Completed (đã giao, qua hạn đổi trả) + cọc Forfeited (mỗi khoản một lần) + đơn InvoicedSale + đơn hàng cuối -- cọc ở DepositPaid hoặc Confirmed KHÔNG BAO GIỜ nằm trong doanh thu
Ghi nhận doanh thu theo BR-04: tiền cọc đã về tài khoản nhưng CHƯA là doanh thu. Khi khách trả đủ phần còn lại và đơn qua hạn đổi trả, cả cọc lẫn phần còn lại cùng thành doanh thu; khi cọc bị mất, riêng cọc thành doanh thu, đúng một lần; cọc được hoàn thì không bao giờ vào. Lô chỉ được chuyển sang Chờ quyết toán khi mọi đơn đặt trước đã ở trạng thái cuối (Completed, Forfeited, Refunded, Returned, hoặc Cancelled với đơn chưa cọc), đơn có hoá đơn và đơn hàng cuối đã thu tiền (Completed), và không còn khiếu nại hay yêu cầu trả hàng nào chưa xử lý xong (TL-14).
Hạn mức số cua đặt trước được giữ bằng đúng khuôn của mục 6.3: một dòng hạn mức cho mỗi Lô, khoá bằng SELECT … WITH (UPDLOCK, ROWLOCK) trong giao dịch khi tạo đơn đặt trước, với ràng buộc CHECK tổng đã giữ và đã cọc không vượt hạn mức.
7. Đo lường
Chỉ số | Cách tính | Ngưỡng mong muốn | Ý nghĩa khi lệch
Số lần bán vượt hạn mức | Đếm số lần tổng số con đã cọc của một Lô vượt số cua đặt trước được | 0 tuyệt đối | Khác 0 nghĩa là ràng buộc CHECK đã bị gỡ hoặc có đường ghi dữ liệu đi vòng qua giao dịch chuẩn
Tỷ lệ giữ chỗ thành đơn đã cọc | Số giữ chỗ chuyển sang Deposited chia tổng số giữ chỗ tạo ra | Trên 60% | Thấp nghĩa là cửa sổ 15 phút quá ngắn, hoặc luồng thanh toán bằng mã QR đang có trở ngại
Thời gian trung bình từ giữ chỗ tới khi tiền cọc về | Trung bình khoảng cách giữa hai mốc đó | Dưới 6 phút | Gần chạm 15 phút nghĩa là cửa sổ cần nới ra, nếu không sẽ có khách chuyển tiền xong mới biết mất chỗ
Số giữ chỗ quá hạn chưa được nhả | Đếm bản ghi còn Active mà expires_at đã qua | Dưới 5 tại mọi thời điểm | Cao nghĩa là tác vụ nền đang không chạy; suất bị giữ oan và việc đặt trước của Lô bị chặn
Tỷ lệ khách gặp thông báo hết suất khi đặt | Số lần tạo giữ chỗ thất bại chia tổng số lần thử | Dưới 10% | Cao nghĩa là suất đang bị giữ oan quá nhiều, cần rút ngắn cửa sổ hoặc xem lại luồng thanh toán
Kiểm thử 50 lượt đặt cọc đồng thời | Số lần chạy kiểm thử 50 lượt đồng thời mà tổng đã giữ và đã cọc vượt hạn mức | 0 | Khác 0 là lỗi chặn phát hành (NFR toàn vẹn của Phiếu v1.4)
8. Điều không được làm
Không gỡ ràng buộc CHECK để chạy nhanh hơn hoặc để xử lý một ca lệch. Đó là toàn bộ phần bảo đảm an toàn của thiết kế. Gỡ nó đi thì mọi lập luận trong tài liệu này mất hiệu lực.
Không cho phép bất kỳ đường ghi dữ liệu nào cập nhật held_crab_count và deposited_crab_count ngoài giao dịch chuẩn ở mục 6.3. Một kịch bản quản trị sửa tay là đủ để phá bất biến.
Không tự khôi phục giữ chỗ khi tiền về muộn. Suất có thể đã được người khác giữ, và khôi phục chính là cách tạo ra bán vượt.
Không gộp hạn mức của nhiều Lô để tăng số con đặt được, dù điều đó tiện cho khách. BR-63 cấm, và nó là điều kiện để doanh thu quy về đúng Lô.
Không dùng số con đang bị giữ như một con số để quảng bá kiểu “sắp hết suất”. Con số đó gồm cả lượt bỏ dở nên không phản ánh nhu cầu thật, và dùng nó để thúc khách là một hành vi gây hiểu nhầm.
Không để mã VietQR của một đơn sống lâu hơn giữ chỗ của đơn đó. Mã sống lâu hơn là nguồn gốc của mọi khoản tiền về muộn phải hoàn trả.
Không tính tiền cọc đặt trước vào doanh thu trước khi đơn được giao và qua hạn đổi trả, hoặc cọc bị mất, và không giải ngân tiền cọc cho chi phí nuôi. Cọc là tiền của khách cho tới lúc đó.
Không thêm khoản bù hay bồi thường nào ngoài Phiếu v1.4, dù chi từ Revenue Pool, từ thù lao Operator hay từ nền tảng. Lỗi của phía bán đi qua khiếu nại, trả hàng và điểm uy tín (TL-31, TL-25).
9. Giới hạn và việc cần làm tiếp
9.1 Những điều chưa được kiểm chứng
Cửa sổ 15 phút lấy theo mặc định giữ tồn của đơn hàng trong code (Orders:ReservationMinutes) cho nhất quán, chưa đo trên hành vi thật của khách sỉ. Khách mua cua không giống nhà đầu tư góp vốn về mức độ cân nhắc, nên con số này nhiều khả năng cần đổi.
Thiết kế giả định một đơn đặt trước có đúng một giữ chỗ, đúng theo BR-67. Nếu về sau cho một đơn đặt nhiều loại hay hạng cua của CÙNG một Lô thì phải xem lại: khi đó một đơn có nhiều giữ chỗ và phải quyết định giữ được một phần thì xử lý ra sao.
Chưa đo hiệu năng của khoá dòng khi nhiều khách cùng tranh hạn mức của một Lô. Phiếu v1.4 đặt mốc 50 lượt đồng thời; ở quy mô này gần như chắc chắn không thành vấn đề, nhưng chưa có số liệu.
Quy tắc chia khi thu hoạch thiếu (ca lệch 2) chưa được thử. Đây là ca duy nhất mà số cua thật giảm sau khi đã nhận cọc, và nó là ca dễ viết sai nhất.
Tỷ lệ cọc, số lượng tối thiểu mỗi đơn và tỷ lệ đặt trước tối thiểu là tham số Admin cấu hình (Phiếu v1.4), chưa đo trên khách thật. Cách tính số cua đặt trước được của Lô (đề xuất: từ số con giống đã khoá) và cách quy đơn theo kg ra số con cần trưởng nhóm xác nhận.
9.2 Việc cần làm tiếp
Viết bộ kiểm thử đồng thời theo NFR của Phiếu v1.4: bắn 50 lượt đặt cọc song song, mỗi lượt 5 con, vào một Lô chỉ còn 20 con đặt trước được, và kiểm tra đúng 4 lượt được giữ, 46 lượt bị từ chối, tổng đã giữ không vượt hạn mức. Đây chính là phần chứng minh mà Phiếu đăng ký đề tài yêu cầu, nên nó phải chạy được trước hội đồng chứ không chỉ nằm trong tài liệu.
Dùng lại prototype giữ chỗ của TL-17 thay vì viết mới, và ghi rõ trong mã nguồn rằng hai chỗ dùng chung một khuôn, để người sửa sau biết sửa một chỗ là phải xem chỗ kia.
Đo thời gian thật từ lúc sinh mã VietQR tới lúc thông báo ngân hàng về, trên ít nhất ba ngân hàng, rồi chốt lại cửa sổ giữ chỗ theo số liệu đó thay vì theo mặc định hiện có trong code.
Thiết kế màn hình đặt trước trên trang Lô (mở từ bản đồ trại) hiển thị số con còn đặt được, số lượng tối thiểu và tỷ lệ cọc, kèm đồng hồ đếm ngược của giữ chỗ để khách biết mình có bao lâu để chuyển cọc.
Viết kiểm thử cho đặt trước: thu hoạch thiếu hàng thì chia theo thứ tự thời điểm cọc và hoàn cọc phần không giao; tổng doanh thu vào quyết toán cộng đúng mỗi khoản cọc bị mất một lần và không cộng cọc đang giữ; Lô không mở thì hoàn đủ cọc.
Code hiện vẫn giữ tồn theo niêm yết sau thu hoạch (stock_reservation trên product_listing, giữ 15 phút) và đặt trước theo kg trên niêm yết khi Lô ở InProduction (trần v_batch_commitment_cap chung với bao tiêu). Đặt trước theo số con khi Lô đang gọi vốn, hạn mức số cua đặt trước và tỷ lệ đặt trước tối thiểu là phần planned.
