-- CT-2026-09: thêm địa chỉ, điện thoại của hai Bên; hiệu lực khi ký tay; ghi rõ cách lập Phụ lục 3. Hợp đồng đã lập vẫn theo mẫu cũ.
INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-09', '27f9525d43adf2d086b6820b08eaa3ef80a659a25a414b52024fb170bf43eb96', 'Active', '2026-12-26T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-09');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code IN ('CT-2026-07', 'CT-2026-08') AND status = 'Active';
GO
