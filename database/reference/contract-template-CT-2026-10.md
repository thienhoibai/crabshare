^^ CỘNG HOÀ XÃ HỘI CHỦ NGHĨA VIỆT NAM
^^ Độc lập - Tự do - Hạnh phúc
^> Lập trên nền tảng CrabShare, ngày {{contract.day}} tháng {{contract.month}} năm {{contract.year}}

# HỢP ĐỒNG HỢP TÁC KINH DOANH NUÔI CUA THEO LÔ
^ (Hợp đồng hợp tác giữa các nhà đầu tư trong nước, không thành lập pháp nhân)
^ Số: {{contract.no}} · Lô: {{batch.batch_code}} · Mẫu: CT-2026-10

Căn cứ Bộ luật Dân sự số 91/2015/QH13, các Điều 504 đến 512 về hợp đồng hợp tác;
Căn cứ Luật Đầu tư số 143/2025/QH15 và Nghị định số 96/2026/NĐ-CP quy định chi tiết và hướng dẫn thi hành một số điều của Luật Đầu tư, về đầu tư theo hình thức hợp đồng hợp tác kinh doanh giữa các nhà đầu tư trong nước;
Căn cứ Luật Giao dịch điện tử số 20/2023/QH15 và Nghị định số 23/2025/NĐ-CP quy định về chữ ký điện tử và dịch vụ tin cậy;
Căn cứ Điều khoản sử dụng nền tảng CrabShare và Bản công bố rủi ro mà Bên B đã đọc và xác nhận trước khi góp vốn;
Căn cứ nhu cầu và khả năng của các bên.

Hợp đồng này được lập dưới dạng điện tử trên nền tảng CrabShare và được các bên ký số theo Điều 24, giữa:

### BÊN A: BÊN NUÔI (đơn vị thực hiện Lô)
|-----------|----------------|
| Tên | {{operator.legal_name}} |
| Mã số thuế | {{operator.tax_code}} |
| Địa chỉ trại nuôi | {{operator.farm_address}} |
| Người đại diện | {{operator.representative}} |
| Điện thoại | {{operator.phone}} |
| Tài khoản nhận giải ngân và thù lao | {{operator.payout_account}} |

### BÊN B: NHÀ ĐẦU TƯ
|-----------|----------------|
| Họ và tên | {{investor.full_name}} |
| Giấy tờ định danh | {{investor.id_or_tax_code}} |
| Địa chỉ liên hệ | {{investor.address}} |
| Điện thoại | {{investor.phone}} |
| Tài khoản nhận tiền | {{investor.payout_account}} |

Bên A và Bên B sau đây gọi riêng là "Bên", gọi chung là "Các Bên".
**Đơn vị điều phối, không phải một Bên:** nền tảng CrabShare cung cấp mẫu hợp đồng, lập bản nháp, điều phối ký số, lưu hồ sơ, ra lệnh và đối soát thanh toán. **Tổ chức trung gian thanh toán** giữ tài khoản riêng của Lô theo Điều 3.
Các Bên thống nhất ký Hợp đồng với các điều khoản sau:

## TÓM TẮT ĐIỀU KHOẢN THƯƠNG MẠI CỐT LÕI
|-----------|----------------|
| Mã và tên Lô | {{batch.batch_code}}: {{batch.title}} |
| Loại cua & chu kỳ RAS | {{batch.crab_type}} · {{batch.cycle_days}} ngày ({{batch.holding_mode}}) |
| Sản lượng kế hoạch | {{batch.planned_quantity}} con |
| Chi phí chuẩn mỗi con | {{batch.standard_cost_per_crab}} đồng |
| Vốn mục tiêu | {{batch.target_capital}} đồng |
| Vốn tối thiểu khả thi | {{batch.min_viable_capital}} đồng |
| Tỷ lệ đặt trước tối thiểu để mở Lô | {{param.min_preorder_pct}}% |
| Các mốc giải ngân | {{batch.milestones}} |
| Bậc thù lao Bên A | {{batch.remuneration_tiers}} |
| Giá sàn xả lô cuối vụ & Đầu ra | {{batch.floor_price_per_kg}} đồng/kg · {{batch.committed_buyer}} |
| Phí nền tảng | {{batch.platform_fee_rate_pct}}% doanh thu thực thu |

## Điều 1. Giải thích từ ngữ
1. **Lô:** một vụ nuôi cua do Bên A thực hiện theo kế hoạch tại Phụ lục 1, mã {{batch.batch_code}}.
2. **Chi phí chuẩn:** ngân sách sản xuất trực tiếp của Lô theo kế hoạch chi phí đã được duyệt và khoá tại Phụ lục 1.
3. **Vốn đã xác nhận:** tổng các khoản góp của Lô đã đủ tiền và đủ chữ ký tại thời điểm đóng gọi vốn.
4. **Tỷ lệ vốn của Bên B:** số tiền góp của Bên B chia cho Vốn đã xác nhận.
5. **Số con được cấp vốn:** phần nguyên của Vốn đã xác nhận chia cho Chi phí chuẩn mỗi con.
6. **Doanh thu thực thu:** tiền bán cua của Lô đã về Tài khoản của Lô, gồm đơn đặt trước đã giao và qua hạn đổi trả, đơn có hoá đơn, tiền cọc khách bỏ và đơn hàng cuối, sau khi trừ các khoản đã hoàn cho khách.
7. **Quỹ doanh thu (Revenue Pool):** Doanh thu thực thu trừ phí nền tảng và Chi phí chuẩn trừ.
8. **Tỷ lệ sống:** 1 trừ (số con chết trong vụ chia cho số con nhận đạt kiểm đầu vào trong Số con được cấp vốn). Cua chết khi vận chuyển đi bán không tính vào Tỷ lệ sống nhưng làm giảm doanh thu.
9. **Tài khoản của Lô:** tài khoản riêng mở cho Lô tại tổ chức trung gian thanh toán. Tiền của các Lô không trộn lẫn.
10. **Giá sàn cuối vụ và bên thu mua:** mức đơn giá tối thiểu trên mỗi kg được khoá khi duyệt Lô để bảo vệ tài sản chung khi bán phần cua thương phẩm còn lại cuối vụ (qua đơn bán sỉ trên nền tảng hoặc bên cam kết thu mua nếu có).
11. **Ngày hiệu lực:** ngày Lô mở theo khoản 3 Điều 4.

