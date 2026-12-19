-- V086: phương án A — bán theo khoảng cân nặng, chất lượng chỉ còn Đạt / Chưa đạt.
-- Cua thịt, cua cái non: Đạt = chắc thịt (C từ mốc Cấp 1 cũ trở lên). Cua gạch, cua gạch dầu: Đạt = có gạch (gạch nhiều, Gđ V).
-- Đặc cấp (SPECIAL) gộp vào Đạt (G1). Quyết định và chào giá cũ giữ nguyên để tra lại; chỉ không tạo mới với SPECIAL.

-- 1. Quy cách hàng: ngừng chào bán quy cách Đặc cấp; hạng của nó bằng Đạt để cua Đạt giao được cho dòng đơn cũ đặt quy cách này.
UPDATE dbo.offer_record
SET status = 'Retired', grade_rank = 1
WHERE record_type = 'Specification' AND grade_code = 'SPECIAL';

UPDATE dbo.offer_record
SET name = REPLACE(name, N' Cấp 1', CASE WHEN crab_type IN ('RoeCrab', 'OilRoeCrab') THEN N' có gạch' ELSE N' chắc thịt' END)
WHERE record_type = 'Specification' AND grade_code = 'G1' AND name LIKE N'% Cấp 1';
GO

-- 2. Dòng đơn đặt trước đòi tối thiểu Đặc cấp: nay chỉ còn Đạt.
UPDATE dbo.sales_record SET min_grade_code = 'G1' WHERE min_grade_code = 'SPECIAL';
GO

-- 3. Bộ quy tắc mới cho mỗi loại cua còn nhãn SPECIAL: gộp khoảng SPECIAL vào G1, các quy tắc khác giữ nguyên.
DECLARE @crabType VARCHAR(20);
DECLARE cur CURSOR LOCAL FAST_FORWARD FOR
    SELECT DISTINCT s.crab_type
    FROM dbo.grading_rule s
    WHERE s.record_type = 'RuleSet' AND s.status = 'Active'
      AND EXISTS (SELECT 1 FROM dbo.grading_rule r WHERE r.record_type = 'Rule' AND r.rule_set_id = s.grading_rule_id AND r.result_label = 'SPECIAL');
OPEN cur;
FETCH NEXT FROM cur INTO @crabType;

WHILE @@FETCH_STATUS = 0
BEGIN
    DECLARE @oldSetId BIGINT = (
        SELECT TOP 1 grading_rule_id FROM dbo.grading_rule
        WHERE record_type = 'RuleSet' AND crab_type = @crabType AND status = 'Active'
        ORDER BY version_no DESC
    );
    DECLARE @nextVersion INT = (
        SELECT ISNULL(MAX(version_no), 0) + 1 FROM dbo.grading_rule WHERE record_type = 'RuleSet' AND crab_type = @crabType
    );
    DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
    DECLARE @newSetId BIGINT;

    INSERT INTO dbo.grading_rule (record_type, standard_id, crab_type, version_no, effective_from, near_threshold_pct, status, note, created_at)
    SELECT 'RuleSet', standard_id, crab_type, @nextVersion, @now, near_threshold_pct, 'Draft',
           COALESCE(note, N'') + N' Phương án A: chất lượng chỉ còn Đạt / Chưa đạt (gộp Đặc cấp vào Đạt).', @now
    FROM dbo.grading_rule WHERE grading_rule_id = @oldSetId;
    SET @newSetId = SCOPE_IDENTITY();

    -- Giữ mọi quy tắc trừ SPECIAL; quy tắc G1 nới ra phủ cả khoảng SPECIAL kề nó (NULL = không giới hạn).
    INSERT INTO dbo.grading_rule (record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound, unit, result_label, boundary, sort_order, rule_note)
    SELECT 'Rule', @newSetId, g.rule_kind, g.metric,
           CASE WHEN sp.grading_rule_id IS NULL THEN g.lower_bound
                WHEN g.lower_bound IS NULL OR sp.lower_bound IS NULL THEN NULL
                WHEN sp.lower_bound < g.lower_bound THEN sp.lower_bound ELSE g.lower_bound END,
           CASE WHEN sp.grading_rule_id IS NULL THEN g.upper_bound
                WHEN g.upper_bound IS NULL OR sp.upper_bound IS NULL THEN NULL
                WHEN sp.upper_bound > g.upper_bound THEN sp.upper_bound ELSE g.upper_bound END,
           g.unit, g.result_label, g.boundary, g.sort_order,
           CASE WHEN sp.grading_rule_id IS NULL THEN g.rule_note
                ELSE CASE WHEN @crabType IN ('RoeCrab', 'OilRoeCrab') THEN N'Đạt: có gạch (gộp Đặc cấp và Cấp 1)' ELSE N'Đạt: chắc thịt (gộp Đặc cấp và Cấp 1)' END END
    FROM dbo.grading_rule g
    OUTER APPLY (
        SELECT TOP 1 s.grading_rule_id, s.lower_bound, s.upper_bound FROM dbo.grading_rule s
        WHERE g.result_label = 'G1' AND s.record_type = 'Rule' AND s.rule_set_id = @oldSetId
          AND s.rule_kind = g.rule_kind AND s.metric = g.metric AND s.result_label = 'SPECIAL'
    ) sp
    WHERE g.record_type = 'Rule' AND g.rule_set_id = @oldSetId AND g.result_label <> 'SPECIAL';

    -- Bộ cũ chỉ có SPECIAL mà không có G1 cho một chỉ số: đổi SPECIAL thành G1.
    INSERT INTO dbo.grading_rule (record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound, unit, result_label, boundary, sort_order, rule_note)
    SELECT 'Rule', @newSetId, s.rule_kind, s.metric, s.lower_bound, s.upper_bound, s.unit, 'G1', s.boundary, s.sort_order, s.rule_note
    FROM dbo.grading_rule s
    WHERE s.record_type = 'Rule' AND s.rule_set_id = @oldSetId AND s.result_label = 'SPECIAL'
      AND NOT EXISTS (SELECT 1 FROM dbo.grading_rule g WHERE g.record_type = 'Rule' AND g.rule_set_id = @oldSetId
                      AND g.rule_kind = s.rule_kind AND g.metric = s.metric AND g.result_label = 'G1');

    UPDATE dbo.grading_rule SET status = 'Retired' WHERE grading_rule_id = @oldSetId;
    UPDATE dbo.grading_rule SET status = 'Active', approved_at = @now WHERE grading_rule_id = @newSetId;

    FETCH NEXT FROM cur INTO @crabType;
END

CLOSE cur;
DEALLOCATE cur;
GO
