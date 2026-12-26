# CrabShare: Business Rule nháp theo mô hình bán mới

> Bản nháp ngày 18/12/2026, cập nhật 19/12/2026: thêm BR-N38 đến BR-N40 (tiền thức ăn); chốt thêm BR-N04, BR-N09, BR-N18, BR-N21, BR-N32, BR-N33; thêm BR-N31 đến BR-N33; thêm mục J: Nhân viên kiểm phẩm vừa cân vừa duyệt hạng (BR-N34 đến BR-N37, bổ sung quy trình đổi QC khi không đến trại được), áp dụng cho mọi Lô; đánh dấu BR-049 tạm dùng chờ trại xác nhận số ngày giữ cua tối đa. Nhóm tạm dùng bản này làm Business Rule cho phần bán hàng của **lô P**. Quy tắc nào không nhắc tới ở đây thì vẫn theo Business Rule v1.5. Lô T và lô A giữ nguyên theo v1.5 cho tới khi nhóm quyết định.

## 1. Cách đọc

Mỗi quy tắc có một trạng thái:

| Trạng thái | Nghĩa |
|---|---|
| Đã chốt | Nhóm đã quyết. Làm theo được |
| Tạm dùng | Tạm làm theo cách này, có thể đổi |
| Chờ chốt | Nội dung ghi ở đây là đề xuất. Chưa làm theo |

Mã **BR-xxx** là quy tắc đang có trong v1.5 được sửa lại. Mã **BR-Nxx** là quy tắc mới, mã tạm; khi phát hành chính thức sẽ đánh số lại.

Từ dùng trong bản này:

| Từ | Nghĩa |
|---|---|
| Bao tiêu | Nhà đầu tư của Lô đặt mua trước cua của chính Lô đó, có cọc, khi Lô đang gọi vốn |
| Cua Đạt | Cua được duyệt hạng và đủ độ chắc thịt, hoặc đủ gạch với cua gạch |
| Cua loại 2 | Cua được duyệt nhưng Chưa đạt. Không phải cua bị loại bỏ |
| Rao bán | Đưa cua đã phân hạng lên trang web để khách sỉ đặt mua |
| Hạn bán | 14 ngày rao bán với giá gốc |
| Đợt giảm giá | 7 ngày bán thêm với giá giảm 20%, sau khi nhà đầu tư biểu quyết |

## 2. Luồng của lô P

1. Người nuôi tạo Lô: khai chi phí, giá cua Đạt, tỷ lệ giảm của loại 2, số ngày nuôi, hạn nhận hàng bao tiêu.
2. Admin duyệt. Các số trên bị khoá và Lô mở gọi vốn.
3. Nhà đầu tư góp vốn, ai muốn thì đăng ký bao tiêu và cọc 20%.
4. Đủ vốn tối thiểu thì Lô mở. Không đủ thì hoàn toàn bộ vốn và cọc.
5. Mua nguồn, nhận cua, lưu nuôi, giải ngân theo mốc.
6. Thu hoạch: người nuôi bắt cua đưa tới trạm, Nhân viên kiểm phẩm tới trại cân và duyệt hạng từng con. Cua Đạt được gán cho đơn bao tiêu trước.
7. Nhà đầu tư nhận hàng bao tiêu trong hạn, hoặc mất cọc.
8. Cua còn lại được rao bán cho khách sỉ với giá gốc trong 14 ngày.
9. Sắp hết hạn bán mà còn cua: nhà đầu tư biểu quyết giảm 20% và bán thêm 7 ngày, hoặc dừng bán và chia cua.
10. Vẫn còn cua sau đợt giảm giá: chia cua cho các nhà đầu tư.
11. Đủ điều kiện đóng bán thì quyết toán.

## 3. Quy tắc