## Điều 2. Mục đích, đối tượng và thời hạn hợp tác
1. Các Bên hợp tác nuôi và bán cua theo Lô để cùng hưởng kết quả và cùng chịu rủi ro theo Hợp đồng này, không thành lập pháp nhân mới.
2. Thông tin Lô:
|-----------|----------------|
| Mã và tên Lô | {{batch.batch_code}}: {{batch.title}} |
| Loại cua | {{batch.crab_type}} |
| Sản lượng kế hoạch | {{batch.planned_quantity}} con |
| Hình thức nuôi | {{batch.holding_mode}} |
| Số ngày nuôi dự kiến | {{batch.cycle_days}} ngày kể từ ngày nhận cua |
| Địa điểm nuôi | {{operator.farm_address}} |
| Hạn gọi vốn | {{batch.funding_deadline}} |
| Ngày nhận cua dự kiến | {{batch.expected_receipt_date}} |
3. Mỗi nhà đầu tư của Lô ký với Bên A một hợp đồng cùng mẫu và cùng điều khoản; các hợp đồng này cùng tạo thành nhóm hợp tác của Lô. Bên B không chọn hàng, hộp hay con cua cụ thể.
4. Thời hạn hợp tác: từ khi Hợp đồng đủ chữ ký đến khi Lô đóng (mọi lệnh chi sau quyết toán đã thành công), hoặc đến khi Hợp đồng chấm dứt theo Điều 21. Bên A thông báo và giải trình trên nền tảng khi ngày thu hoạch lệch khỏi kế hoạch.

## Điều 3. Đóng góp của các Bên và thanh toán vốn góp
1. Bên B góp {{contribution.amount}} đồng ({{contribution.amount_words}}) bằng tiền.
2. Bên A góp cơ sở nuôi, hệ thống hộp và lọc tuần hoàn, nguồn điện dự phòng, nhân công và kinh nghiệm kỹ thuật, và tự chịu phần chi phí cố định không giảm theo số con. Theo quy tắc tách biệt vai trò của nền tảng, Bên A là đơn vị vận hành Lô và không góp vốn tiền mặt với tư cách nhà đầu tư vào Lô.
3. Vốn góp trả một lần, đủ số tiền, bằng mã thanh toán (VietQR hoặc cổng VNPay) vào Tài khoản của Lô; không chia đợt. Mỗi mã thanh toán có nội dung chuyển khoản riêng và hết hạn cùng lúc với lượt giữ chỗ ({{param.hold_minutes}} phút).
4. Tiền chuyển sai số tiền, hoặc tiền đến khi giữ chỗ đã hết hạn, được hoàn lại sau khi đối soát. Tiền chuyển sai nội dung hoặc sai tài khoản đến mức không khớp được khoản thu nào thì không được tính là vốn góp và chờ quản trị viên đối soát.
5. CrabShare không nhận và không giữ tiền của các Bên. Vốn góp, tiền bán cua, tiền hoàn và tiền chi trả của Lô chỉ đi qua Tài khoản của Lô.

## Điều 4. Xác nhận khoản góp, mở Lô và hoàn vốn
1. Khoản góp của Bên B được xác nhận khi đã nhận đủ tiền và Hợp đồng đã đủ chữ ký của hai Bên. {{batch.signing_order}}
2. Hết hạn gọi vốn mà khoản góp chưa đủ tiền hoặc chưa đủ chữ ký thì khoản góp không được tính vào Vốn đã xác nhận, phần đã trả được hoàn đủ và Hợp đồng chấm dứt.
3. Khi Vốn đã xác nhận đạt 100% Vốn mục tiêu và tỷ lệ đặt trước đạt mức tại điểm (b), Bên A hoặc quản trị viên có thể mở Lô sớm. Nếu không, Lô mở khi hết hạn gọi vốn và đạt cả hai điều kiện: (a) Vốn đã xác nhận không thấp hơn vốn tối thiểu khả thi {{batch.min_viable_capital}} đồng; (b) tỷ lệ đặt trước không thấp hơn {{param.min_preorder_pct}}%.
4. Lô không mở, hoặc Lô bị huỷ trước khi mở, thì vốn góp được hoàn 100% tự động, không cần Bên B yêu cầu, và Hợp đồng chấm dứt; không Bên nào phải bồi thường cho Bên kia vì lý do này.
5. Lô mở thì Bên A chỉ mua và nuôi Số con được cấp vốn; phần vốn lẻ không đủ một con được hoàn cho các nhà đầu tư theo Tỷ lệ vốn.
6. Sau khi khoản góp được xác nhận, Bên B không rút vốn. Vốn chỉ được hoàn trước khi quyết toán trong các trường hợp nêu tại Điều này, khi Lô không thể triển khai sau chốt vốn và khi thanh lý sớm theo Điều 12.

