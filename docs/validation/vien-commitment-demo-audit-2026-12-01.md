# Rà soát demo Commitment của Viên

Ngày 01/12/2026. Mốc rà soát `origin/develop` tại `1315b09`. Hai bản Commitment R2 được dùng để đối chiếu kịch bản và trách nhiệm. Tài liệu ghi chờ giảng viên xác nhận. Kết quả dưới đây là kiểm chứng local, còn yêu cầu chạy liền mạch trên staging cần được diễn tập riêng.

## Phạm vi Viên phụ trách

| Mục | Điểm bắt đầu và kết thúc |
|---|---|
| Commitment WF-01, DS-01a/b | Đăng ký và duyệt hộ nuôi → khai trại và hộp → tạo, sửa và duyệt lô P → Funding, khóa chi phí, chào giá và mốc giải ngân. Viên trình bày WF-01, phụ trách F-02 và F-03. F-01 có Khôi phụ trách và là điều kiện đầu vào. |
| Commitment WF-04, F-08 | Lô Sourcing → đơn mua nguồn → phiếu nhận và lô nguồn → QC được phân công kiểm từng con → truy xuất cua đạt và ghi lý do cua loại. |
| Commitment WF-04, F-09 và NFR-03 | Thiết bị gửi dữ liệu → hệ thống nhận, lưu một lần khi gửi lặp, từ chối thiết bị không hợp lệ và xử lý mất kết nối. Khôi trình bày toàn WF-04 và phụ trách F-10. |
| Hồi quy từ test report của Viên | Nhật ký, phiên bản ngưỡng nước, cảnh báo và đối tác. Giữ riêng cảnh báo thiết bị với kết quả nhật ký ngoài khoảng. |

## Kết quả chạy lại

| Hạng mục | Kết quả và bằng chứng |
|---|---|
| Web theo ba cụm cũ | 57 bài Playwright đạt trên `65b9293` với API giả lập. Toàn bộ khác biệt giữa mốc này và `1315b09` nằm ở trạng thái hiển thị định vị. Chạy lại 4 bài onboarding trên đúng `1315b09`, tất cả đạt. |
| API và nghiệp vụ | 216 bài .NET đạt, 0 bỏ qua. Bộ lọc gồm vòng đời lô, xét duyệt hộ, đối tác và giấy tờ, nhập hàng và lưu nuôi, nhận dữ liệu thiết bị, nhật ký và cảnh báo. F-08 kiểm tra người QC không được phân công bị chặn, cua đạt có mã và vùng xuất xứ, cua loại có lý do và không có mã, thả có bằng chứng làm chuyển sang InProduction. |
| WF-01 qua API thật và LocalDB riêng | Tạo tài khoản mới → nộp ảnh thử → Admin duyệt → bổ sung vị trí cho đúng trại → tạo 2 dàn × 20 hộp → tạo lô P → lưu chi phí → yêu cầu sửa → nộp lại → duyệt. Lô `B-e0db47858fe94a1caa` vào Funding, chi phí 500.000 đ/con, v1 Superseded, v2 Locked. Tài khoản lô Open. Các mốc Receipt 80%, MidCycle 5%, Settlement 15%. API chặn sửa điều khoản và chi phí sau khóa. Ảnh thử chỉ kiểm tra đường upload, chưa chứng minh chụp được ảnh thật tại trại. |
| DS-01b qua API thật | Tên pháp lý trống bị chặn 400 khi tạo hồ sơ. Hồ sơ hợp lệ về dữ liệu được gửi, Admin từ chối có lý do, sau đó tạo lô bị chặn `batch.operator_not_approved`. Giá sàn cao hơn chào bán và kế hoạch thiếu dự phòng đều bị chặn. Đã đi tiếp nhánh yêu cầu sửa, duyệt và chặn sửa sau khóa. |
| F-09 qua API thật và LocalDB riêng | Hai mã bản tin nước hợp lệ được nhận 202. Gửi lặp mỗi mã ba lần, xen kẽ bản tin cũ và mới, đều nhận 409. Truy vấn DB thấy mỗi ID đúng một Message Accepted và một WaterReading. Khóa thiết bị lạ bị từ chối 403. Đây là một phần NFR-03. Cần diễn tập camera, trạm đo và webhook tiền theo phạm vi trình bày của từng người. |

