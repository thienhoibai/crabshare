# Decisions

Nghiệp vụ người dùng đã chốt. Thêm dòng mới ở cuối mỗi mục, kèm ngày; không xoá dòng cũ, quyết định bị thay thì ghi rõ. Chi tiết từng quy tắc: `docs/research/business-rule-nhap-mo-hinh-ban-moi.md`.

## Tiền thức ăn khi tạo Lô (đã merge vào develop qua PR #375)
- Người nuôi chỉ nhập giá dự kiến 1 kg thức ăn tươi; số kg do máy chủ tính lại, không tin số gửi lên. Không bắt ảnh báo giá (chưa mua gì lúc tạo Lô).
- Mức ăn 7%, giá tối đa 70.000 đ/kg, 14 ngày bán, 7 ngày bán đầu do vốn góp trả: đều là tham số Admin (`FeedPctDefaultPerDay`, `FeedUnitPriceHardMaxVnd`, `SaleDays`, `InvestorSaleDays`, file V092). Không ghi cứng ở web hay mobile; chưa tải được cấu hình thì form chặn lưu.
- 70.000 đ/kg là số quy đổi từ trại hộp ở Hà Nội (khoảng 1.000 đ/con/ngày, 2022), không phải giá có nguồn trực tiếp.
- Lô đã duyệt hoặc đã mở gọi vốn giữ giá trị cũ theo ngày hiệu lực.
- Chưa làm, để sau: người nuôi ghi giá mua thức ăn thật trong nhật ký.

## Phân hạng
- 2026-12-17 — Chỉ còn hai hạng Đạt / Chưa đạt, giá theo khoảng cân. Cua gạch ghi Có / Không; "gạch ít" tính là Không.
- 2026-12-19 — QC được phân công tới trại, điểm danh, rồi vừa cân vừa duyệt. Người nuôi không cân khi phân loại nữa. Cân nhập, cân xuất, cân khi khách nhận giữ nguyên người làm cũ.
- 2026-12-19 — Khi QC được phân công cân phân hạng không đến trại được: tận dụng cơ chế bốc thăm đổi QC sẵn có (QC báo bận kèm lý do để hệ thống tự bốc ngẫu nhiên QC khác, loại trừ QC cũ); nếu quá hạn chưa điểm danh hoặc hết người trong pool thì Admin đổi thủ công/khẩn cấp và ghi audit log.

## Bao tiêu (đã code)
- 2026-12-18 — Chỉ nhà đầu tư đã góp vốn vào Lô được bao tiêu, cọc 20%, giá bằng giá công khai của Lô. Chỉ bao tiêu cua Đạt. Cọc tách riêng khỏi vốn nuôi; Lô bị huỷ thì hoàn 100%.
- 2026-12-18 — Bao tiêu là tuỳ chọn, không phải điều kiện mở Lô; mở Lô chỉ xét vốn.
- 2026-12-19 — Huỷ bao tiêu trước khi Lô mở thì hoàn đủ cọc; Lô đã mở thì mất cọc. (Thay quyết định cũ "không được huỷ".)
- 2026-12-19 — Chưa trả cọc thì giữ chỗ 15 phút; người dùng thấy đủ, không làm thêm.
- 2026-12-19 — Bao tiêu nằm hẳn trong cổng Nhà đầu tư; cổng Khách hàng không thấy đặt trước.
- 2026-12-19 — Chỉ nhận bao tiêu khi Lô đang gọi vốn; sau đó nhà đầu tư mua như khách bình thường.
- 2026-12-19 — Bao tiêu tối đa 50% số con của Lô, Admin chỉnh được (`MaxOfftakePct`). (Thay 70% và 100%.) Lý do: không cam kết chắc số lượng và size đầu ra.
- 2026-12-19 — Giao thiếu thì cọc phần thiếu trừ vào tiền còn phải trả, dư thì hoàn. (Phần bỏ cọc khi thu hoạch thiếu: xem quyết định 2026-12-20.)
- 2026-12-19 — Không thêm ô "số con dự kiến theo size": vỗ béo để cua lớn nhất có thể, không ai đoán chắc được.
- 2026-12-19 — Lô T, A giữ luật đặt trước cũ, không áp trần 50%. (Đã thay, xem 2026-12-25.)

