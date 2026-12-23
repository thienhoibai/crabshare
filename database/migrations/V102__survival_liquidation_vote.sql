-- V102: WF3 — biểu quyết thanh lý sớm theo tỷ lệ sống lũy kế của Lô.
-- Không sửa dữ liệu phiếu cũ. Lô đã duyệt trước đây không nhận chính sách mới (survival_policy_version để trống).

-- 1. Một Lô chỉ có một phiếu đang mở. Có trùng thì dừng và báo danh sách để đối soát, không tự xoá quyết định.
IF EXISTS (SELECT 1 FROM dbo.batch_record WHERE record_type = 'CollectiveDecision' AND [status] = 'Open' GROUP BY batch_id HAVING COUNT(*) > 1)
BEGIN
    DECLARE @list NVARCHAR(1500) = (
        SELECT STRING_AGG(CONCAT('batch_id=', d.batch_id, ' (', d.numbers, ')'), '; ')
        FROM (SELECT batch_id, STRING_AGG(decision_no, ',') AS numbers
              FROM dbo.batch_record WHERE record_type = 'CollectiveDecision' AND [status] = 'Open'
              GROUP BY batch_id HAVING COUNT(*) > 1) d);
    DECLARE @message NVARCHAR(2048) = CONCAT(N'V102 dừng: có Lô đang mở nhiều phiếu biểu quyết, cần đối soát trước: ', @list);
    THROW 51020, @message, 1;
END;
GO

-- 2. Ba mốc tỷ lệ sống (Admin đổi được, có ngày hiệu lực).
INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
SELECT v.param_key, v.value, '2026-01-01T00:00:00+07:00', v.note
FROM (VALUES
    ('SurvivalVotePct1', 70, N'Mốc tỷ lệ sống thứ nhất tự mở biểu quyết thanh lý sớm (%)'),
    ('SurvivalVotePct2', 50, N'Mốc tỷ lệ sống thứ hai tự mở biểu quyết thanh lý sớm (%)'),
    ('SurvivalVotePct3', 30, N'Mốc tỷ lệ sống cuối tự mở biểu quyết thanh lý sớm (%)')
) v(param_key, value, note)
WHERE NOT EXISTS (SELECT 1 FROM dbo.platform_parameter p WHERE p.param_key = v.param_key);
GO

-- 3. Điều khoản chốt theo Lô, mẫu số N và mốc hết cua.
ALTER TABLE dbo.batch ADD
    survival_policy_version INT NULL,
    survival_vote_pct1 TINYINT NULL,
    survival_vote_pct2 TINYINT NULL,
    survival_vote_pct3 TINYINT NULL,
    survival_vote_hours INT NULL,
    survival_vote_min_turnout_pct DECIMAL(5,2) NULL,
    survival_vote_extension_hours INT NULL,
    survival_base_count INT NULL,
    survival_base_at DATETIMEOFFSET(3) NULL,
    survival_base_note NVARCHAR(300) NULL,
    stock_depleted_at DATETIMEOFFSET(3) NULL;
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_survival_policy CHECK (
    survival_policy_version IS NULL OR (
        survival_vote_pct1 IS NOT NULL AND survival_vote_pct2 IS NOT NULL AND survival_vote_pct3 IS NOT NULL
        AND survival_vote_hours IS NOT NULL
        AND survival_vote_pct1 < 100 AND survival_vote_pct1 > survival_vote_pct2
        AND survival_vote_pct2 > survival_vote_pct3 AND survival_vote_pct3 > 0));
GO

-- 4. Nguồn mở phiếu, số liệu lúc mở/chốt, sự cố liên kết, bản chụp cử tri.
ALTER TABLE dbo.batch_record ADD
    opened_source VARCHAR(20) NULL,
    trigger_threshold_pct TINYINT NULL,
    survival_base_count INT NULL,
    dead_at_open INT NULL,
    dead_at_close INT NULL,
    incident_alert_id BIGINT NULL,
    incident_evidence_id BIGINT NULL,
    close_reason VARCHAR(30) NULL,
    request_key VARCHAR(80) NULL,
    eligible_snapshot_json NVARCHAR(MAX) NULL,
    notified_threshold_pct TINYINT NULL;
