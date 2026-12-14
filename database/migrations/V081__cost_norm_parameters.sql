-- V081 — Tham số định mức chi phí sản xuất (thức ăn, điện nước RAS) và ngưỡng cảnh báo lệch chuẩn cho Lô P (BR-217, BR-218).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedPctMinPerDay')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedPctMinPerDay', 3, '2026-01-01T00:00:00+07:00', N'Tỷ lệ thức ăn tối thiểu chuẩn (% khối lượng đàn/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedPctDefaultPerDay')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedPctDefaultPerDay', 5, '2026-01-01T00:00:00+07:00', N'Tỷ lệ thức ăn tự tính mặc định (% khối lượng đàn/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedPctMaxPerDay')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedPctMaxPerDay', 8, '2026-01-01T00:00:00+07:00', N'Tỷ lệ thức ăn tối đa chuẩn (% khối lượng đàn/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedPctHardCapPerDay')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedPctHardCapPerDay', 10, '2026-01-01T00:00:00+07:00', N'Trần sinh học chặn cứng khẩu phần thức ăn (% khối lượng đàn/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedUnitPriceRefVnd')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedUnitPriceRefVnd', 35000, '2026-01-01T00:00:00+07:00', N'Đơn giá thức ăn tham chiếu mặc định (đ/kg)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'FeedUnitPriceHardMaxVnd')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('FeedUnitPriceHardMaxVnd', 120000, '2026-01-01T00:00:00+07:00', N'Trần đơn giá thức ăn chặn cứng (đ/kg)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'UtilitiesRateDefaultVnd')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('UtilitiesRateDefaultVnd', 1000, '2026-01-01T00:00:00+07:00', N'Định mức điện, nước RAS tự tính mặc định (đ/hộp/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'UtilitiesRateHardMaxVnd')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('UtilitiesRateHardMaxVnd', 5000, '2026-01-01T00:00:00+07:00', N'Trần điện, nước RAS chặn cứng (đ/hộp/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'CostDeviationYellowPct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('CostDeviationYellowPct', 20, '2026-01-01T00:00:00+07:00', N'Ngưỡng vàng lệch đơn giá thức ăn tham chiếu hoặc định mức điện, nước RAS (%)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'CostDeviationRedPct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('CostDeviationRedPct', 40, '2026-01-01T00:00:00+07:00', N'Ngưỡng đỏ vượt đơn giá thức ăn tham chiếu hoặc định mức điện, nước RAS (%)');
GO
