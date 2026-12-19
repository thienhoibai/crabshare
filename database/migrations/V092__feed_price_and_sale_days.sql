-- V092: Tiền thức ăn nhập theo giá 1 kg, máy tự tính số kg. Chỉ thêm giá trị tham số mới có ngày hiệu lực, không thêm bảng hay cột.
-- Lô đã mở gọi vốn hoặc đã duyệt trước thời điểm chạy file này vẫn đọc giá trị cũ. Admin chỉnh tất cả ở trang Tham số.
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
DECLARE @start DATETIMEOFFSET(3) = '2026-01-01T00:00:00+07:00';

INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES
 ('FeedPctMinPerDay',        5,     @now, N'Mức thấp của giáo trình nuôi cua biển, Đại học Cần Thơ (5–10% khối lượng thân/ngày)'),
 ('FeedPctDefaultPerDay',    7,     @now, N'Mức thấp của sổ tay nuôi cua FAO (7–10%), nằm trong khoảng 5–10% của Đại học Cần Thơ'),
 ('FeedPctMaxPerDay',        10,    @now, N'Mức cao của cả FAO và Đại học Cần Thơ'),
 ('FeedPctHardCapPerDay',    15,    @now, N'Mức chặn cứng khẩu phần thức ăn (% khối lượng đàn/ngày)'),
 ('FeedUnitPriceHardMaxVnd', 70000, @now, N'Giá tối đa của 1 kg thức ăn tươi (đ/kg), để chặn gõ nhầm và khai giá quá cao'),
 ('InvestorSaleDays',        0,     @start, N'Lô mở trước khi có luật này: vốn góp không trả chi phí ngày bán'),
 ('InvestorSaleDays',        7,     @now, N'Số ngày bán đầu tiên mà vốn góp trả thức ăn và điện nước; các ngày sau người nuôi tự trả'),
 ('SaleDays',                14,    @start, N'Số ngày bán sau thu hoạch của mỗi Lô gọi vốn');
GO