### A. Tạo và duyệt Lô

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-044 | Trước khi nhận vốn, trang gọi vốn công bố: giá cua Đạt theo từng khoảng cân, tỷ lệ giảm giá loại 2, số ngày bán và hạn nhận hàng bao tiêu. Trang cũng ghi rõ cua bán không hết có thể bị giảm giá 20% hoặc được chia bằng hiện vật, và không có mức giá tối thiểu nào được cam kết. Lô không có bên cam kết thu mua. | Công bố giá sàn và bên cam kết thu mua | Đã chốt |
| BR-045 | Mọi giá là số nguyên dương VND. Lô P không dùng giá sàn: giá chỉ giảm qua đợt giảm giá đã biểu quyết. | Giá sàn không cao hơn chào giá thấp nhất | Tạm dùng |
| BR-049 | Người nuôi khai số ngày nuôi. **Mọi Lô có hạn bán 14 ngày**, người nuôi không chọn. | Khai số ngày bán, không giới hạn giá trị | Tạm dùng (chờ trại xác nhận giữ cua tối đa 21 ngày) |
| BR-N01 | Thức ăn và điện nước trong Chi phí chuẩn tính trên **số ngày nuôi cộng 7 ngày bán**. Từ ngày bán thứ 8 tới khi bán xong hoặc chia cua, kể cả 7 ngày giảm giá (ngày 15 đến 21), **người nuôi tự chịu** (sửa 19/12/2026). Cua giống tính một lần. | Không có | Đã chốt |
| BR-N38 | **Người nuôi chỉ nhập giá dự kiến của 1 kg thức ăn tươi** (cá tạp, ốc…), không phải nộp báo giá. Máy tính số kg = số con × cỡ giữa khoảng cân đầu vào × mức ăn mỗi ngày × (số ngày nuôi + 7 ngày bán), rồi nhân với giá ra tiền. Ví dụ 100 con cỡ 200–250 g, nuôi 30 ngày: 22,5 kg × 7% × 37 ngày = 58,3 kg; giá 30.000 đ/kg thì tiền thức ăn là 1.749.000 đ, khoảng 473 đ/con/ngày. | Người nuôi nhập tổng tiền | Đã chốt |
| BR-N39 | Mức ăn mỗi ngày mặc định **7% khối lượng cua**. Chỉ Admin đổi được, trong khoảng 5–10%. Nguồn: FAO, sổ tay nuôi cua (Technical Paper 567), mục 9.3.3, trang 61: 7–10%; giáo trình nuôi cua biển, Đại học Cần Thơ, mục 4.2.3, trang 101: 5–10%. | Không có | Đã chốt |
| BR-N40 | Giá 1 kg thức ăn không được cao hơn **mức tối đa do Admin đặt** (ban đầu 70.000 đ/kg). Quá mức thì không lưu được và hệ thống nêu rõ lý do. Khi có từ 5 Lô đã duyệt trở lên, giá lệch quá 20% so với giá giữa của các Lô đó thì nhắc Admin, không chặn. | Không có | Đã chốt |
| BR-N02 | Giá loại 2 = giá cua Đạt cùng khoảng cân × (100% − tỷ lệ giảm loại 2). **Admin đặt khoảng cho phép trong trang Tham số**, ban đầu từ 10% đến 20%, mặc định 15%. **Người nuôi chọn một số trong khoảng đó** cho từng Lô. Hệ thống kiểm tra khi người nuôi gửi duyệt và kiểm tra lại khi Admin duyệt. | Người nuôi tự ghi đơn giá từng lần bán | Đã chốt |
| BR-N03 | Hạn nhận hàng bao tiêu mặc định **3 ngày**. Người nuôi được nhập từ 1 đến 7 ngày khi tạo Lô. | Không có | Đã chốt |
| BR-N04 | Hạn nhận hàng bao tiêu phải kết thúc trước khi mở biểu quyết, tối đa **7 ngày**. | Không có | Đã chốt |
| BR-053, BR-054 | Khi Admin duyệt, khoá thêm: tỷ lệ giảm loại 2, số ngày bán, hạn nhận hàng bao tiêu. Muốn đổi thì huỷ Lô và tạo Lô mới. | Khoá chi phí, chào giá, giá sàn, bậc thù lao | Đã chốt |

