-- CT-2026-10: CT-2026-09 thêm điều khoản ký trước trả sau và giới hạn góp vốn mỗi người. Điều khoản theo loại Lô là chỗ điền,
-- nên Lô cũ lập hợp đồng theo mẫu này vẫn in câu cũ. Hợp đồng đã lập không đổi.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-10', '7ee62363f9cb34d0d050a65777778bebca25206bf2380737c5206e5b95da5789', 'Active', '2026-12-26T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-10');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-09' AND status = 'Active';
GO