## Điều 5. Tỷ lệ vốn
1. Tỷ lệ vốn của Bên B được tính theo công thức:
>> Tỷ lệ vốn của Bên B = {{contribution.amount}} đồng ÷ Vốn đã xác nhận của Lô
   Tỷ lệ này được chốt tại thời điểm đóng gọi vốn và không ghi trước bằng một phần trăm cố định, vì tổng vốn chưa biết khi ký.
2. Khi đóng gọi vốn, nền tảng lập Phụ lục 3 ghi Vốn đã xác nhận, Tỷ lệ vốn của Bên B, Số con được cấp vốn và phần vốn lẻ được hoàn, gửi cho hai Bên và lưu kèm Hợp đồng. Phụ lục 3 chỉ ghi kết quả tính theo công thức đã ký, không thay đổi điều khoản.
3. Tỷ lệ vốn dùng để chia kết quả, phân bổ lỗ và tính trọng số biểu quyết.

## Điều 6. Tài sản của Lô
1. Kể từ Ngày hiệu lực, đàn cua của Lô, cua đã thu hoạch chưa bán và quyền thu tiền bán cua của Lô là tài sản chung theo phần của các nhà đầu tư đã góp vốn vào Lô theo Tỷ lệ vốn; Bên A trực tiếp giữ, chăm sóc và vận hành theo phạm vi uỷ quyền tại Điều 7.
2. Không phân chia tài sản chung trước khi chấm dứt hợp tác, trừ trường hợp thanh lý sớm theo Điều 12.
3. Bên A không được: (a) dùng tài sản của Lô để bảo đảm cho nghĩa vụ không thuộc Lô; (b) trộn cua của Lô với cua của Lô khác hoặc của Bên A; (c) di chuyển cua giữa các hộp hoặc ra khỏi trại mà không ghi sự kiện trên nền tảng; (d) bán toàn bộ hoặc chuyển đàn cua cho người khác ngoài phạm vi Điều 7.
4. Sau thu hoạch, cua được tách riêng theo Lô; mỗi đơn hàng chỉ chứa cua của một Lô và có mã QR truy về trại và Lô.

## Điều 7. Uỷ quyền vận hành cho Bên A
1. Các nhà đầu tư của Lô giao cho Bên A quản lý, nuôi giữ và tự thực hiện các việc thường ngày sau, không cần xin ý kiến từng người: nhận và thả cua theo Số con được cấp vốn; chăm sóc, cho ăn, xử lý kỹ thuật; ghi nhận cua chết, loại bỏ xác cua; thu hoạch, phân hạng, bảo quản; giao đơn đặt trước theo giá đã khoá; lập đơn bán sỉ có hoá đơn thu tiền trực tiếp vào Tài khoản của Lô đối với cua dưới chuẩn, cua của khách bỏ cọc, hoặc phần cua thương phẩm còn dư với đơn giá không dưới giá sàn {{batch.floor_price_per_kg}} đồng/kg (hoặc lập đơn hàng cuối cho bên cam kết thu mua nếu Lô có chỉ định); thu tiền vào Tài khoản của Lô.
2. Các việc làm thay đổi bản chất hoặc phần lớn giá trị tài sản của Lô phải có quyết định tập thể theo Điều 12, gồm: thanh lý sớm; bán xả phần cua còn lại thấp hơn mức giá sàn đã khoá (hoặc khi bên cam kết thu mua đã chỉ định từ chối mua); chuyển đàn cua sang cơ sở hoặc chủ thể khác; thay người nuôi giữa vụ.
3. Uỷ quyền có hiệu lực đến khi Lô đóng. Các Bên cam kết không chấm dứt uỷ quyền giữa vụ, trừ khi Bên A vi phạm nghiêm trọng theo khoản 2 Điều 20 hoặc theo quyết định tập thể; bên chấm dứt trái cam kết này phải bồi thường thiệt hại phát sinh.
4. Mọi việc định đoạt tài sản của Lô được ghi thành sự kiện trên nền tảng (người làm, thời điểm, số lượng, ảnh hoặc chứng từ). Sự kiện không sửa xoá được; sai sót được sửa bằng sự kiện đính chính.

## Điều 8. Chi phí chuẩn và cơ sở quyết toán
1. Chi phí chuẩn của Lô là {{standard_cost.total}} đồng theo kế hoạch chi phí phiên bản {{standard_cost.version_no}}, khoá ngày {{standard_cost.locked_on}}. Chi phí chuẩn mỗi con là {{batch.standard_cost_per_crab}} đồng. Chi tiết tại Phụ lục 1.
2. Cơ sở quyết toán: {{batch.settlement_basis}}. Quyết toán trừ Chi phí chuẩn của Số con được cấp vốn (Chi phí chuẩn trừ), không giảm theo số cua chết, trừ phần bị loại do lỗi của Bên A theo khoản 6 Điều 11.
3. Phần tiết kiệm so với Chi phí chuẩn thuộc Bên A; phần chi vượt Chi phí chuẩn do Bên A tự trả.
4. Sau khi Lô được duyệt, Chi phí chuẩn, chào giá, giá sàn và bậc thù lao không sửa được.