GO

ALTER TABLE dbo.batch_record ADD CONSTRAINT ck_collective_decision_source CHECK (
    opened_source IS NULL OR opened_source IN ('AutoSurvival', 'Operator', 'AutoSurplus'));
GO

-- Phiếu do hệ thống mở không có người đề xuất; phiếu thủ công và phiếu cũ vẫn bắt buộc.
ALTER TABLE dbo.batch_record DROP CONSTRAINT ck_batch_record_collectivedecision_required;
GO
ALTER TABLE dbo.batch_record ADD CONSTRAINT ck_batch_record_collectivedecision_required CHECK (
    record_type <> 'CollectiveDecision' OR (
        decision_no IS NOT NULL AND batch_id IS NOT NULL AND decision_kind IS NOT NULL AND proposal IS NOT NULL
        AND (proposed_by IS NOT NULL OR (opened_source IS NOT NULL AND opened_source IN ('AutoSurvival', 'AutoSurplus')))
        AND opened_at IS NOT NULL AND closes_at IS NOT NULL AND status IS NOT NULL
        AND eligible_capital IS NOT NULL AND yes_capital IS NOT NULL AND no_capital IS NOT NULL));
GO

CREATE UNIQUE INDEX ux_collective_decision_open_batch ON dbo.batch_record (batch_id)
    WHERE record_type = 'CollectiveDecision' AND [status] = 'Open';
GO

CREATE UNIQUE INDEX ux_collective_decision_request_key ON dbo.batch_record (batch_id, request_key)
    WHERE record_type = 'CollectiveDecision' AND request_key IS NOT NULL;
GO

-- 5. Mốc đã xử lý: mỗi mốc của một Lô dùng đúng một lần.
CREATE TABLE dbo.survival_vote_threshold (
    survival_vote_threshold_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_survival_vote_threshold PRIMARY KEY,
    batch_id BIGINT NOT NULL CONSTRAINT fk_survival_vote_threshold_batch REFERENCES dbo.batch(batch_id),
    policy_version INT NOT NULL,
    threshold_pct TINYINT NOT NULL,
    decision_id BIGINT NOT NULL CONSTRAINT fk_survival_vote_threshold_decision REFERENCES dbo.batch_record(batch_record_id),
    is_trigger BIT NOT NULL,
    alive_count INT NOT NULL,
    base_count INT NOT NULL,
    created_at DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT ux_survival_vote_threshold UNIQUE (batch_id, policy_version, threshold_pct)
);
GO

-- 6. Loại cảnh báo cho việc Admin phải xử lý của biểu quyết tỷ lệ sống.
ALTER TABLE dbo.care_record DROP CONSTRAINT ck_alert_alert_type;
GO
ALTER TABLE dbo.care_record ADD CONSTRAINT ck_alert_alert_type CHECK (record_type <> 'Alert' OR ([alert_type]='MissingCareLog' OR [alert_type]='NoCrabDetected'
    OR [alert_type]='DeviceOffline' OR [alert_type]='EvidenceFlag' OR [alert_type]='DataSilence' OR [alert_type]='LowStock' OR [alert_type]='MilestoneDelay'
    OR [alert_type]='WaterQuality' OR [alert_type]='Mortality' OR [alert_type]='HarvestDue' OR [alert_type]='HarvestOverdue' OR [alert_type]='TransportLoss'
    OR [alert_type]='SurvivalVote'));
GO

-- 7. Mẫu hợp đồng có Điều 12 nêu mốc tỷ lệ sống, gia hạn và xử lý hoà. Chỉ áp dụng cho Lô mới; Hợp đồng đã lập không đổi.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-07', '91c8fd3c8a577ef27cd0b36de064f342d533b7163e83ddde4f9a311dc1489184', 'Active', '2026-12-23T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-07');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-06' AND status = 'Active';
GO