## Ưu tiên trước khi trình bày

| Mức | Phát hiện | Xử lý đề xuất |
|---|---|---|
| Cao | **DS-01a có thể chỉ hiện hai mốc.** Lô lưu nuôi có tổng 20 triệu gồm tiền cua và dự phòng vẫn được duyệt nhưng thiếu MidCycle. Code chỉ sinh mốc này nếu có chi phí thức ăn, điện nước hoặc nhân công thuộc lô. Commitment F-03 mong đợi ba mốc mặc định. | Dùng dữ liệu đã chạy qua: 40 × 400.000 đ tiền cua, 1 triệu thức ăn, 3 triệu dự phòng. Sau demo cần thống nhất quy tắc cho lô lưu nuôi có chi phí giữa vụ bằng 0. Không gán tỷ lệ giả để đủ ba mốc. |
| Cao | **Thiếu vị trí xuất hàng nằm trong “Tuỳ chọn thêm”.** Nút đi tiếp không kiểm tra điều kiện này. Đã tái hiện bằng Playwright trên 1315b09: mở liên kết về hồ sơ, sau đó mở lại Tạo Lô từ đầu thì tên chưa lưu bị mất. Nút Back của trình duyệt trong lượt thử vẫn giữ tên. | Đưa trạng thái vị trí và hướng dẫn ngay bước 1. Cho xác nhận tại chỗ hoặc mở luồng riêng mà vẫn giữ bản nháp. GPS và bản đồ vẫn tùy chọn trong đăng ký. |
| Cao | **DS-01b ghi “nộp thiếu tên pháp lý rồi Admin từ chối”, trong khi UI/API chặn trước khi có hồ sơ để duyệt.** | Trình bày thành hai kiểm tra riêng. Bỏ trống tên để thấy chặn tại form. Sau đó gửi một hồ sơ đầy đủ trường và dùng lý do từ chối rõ ràng, chẳng hạn địa chỉ không khớp ảnh demo. |
| Cao | **F-08 diễn đạt giới hạn mua chỉ bằng số đã cấp vốn. BR-098 và code tính thêm phần thả bù từ dự phòng.** | Khi minh họa mua nguồn ban đầu, dùng số con đã cấp vốn. Khi test vượt trần theo code, dùng số lớn hơn cả vốn và phần thả bù. Xác nhận với nhóm cách diễn đạt giới hạn cho lần mua đầu trong tài liệu. |
| Vừa | **Giá tham khảo và MAPE đang có dữ liệu seed.** Bản ghi offer trong DB lưu 390.000–450.000 đ/kg và MAPE 8,40%. Migration điền giá và MAPE theo nhóm cua, size và hạng. | Demo khả năng hiển thị và lưu ảnh chụp giá tham khảo. Chỉ gọi đây là kết quả dự báo trên dữ liệu lịch sử nếu nhóm có tập dữ liệu và kết quả đánh giá tương ứng. |
| Vừa | **Trình tự giữa cam kết và thao tác đã thay đổi.** Commitment mô tả khai nơi, dàn và hộp trước duyệt. Luồng web mới chỉ khai một địa chỉ Trại 1 ở hồ sơ, bổ sung vị trí tùy chọn và chuẩn bị 40 hộp sau khi duyệt trước khi tạo lô. | Dùng đúng thứ tự đang chạy. Đồng bộ kịch bản để giải thích rõ khi nào Admin duyệt hồ sơ và khi nào hộ nuôi khai dữ liệu vận hành. |
| Cần chốt | **Hồ sơ Rejected được sửa nhưng code gửi xét duyệt chỉ nhận Draft.** Chưa có quy tắc cho phép mở lại hay nộp lại hồ sơ hộ nuôi. | Giữ nhánh demo dừng ở Rejected và chặn tạo lô. Chốt khả năng nộp lại trước khi thay đổi trạng thái. |

## Checklist test tay trên staging

