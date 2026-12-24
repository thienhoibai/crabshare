-- WF-03: lịch buổi QC thu hoạch, điểm danh có xác minh vị trí, sự cố/bàn giao và thất thoát (trạng thái tồn Lost).

-- 1. Giờ điểm danh tách khỏi giờ trả lời lịch của Nhân viên kiểm phẩm.
ALTER TABLE dbo.qc_record ADD
    arrived_at DATETIMEOFFSET(3) NULL,
    arrival_method VARCHAR(20) NULL,
    arrival_confirmed_by BIGINT NULL,
    arrival_distance_m INT NULL,
    arrival_accuracy_m INT NULL;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_arrival_method CHECK (
    arrival_method IS NULL OR arrival_method IN ('Gps', 'AdminVerified', 'Legacy', 'Direct')
);
GO

ALTER TABLE dbo.qc_record DROP CONSTRAINT ck_qc_assignment_schedule_purpose;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_schedule_purpose CHECK (
    record_type <> 'Assignment' OR schedule_purpose IS NULL OR schedule_purpose IN (
        'Initial', 'Replacement', 'MidCycle', 'RemoteVerify', 'Harvest'
    )
);
GO

-- Trước bản này responded_at của buổi cân chính là giờ điểm danh. Chỉ chuyển cho GradingSession, không tạo vị trí giả.
UPDATE dbo.qc_record
SET arrived_at = responded_at, arrival_method = 'Legacy', response_status = 'Accepted'
WHERE record_type = 'Assignment' AND assignment_kind = 'GradingSession' AND responded_at IS NOT NULL;
GO

-- 2. Kế hoạch buổi thu hoạch của Lô lưu nuôi: một dòng mỗi Lô, lưu được cả khi chưa có người kiểm.
CREATE TABLE dbo.harvest_visit (
    harvest_visit_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_harvest_visit PRIMARY KEY,
    batch_id BIGINT NOT NULL CONSTRAINT fk_harvest_visit_batch REFERENCES dbo.batch (batch_id),
    scheduled_date DATE NOT NULL,
    slot_code VARCHAR(20) NULL,
    site_id BIGINT NULL,
    site_name NVARCHAR(200) NULL,
    site_latitude DECIMAL(9, 6) NULL,
    site_longitude DECIMAL(9, 6) NULL,
    schedule_version INT NOT NULL CONSTRAINT df_harvest_visit_version DEFAULT 1,
    started_at DATETIMEOFFSET(3) NULL,
    paused_at DATETIMEOFFSET(3) NULL,
    pause_reason VARCHAR(20) NULL,
    pause_note NVARCHAR(500) NULL,
    paused_by BIGINT NULL,
    wait_until DATETIMEOFFSET(3) NULL,
    notified_t60_at DATETIMEOFFSET(3) NULL,
    notified_t15_at DATETIMEOFFSET(3) NULL,
    created_at DATETIMEOFFSET(3) NOT NULL,
    updated_at DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT uq_harvest_visit_batch UNIQUE (batch_id),
    CONSTRAINT ck_harvest_visit_pause CHECK (pause_reason IS NULL OR pause_reason IN ('Break', 'Station', 'PowerCut', 'Handover', 'Other'))
);
GO

