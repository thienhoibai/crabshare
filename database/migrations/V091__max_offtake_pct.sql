-- V091: Trần bao tiêu (%) của Lô gọi vốn: tổng bao tiêu và bao tiêu từng khoảng cân không vượt tỷ lệ này,
-- phần còn lại bù cho cua chết và cua lệch khoảng cân. Admin chỉnh ở trang Tham số. Không thêm bảng hay cột.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'MaxOfftakePct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('MaxOfftakePct', 50, '2026-01-01T00:00:00+07:00', N'Tổng bao tiêu tối đa của Lô gọi vốn (% số con có vốn, áp cả cho từng khoảng cân)');
GO
