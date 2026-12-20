-- V093: Biểu quyết thanh lý sớm được gia hạn một lần khi ít vốn bỏ phiếu. Thêm một cột vào bảng có sẵn và hai tham số, không thêm bảng.
ALTER TABLE dbo.batch_record ADD extended_at DATETIMEOFFSET(3) NULL;
GO
DECLARE @start DATETIMEOFFSET(3) = '2026-01-01T00:00:00+07:00';

INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES
 ('LiquidationMinTurnoutPct',  50, @start, N'Hết hạn mà vốn đã bỏ phiếu dưới mức này thì gia hạn một lần; sau đó chốt theo phiếu đã có'),
 ('LiquidationExtensionHours', 24, @start, N'Thời gian gia hạn biểu quyết thanh lý sớm (giờ)');
GO