### B. Gọi vốn và mở Lô

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-056 | Trang gọi vốn hiện vốn đã góp, cơ cấu vốn và **số con đã được bao tiêu**. Một người bao tiêu toàn bộ sản lượng thì phải thấy rõ điều đó. Không hiện lợi nhuận kỳ vọng. | Hiện giá sàn, bên cam kết thu mua, tỷ lệ đặt trước | Đã chốt |
| BR-077 | Hết hạn gọi vốn, Lô mở khi vốn đã xác nhận ≥ vốn tối thiểu khả thi. Bao tiêu không phải là điều kiện mở Lô. | Cần thêm tỷ lệ đặt trước tối thiểu | Đã chốt |
| BR-079 | Lô không mở thì hệ thống tự hoàn 100% vốn góp và 100% cọc bao tiêu cùng lúc. | Hoàn vốn và cọc của khách | Đã chốt |

### C. Đăng ký bao tiêu

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-085 | Chỉ nhà đầu tư có khoản góp đã xác nhận ở chính Lô đó được bao tiêu, và chỉ khi Lô đang gọi vốn. Khách sỉ không đặt trước. Nhà đầu tư đặt, trả cọc và nhận cua ngay trong khu Nhà đầu tư; khu Khách hàng không có phần đặt trước. | Khách đặt trước khi lô P đang gọi vốn | Đã chốt |
| BR-086 | Lô đã mở thì không nhận thêm bao tiêu. | Không nhận đặt trước mới; cua dư bán qua đơn có hoá đơn hoặc đơn hàng cuối | Đã chốt |
| BR-N05 | Chỉ bao tiêu **cua Đạt**, theo khoảng cân, theo số con hoặc số kg. Giá là giá công khai đã khoá, không giảm riêng cho ai. | Đặt theo quy cách và hạng tối thiểu | Đã chốt |
| BR-N06 | Tổng bao tiêu của cả Lô tối đa **50% số con được cấp vốn**, làm tròn xuống; từng khoảng cân cũng tối đa 50% số con chào bán của khoảng cân đó. Thu hoạch không đủ số con đã đặt thì cọc của phần thiếu được trả lại: trừ vào phần còn phải trả, còn dư thì chuyển khoản hoàn; không giao được con nào thì hoàn hết cọc. Phần còn lại bù cho cua chết và cua lệch khoảng cân. Admin chỉnh mức này trong trang Tham số, Lô đang gọi vốn giữ mức lúc mở gọi vốn. Một người vẫn được góp 100% vốn và lấy hết phần được bao tiêu; muốn mua thêm thì mua cua dư như mọi khách hàng. | Không có | Đã chốt (sửa 19/12/2026) |
| BR-092 | Cọc bao tiêu = 20% × giá trị ước tính. Giá trị ước tính = số con × khối lượng quy đổi × giá mỗi kg. | Công thức giữ nguyên | Đã chốt |
| BR-093, BR-095 | Cọc tách khỏi vốn góp, chưa phải doanh thu và không dùng để nuôi cua. Tiền mua cua phải là **tiền mới**, không được trừ vào vốn đã góp. | Giữ nguyên | Đã chốt |
| BR-094 | Người nuôi của Lô và bên liên quan không được bao tiêu ở Lô đó. | Cấm đặt trước | Đã chốt |
| BR-096 | Huỷ bao tiêu trước khi Lô mở thì được hoàn đủ cọc. Lô đã mở mà huỷ thì mất cọc. | Huỷ sau khi cọc thì mất cọc | Đã chốt (sửa 19/12/2026) |

