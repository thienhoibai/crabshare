/* V113 — WF3: tự động phân QC thăm trại giữa vụ và lịch QC của Admin.
   qc_visit_dispatch: mỗi vòng thăm của một Lô, có cả khi chưa tìm được QC nên chưa có dòng phân công nào.
   qc_visit_alert   : sự cố lịch QC cần Admin xem; mỗi vòng chỉ có một dòng đang mở cho mỗi loại sự cố.
   qc_notice        : email lịch QC chờ gửi, ghi cùng giao dịch nghiệp vụ, gửi sau khi commit và được thử lại. Thông báo trên web nằm ở user_record (V102).
   MidCycleVisitAutoAssignEnabled tắt sẵn: chỉ bật khi app QC đang dùng đã có nút nhận lịch. */

ALTER TABLE dbo.qc_record ADD decline_scope VARCHAR(10) NULL, late_reason NVARCHAR(300) NULL;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_decline_scope CHECK (
    decline_scope IS NULL OR (record_type = 'Assignment' AND decline_scope IN ('Slot', 'Visit')));
GO

CREATE INDEX ix_qc_assignment_visit_round
    ON dbo.qc_record (batch_id, schedule_round_key)
    WHERE record_type = 'Assignment' AND schedule_round_key IS NOT NULL;
GO

CREATE TABLE dbo.qc_visit_dispatch (
    dispatch_id           BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_qc_visit_dispatch PRIMARY KEY,
    batch_id              BIGINT NOT NULL CONSTRAINT fk_qc_visit_dispatch_batch REFERENCES dbo.batch (batch_id),
    round_no              INT NOT NULL,
    round_key             VARCHAR(40) NOT NULL,
    state                 VARCHAR(20) NOT NULL,
    reason                VARCHAR(30) NULL,
    eligible_at           DATETIMEOFFSET(3) NULL,
    current_assignment_id BIGINT NULL CONSTRAINT fk_qc_visit_dispatch_assignment REFERENCES dbo.qc_record (qc_record_id),
    request_reason        NVARCHAR(300) NULL,
    requested_by          BIGINT NULL CONSTRAINT fk_qc_visit_dispatch_requester REFERENCES dbo.app_user (user_id),
    search_reset_at       DATETIMEOFFSET(3) NULL,
    escalated_at          DATETIMEOFFSET(3) NULL,
    handled_by            BIGINT NULL CONSTRAINT fk_qc_visit_dispatch_handler REFERENCES dbo.app_user (user_id),
    handled_at            DATETIMEOFFSET(3) NULL,
    version               INT NOT NULL CONSTRAINT df_qc_visit_dispatch_version DEFAULT (1),
    created_at            DATETIMEOFFSET(3) NOT NULL,
    updated_at            DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT ck_qc_visit_dispatch_state CHECK (state IN ('Waiting', 'Open', 'NeedsAdmin', 'Completed', 'Stopped')),
    CONSTRAINT ux_qc_visit_dispatch_round UNIQUE (batch_id, round_no)
);
GO

CREATE INDEX ix_qc_visit_dispatch_state ON dbo.qc_visit_dispatch (state);
GO

CREATE TABLE dbo.qc_visit_alert (
    alert_id     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_qc_visit_alert PRIMARY KEY,
    dispatch_id  BIGINT NOT NULL CONSTRAINT fk_qc_visit_alert_dispatch REFERENCES dbo.qc_visit_dispatch (dispatch_id),
    batch_id     BIGINT NOT NULL CONSTRAINT fk_qc_visit_alert_batch REFERENCES dbo.batch (batch_id),
    kind         VARCHAR(20) NOT NULL,
    level        VARCHAR(10) NOT NULL,
    reason       VARCHAR(30) NULL,
    message      NVARCHAR(500) NOT NULL,
    eligible_at  DATETIMEOFFSET(3) NULL,
    opened_at    DATETIMEOFFSET(3) NOT NULL,
    urgent_at    DATETIMEOFFSET(3) NULL,
    closed_at    DATETIMEOFFSET(3) NULL,
    close_reason VARCHAR(30) NULL,
    CONSTRAINT ck_qc_visit_alert_kind CHECK (kind IN ('NoConfirmedQc', 'ReceiptPending', 'DataError', 'Anomaly', 'ReportMissing')),
    CONSTRAINT ck_qc_visit_alert_level CHECK (level IN ('Normal', 'Early', 'Urgent'))
);
GO

CREATE UNIQUE INDEX ux_qc_visit_alert_open ON dbo.qc_visit_alert (dispatch_id, kind) WHERE closed_at IS NULL;
GO

CREATE TABLE dbo.qc_notice (
    notice_id         BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_qc_notice PRIMARY KEY,
    event_key         VARCHAR(120) NOT NULL,
    recipient_user_id BIGINT NOT NULL CONSTRAINT fk_qc_notice_recipient REFERENCES dbo.app_user (user_id),
    kind              VARCHAR(30) NOT NULL,
    batch_id          BIGINT NULL CONSTRAINT fk_qc_notice_batch REFERENCES dbo.batch (batch_id),
    assignment_id     BIGINT NULL CONSTRAINT fk_qc_notice_assignment REFERENCES dbo.qc_record (qc_record_id),
    title             NVARCHAR(200) NOT NULL,
    body              NVARCHAR(1500) NOT NULL,
    link              VARCHAR(200) NOT NULL,
    severity          VARCHAR(10) NOT NULL,
    created_at        DATETIMEOFFSET(3) NOT NULL,
    sent_at           DATETIMEOFFSET(3) NULL,
    attempts          INT NOT NULL CONSTRAINT df_qc_notice_attempts DEFAULT (0),
    claimed_until     DATETIMEOFFSET(3) NULL,
    last_error        NVARCHAR(300) NULL,
    CONSTRAINT ck_qc_notice_severity CHECK (severity IN ('Info', 'High')),
    CONSTRAINT ux_qc_notice_event UNIQUE (event_key, recipient_user_id)
);
GO

CREATE INDEX ix_qc_notice_unsent ON dbo.qc_notice (notice_id) WHERE sent_at IS NULL;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'MidCycleVisitAutoAssignEnabled')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('MidCycleVisitAutoAssignEnabled', 0, '2026-01-01T00:00:00+07:00', N'V113: tự động phân QC thăm trại giữa vụ, tắt tới khi app QC có nút nhận lịch');
GO
