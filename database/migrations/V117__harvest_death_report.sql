-- V117 — Người nuôi báo cua chết trong buổi kiểm thu hoạch (WF03): báo cáo chờ người kiểm kết luận, chưa trừ tồn, chưa đóng hộp.
-- Dùng lại bảng sự cố của V111. Ảnh là ảnh bằng chứng người nuôi đã chụp trong ứng dụng.

ALTER TABLE dbo.harvest_incident ADD
    evidence_id BIGINT NULL CONSTRAINT fk_harvest_incident_evidence REFERENCES dbo.evidence_record (evidence_record_id),
    occurred_at DATETIMEOFFSET(3) NULL;
GO

ALTER TABLE dbo.harvest_incident DROP CONSTRAINT ck_harvest_incident_kind;
GO

ALTER TABLE dbo.harvest_incident ADD CONSTRAINT ck_harvest_incident_kind CHECK (kind IN ('NoConfirmedQc', 'QcNoShow', 'QcUnavailable', 'LocationCheck',
    'SiteNotReady', 'FarmerAbsent', 'Interruption', 'Handover', 'RescheduleRequest', 'VisitMissed', 'MissingCrab', 'DeathReport'));
GO

-- Báo chết luôn gắn với một con cua, một ảnh và thời điểm chết; thiếu thì người kiểm không có gì để kết luận.
ALTER TABLE dbo.harvest_incident ADD CONSTRAINT ck_harvest_incident_death CHECK (
    kind <> 'DeathReport' OR (crab_unit_id IS NOT NULL AND evidence_id IS NOT NULL AND occurred_at IS NOT NULL));
GO
