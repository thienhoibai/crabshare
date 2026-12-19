-- V090 — Ngưỡng hao hụt vận chuyển (%): cân lần hai hụt quá mức này so với cân lần một (tính trên số con thực nhận)
-- thì biên bản phải ghi lý do và hệ thống báo Quản trị bằng cảnh báo TransportLoss. Không chặn ghi nhận (BR-165).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'TransportLossAlertPct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('TransportLossAlertPct', 5, '2026-01-01T00:00:00+07:00', N'Ngưỡng hao hụt vận chuyển: cân lần hai hụt quá mức này so với cân lần một thì phải ghi lý do và báo Quản trị (%)');
GO

-- Loại cảnh báo mới: hao hụt vận chuyển vượt ngưỡng.
ALTER TABLE dbo.care_record DROP CONSTRAINT ck_alert_alert_type;
ALTER TABLE dbo.care_record ADD CONSTRAINT ck_alert_alert_type CHECK (record_type <> 'Alert' OR ([alert_type]='MissingCareLog' OR [alert_type]='NoCrabDetected'
    OR [alert_type]='DeviceOffline' OR [alert_type]='EvidenceFlag' OR [alert_type]='DataSilence' OR [alert_type]='LowStock' OR [alert_type]='MilestoneDelay'
    OR [alert_type]='WaterQuality' OR [alert_type]='Mortality' OR [alert_type]='HarvestDue' OR [alert_type]='HarvestOverdue' OR [alert_type]='TransportLoss'));
GO