- [ ] **DS-01a:** Chuẩn bị một tài khoản hộ nuôi mới, một Admin, bên cam kết thu mua đã xác minh và ảnh demo đúng nội dung. Đăng ký → khai Trại 1 → tải ảnh → gửi → Admin duyệt → đặt ghim nếu thiếu vị trí → thêm hai dàn, mỗi dàn 20 hộp → tạo lô P. Tại màn Admin xác nhận chi phí 20 triệu, 500.000 đ/con, ba mốc tổng 100%, lô Funding và tài khoản Open. Thử sửa chào giá và chi phí đã khóa.
- [ ] **DS-01b:** Bỏ tên pháp lý để thấy form chặn. Dùng hồ sơ demo đủ trường để kiểm tra Admin từ chối có lý do và người bị từ chối không tạo được lô. Trên lô riêng của hộ đã duyệt, thử giá sàn sai, thiếu dự phòng và yêu cầu sửa trước khi duyệt. Kiểm tra hai phiên bản chi phí.
- [ ] **F-08:** Dùng lô Sourcing đã cấp vốn 40 con từ đợt diễn tập WF-02. Kiểm tra nhà cung cấp đã xác minh, QC pool và tài khoản QC được phân công. Tạo đơn 40 con, nhập lô nguồn và ngày thu, QC duyệt 39 và loại 1 với lý do. Mở hồ sơ cua đạt để truy ngược phiếu nhận, lô nguồn và xuất xứ. Thả con đầu tiên theo đường bằng chứng đã chuẩn bị và kiểm tra InProduction.
- [ ] **F-09:** Dùng cảm biến và camera đã đăng ký đúng phạm vi. Xem bản tin lên biểu đồ hoặc hình hộp, phân biệt nguồn thật/giả lập. Thử gửi lặp, thiết bị lạ và quá thời gian offline. Camera của thiết bị hiển thị ở hộp theo F-09. Bằng chứng chụp bằng app và thăm trại thuộc phần phối hợp của Khôi.
- [ ] **Hồi quy nhật ký/cảnh báo/đối tác:** Thử trong khoảng, ngoài khoảng, trùng ngày, phiên bản ngưỡng và luồng Open → Acknowledged → Resolved. Kiểm tra giấy tờ, bên liên quan và Admin xét duyệt.
- [ ] **Để riêng theo quyết định của Viên:** test thiết bị di động thật và KYC mobile là TODO. Tiêu chí tạm dừng hộ nuôi đang hoãn. Thêm trại bổ sung và xét duyệt bằng chứng theo trại còn mở.

## Tham chiếu domain và UX

- GS1 dùng các sự kiện tiếp nhận và dữ liệu định danh lô, nguồn và số lượng để kiểm chứng khả năng truy xuất. Khi demo F-08, nên mở từ cua đã kiểm tới lô nguồn và phiếu nhận. [GS1 Seafood and Aquaculture Traceability](https://ref.gs1.org/guidelines/fish-seafood-traceability/)
- FAO nêu nước, thức ăn, tăng trưởng, tỷ lệ sống và sức khỏe là dữ liệu theo dõi hữu ích. Khi trình bày Nhật ký, dùng khoảng được cấu hình cho lô và nhãn ngoài khoảng của CrabShare. [FAO Mud Crab Culture](https://www.fao.org/4/ba0110e/ba0110e.pdf#page=75)
- GrabMerchant cho nhập địa chỉ rồi đặt ghim đúng điểm. Apple hướng dẫn chỉ xin quyền vị trí tại thời điểm dùng tính năng. Đây là cơ sở giữ GPS tùy chọn và tách địa chỉ khỏi bước xác nhận vị trí. [GrabMerchant](https://help.grab.com/merchant/vi-vn/360027910531) · [Apple HIG](https://developer.apple.com/design/human-interface-guidelines/privacy)
- GOV.UK hướng dẫn cho kiểm tra, sửa dữ liệu trước khi gửi và điền lại dữ liệu sẵn có khi người dùng quay lại. Áp dụng ở bước gửi duyệt và đường bổ sung vị trí giữa lúc soạn lô. [GOV.UK Check Answers](https://design-system.service.gov.uk/patterns/check-answers/)
