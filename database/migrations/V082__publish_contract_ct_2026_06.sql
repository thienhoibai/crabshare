-- Bỏ kỳ bán cố định trên lô P mới. Hợp đồng đã lập vẫn tham chiếu phiên bản cũ.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-06', '09c186a2d3afff98514d2d344c9d5cefbf8abf156be27c93c0aec202228b773d', 'Active', '2026-12-16T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-06');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-05' AND status = 'Active';
GO
