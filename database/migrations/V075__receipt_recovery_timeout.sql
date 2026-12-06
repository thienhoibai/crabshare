-- V075 — Tham số cảnh báo phiếu kiểm đầu vào bị treo (giờ).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ReceiptStuckAlertHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ReceiptStuckAlertHours', 4, '2026-01-01T00:00:00+07:00', N'Thời gian cảnh báo phiếu kiểm đầu vào bị treo (giờ)');
GO
