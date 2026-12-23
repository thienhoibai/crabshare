-- V108: giới hạn góp vốn mỗi người và ký hợp đồng trước trả tiền sau.
-- Không sửa dữ liệu cũ. Lô đã duyệt trước đây không nhận chính sách mới (funding_policy_version để trống).

-- 1. Phiên bản quy tắc và mức góp cao nhất, chốt theo Lô lúc duyệt (mức thấp nhất dùng cột min_contribution đã có).
ALTER TABLE dbo.batch ADD
    funding_policy_version INT NULL,
    max_investor_contribution DECIMAL(18,0) NULL;
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_funding_policy CHECK (
    (funding_policy_version IS NULL AND max_investor_contribution IS NULL)
    OR (funding_policy_version IS NOT NULL AND max_investor_contribution IS NOT NULL));
GO

-- 2. Lúc khoản góp đã trả tiền và mốc email nhắc ký đã gửi.
ALTER TABLE dbo.contribution ADD
    paid_at DATETIMEOFFSET(3) NULL,
    sign_notice_stage TINYINT NOT NULL CONSTRAINT df_contribution_sign_notice_stage DEFAULT 0;
GO

-- 3. Số người góp tối đa và trần mỗi người (Admin đổi được, có ngày hiệu lực).
INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
SELECT v.param_key, v.value, '2026-01-01T00:00:00+07:00', v.note
FROM (VALUES
    ('MaxInvestorsPerBatch', 10, N'Số người góp tối đa mỗi Lô'),
    ('MaxInvestorPct', 40, N'Mức góp tối đa mỗi người (% vốn mục tiêu)')
) v(param_key, value, note)
WHERE NOT EXISTS (SELECT 1 FROM dbo.platform_parameter p WHERE p.param_key = v.param_key);
GO