-- 3. Sự cố của buổi thu hoạch (vắng mặt, xác minh vị trí, gián đoạn, hộp trống...).
CREATE TABLE dbo.harvest_incident (
    harvest_incident_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_harvest_incident PRIMARY KEY,
    batch_id BIGINT NOT NULL CONSTRAINT fk_harvest_incident_batch REFERENCES dbo.batch (batch_id),
    assignment_id BIGINT NULL,
    schedule_version INT NOT NULL CONSTRAINT df_harvest_incident_version DEFAULT 0,
    kind VARCHAR(30) NOT NULL,
    status VARCHAR(30) NOT NULL,
    severity VARCHAR(10) NOT NULL,
    crab_unit_id BIGINT NULL,
    box_assignment_id BIGINT NULL,
    reported_by BIGINT NULL,
    reporter_role VARCHAR(20) NOT NULL,
    opened_at DATETIMEOFFSET(3) NOT NULL,
    note NVARCHAR(500) NULL,
    photo_uri NVARCHAR(500) NULL,
    photo_type VARCHAR(100) NULL,
    latitude DECIMAL(9, 6) NULL,
    longitude DECIMAL(9, 6) NULL,
    accuracy_m INT NULL,
    distance_m INT NULL,
    location_reason VARCHAR(40) NULL,
    requested_date DATE NULL,
    requested_slot_code VARCHAR(20) NULL,
    explanation_choice VARCHAR(30) NULL,
    explanation_note NVARCHAR(500) NULL,
    explanation_photo_uri NVARCHAR(500) NULL,
    explanation_photo_type VARCHAR(100) NULL,
    explained_by BIGINT NULL,
    explained_at DATETIMEOFFSET(3) NULL,
    explanation_due_at DATETIMEOFFSET(3) NULL,
    explanation_overdue_at DATETIMEOFFSET(3) NULL,
    due_at DATETIMEOFFSET(3) NULL,
    overdue_at DATETIMEOFFSET(3) NULL,
    acknowledged_at DATETIMEOFFSET(3) NULL,
    acknowledged_by BIGINT NULL,
    reminder_count INT NOT NULL CONSTRAINT df_harvest_incident_reminders DEFAULT 0,
    last_reminded_at DATETIMEOFFSET(3) NULL,
    resolution VARCHAR(30) NULL,
    resolution_note NVARCHAR(500) NULL,
    cause VARCHAR(20) NULL,
    resolved_by BIGINT NULL,
    resolved_at DATETIMEOFFSET(3) NULL,
    updated_at DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT ck_harvest_incident_kind CHECK (kind IN ('NoConfirmedQc', 'QcNoShow', 'QcUnavailable', 'LocationCheck', 'SiteNotReady',
        'FarmerAbsent', 'Interruption', 'Handover', 'RescheduleRequest', 'VisitMissed', 'MissingCrab')),
    CONSTRAINT ck_harvest_incident_status CHECK (status IN ('Open', 'AwaitingDeathRecord', 'Resolved', 'Cancelled')),
    CONSTRAINT ck_harvest_incident_severity CHECK (severity IN ('Normal', 'Urgent')),
    CONSTRAINT ck_harvest_incident_cause CHECK (cause IS NULL OR cause IN ('Qc', 'Farm', 'System', 'ForceMajeure'))
);
GO

CREATE UNIQUE INDEX ux_harvest_incident_open_kind ON dbo.harvest_incident (batch_id, kind)
    WHERE crab_unit_id IS NULL AND status = 'Open';
GO

CREATE UNIQUE INDEX ux_harvest_incident_open_crab ON dbo.harvest_incident (crab_unit_id)
    WHERE crab_unit_id IS NOT NULL AND status IN ('Open', 'AwaitingDeathRecord');
GO

CREATE INDEX ix_harvest_incident_batch ON dbo.harvest_incident (batch_id, status);
GO

-- 4. Thất thoát đã xác nhận: tách khỏi chết, huỷ và bán.
ALTER TABLE dbo.crab_unit DROP CONSTRAINT ck_crab_unit_inventory;
GO

ALTER TABLE dbo.crab_unit ADD CONSTRAINT ck_crab_unit_inventory CHECK (
    inventory_status IN ('PendingVerification', 'Received', 'Holding', 'Graded', 'Allocated', 'Shipped', 'Delivered', 'Sold', 'Dead', 'Destroyed', 'Returned', 'Lost')
);
GO

ALTER TABLE dbo.inventory_record DROP CONSTRAINT ck_inventory_event_type;
GO

ALTER TABLE dbo.inventory_record ADD CONSTRAINT ck_inventory_event_type CHECK (
    record_type <> 'Event' OR event_type IN ('Returned', 'Destroyed', 'Sold', 'Delivered', 'Shipped', 'Released', 'Allocated', 'Downgraded',
        'Graded', 'Molted', 'Died', 'Inspected', 'AbnormalFeeding', 'Moved', 'Boxed', 'Received', 'Lost')
);
GO

ALTER TABLE dbo.inventory_record DROP CONSTRAINT ck_box_assignment_leave;
GO

ALTER TABLE dbo.inventory_record ADD CONSTRAINT ck_box_assignment_leave CHECK (
    record_type <> 'BoxAssignment' OR leave_reason IS NULL OR leave_reason IN (
        'Moved', 'Died', 'Harvested', 'Destroyed', 'Returned', 'Lost'
    )
);
GO
