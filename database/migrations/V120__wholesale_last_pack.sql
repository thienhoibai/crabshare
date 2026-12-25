-- V120 — Mua sỉ không ép khách mua hết phần lẻ. Lô còn từ số con này trở xuống thì phần còn lại bán nguyên gói (gói cuối). Admin chỉnh ở trang Tham số.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleLastPackCrabs')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleLastPackCrabs', 30, '2026-01-01T00:00:00+07:00', N'Lô còn từ số con này trở xuống thì bán nguyên gói');
GO
