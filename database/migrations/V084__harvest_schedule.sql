-- V084 — Lịch thu hoạch của Lô có lưu nuôi.
-- * Thu hoạch sớm: chưa đủ số ngày nuôi tối thiểu của loại cua thì chặn; sớm hơn ngưỡng cho phép thì bắt lý do và ảnh.
-- * Quá hạn: nhắc người nuôi, quá ngưỡng thì báo Admin, nhà đầu tư và khách đặt trước.
-- * Gia hạn: người nuôi xin thêm ngày (tối đa tới số ngày nuôi tối đa của loại cua), Admin duyệt; mỗi Lô được duyệt một lần.
-- Bảng holding_schedule_change ghi mọi thay đổi lịch và các mốc đã báo, để việc định kỳ không báo trùng.

CREATE TABLE dbo.holding_schedule_change (
    holding_schedule_change_id bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_holding_schedule_change PRIMARY KEY,
    batch_id bigint NOT NULL CONSTRAINT fk_holding_schedule_change_batch REFERENCES dbo.batch(batch_id),
    -- EarlyHarvest: bắt đầu thu hoạch sớm. Extension: đề nghị gia hạn. DueNotice/OverdueNotice/OverdueEscalated/MaxReached: mốc đã báo.
    kind varchar(30) NOT NULL,
    -- Recorded (mốc, thu hoạch sớm), Pending/Approved/Rejected (gia hạn).
    status varchar(20) NOT NULL,
    days int NOT NULL,
    reason_code varchar(30) NULL,
    reason_note nvarchar(300) NULL,
    evidence_id bigint NULL,
    previous_end_date date NULL,
    new_end_date date NULL,
    notice_date date NULL,
    requested_by bigint NULL CONSTRAINT fk_holding_schedule_change_requested_by REFERENCES dbo.app_user(user_id),
    requested_at datetimeoffset(3) NOT NULL,
    decided_by bigint NULL CONSTRAINT fk_holding_schedule_change_decided_by REFERENCES dbo.app_user(user_id),
    decided_at datetimeoffset(3) NULL,
    decision_note nvarchar(300) NULL,
    CONSTRAINT ck_holding_schedule_change_kind CHECK (kind IN ('EarlyHarvest', 'Extension', 'DueNotice', 'OverdueNotice', 'OverdueEscalated', 'MaxReached')),
    CONSTRAINT ck_holding_schedule_change_status CHECK (status IN ('Recorded', 'Pending', 'Approved', 'Rejected')),
    CONSTRAINT ck_holding_schedule_change_days CHECK (days >= 0 AND days <= 365),
    CONSTRAINT ck_holding_schedule_change_extension CHECK (kind <> 'Extension' OR (days >= 1 AND reason_code IS NOT NULL AND requested_by IS NOT NULL)),
    CONSTRAINT ck_holding_schedule_change_decision CHECK (status NOT IN ('Approved', 'Rejected') OR (decided_by IS NOT NULL AND decided_at IS NOT NULL))
);
GO

CREATE INDEX ix_holding_schedule_change_batch ON dbo.holding_schedule_change (batch_id, kind, status);
GO

-- Một Lô chỉ có một đề nghị gia hạn đang chờ và tối đa một lần được duyệt.
CREATE UNIQUE INDEX ux_holding_schedule_change_pending ON dbo.holding_schedule_change (batch_id)
    WHERE kind = 'Extension' AND status = 'Pending';
GO
CREATE UNIQUE INDEX ux_holding_schedule_change_approved ON dbo.holding_schedule_change (batch_id)
    WHERE kind = 'Extension' AND status = 'Approved';
GO

-- Hai loại cảnh báo mới cho lịch thu hoạch.
ALTER TABLE dbo.care_record DROP CONSTRAINT ck_alert_alert_type;
ALTER TABLE dbo.care_record ADD CONSTRAINT ck_alert_alert_type CHECK (record_type <> 'Alert' OR ([alert_type]='MissingCareLog' OR [alert_type]='NoCrabDetected'
    OR [alert_type]='DeviceOffline' OR [alert_type]='EvidenceFlag' OR [alert_type]='DataSilence' OR [alert_type]='LowStock' OR [alert_type]='MilestoneDelay'
    OR [alert_type]='WaterQuality' OR [alert_type]='Mortality' OR [alert_type]='HarvestDue' OR [alert_type]='HarvestOverdue'));
GO

IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'HarvestEarlyToleranceDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('HarvestEarlyToleranceDays', 3, '2026-01-01T00:00:00+07:00', N'Thu hoạch sớm hơn ngày đến hạn quá số ngày này thì phải nêu lý do và chụp ảnh (ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'HarvestOverdueEscalateDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('HarvestOverdueEscalateDays', 3, '2026-01-01T00:00:00+07:00', N'Quá hạn thu hoạch hơn số ngày này thì báo Admin, nhà đầu tư và khách đặt trước (ngày)');