## Điều 9. Giải ngân theo mốc
1. Chi phí chuẩn được giải ngân từ Tài khoản của Lô vào tài khoản nhận tiền đã xác minh của Bên A theo các mốc tại Phụ lục 2:
>> Số tiền mốc = Tỷ lệ của mốc × Chi phí chuẩn mỗi con × Số con được cấp vốn
2. Tới mỗi mốc, nền tảng kiểm bằng chứng của mốc. Đủ bằng chứng thì quản trị viên duyệt và ra lệnh chi; thiếu bằng chứng thì mốc chờ.
3. Mốc giữa vụ chỉ được duyệt khi có biên bản thăm trại do nhân viên kiểm phẩm được phân công ngẫu nhiên lập tại trại trong ứng dụng, kèm ảnh có vị trí, giờ máy chủ và số hộp.
4. Chi phí chuẩn phục vụ sản xuất được giải ngân theo đúng tiến độ và bằng chứng của từng đợt tại Phụ lục 2; thù lao công nuôi của Bên A chỉ được tính và chi khi quyết toán theo Điều 11.

## Điều 10. Bán hàng và giá
1. Cua được phân hạng theo bộ quy tắc nội bộ tham chiếu tiêu chuẩn T/SCFA 0014-2024. Kết quả phân hạng không phải chứng nhận chất lượng.
2. Giá bán mỗi kg theo từng quy cách, giá sàn cuối vụ và đầu ra cuối vụ ({{batch.committed_buyer}}) được khoá khi Lô được duyệt (Phụ lục 2). Giá đã gồm giao hàng trong bán kính {{batch.delivery_radius_km}} km.
3. Lô bán qua đơn đặt trước B2B mở xuyên suốt quá trình gọi vốn và nuôi (khách đặt cọc {{param.deposit_pct}}%), đơn bán sỉ có hoá đơn và đơn hàng cuối vụ. {{batch.sale_period}}, phần cua thương phẩm còn dư ngoài đơn đặt trước được bán trực tiếp qua đơn bán sỉ có hoá đơn trên nền tảng hoặc cho bên cam kết thu mua (nếu có) với đơn giá không dưới giá sàn {{batch.floor_price_per_kg}} đồng/kg.
4. Mức giá sàn {{batch.floor_price_per_kg}} đồng/kg là ngưỡng bảo vệ tài sản chung của Lô; việc bán phần cua còn lại với đơn giá thấp hơn {{batch.floor_price_per_kg}} đồng/kg (hoặc xử lý khi bên cam kết thu mua đã chỉ định không mua) phải được các nhà đầu tư chấp thuận bằng quyết định tập thể theo Điều 12. Bên A và CrabShare không cam kết hay bảo đảm lợi nhuận tài chính, không bảo lãnh đầu ra và không bù chênh lệch giá.
5. Mọi tiền bán cua của Lô chỉ được thu vào Tài khoản của Lô.

## Điều 11. Phí nền tảng, quyết toán và chia kết quả
1. Phí nền tảng = {{batch.platform_fee_rate_pct}}% × Doanh thu thực thu, tính một lần khi quyết toán và chuyển từ Tài khoản của Lô cho CrabShare. Phí không trừ vào vốn góp; vụ lỗ vẫn tính phí trên Doanh thu thực thu.
2. Quỹ doanh thu được tính theo công thức:
>> Quỹ doanh thu = Doanh thu thực thu − Phí nền tảng − Chi phí chuẩn trừ
3. Thù lao của Bên A = tỷ lệ thù lao của bậc ứng với Tỷ lệ sống (Phụ lục 2) × Quỹ doanh thu, chỉ khi Quỹ doanh thu dương, làm tròn xuống tới đồng. Với cùng Quỹ doanh thu, Tỷ lệ sống thấp hơn không cho thù lao cao hơn.
4. Quỹ doanh thu không âm:
>> Bên B nhận = Vốn góp + Tỷ lệ vốn × (Quỹ doanh thu − Thù lao Bên A)
5. Quỹ doanh thu âm:
>> Phần lỗ của Bên B = Tỷ lệ vốn × |Quỹ doanh thu|, tối đa bằng Vốn góp; Bên B nhận = Vốn góp − Phần lỗ
   Bên A không có thù lao và chịu phần lỗ còn lại, nếu có. CrabShare không chịu lỗ. Không Bên nào bị gọi góp thêm vốn.
6. Bên A cam kết có nguồn điện dự phòng và phản hồi cảnh báo khẩn trong 30 phút. Nếu cua chết vì Bên A không có điện dự phòng như đã cam kết hoặc bỏ qua cảnh báo khẩn, thì Chi phí chuẩn của số con chết vì lỗi đó không được tính vào Chi phí chuẩn trừ, các mốc chưa chi của số con đó bị giữ lại, và phần đã giải ngân vượt số được tính phải hoàn vào Tài khoản của Lô. Không có lỗi của Bên A thì thiệt hại là rủi ro chung, chia theo khoản 4 và khoản 5 Điều này. Kết luận có lỗi hay không dựa trên nhật ký hệ thống và giải trình của Bên A, được ghi vào nhật ký kiểm toán.
7. Mỗi Lô quyết toán độc lập; không chuyển lãi hay lỗ sang Lô khác. Tiền tính bằng số nguyên đồng; phần chia làm tròn theo phương pháp phần dư lớn nhất để tổng khớp tới đồng.
8. Lô chờ quyết toán khi: mọi con cua đã được giao, bán, ghi chết hoặc huỷ; mọi đơn hàng đã kết thúc và thu đủ tiền; mọi khoản hoàn cho khách đã xong; đã hết hạn đổi trả ({{param.return_window_hours}} giờ) và không còn khiếu nại đang mở; không còn giao dịch chưa đối soát.
9. Nền tảng công bố bảng quyết toán đề xuất; Bên B có {{settlement.feedback_days}} ngày để phản hồi. Phát hiện sai số liệu thì bảng được tính lại, công bố lại và hạn phản hồi tính lại từ lần công bố mới. Hết hạn mà không còn phản hồi chưa xử lý, quản trị viên duyệt khi số dư Tài khoản của Lô khớp tổng số tiền cần chi. Bảng đã duyệt không sửa được.
10. Sau khi duyệt, tổ chức trung gian thanh toán chi theo lệnh: phần Chi phí chuẩn chưa giải ngân và thù lao cho Bên A, khoản chi trả cho từng nhà đầu tư, phí nền tảng cho CrabShare. Lệnh chi thất bại được gửi lại sau khi sửa thông tin tài khoản, không lập lệnh mới cho cùng khoản.

