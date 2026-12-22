-- Khung giờ nhận hàng của khách mua sỉ, Admin đổi được (mặc định 07:00 đến 20:00, mỗi 30 phút một mốc, giờ Việt Nam).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleReceiveOpenHour')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleReceiveOpenHour', 7, '2026-01-01T00:00:00+07:00', N'Giờ bắt đầu nhận hàng của khách mua sỉ');
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleReceiveCloseHour')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleReceiveCloseHour', 20, '2026-01-01T00:00:00+07:00', N'Giờ kết thúc nhận hàng của khách mua sỉ');
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleReceiveMinuteStep')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleReceiveMinuteStep', 30, '2026-01-01T00:00:00+07:00', N'Bước phút khi chọn giờ nhận hàng của khách mua sỉ');
GO
