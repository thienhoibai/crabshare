-- V095: Cập nhật ngưỡng size M cho Cua thịt (FatteningMudCrab) từ 200–<300 g lên 250–<300 g
-- để hiển thị rõ mốc "Từ 250 đến dưới 300 g" trên form lập Lô P.
-- Bộ quy tắc cũ được chuyển Retired nên các Lô đã duyệt trước đó vẫn giữ nguyên bộ quy tắc đã khoá.

DECLARE @crabType VARCHAR(20) = 'FatteningMudCrab';
DECLARE @oldSetId BIGINT = (
    SELECT TOP 1 grading_rule_id
    FROM dbo.grading_rule
    WHERE record_type = 'RuleSet' AND crab_type = @crabType AND status = 'Active'
    ORDER BY version_no DESC
);

IF @oldSetId IS NOT NULL AND NOT EXISTS (
    SELECT 1
    FROM dbo.grading_rule
    WHERE record_type = 'Rule'
      AND rule_set_id = @oldSetId
      AND rule_kind = 'Size'
      AND metric = 'WeightG'
      AND result_label = 'M'
      AND lower_bound = 250
      AND upper_bound = 300
)
BEGIN
    DECLARE @nextVersion INT = (
        SELECT ISNULL(MAX(version_no), 0) + 1
        FROM dbo.grading_rule
        WHERE record_type = 'RuleSet' AND crab_type = @crabType
    );
    DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
    DECLARE @newSetId BIGINT;

    INSERT INTO dbo.grading_rule (
        record_type, standard_id, crab_type, version_no, effective_from,
        near_threshold_pct, status, note, created_at
    )
    SELECT 'RuleSet', standard_id, crab_type, @nextVersion, @now,
           near_threshold_pct, 'Draft',
           COALESCE(note, N'') + N' Cập nhật mốc M (250–<300 g) cho Cua thịt.',
           @now
    FROM dbo.grading_rule
    WHERE grading_rule_id = @oldSetId;

    SET @newSetId = SCOPE_IDENTITY();

    -- Sao chép toàn bộ quy tắc không phải size M từ bộ cũ.
    INSERT INTO dbo.grading_rule (
        record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound,
        unit, result_label, boundary, sort_order, rule_note
    )
    SELECT 'Rule', @newSetId, rule_kind, metric, lower_bound, upper_bound,
           unit, result_label, boundary, sort_order, rule_note
    FROM dbo.grading_rule
    WHERE record_type = 'Rule'
      AND rule_set_id = @oldSetId
      AND NOT (rule_kind = 'Size' AND metric = 'WeightG' AND result_label = 'M');

    -- Thêm mốc M mới: 250 đến dưới 300 g.
    INSERT INTO dbo.grading_rule (
        record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound,
        unit, result_label, boundary, sort_order, rule_note
    )
    VALUES
        ('Rule', @newSetId, 'Size', 'WeightG', 250, 300, 'g', 'M', 'LowerInclusive', 1, N'Mốc 250–<300 g');

    UPDATE dbo.grading_rule SET status = 'Retired' WHERE grading_rule_id = @oldSetId;
    UPDATE dbo.grading_rule SET status = 'Active', approved_at = @now WHERE grading_rule_id = @newSetId;
END
GO