### D. Nhận hàng bao tiêu và mất cọc

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-160 | Cua Đạt được gán cho đơn bao tiêu trước khi rao bán, đơn cọc trước được ưu tiên. Cua đã gán mà chết thì **tự gỡ khỏi đơn và tìm con thay** cùng khoảng cân. Không có con thay thì đơn thành giao thiếu. Được giao khoảng cân gần nhất nếu nhà đầu tư đồng ý. | Đã có ý gỡ và gán lại khi cua chết; thiếu thì giao hạng cao hơn | Đã chốt |
| BR-N07 | Nhà đầu tư phải nhận **hết số cua thực có** của đơn bao tiêu, không được nhận một phần. Cua chết, hỏng khi giao, hoặc khiếu nại được chấp nhận thì không tính tiền và không coi là từ chối nhận. | Không có | Đã chốt |
| BR-166, BR-167 | Phần còn lại = tiền hàng − toàn bộ cọc, kể cả cọc của những con bị thiếu. Chỉ khi kết quả âm, hệ thống mới hoàn phần chênh. | Công thức giữ nguyên | Đã chốt |
| BR-169 | Quá hạn nhận hàng mà không nhận, hoặc không trả phần còn lại, thì mất cọc. Cọc vào doanh thu của Lô đúng một lần. Người bỏ cọc vẫn được chia doanh thu theo tỷ lệ vốn. | Mất cọc; cua bán tiếp qua đơn có hoá đơn | Đã chốt |
| BR-N08 | Cua của đơn mất cọc được rao lại với **giá gốc** trong hạn bán. Cua này chỉ giảm giá khi cả Lô vào đợt giảm giá. | Người nuôi tự ghi đơn giá bán lại | Tạm dùng |
| BR-N09 | Thu hoạch thiếu mà nhà đầu tư vẫn bỏ cọc thì mất toàn bộ tiền cọc, không hoàn phần của số con thiếu (chốt lại 20/12/2026). | Không có | Đã chốt |

Ví dụ BR-166: bao tiêu 50 con, giá trị ước tính 20.000.000 đ, cọc 4.000.000 đ. Thu hoạch được 40 con, tiền hàng 16.000.000 đ. Nhà đầu tư trả thêm 12.000.000 đ.

Ví dụ BR-N09: bao tiêu 50 con, cọc 4.000.000 đ, thu hoạch được 40 con và nhà đầu tư không nhận. Mất cả 4.000.000 đ tiền cọc.

Ví dụ BR-N08: giá gốc 400.000 đ/kg, cọc đã mất tương ứng 80.000 đ/kg. Bán lại được giá gốc thì Lô thu 480.000 đ/kg (120%). Phải bán trong đợt giảm giá thì Lô thu 320.000 + 80.000 = 400.000 đ/kg (100%).

### E. Rao bán cho khách sỉ

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-N10 | Khi mọi con đã có kết quả phân hạng, Lô chuyển sang đang bán. Cua Đạt chưa gán cho bao tiêu và cua loại 2 được rao bán. Hạn bán đếm từ lúc này. | Số ngày bán tính từ khi thu hoạch xong | Đã chốt |
| BR-N11 | Trang rao bán hiện, theo từng khoảng cân và loại, **số con còn mua được**: không gồm cua đã gán, đang giữ chỗ, đã bán hoặc đã chết. | Không có | Đã chốt |
| BR-159, BR-177 | Cua loại 2 bán qua trang rao bán theo giá loại 2. Cua ngoài quy cách chỉ bán khi Lô có chào giá cho quy cách này. Cua bị loại bỏ không được bán. | Cua dưới chuẩn chỉ bán qua đơn có hoá đơn | Đã chốt |
| BR-N12 | Giá rao bán là giá đã khoá khi Lô mở gọi vốn, không đổi trong hạn bán. | Giá không đổi (BR-088) | Đã chốt |
| BR-087 | Chỉ khách sỉ đã hoàn tất hồ sơ được mua. Mỗi đơn từ **10 con** trở lên và không vượt số con đang rao. Cả Lô còn dưới 10 con thì khách phải mua hết phần còn lại. | Có mức tối thiểu, không có quy tắc cho phần lẻ cuối | Đã chốt |
| BR-N13 | Mỗi khách chỉ có một đơn chưa trả cọc trong một Lô. | Không có | Đã chốt |
| BR-090 | Đơn rao bán giữ cua trong **2 giờ**. Quá hạn mà chưa cọc thì đơn tự huỷ và cua trở lại trang rao bán. | Giữ 15 phút | Đã chốt |
| BR-N30 | Người nuôi của Lô và bên liên quan không được mua cua rao bán của Lô đó. | Không có | Tạm dùng |
| BR-N14 | Khách tự đặt trên web và cọc 20%. Người nuôi xác nhận rồi lập chuyến giao. Khách trả phần còn lại khi nghiệm thu. | Giống luồng đặt trước | Đã chốt |
| BR-N15 | Đơn bao tiêu và đơn rao bán dùng chung luồng giao hàng, cân hai lần, nghiệm thu và khiếu nại của v1.5. Khiếu nại được chấp nhận thì trừ vào phần còn lại. | Đã có cho đơn đặt trước | Đã chốt |

