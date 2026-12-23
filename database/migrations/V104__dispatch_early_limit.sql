-- V104 — Trại chỉ được xuất hàng trong số giờ này trước giờ khách hẹn nhận. Muốn sớm hơn phải đề nghị đổi lịch và khách đồng ý.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DispatchMaxEarlyHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DispatchMaxEarlyHours', 12, '2026-01-01T00:00:00+07:00', N'Xuất hàng sớm nhất bao nhiêu giờ trước giờ khách hẹn nhận');
GO