- 2026-12-20 — Thanh lý sớm (đang nuôi gặp sự cố): không ai bỏ phiếu thì nuôi tiếp. Biểu quyết cuối hạn bán không đổi: không ai bỏ phiếu thì giảm giá. Hết hạn mà dưới 50% vốn bỏ phiếu thì gia hạn một lần 24 giờ kèm email nhắc, sau đó chốt theo phiếu đã có, bên nhiều vốn hơn thắng. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Hộp trống: chặn hai lô giữ cùng hộp. Lô giữ hộp từ lúc gửi duyệt; từ chối, trả sửa, hủy thì nhả; vốn thấp hơn thì giữ theo số con được cấp vốn. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Lô không mở: máy tự gửi hoàn 100%, mỗi khoản một lần, lệnh lỗi mới báo Admin; gồm cả người đã trả tiền nhưng chưa ký xong hợp đồng. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Bỏ hẳn quỹ dự phòng sự cố ở lô mới (luật không có, không có cách chi ra). Lô cũ đã có quỹ giữ cách quyết toán cũ (đề xuất của Claude). Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Trại giao thiếu cua: bỏ khoản hỗ trợ 10% cho người mua (luật không có). Vẫn hoàn cọc phần thiếu. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Hồ sơ trại bị từ chối: Admin chọn phần sai, chủ trại chỉ sửa phần đó rồi gửi lại. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Nhà đầu tư góp sai số tiền: tự lập lệnh hoàn đủ, gửi email, giữ chỗ tới hạn. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Cua chết hàng loạt: Admin phải chọn Nuôi tiếp hoặc Dừng khi đóng cảnh báo. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Thu hoạch thiếu mà nhà đầu tư vẫn bỏ cọc: mất toàn bộ cọc, không hoàn phần thiếu. Thay quyết định 2026-12-19; code đã chạy đúng. (Đã thay, xem 2026-12-25.)
- 2026-12-25 — Thu hoạch thiếu cua, nhà đầu tư không nhận vì thiếu: hoàn đủ cọc của dòng thiếu, vì lý do là thiếu cua. Code develop đang làm đúng vậy (`OfftakeShortageService`). Đủ cua mà tự ý bỏ đơn thì vẫn mất cọc.
- 2026-12-25 — Lô T, A không cho đặt trước, theo code hiện tại; khách chỉ mua sau phân hạng.
- 2026-12-25 — Cua của đơn mất cọc bán lại đúng giá gốc, không giảm 20%; tiền cọc bị mất tính vào doanh thu Lô. Đã sửa ở nhánh `fix/resale-original-price` (thư mục `D:\crabshare-resale`), chưa commit.
- 2026-12-25 — Nhắc lại luật cua bán không hết: giảm 20% bán thêm 7 ngày (người nuôi chịu chi phí nuôi) hoặc chia cua. Phiên WF01 đang làm ở nhánh `feat/web-only-surplus-sales`.
- 2026-12-20 — Đơn có hoá đơn và đơn hàng cuối: số kg lấy từ cân phân hạng, trại không được nhập. Đã commit và merge vào develop qua PR #376.
- 2026-12-20 — Giá cua loại 2 = giá cua Đạt cùng khoảng cân trừ 10–20% (mặc định 15%), người nuôi chọn khi tạo Lô, Admin đặt khoảng; máy tính sẵn giá khi bán. Bỏ ý "50% giá sàn" đã thử cùng ngày. Migration V094. Đã commit và merge vào develop qua PR #376.