## Điều 12. Quyết định tập thể và thanh lý sớm
1. Quyết định tập thể dùng cho: thanh lý sớm; chấp thuận bán phần cua còn lại thấp hơn mức giá sàn (hoặc khi bên cam kết thu mua không mua); các việc tại khoản 2 Điều 7.
2. Mỗi phiếu có trọng số bằng Tỷ lệ vốn của người bỏ phiếu. Bên liên quan của Bên A không được biểu quyết ở quyết định có xung đột lợi ích.
3. Thời gian biểu quyết mặc định là {{batch.vote_hours}} giờ. Quyết định được thông qua ngay khi phần vốn đồng ý vượt một nửa tổng vốn có quyền biểu quyết. Hết thời gian, phần vốn của bên nào lớn hơn thì bên đó thắng; hai phần vốn bằng nhau thì bên có nhiều người biểu quyết hơn thắng; bằng nhau cả về số người thì quyết định không được thông qua. Không có phiếu hợp lệ nào thì quyết định không được thông qua.
4. Thanh lý sớm (dịch bệnh, thiên tai, chết hàng loạt): cua còn lại được bán qua đơn có hoá đơn; các mốc chưa giải ngân dừng lại; phần vốn chưa giải ngân được hoàn cho nhà đầu tư trước khi tính Quỹ doanh thu; Bên A chỉ được giải ngân thêm phần Chi phí chuẩn đã phát sinh có chứng từ.
5. Riêng biểu quyết thanh lý sớm: hết thời gian đầu mà phần vốn đã tham gia dưới {{batch.vote_min_turnout_pct}}% tổng vốn có quyền biểu quyết thì biểu quyết được gia hạn một lần thêm {{batch.vote_extension_hours}} giờ, sau đó chốt theo khoản 3.
6. Biểu quyết tự mở theo tỷ lệ sống. Mốc áp dụng cho Lô này: {{batch.survival_vote_thresholds}}. Khi Lô có mốc áp dụng thì thực hiện như sau:
   a) Tỷ lệ sống lũy kế bằng số cua còn sống chia cho số con nhận chính thức sau khi chốt nhận cua. Cua chết không được thay bằng cách thả thêm để đổi tỷ lệ này.
   b) Khi tỷ lệ sống xuống bằng hoặc thấp hơn một mốc chưa xử lý, nền tảng tự mở một biểu quyết thanh lý sớm. Mỗi mốc dùng một lần; một lần đánh giá vượt nhiều mốc chỉ mở một biểu quyết tại mốc thấp nhất đã tới. Một Lô chỉ có một biểu quyết đang mở.
   c) Đồng ý nghĩa là thanh lý sớm số cua còn sống. Không đồng ý nghĩa là tiếp tục nuôi.
   d) Trong lúc còn biểu quyết thanh lý sớm đang mở, các mốc chưa chi tạm dừng giải ngân. Bên A vẫn chăm sóc đàn cua, ghi nhận cua chết và bổ sung bằng chứng.
   đ) Khi các mốc đã dùng hết hoặc kết quả là tiếp tục nuôi, Bên A chỉ được đề nghị biểu quyết lại khi có thêm cua chết hợp lệ hoặc có sự cố nghiêm trọng mới có bằng chứng.

## Điều 13. Quyền và nghĩa vụ của Bên A
### 1. Quyền
a) Nhận giải ngân Chi phí chuẩn theo mốc và nhận thù lao theo Điều 11;
b) Tự quyết định các biện pháp kỹ thuật nuôi trong phạm vi Điều 7;
c) Hưởng phần tiết kiệm so với Chi phí chuẩn.
### 2. Nghĩa vụ
a) Nuôi đúng Số con được cấp vốn tại địa điểm đã khai, theo quy trình kỹ thuật; ghi nhật ký chăm sóc trong ứng dụng; chụp ảnh trực tiếp của hộp cho mỗi lần thả cua hoặc ghi nhận cua chết;
b) Duy trì camera và cảm biến nước của Lô gửi dữ liệu lên nền tảng; xử lý khi thiết bị mất kết nối;
c) Duy trì nguồn điện dự phòng và phản hồi cảnh báo khẩn trong 30 phút;
d) Thông báo trên nền tảng trong 24 giờ khi có sự cố ảnh hưởng tới đàn cua, như dịch bệnh, chết hàng loạt, mất điện kéo dài, thiên tai;
đ) Lưu chứng từ chi phí và cung cấp đủ bằng chứng của từng mốc;
e) Tuân thủ các điều cấm tại khoản 3 Điều 6;
g) Thực hiện nghĩa vụ hoá đơn và thuế đối với việc bán cua của Lô theo pháp luật;
h) Chịu trách nhiệm trước bên thứ ba về các nghĩa vụ phát sinh từ việc vận hành trại, như nhân công, nhà cung cấp, môi trường;
i) Chịu chi phí cố định và phần chi vượt Chi phí chuẩn;
k) Bảo mật thông tin cá nhân của nhà đầu tư.

