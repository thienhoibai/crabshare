-- V106 — Khách mua sỉ được chia đơn thành nhiều đợt giao ngay lúc đặt, tối đa số đợt này (1 = chỉ giao một đợt).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleMaxDeliveries')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleMaxDeliveries', 2, '2026-01-01T00:00:00+07:00', N'Số đợt giao tối đa của một đơn mua sỉ');
GO
