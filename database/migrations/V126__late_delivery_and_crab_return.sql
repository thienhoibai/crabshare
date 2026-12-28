-- V126 — Luật trễ hẹn, trại xin huỷ đợt và cua về lại trại. Không thêm bảng, chỉ thêm cột trên delivery_record.
-- schedule_confirmed_at: đơn bao tiêu đặt giờ từ lúc góp vốn, sau phân hạng trại phải chốt lại giờ rồi mới tính trễ.
-- schedule_reply_due_at: hạn nhà đầu tư trả lời giờ giao chốt lại sau phân hạng; im lặng tới hạn thì theo giờ của trại.
-- cancel_requested_at, cancel_request_reason: còn đủ cua mà trại muốn huỷ đợt thì chờ Quản trị viên duyệt.
-- arrival_photo_uri: ảnh tại điểm hẹn; return_photo_uri: ảnh cua chết hoặc mất khi trại đối soát cua về.
ALTER TABLE dbo.delivery_record ADD
    schedule_confirmed_at datetimeoffset(3) NULL,
    schedule_reply_due_at datetimeoffset(3) NULL,
    cancel_requested_at datetimeoffset(3) NULL,
    cancel_request_reason nvarchar(300) NULL,
    arrival_photo_uri nvarchar(500) NULL,
    return_photo_uri nvarchar(500) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DeliveryLateGraceMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DeliveryLateGraceMinutes', 60, '2026-01-01T00:00:00+07:00', N'Quá giờ hẹn bao nhiêu phút mà trại chưa tới thì khách được huỷ đợt và nhận lại đủ cọc');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'LateRescheduleExtraHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('LateRescheduleExtraHours', 24, '2026-01-01T00:00:00+07:00', N'Đơn sỉ: trại dời lịch quá hạn nhận tối đa một lần, thêm nhiều nhất bao nhiêu giờ so với giờ đang hẹn');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'CrabReturnConfirmHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('CrabReturnConfirmHours', 12, '2026-01-01T00:00:00+07:00', N'Hạn trại xác nhận từng con cua khách không nhận đã về trại, quá hạn thì báo Quản trị viên (giờ)');
GO
