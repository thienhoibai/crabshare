-- CT-2026-08: thêm địa chỉ, điện thoại của hai Bên; hiệu lực khi ký tay; ghi rõ cách lập Phụ lục 3. Hợp đồng đã lập vẫn theo mẫu cũ.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-08', 'bf44fcd00d5ce2f3e41cba95470d2e8c6a27d767ee6a3b56b502dcaacdea8ded', 'Active', '2026-12-25T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-08');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-07' AND status = 'Active';
GO