## Điều 14. Quyền và nghĩa vụ của Bên B
### 1. Quyền
a) Xem dữ liệu của Lô trên nền tảng: nhật ký chăm sóc, ảnh, số cua chết, dữ liệu thiết bị, các lần giải ngân và doanh thu;
b) Nhận thông báo về sự cố, mốc giải ngân và quyết toán;
c) Biểu quyết theo Điều 12 và phản hồi bảng quyết toán theo Điều 11;
d) Nhận khoản chi trả theo Điều 11 và được hoàn vốn theo Điều 4;
đ) Yêu cầu gói chứng cứ khi có tranh chấp.
### 2. Nghĩa vụ
a) Góp đủ vốn đúng hạn theo Điều 3;
b) Cung cấp thông tin định danh và tài khoản nhận tiền chính chủ, cập nhật khi thay đổi;
c) Không rút vốn sau khi khoản góp được xác nhận;
d) Không can thiệp vào việc vận hành thường ngày của Bên A trong phạm vi Điều 7;
đ) Tự kê khai và nộp thuế đối với thu nhập của mình;
e) Giữ bí mật thông tin không công khai của Lô.

## Điều 15. Vai trò của CrabShare và tổ chức trung gian thanh toán
1. CrabShare không phải một Bên của Hợp đồng, không ký thay, không công chứng hay chứng thực, không bảo lãnh nghĩa vụ của Bên nào và không bảo đảm kết quả của Lô.
2. CrabShare cung cấp mẫu và lập bản nháp hợp đồng; điều phối ký số; xác minh danh tính và tài khoản nhận tiền; ra lệnh và đối soát thanh toán qua tổ chức trung gian; lưu hồ sơ và nhật ký kiểm toán; cung cấp gói chứng cứ.
3. CrabShare chỉ được nhận phí nền tảng theo khoản 1 Điều 11.
4. Thay đổi tài khoản nhận tiền của một Bên chỉ có hiệu lực sau khi được xác minh lại trên nền tảng.

## Điều 16. Rủi ro và giới hạn trách nhiệm
1. Bên B xác nhận đã đọc Bản công bố rủi ro và hiểu rằng nuôi cua có rủi ro dịch bệnh, thời tiết, cua chết, giá bán biến động và người mua không thực hiện cam kết; Bên B có thể mất một phần hoặc toàn bộ vốn góp.
2. Hợp đồng không hứa hẹn lợi nhuận, lợi suất hay thời điểm hoàn vốn. Số liệu, gợi ý giá và hình ảnh trên nền tảng không phải cam kết về kết quả.
3. Kết quả đo và phân hạng bằng thiết bị và trí tuệ nhân tạo có sai số; khi có nghi ngờ, kết quả kiểm tra trực tiếp của nhân viên kiểm phẩm được dùng.
4. Các Bên thoả thuận trách nhiệm tài sản của Bên B đối với kết quả và nghĩa vụ phát sinh từ Lô giới hạn ở số vốn đã góp. Bên A chịu nghĩa vụ đối với bên thứ ba phát sinh từ việc vận hành trại.

## Điều 17. Sự kiện bất khả kháng
1. Sự kiện bất khả kháng là sự kiện xảy ra một cách khách quan, không thể lường trước được và không thể khắc phục được mặc dù đã áp dụng mọi biện pháp cần thiết và khả năng cho phép (Điều 156 Bộ luật Dân sự), như thiên tai, dịch bệnh, hoả hoạn không do lỗi của Bên nào, quyết định của cơ quan nhà nước có thẩm quyền.
2. Bên gặp sự kiện bất khả kháng thông báo trên nền tảng trong 24 giờ kể từ khi biết, kèm bằng chứng, và áp dụng biện pháp hạn chế thiệt hại.
3. Thiệt hại do sự kiện bất khả kháng là rủi ro chung, chia theo Điều 11; các nhà đầu tư có thể biểu quyết thanh lý sớm theo Điều 12.
4. Máy phát dự phòng hỏng dù đã được bảo trì đúng hạn không bị coi là lỗi của Bên A. Không có nguồn điện dự phòng như đã cam kết không được coi là sự kiện bất khả kháng.

## Điều 18. Thuế
1. Phần vốn góp gốc được hoàn trả cho Bên B không phải là thu nhập chịu thuế. Bảng quyết toán ghi số trước thuế và không khấu trừ thuế, trừ trường hợp pháp luật bắt buộc khấu trừ tại nguồn. Trường hợp pháp luật thuế yêu cầu khấu trừ tại nguồn thuế thu nhập cá nhân từ đầu tư vốn (thuế suất 5%), khoản khấu trừ chỉ tính trên phần lợi nhuận dương thực nhận vượt vốn góp gốc của Bên B và được hiển thị thành một dòng riêng trên bảng quyết toán.
2. Mỗi Bên tự kê khai và nộp thuế đối với thu nhập của mình từ Lô. Bên A thực hiện nghĩa vụ hoá đơn và thuế đối với hoạt động bán cua của Lô.

