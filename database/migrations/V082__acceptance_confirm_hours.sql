-- V082 — Hạn nhà hàng xác nhận biên bản nghiệm thu do trại ghi (giờ). Quá hạn mà nhà hàng không xác nhận và không gửi biên bản riêng
-- thì việc định kỳ tự xác nhận theo biên bản đang chờ, để chuyến giao, đơn và quyết toán Lô không bị treo (BR-165).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'AcceptanceConfirmHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('AcceptanceConfirmHours', 12, '2026-01-01T00:00:00+07:00', N'Hạn nhà hàng xác nhận biên bản nghiệm thu, quá hạn hệ thống tự xác nhận (giờ)');