## Bán sau thu hoạch (đã chốt, phần lớn chưa code; kiểm code trước khi làm)
- 2026-12-18 — Rao bán cho khách sỉ: giá theo lúc tạo Lô, không đổi; cọc 20%, trả nốt khi nghiệm thu; tối thiểu 10 con; giữ hàng 2 giờ; mỗi khách một đơn chưa cọc trong một Lô.
- 2026-12-18 — Cua Chưa đạt bán loại 2, giảm 10–20%: Admin đặt khoảng, người nuôi chọn theo Lô.
- 2026-12-18 — Thời gian bán 7 hoặc 14 ngày. Nhà đầu tư trả chi phí 7 ngày đầu; ngày 8–14 người nuôi tự chịu. (Đã thay, xem 2026-12-19.)
- 2026-12-18 — Còn cua ở 2 ngày cuối hạn bán thì nhà đầu tư biểu quyết theo tỷ lệ vốn (hoà vốn thì xét số người): giảm 20% bán thêm 7 ngày, hoặc dừng bán và chia cua.
- 2026-12-19 — Không ai bỏ phiếu thì chọn giảm giá. Đợt giảm giá: trả trước 100%, tối thiểu 20 con, phần lẻ phải mua hết. Nhà đầu tư của Lô không được mua trong đợt này.
- 2026-12-19 — Hạn nhận hàng bao tiêu phải kết thúc trước khi mở biểu quyết.
- 2026-12-18 — Hết đợt giảm vẫn còn cua thì chia cho nhà đầu tư theo tỷ lệ vốn. Bỏ bên thu mua cuối Lô.
- 2026-12-19 — Địa chỉ nhận cua của nhà đầu tư: không bắt nhập khi đăng ký/góp vốn; chỉ bắt buộc (địa chỉ ghim bản đồ + SĐT) khi chọn giao tận nơi (bao tiêu hoặc chia cua). Ngoài bán kính giao của Lô thì chỉ được chọn đến trại lấy hoặc uỷ quyền người khác nhận.
- 2026-12-19 — Lịch giao cua được chia cuối Lô: trại chia xong trong 1 ngày, đề xuất ngày giờ giao trong 2 ngày tiếp theo; nhà đầu tư xác nhận hoặc xin đổi giờ 1 lần trong 24 giờ, không trả lời thì giao theo lịch trại.
- 2026-12-19 — Thời gian bán 7 hoặc 14 ngày: tạm giữ. (Đã thay bởi dòng dưới.)
- 2026-12-19 — Mọi Lô bán 14 ngày, người nuôi không chọn. Nhà đầu tư trả thức ăn, điện nước ngày bán 1–7 (nằm trong vốn). Từ ngày 8, kể cả 7 ngày giảm giá (15–21), người nuôi tự chịu để có động lực bán. Bỏ khoản dự phòng của nhà đầu tư. Vẫn chờ trại xác nhận cua giữ được 21 ngày.
- 2026-12-23 — Khách trả đủ tiền tại điểm hẹn (30 phút, Admin chỉnh được) thì trại mới giao cua. Quá hạn: trại chờ thêm hoặc mang cua về, khách chỉ mất cọc, không thành nợ. Đơn đã giao trước đó giữ hạn 24 giờ.
- 2026-12-25 — Lô thanh lý sớm bán trên trang mua sỉ, giá giảm 20% trên giá đã chào; người nuôi không tự đặt giá (thay phần cuối BR-N50). Bán 7 ngày, trả trước 100%, mỗi đơn từ 20 con; còn cua thì chia cho nhà đầu tư.
- 2026-12-25 — Lô T/A hết 14 ngày còn cua thì bán tiếp giá gốc trên trang mua sỉ tới khi hết; không biểu quyết, không giảm giá, không chia cua.
- 2026-12-25 — Khách đã trả trước 100% (đợt giảm giá, thanh lý sớm, gói mua lại cua mất cọc) rồi đổi ý: mất 20% như đơn thường, hoàn 80%.
- 2026-12-25 — Chia cua mà giao không ai nhận: hẹn lại một lần; vẫn không nhận thì nhà đầu tư mất phần cua đó, không bồi hoàn. Thay ý "trại bán trong 2 ngày" của BR-N26 vì không bán ngoài web.
- 2026-12-25 — Chia cua, người nhận dư cua mà tiền chia không đủ để trừ: trả thêm phần lệch trước khi nhận.
- 2026-12-25 — Giao cua được chia: trại chụp ảnh lúc giao, nhà đầu tư bấm "Đã nhận"; quá 24 giờ không bấm thì tính là đã nhận.
- 2026-12-25 — Mua sỉ không ép mua hết phần lẻ (bỏ BR-N31): Lô còn 19 con vẫn mua được 10 con. Mỗi đơn vẫn từ 10 con (đợt giảm giá 20 con). Lô còn từ 30 con trở xuống (Admin chỉnh được, tham số WholesaleLastPackCrabs) thì phần còn lại là gói cuối, bán nguyên gói. Hết 14 ngày mà gói cuối không ai mua: Lô P dưới 10 con thì chia luôn cho nhà đầu tư, từ 10 con thì vẫn biểu quyết; Lô T trại giữ lại, 0 đồng doanh thu; Lô A trả nhà cung cấp.
- 2026-12-25 — Trang mua cua sỉ làm lại theo bản phác: khách nhập cỡ, số con, ngày nhận, nơi nhận; hệ thống gợi ý Lô phù hợp, hiện sẵn tổng tiền và tiền cọc. Mỗi đơn vẫn một Lô. Làm ở PR riêng, sau phần bỏ bán ngoài web.