## Điều 19. Thừa kế, mất năng lực và chuyển nhượng
1. Bên B chết hoặc bị Toà án tuyên bố đã chết thì quyền và nghĩa vụ theo Hợp đồng được chuyển cho người thừa kế theo pháp luật; khoản chi trả được giữ trong Tài khoản của Lô cho tới khi người thừa kế xuất trình giấy tờ hợp lệ.
2. Bên B mất hoặc bị hạn chế năng lực hành vi dân sự thì người đại diện theo pháp luật thực hiện quyền và nghĩa vụ thay Bên B.
3. Bên A giải thể, phá sản hoặc không thể tiếp tục nuôi thì các nhà đầu tư quyết định tập thể việc thanh lý sớm hoặc chuyển đàn cua cho người nuôi khác.
4. Bên B không chuyển nhượng phần vốn góp cho người khác khi Lô đang chạy, trừ trường hợp thừa kế.

## Điều 20. Vi phạm hợp đồng
1. Bên vi phạm phải thực hiện đúng nghĩa vụ và bồi thường thiệt hại thực tế do vi phạm gây ra.
2. Vi phạm nghiêm trọng của Bên A gồm: dùng tài sản của Lô để bảo đảm nghĩa vụ riêng; trộn hoặc bán cua của Lô ngoài kế hoạch; khai sai hoặc làm giả bằng chứng của mốc; thu tiền bán cua ngoài Tài khoản của Lô. Khi đó các mốc chưa chi bị dừng, và ngoài việc yêu cầu bồi thường, các nhà đầu tư có thể quyết định tập thể thay người nuôi hoặc thanh lý sớm.

## Điều 21. Sửa đổi và chấm dứt hợp đồng
1. Việc sửa đổi, bổ sung Hợp đồng chỉ thực hiện bằng phụ lục điện tử có chữ ký số của hai Bên. Khi mẫu hợp đồng có phiên bản mới, hợp đồng đã ký vẫn theo phiên bản cũ, trừ khi hai Bên ký lại.
2. Hợp đồng chấm dứt khi:
  a) Khoản góp không được xác nhận trong các trường hợp nêu tại Điều 4;
  b) Lô không mở hoặc bị huỷ trước khi mở;
  c) Lô đóng sau khi mọi lệnh chi đã thành công, tức mục đích hợp tác đã đạt được;
  d) Thanh lý sớm đã xong và đã chi trả;
  đ) Các Bên thoả thuận chấm dứt;
  e) Theo quyết định của cơ quan nhà nước có thẩm quyền.
3. Chấm dứt Hợp đồng không làm mất nghĩa vụ thanh toán, bồi thường, bảo mật và giải quyết tranh chấp đã phát sinh.

## Điều 22. Bằng chứng, dữ liệu và bảo mật
1. Các Bên đồng ý dùng các dữ liệu sau làm chứng cứ: file hợp đồng đã ký; nhật ký chăm sóc, ảnh chụp trong ứng dụng và dữ liệu thiết bị của Lô; biên bản thăm trại; chứng từ chi phí; giao dịch của Tài khoản của Lô; nhật ký kiểm toán chỉ ghi thêm của nền tảng.
2. Dữ liệu trên nền tảng là thông điệp dữ liệu, có giá trị như văn bản và được dùng làm chứng cứ theo Luật Giao dịch điện tử.
3. Dữ liệu cá nhân chỉ được xử lý cho mục đích thực hiện Hợp đồng, theo pháp luật về bảo vệ dữ liệu cá nhân. Mỗi nhà đầu tư chỉ thấy dòng quyết toán của mình và số tổng của Lô; số liệu công khai của Lô không gồm thông tin cá nhân.

## Điều 23. Giải quyết tranh chấp
1. Tranh chấp được giải quyết trước hết bằng thương lượng, hoà giải trong 30 ngày kể từ ngày một Bên gửi yêu cầu qua nền tảng.
2. Không giải quyết được bằng thương lượng, hoà giải thì một Bên có quyền khởi kiện tại Toà án nhân dân có thẩm quyền theo pháp luật Việt Nam.
3. CrabShare cung cấp gói chứng cứ theo yêu cầu của các Bên hoặc của cơ quan có thẩm quyền, không phán xử.

## Điều 24. Hình thức hợp đồng, ký điện tử và hiệu lực
1. Hợp đồng được lập dưới dạng thông điệp dữ liệu (file PDF) và ký bằng chữ ký số theo Luật Giao dịch điện tử. Hai Bên ký số tuần tự trên cùng một thông điệp dữ liệu (file PDF); {{batch.signing_sequence}} và Bên ký sau ký nối tiếp trực tiếp trên đúng phiên bản file đã có chữ ký số của Bên ký trước.
2. Mỗi lần ký tạo một phiên bản file mới. Bản đủ hai chữ ký được lưu nguyên vẹn kèm thời điểm nhận; mỗi Bên tải được bản này trên nền tảng.
3. Khi dịch vụ ký số gián đoạn, hai Bên có thể ký tay bản in; quản trị viên đối chiếu đủ chữ ký và tải bản quét lên; bản quét được lưu như bản ký số.
4. Hợp đồng có hiệu lực từ thời điểm có đủ chữ ký số của hai Bên, hoặc từ khi quản trị viên xác nhận bản quét có đủ chữ ký tay của hai Bên theo khoản 3 Điều này. Quyền và nghĩa vụ về vận hành Lô, giải ngân và quyết toán phát sinh từ Ngày hiệu lực.
5. Các Phụ lục kèm theo là bộ phận không tách rời của Hợp đồng.

[[chu_ky]]

---
## PHỤ LỤC 1. KẾ HOẠCH CHI PHÍ CHUẨN CỦA LÔ
^ Kèm theo Hợp đồng số {{contract.no}}
Kế hoạch chi phí phiên bản {{standard_cost.version_no}}, khoá ngày {{standard_cost.locked_on}}.
|--|-----------|----:|----|-----:|------:|
| STT | Hạng mục | Số lượng | Đơn vị | Đơn giá (đ) | Thành tiền (đ) |
|--|-----------|----:|----|-----:|------:|
{{annex.cost_rows}}
| | **Tổng Chi phí chuẩn** | | | | **{{standard_cost.total}}** |