### F. Biểu quyết và giảm giá

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-182 | Hết hạn bán mà còn cua thì nhà đầu tư biểu quyết một trong hai: (a) **giảm 20% và bán thêm 7 ngày**; (b) **dừng bán và chia cua**. | Biểu quyết khi bên cam kết không mua | Đã chốt |
| BR-211 | Mỗi phiếu có trọng số bằng **tỷ lệ vốn góp**. Bên có nhiều vốn hơn thắng. Vốn bằng nhau thì xét số người. Người nuôi và bên liên quan không được biểu quyết. Trang kết quả hiện cả tỷ lệ vốn và số người của mỗi bên. | Tính theo vốn, chưa nói khi hoà | Đã chốt |
| BR-N16 | Thời gian biểu quyết là **2 ngày**. Hệ thống gửi email cho mọi nhà đầu tư có quyền. | Không quy định | Đã chốt |
| BR-N17 | Biểu quyết mở vào **2 ngày cuối của hạn bán**, nếu lúc đó còn cua. Trong 2 ngày này vẫn bán giá gốc. Bán hết thì huỷ biểu quyết. | Không có | Đã chốt |
| BR-N18 | Không ai bỏ phiếu, hoặc hoà cả vốn lẫn số người, thì chọn phương án giảm giá. | Không có | Đã chốt |
| BR-N19 | Đợt giảm giá kéo dài 7 ngày từ khi có kết quả biểu quyết. Trang Lô hiện nổi bật mức giảm và số ngày còn lại. Mỗi Lô tối đa một đợt. | Không có | Đã chốt |
| BR-N20 | Trong đợt giảm giá, mọi cua còn lại, kể cả loại 2 và cua bỏ cọc, giảm 20% trên giá đang áp dụng. Không con nào bị giảm hai lần mức 20%. | Không có | Tạm dùng |
| BR-N21 | Chống khách chờ giảm giá: trang Lô chỉ ghi ngày hết hạn bán, không báo trước khả năng giảm giá; mua trong đợt giảm giá phải trả trước 100% và từ 20 con mỗi đơn; khách đã để 2 đơn quá hạn cọc ở Lô này thì không được mua trong đợt giảm giá. | Không có | Đã chốt |
| BR-N31 | **Mua luôn phần lẻ.** Nếu sau đơn này Lô còn ít hơn số con tối thiểu của một đơn (10 con trong hạn bán, 20 con trong đợt giảm giá) thì khách phải mua hết phần còn lại, hoặc giảm số lượng để phần còn lại đủ một đơn. Lô chỉ còn ít hơn mức tối thiểu thì đơn phải lấy hết. | Không có | Tạm dùng |
| BR-N22 | Nhà đầu tư của Lô không được mua cua của Lô đó trong đợt giảm giá. Muốn lấy cua thì bao tiêu từ đầu, hoặc mua giá gốc trong hạn bán. | Không có | Đã chốt |

