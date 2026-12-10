-- V078 — Số ngày chuẩn bị nguồn giống sau hạn gọi vốn (sourcing_lead_days) và mẫu hợp đồng CT-2026-04 thay CT-2026-03.
-- Toàn văn mẫu hợp đồng ở database/reference/contract-template-CT-2026-04.md (UTF-8 không BOM, LF; mã băm phải khớp).
-- Hợp đồng đã lập theo CT-2026-03 vẫn giữ nguyên mẫu cũ và bản ghi mẫu cũ chuyển sang Retired.

ALTER TABLE dbo.batch ADD sourcing_lead_days SMALLINT NOT NULL
    CONSTRAINT df_batch_sourcing_lead_days DEFAULT (3);
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_sourcing_lead_days
    CHECK (sourcing_lead_days BETWEEN 1 AND 30);
GO

INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-04', '50352e49914f5f6e255ad8969f5c69bd193f733f37a9c78be48f735b06d7494b', 'Active', '2026-12-09T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-04');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-03' AND status = 'Active';
GO
