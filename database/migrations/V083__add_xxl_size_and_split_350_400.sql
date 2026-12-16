-- V083: bổ sung cỡ XXL (>= 400 g) và tách mốc 350–400 g (XL) + >= 400 g (XXL) cho Cua thịt và Cua gạch (BR-038).
-- Bộ quy tắc cũ được chuyển Retired nên các Lô đã duyệt trước đó vẫn giữ nguyên bộ quy tắc đã khoá.

ALTER TABLE dbo.grading_rule DROP CONSTRAINT ck_grade_rule_label;
ALTER TABLE dbo.grading_rule ADD CONSTRAINT ck_grade_rule_label
    CHECK (record_type <> 'Rule' OR (result_label IN ('REJECT', 'BELOW', 'G1', 'SPECIAL', 'OUT', 'M', 'L', 'XL', 'XXL')));
GO

ALTER TABLE dbo.offer_record DROP CONSTRAINT ck_product_specification_size;
ALTER TABLE dbo.offer_record ADD CONSTRAINT ck_product_specification_size
    CHECK (record_type <> 'Specification' OR (size_code IN ('OUT', 'M', 'L', 'XL', 'XXL')));
GO

ALTER TABLE dbo.grade_decision DROP CONSTRAINT ck_grade_decision_size;
ALTER TABLE dbo.grade_decision ADD CONSTRAINT ck_grade_decision_size
    CHECK ((proposed_size IS NULL OR proposed_size IN ('M', 'L', 'XL', 'XXL', 'OUT'))
       AND (final_size    IS NULL OR final_size    IN ('M', 'L', 'XL', 'XXL', 'OUT')));
GO

-- Bổ sung quy cách chào bán cỡ XXL (size_rank = 4) cho Cua thịt và Cua gạch.
;WITH types AS (
    SELECT * FROM (VALUES
        ('FatteningMudCrab', 'FAT', N'Cua thịt', CAST(510000 AS DECIMAL(18,0)), CAST(8.40 AS DECIMAL(5,2))),
        ('RoeCrab',          'ROE', N'Cua gạch', CAST(690000 AS DECIMAL(18,0)), CAST(9.80 AS DECIMAL(5,2)))
    ) t(crab_type, abbr, label, base_low, mape_pct)
), grades AS (
    SELECT * FROM (VALUES
        ('SPECIAL', 2, N'Đặc cấp', CAST(40000 AS DECIMAL(18,0))),
        ('G1',      1, N'Cấp 1',   CAST(0     AS DECIMAL(18,0)))
    ) g(grade_code, grade_rank, label, grade_delta)
)
INSERT INTO dbo.offer_record (
    record_type, spec_code, species, crab_type, size_code, grade_code,
    live_condition, name, size_rank, grade_rank, status, created_at,
    ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct
)
SELECT 'Specification',
       t.abbr + '-XXL-' + g.grade_code,
       N'Scylla paramamosain',
       t.crab_type,
       'XXL',
       g.grade_code,
       'Live',
       t.label + N' size XXL ' + g.label,
       4,
       g.grade_rank,
       'Active',
       SYSDATETIMEOFFSET(),
       t.base_low + g.grade_delta,
       t.base_low + g.grade_delta + 60000,
       t.mape_pct
FROM types t
CROSS JOIN grades g
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.offer_record existing
    WHERE existing.record_type = 'Specification'
      AND existing.spec_code = t.abbr + '-XXL-' + g.grade_code
);
GO

-- Tạo bộ quy tắc phân hạng phiên bản mới cho Cua thịt và Cua gạch: XL = 350–<400 g, XXL = >= 400 g.
DECLARE @crabTypes TABLE (crab_type VARCHAR(20));
INSERT INTO @crabTypes VALUES ('FatteningMudCrab'), ('RoeCrab');

DECLARE @crabType VARCHAR(20);
DECLARE cur CURSOR LOCAL FAST_FORWARD FOR SELECT crab_type FROM @crabTypes;
OPEN cur;
FETCH NEXT FROM cur INTO @crabType;

WHILE @@FETCH_STATUS = 0
BEGIN
    DECLARE @oldSetId BIGINT = (
        SELECT TOP 1 grading_rule_id
        FROM dbo.grading_rule
        WHERE record_type = 'RuleSet' AND crab_type = @crabType AND status = 'Active'
        ORDER BY version_no DESC
    );

    IF @oldSetId IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM dbo.grading_rule
        WHERE record_type = 'Rule' AND rule_set_id = @oldSetId AND rule_kind = 'Size' AND result_label = 'XXL'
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
               COALESCE(note, N'') + N' Tách ngưỡng XL (350–<400 g) và XXL (từ 400 g).',
               @now
        FROM dbo.grading_rule
        WHERE grading_rule_id = @oldSetId;

        SET @newSetId = SCOPE_IDENTITY();

        -- Sao chép toàn bộ quy tắc không phải size XL từ bộ cũ.
        INSERT INTO dbo.grading_rule (
            record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound,
            unit, result_label, boundary, sort_order, rule_note
        )
        SELECT 'Rule', @newSetId, rule_kind, metric, lower_bound, upper_bound,
               unit, result_label, boundary, sort_order, rule_note
        FROM dbo.grading_rule
        WHERE record_type = 'Rule' AND rule_set_id = @oldSetId
          AND NOT (rule_kind = 'Size' AND metric = 'WeightG' AND result_label = 'XL');

        -- Thêm mốc XL (350 đến dưới 400 g) và XXL (từ 400 g trở lên).
        INSERT INTO dbo.grading_rule (
            record_type, rule_set_id, rule_kind, metric, lower_bound, upper_bound,
            unit, result_label, boundary, sort_order, rule_note
        )
        VALUES
            ('Rule', @newSetId, 'Size', 'WeightG', 350, 400,  'g', 'XL',  'LowerInclusive', 3, N'Mốc 350–<400 g'),
            ('Rule', @newSetId, 'Size', 'WeightG', 400, NULL, 'g', 'XXL', 'LowerInclusive', 4, N'Mốc từ 400 g trở lên');

        UPDATE dbo.grading_rule SET status = 'Retired' WHERE grading_rule_id = @oldSetId;
        UPDATE dbo.grading_rule SET status = 'Active', approved_at = @now WHERE grading_rule_id = @newSetId;
    END

    FETCH NEXT FROM cur INTO @crabType;
END

CLOSE cur;
DEALLOCATE cur;
GO
