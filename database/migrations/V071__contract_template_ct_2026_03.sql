-- V071 — Mẫu hợp đồng CT-2026-03 thay CT-2026-02: hợp đồng hợp tác kinh doanh nuôi cua theo Lô, 24 điều và 4 phụ lục.
-- Căn cứ: Bộ luật Dân sự 2015 Điều 504–512 và 156; Luật Đầu tư 143/2025/QH15 và Nghị định 96/2026/NĐ-CP Điều 77 (nội dung hợp đồng BCC);
-- Luật Giao dịch điện tử 20/2023/QH15 và Nghị định 23/2025/NĐ-CP; danh mục điều khoản bắt buộc TL-19 mục 6.3; Business Rule v1.5.
-- Toàn văn ở database/reference/contract-template-CT-2026-03.md (giữ LF; mã băm phải khớp). Hợp đồng đã lập vẫn giữ mẫu cũ.
-- Mẫu nằm trong bảng gộp contract_record (record_type = 'Template', V048).

INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-03', 'eb864510f35952316eca89146d6a75883be25abf906f6d4a5722a9d3a49c025f', 'Active', '2026-12-06T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-03');
GO
UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code IN ('CT-2026-01', 'CT-2026-02') AND status = 'Active';
GO