Ví dụ BR-N31, đợt giảm giá còn 47 con: khách được mua từ 20 đến 27 con (còn lại ít nhất 20 con), hoặc mua hết 47 con. Không được mua 30 con, vì 17 con còn lại không đủ một đơn.

### G. Chia cua cho nhà đầu tư

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-N23 | Nhà đầu tư chọn chia cua, hoặc hết đợt giảm giá mà còn cua, thì cua còn lại được chia cho các nhà đầu tư. Người nuôi lên đơn gửi cua về. **Nhà đầu tư phải nhận**, sau đó tự bán hoặc tự dùng. | Không chia hiện vật | Đã chốt |
| BR-N24 | Chia theo tỷ lệ vốn, tính bằng **giá trị** (kg × giá đã giảm). Không cắt con cua. Ai nhận dư thì bị trừ, ai nhận thiếu thì được cộng bằng tiền khi quyết toán; tổng bù trừ bằng 0. | Không có | Tạm dùng |
| BR-N25 | Đến trại nhận thì miễn phí. Giao tận nơi thì **người nhận trả phí**, trừ vào tiền quyết toán của người đó; không đủ để trừ thì trả trước khi giao. Cua chết sau khi đã bàn giao thì người nhận chịu. | Không có | Tạm dùng |
| BR-N26 | Nhà đầu tư chọn cách nhận trước khi chia: chọn ngay lúc bỏ phiếu, hoặc trong 2 ngày cuối của đợt giảm giá. Có ba cách: đến trại lấy, giao về địa chỉ, uỷ quyền người khác nhận. Không chọn thì giao về địa chỉ trong hồ sơ. **Giao mà không ai nhận** thì trại bán số cua đó trong 2 ngày, không bán cho người nuôi hoặc bên liên quan; tiền thu được, sau khi trừ phí, thuộc về nhà đầu tư đó. Không bán được thì huỷ, không bồi hoàn. | Không có | Tạm dùng |
| BR-N32 | **Địa chỉ của nhà đầu tư.** Không bắt nhập khi đăng ký tài khoản hoặc góp vốn. Bắt buộc có địa chỉ đã ghim bản đồ và số điện thoại khi nhà đầu tư chọn giao tận nơi, dù là hàng bao tiêu hay cua được chia. Địa chỉ ngoài bán kính giao của Lô thì chỉ được chọn đến trại lấy hoặc uỷ quyền người khác nhận. | Chỉ khách đặt hàng mới cần địa chỉ | Đã chốt |
| BR-N33 | **Lịch giao cua được chia.** Trại chia cua trong 1 ngày sau khi hết đợt giảm giá, hoặc sau khi biểu quyết chọn chia cua, rồi đề xuất ngày giờ giao trong 2 ngày tiếp theo. Nhà đầu tư xác nhận hoặc xin đổi giờ một lần, trong 24 giờ. Không trả lời thì giao theo lịch của trại. | Không có | Đã chốt |
| BR-N27 | Cua đã chia ghi 0 đồng doanh thu, vì Lô không thu được tiền. | Không có | Tạm dùng |

### H. Đóng bán và quyết toán

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-183 | Điều kiện 1 đổi thành: mọi con cua đã được giao, bán, **chia cho nhà đầu tư**, ghi chết hoặc huỷ. Điều kiện 3 bỏ phần đơn hàng cuối. Các điều kiện khác giữ nguyên. | Chưa có trạng thái chia cua | Đã chốt |
| BR-185 | Doanh thu thực thu gồm: đơn bao tiêu và đơn rao bán đã qua hạn đổi trả, đơn có hoá đơn khi thanh lý sớm, tiền cọc bị mất. | Có đơn hàng cuối | Đã chốt |
| BR-N28 | Chi phí 7 ngày bán nằm trong Chi phí chuẩn nên theo đúng BR-190: bán xong sớm thì phần chưa dùng thuộc người nuôi. | Mọi phần tiết kiệm thuộc người nuôi | Đã chốt |
| BR-N29 | **Bỏ** khoản dự phòng của nhà đầu tư cho 7 ngày giảm giá (sửa 19/12/2026). Chi phí đợt này do người nuôi tự chịu theo BR-N01, để có động lực bán hết sớm. | Không có | Đã chốt |

