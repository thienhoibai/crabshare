-- V099: Cập nhật định mức thức ăn và điện, nước RAS về sát thực tế nuôi hộp tại Việt Nam.
-- Lô đã mở gọi vốn hoặc đã duyệt trước thời điểm chạy file này vẫn đọc giá trị cũ theo ngày hiệu lực (BR-218).
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();

INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES
 ('FeedPctMinPerDay',        2,   @now, N'Mức thấp cho nuôi cua hộp RAS (thức ăn viên ẩm/công nghiệp hoặc khẩu phần tiết kiệm)'),
 ('FeedPctDefaultPerDay',    4.5, @now, N'Mức gợi ý nuôi cua hộp RAS bằng mồi tươi (3–5% khối lượng thân/ngày)'),
 ('FeedPctMaxPerDay',        8,   @now, N'Mức cao bình thường cho nuôi cua hộp RAS bằng mồi tươi'),
 ('UtilitiesRateDefaultVnd', 350, @now, N'Định mức điện, nước RAS không chiller (bơm 24/7, sục khí, UV, bù nước; ~10.500 đ/hộp/tháng)');
GO