## Kỹ thuật
- Nội dung commit: không dùng mã hay mẫu Jira nữa (19/12/2026). Tiêu đề commit và PR bằng tiếng Anh, phần thân bằng tiếng Việt, giải thích nghiệp vụ đã bàn để đồng đội pull về đọc hiểu.
- 2026-12-18 — Hạn chế thêm bảng DB; phương án gộp dừng ở 40 bảng, giữ riêng `gradeai_image_blob` (`docs/research/phuong-an-gop-bang-database.md`). Chưa làm.
- 2026-12-18 — Không lưu mã băm CCCD; người dùng đã huỷ phần này.

- 2026-12-25 — Nhà đầu tư báo chưa nhận cua chia và báo đúng: trại đền tiền đúng giá trị. Quá hạn trả thêm: chuyển con cua gây vượt sang người nhận thiếu nhất. (đã làm)
- 2026-12-25 — Dừng để tiết kiệm quota. Code gộp ở D:\crabshare-resale, nhánh feat/surplus-crab-sales-and-distribution (đã commit, CHƯA push). Còn: chạy đủ test máy chủ/web/app, push, mở PR vào develop; luật gói cuối cho Lô T/A chờ chốt (cần trạng thái cua mới?); màn đền tiền chưa có test web.
- 2026-12-25 — Đã push và mở PR thienhoibai/crabshare#468 vào develop (test máy chủ 1703/1703). Chưa merge. Còn: gói cuối Lô T/A, trang mua cua mới.
- 2026-12-28 — Trễ hẹn: quá giờ hẹn 60 phút mà trại chưa tới thì khách huỷ đợt, nhận đủ cọc. Không tính trễ khi đang chờ khách trả lời, hoặc trại đã báo tới kèm ảnh. Bao tiêu chỉ tính theo giờ chốt lại sau phân hạng (trại quên quá 24 giờ thì vẫn tính).
- 2026-12-28 — Đơn sỉ: trại dời quá mốc 48 giờ được một lần, thêm tối đa 24 giờ, khách phải đồng ý.
- 2026-12-28 — Trại huỷ đợt: hoàn cọc đợt đó ngay. Còn đủ cua hoặc chưa phân hạng xong thì Quản trị viên duyệt.
- 2026-12-28 — Cua khách không nhận: trại xác nhận từng con đã về, còn sống, mới bán lại; hạn 12 giờ; báo chết hoặc mất phải có ảnh. Khách bỏ hàng thì con chết không tính vào tỷ lệ sống của trại.