### I. Tham số do Admin cấu hình

Theo BR-218, giá trị mới chỉ áp cho Lô mở gọi vốn sau ngày hiệu lực. Lô đang chạy giữ giá trị cũ.

| Tham số | Giá trị ban đầu | Trạng thái |
|---|---|---|
| Tỷ lệ giảm loại 2: thấp nhất, cao nhất, mặc định | 10%, 20%, 15% | Đã chốt |
| Mức ăn mỗi ngày (% khối lượng cua) | 7%, chỉ đặt từ 5% đến 10% | Đã chốt |
| Giá tối đa của 1 kg thức ăn tươi | 70.000 đ/kg | Đã chốt |
| Số ngày bán của mỗi Lô; số ngày bán đầu do vốn góp trả | 14 ngày; 7 ngày | Đã chốt |
| Tỷ lệ cọc | 20% | Đã chốt |
| Thời gian giữ đơn rao bán | 2 giờ | Đã chốt |
| Số con tối thiểu mỗi đơn | 10 con | Đã chốt |
| Thời gian biểu quyết | 2 ngày | Đã chốt |
| Mức giảm và số ngày của đợt giảm giá | 20%, 7 ngày | Đã chốt |
| Số con tối thiểu mỗi đơn trong đợt giảm giá | 20 con | Đã chốt |

### J. Cân và duyệt phân hạng

Mục này áp dụng cho mọi Lô, không riêng lô P.

| Mã | Quy tắc | Trong v1.5 | Trạng thái |
|---|---|---|---|
| BR-N34 | **Nhân viên kiểm phẩm được phân cho Lô vừa cân vừa duyệt hạng.** Chỉ người này được mở lượt đo, bắt đầu cân, cân lại, huỷ lượt và nhập số đo tay. Người nuôi bắt cua đưa tới trạm, trông coi thiết bị và chỉ xem kết quả. | Người nuôi cân, Nhân viên kiểm phẩm chỉ duyệt | Đã chốt |
| BR-N35 | Nhân viên kiểm phẩm phải **điểm danh có mặt tại trại** thì mới cân được. Hệ thống ghi người và giờ điểm danh. | Không có | Đã chốt |
| BR-N36 | Trạm đang được giữ để cân một Lô thì không nhận việc khác cho tới khi trả trạm. Lô thử trạm không đem bán nên người nuôi vẫn tự cân để kiểm tra thiết bị. | Không có | Đã chốt |
| BR-017, BR-150 | Hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm **ngay khi người nuôi bắt đầu thu hoạch**. Con bị giữ lại vẫn cần Nhân viên kiểm phẩm thứ hai xác nhận. | Phân người cho buổi đo, không nói rõ lúc nào | Đã chốt |
| BR-224 | **Nhân viên kiểm phẩm** mở lượt đo với mã cua trước khi đặt cua vào trạm. Phần còn lại giữ nguyên. | Người nuôi mở lượt đo | Đã chốt |
| BR-N37 | **Đổi Nhân viên kiểm phẩm khi không đến trại được.** Nhân viên kiểm phẩm được phân công bấm báo bận kèm lý do để hệ thống tự bốc thăm ngẫu nhiên một Nhân viên kiểm phẩm khác (loại trừ người cũ). Nếu đã quá hạn chưa điểm danh hoặc hết người khả dụng thì Admin đổi thủ công hoặc đổi khẩn cấp; mọi lần đổi đều ghi nhật ký kiểm toán. | Không có | Đã chốt |