|-------------|-----:|
| Chi phí chuẩn mỗi con (tổng ÷ {{batch.planned_quantity}} con, làm tròn lên tới đồng) | {{batch.standard_cost_per_crab}} đ |
| Vốn mục tiêu | {{batch.target_capital}} đ |
| Vốn tối thiểu khả thi | {{batch.min_viable_capital}} đ |
| Mức góp tối thiểu của một khoản góp | {{batch.min_contribution}} đ |
| Mức góp tối đa của một nhà đầu tư | {{batch.max_contribution}} |
| Phần lẻ cuối | {{batch.remainder_rule}} |
| Tỷ lệ đặt trước tối thiểu để mở Lô | {{param.min_preorder_pct}}% |
> Chi phí cố định không giảm theo số con (điện, lọc nước, nhân công) do Bên A tự chịu khi Lô không đủ vốn mục tiêu. Bên A đặt vốn tối thiểu khả thi ở số con thấp nhất mà mình vẫn chấp nhận được phần tự chịu đó.

---
## PHỤ LỤC 2. MỐC GIẢI NGÂN, BẬC THÙ LAO VÀ GIÁ BÁN
### 1. Mốc giải ngân Chi phí chuẩn
|--|-----|-----------|---:|-----:|-----|
| Mốc | Tên mốc | Bằng chứng cần có | Tỷ lệ | Số tiền nếu cấp vốn đủ {{batch.planned_quantity}} con (đ) | Thời điểm |
|--|-----|-----------|---:|-----:|-----|
{{annex.milestone_rows}}
> Số tiền thực của mỗi mốc tính lại theo Số con được cấp vốn ghi ở Phụ lục 3.
### 2. Bậc thù lao của Bên A
|-----------|-----:|
| Tỷ lệ sống | Tỷ lệ thù lao trên Quỹ doanh thu |
|-----------|-----:|
{{annex.tier_rows}}
### 3. Chào giá và điều kiện bán sỉ
|-----------|-----:|-----:|
| Quy cách | Khối lượng quy đổi mỗi con | Giá mỗi kg (đ) |
|-----------|-----:|-----:|
{{annex.offer_rows}}

|-------------|--------|
| Giá sàn cuối vụ | {{batch.floor_price_per_kg}} đ/kg |
| Đầu ra cuối vụ | {{batch.committed_buyer}} |
| Bán kính giao hàng đã gồm trong giá | {{batch.delivery_radius_km}} km |
| Tỷ lệ cọc của đơn đặt trước | {{param.deposit_pct}}% |
| Hạn đổi trả | {{param.return_window_hours}} giờ |
| Tỷ lệ phí nền tảng | {{batch.platform_fee_rate_pct}}% doanh thu thực thu |

---
## PHỤ LỤC 3. XÁC NHẬN CHỐT VỐN
^ Nền tảng tự lập khi đóng gọi vốn, gửi cho hai Bên và lưu kèm Hợp đồng số {{contract.no}}
|-------------|--------|
| Thời điểm đóng gọi vốn | ……/……/20…… ……:…… |
| Vốn đã xác nhận của Lô | …………………… đ |
| Vốn góp của Bên B | {{contribution.amount}} đ |
| Tỷ lệ vốn của Bên B | ……………… % |
| Số con được cấp vốn | ……………… con |
| Phần vốn lẻ hoàn cho Bên B | …………………… đ |
| Kết quả mở Lô | Lô mở / Lô không mở |
> Bảng này để trống khi ký vì chưa đóng gọi vốn. Nền tảng tự lập số liệu lúc đóng gọi vốn và hiển thị kèm Hợp đồng cho hai Bên. Phụ lục này chỉ ghi kết quả tính theo Điều 4 và Điều 5, không thay đổi điều khoản của Hợp đồng.

## PHỤ LỤC 4. VÍ DỤ CÁCH TÍNH KHI QUYẾT TOÁN
^ Ví dụ chỉ minh hoạ công thức tại Điều 11, không phải dự báo kết quả của Lô.
Giả sử một Lô có Vốn đã xác nhận 100.000.000 đ, Chi phí chuẩn trừ 100.000.000 đ, phí nền tảng 2%, Bên B góp 5.000.000 đ (Tỷ lệ vốn 5%).
|--------|----------:|--------:|--------:|
| Khoản | Trường hợp 1 | Trường hợp 2 | Trường hợp 3 |
|--------|----------:|--------:|--------:|
| Doanh thu thực thu | 150.000.000 | 60.000.000 | 0 |
| Phí nền tảng 2% | 3.000.000 | 1.200.000 | 0 |
| Quỹ doanh thu | 47.000.000 | −41.200.000 | −100.000.000 |
| Tỷ lệ sống và thù lao Bên A | 90%: 10% = 4.700.000 | không có | không có |
| Phần lỗ của Bên B | 0 | 5% × 41.200.000 = 2.060.000 | 5.000.000 (tối đa bằng vốn góp) |
| **Bên B nhận** | **5.000.000 + 5% × 42.300.000 = 7.115.000** | **2.940.000** | **0** |
> Trường hợp 3: Bên B mất toàn bộ vốn góp nhưng không phải góp thêm; phần lỗ vượt vốn của các nhà đầu tư, nếu có, do Bên A chịu.
