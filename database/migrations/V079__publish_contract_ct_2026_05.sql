-- V079 — Phát hành mẫu hợp đồng CT-2026-05 thay CT-2026-04: chuẩn hoá giải ngân vốn lưu động 2 đợt (không giữ lại Chi phí chuẩn tới quyết toán),
-- bỏ dự phòng thả bù, làm rõ giá sàn chống bán phá giá cuối vụ cùng đầu ra bán sỉ trên nền tảng / bên cam kết thu mua tuỳ chọn, và mở Lô sớm khi đủ 100% vốn mục tiêu.
-- Toàn văn mẫu hợp đồng ở database/reference/contract-template-CT-2026-05.md (UTF-8 không BOM, LF; mã băm phải khớp).
-- Hợp đồng đã lập theo CT-2026-04 vẫn giữ nguyên mẫu cũ và bản ghi mẫu cũ chuyển sang Retired.

INSERT INTO dbo.contract_record (record_type, version_code, content_hash, status, effective_from, created_at, updated_at)
SELECT 'Template', 'CT-2026-05', '34efe773a7702185f5e729a3e890bb4d500ee8f55d3ccd38236c1c74f0e610d5', 'Active', '2026-12-10T00:00:00+07:00', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET()
WHERE NOT EXISTS (SELECT 1 FROM dbo.contract_record WHERE record_type = 'Template' AND version_code = 'CT-2026-05');
GO

UPDATE dbo.contract_record SET status = 'Retired', updated_at = SYSDATETIMEOFFSET()
WHERE record_type = 'Template' AND version_code = 'CT-2026-04' AND status = 'Active';
GO