Không đổi: cân lúc nhập cua, cân lúc xuất giao và cân khi khách nhận hàng.

### K. Chốt thêm ngày 20/12/2026

| Mã | Quy tắc | Trạng thái |
|---|---|---|
| BR-N41 | Biểu quyết thanh lý sớm khi đang nuôi gặp sự cố: không ai bỏ phiếu thì **nuôi tiếp**. Hết hạn mà dưới 50% vốn bỏ phiếu thì gia hạn một lần 24 giờ kèm email nhắc, sau đó chốt theo phiếu đã có. | Đã chốt |
| BR-N42 | Lô giữ hộp trống từ lúc gửi duyệt. Hai lô không được giữ cùng một hộp. Lô bị từ chối, trả sửa hoặc huỷ thì nhả hộp. | Đã chốt |
| BR-N43 | Lô không mở thì hệ thống tự gửi hoàn 100%, gồm cả người đã trả tiền nhưng chưa ký xong hợp đồng. Lệnh lỗi mới báo Admin. | Đã chốt |
| BR-N44 | Lô mới không có quỹ dự phòng sự cố. | Đã chốt |
| BR-N45 | Trại giao thiếu cua thì không chi khoản hỗ trợ 10% cho người mua; vẫn hoàn cọc phần thiếu. | Đã chốt |
| BR-N46 | Từ chối hồ sơ trại: Admin chọn phần sai, chủ trại chỉ sửa được phần đó rồi gửi lại. | Đã chốt |
| BR-N47 | Nhà đầu tư góp sai số tiền: hệ thống lập lệnh hoàn đủ số đã nhận, gửi email, vẫn giữ chỗ đến hạn. | Đã chốt |
| BR-N48 | Cua chết hàng loạt: Admin phải chọn Nuôi tiếp hoặc Dừng khi đóng cảnh báo. | Đã chốt |
| BR-N49 | Đơn có hoá đơn và đơn hàng cuối: số kg lấy từ lần cân phân hạng, người nuôi không nhập. | Đã chốt |
| BR-N50 | Đơn có hoá đơn bán cua loại 2 theo đúng giá của BR-N02, hệ thống tính sẵn, người nuôi không nhập giá. Muốn bán rẻ hơn thì nhà đầu tư phải biểu quyết. Lô thanh lý sớm thì người nuôi tự đặt giá. | Đã chốt |
| BR-N51 | Lô không chào giá khoảng cân của con cua thì lấy giá khoảng nhỏ hơn gần nhất có giá; không có nữa thì lấy khoảng nhỏ nhất. Lô cũ chưa có tỷ lệ giảm thì dùng mức mặc định 15%. | Tạm dùng |

## 4. Quy tắc bỏ ở lô P

| Mã trong v1.5 | Nội dung cũ | Lý do bỏ |
|---|---|---|
| BR-078 | Đơn nào được tính vào tỷ lệ đặt trước | Không còn tỷ lệ đặt trước tối thiểu |
| BR-097 | Giữ cọc của đơn huỷ trong lúc gọi vốn | Huỷ trước khi Lô mở thì hoàn cọc ngay (sửa 19/12/2026) |
| BR-179, BR-180, BR-181 | Đơn hàng cuối cho bên cam kết thu mua | Không còn bên cam kết thu mua |

## 5. Việc phải xong trước khi bản này có hiệu lực

1. Hỏi trại: cua giữ trong hộp được bao nhiêu ngày sau thu hoạch. Trường hợp dài nhất là 14 ngày bán cộng 7 ngày giảm giá, tổng 21 ngày. TL-23 ghi rõ chưa có số liệu này.
2. Người hướng dẫn đồng ý sửa Phiếu đăng ký, gồm cả phần kiểm thử của câu hỏi nghiên cứu RQ1.
