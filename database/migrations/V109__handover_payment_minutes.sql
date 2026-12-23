-- V109 — Khách trả đủ phần còn lại tại điểm hẹn thì trại mới giao cua. Quá số phút này trại được chọn chờ thêm hoặc mang cua về.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'HandoverPaymentMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('HandoverPaymentMinutes', 30, '2026-01-01T00:00:00+07:00', N'Thời gian khách trả phần còn lại tại điểm hẹn (phút)');
GO
