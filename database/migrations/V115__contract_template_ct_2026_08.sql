-- Mẫu hợp đồng nêu điều khoản ký trước trả sau và giới hạn góp vốn mỗi người (2026-12-23). Điều khoản theo loại Lô là chỗ điền,
-- nên Lô cũ lập hợp đồng theo mẫu này vẫn in câu cũ. Hợp đồng đã lập không đổi.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-08', 'efbabd93b63c7b42dae471d8bc7651f98eafa6ae15283010069be3043d71275b', 'Active', '2026-12-24T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-08');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-07' AND status = 'Active';
GO
