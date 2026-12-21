-- V096: Khách sỉ tự đặt cua dư trên web và cọc như đơn bao tiêu. Dùng lại các bảng đơn hàng đang có, không thêm bảng.
-- 1) Dòng đơn ghi được cua loại 2 (BELOW); một đơn có thể mua cùng khoảng cân cả cua Đạt và cua loại 2.
ALTER TABLE dbo.sales_record DROP CONSTRAINT ck_sales_order_line_grade;
ALTER TABLE dbo.sales_record ADD CONSTRAINT ck_sales_order_line_grade
    CHECK (record_type <> 'Line' OR min_grade_code IS NULL OR min_grade_code IN ('G1', 'SPECIAL', 'BELOW'));
GO

DROP INDEX ux_sales_order_line_spec ON dbo.sales_record;
CREATE UNIQUE INDEX ux_sales_order_line_spec ON dbo.sales_record (order_id, spec_id, min_grade_code) WHERE record_type = 'Line';
GO

-- 2) Thời gian giữ cua chờ khách sỉ chuyển cọc, Admin đổi được.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleHoldMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleHoldMinutes', 120, '2026-01-01T00:00:00+07:00', N'Giữ cua 2 giờ chờ khách sỉ chuyển cọc');
GO
