-- V094: Giá cua loại 2 = giá cua Đạt cùng khoảng cân trừ tỷ lệ giảm. Người nuôi chọn tỷ lệ khi tạo Lô, trong khoảng Admin đặt ở trang Tham số.
-- Thêm một cột vào bảng có sẵn và ba tham số, không thêm bảng. Lô cũ để trống cột này thì dùng mức mặc định.
ALTER TABLE dbo.batch ADD grade2_discount_pct DECIMAL(5,2) NULL
    CONSTRAINT ck_batch_grade2_discount CHECK (grade2_discount_pct IS NULL OR (grade2_discount_pct >= 0 AND grade2_discount_pct < 100));
GO
DECLARE @start DATETIMEOFFSET(3) = '2026-01-01T00:00:00+07:00';

INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES
 ('Grade2DiscountMinPct',     10, @start, N'Tỷ lệ giảm giá cua loại 2 thấp nhất người nuôi được chọn (% giá cua Đạt)'),
 ('Grade2DiscountMaxPct',     20, @start, N'Tỷ lệ giảm giá cua loại 2 cao nhất người nuôi được chọn (% giá cua Đạt)'),
 ('Grade2DiscountDefaultPct', 15, @start, N'Tỷ lệ giảm giá cua loại 2 điền sẵn khi tạo Lô và dùng cho Lô cũ chưa có tỷ lệ');
GO
