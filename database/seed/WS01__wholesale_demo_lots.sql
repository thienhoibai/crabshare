-- Explicit local test fixtures, not a migration or production lifecycle action.
-- Tạo 3 Lô đã phân hạng, không có bên bao tiêu cam kết, để thử trang mua sỉ của khách (/customer/direct-sales):
--   CS-2612-WF5: 12 con (10 Đạt + 2 loại 2) -> dưới 20 con nên phải mua hết một lần
--   CS-2612-WF6: 30 con (26 Đạt + 4 loại 2) -> mua từ 10 con, không để lại dưới 10 con lẻ
--   CS-2612-WF7: 15 con Đạt                 -> mua hết 15 con
-- Chạy qua backend/scripts/seed-wholesale-lots.ps1 sau khi đã chạy DbMigrator (cần V096) và có ít nhất một Lô đã phân hạng.
-- Cua và quyết định phân hạng được sao từ một quyết định Đạt hiện hành có sẵn trong DB (cùng khoảng cân, cùng chào giá).
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CrabShareDev' AND DB_NAME() NOT LIKE N'CrabShare%Test%'
    THROW 51000, 'Wholesale demo lots may only be added to CrabShareDev or a CrabShare*Test* database.', 1;

BEGIN TRANSACTION;
BEGIN TRY
    DECLARE @lots TABLE (seq INT IDENTITY(1,1) PRIMARY KEY, n INT NOT NULL, code VARCHAR(20) NOT NULL, good INT NOT NULL, below INT NOT NULL);
    INSERT INTO @lots (n, code, good, below) VALUES (5, 'CS-2612-WF5', 10, 2), (6, 'CS-2612-WF6', 26, 4), (7, 'CS-2612-WF7', 15, 0);

    IF EXISTS (SELECT 1 FROM dbo.batch WHERE batch_code IN (SELECT code FROM @lots))
        THROW 51001, 'Wholesale demo lots already exist; nothing was added.', 1;

    -- Quyết định mẫu: Đạt, hiện hành, của một Lô có chào giá.
    DECLARE @templateDecisionId BIGINT, @templateCrabId BIGINT, @templateBatchId BIGINT;
    SELECT TOP (1) @templateDecisionId = d.grade_decision_id, @templateCrabId = d.crab_unit_id, @templateBatchId = d.batch_id
    FROM dbo.grade_decision d
    JOIN dbo.crab_unit c ON c.crab_unit_id = d.crab_unit_id
    WHERE d.is_current = 1 AND d.status = 'Approved' AND d.final_grade = 'G1' AND d.weight_g IS NOT NULL
      AND EXISTS (SELECT 1 FROM dbo.offer_record o WHERE o.batch_id = d.batch_id AND o.record_type = 'Offer')
    ORDER BY d.grade_decision_id DESC;
    IF @templateDecisionId IS NULL
        THROW 51002, 'No approved grade-A decision with a priced batch exists to copy from; run the grading demo first.', 1;

    DECLARE @cols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns
        WHERE object_id = OBJECT_ID('dbo.batch') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_code', 'gradeai_prefix'));
    DECLARE @k INT = 1, @total INT = (SELECT COUNT(*) FROM @lots);
    DECLARE @n INT, @code VARCHAR(20), @good INT, @below INT, @newBatch BIGINT, @i INT, @crabCode VARCHAR(12), @decisionNo VARCHAR(20), @isBelow BIT, @sql NVARCHAR(MAX);

    WHILE @k <= @total
    BEGIN
        SELECT @n = n, @code = code, @good = good, @below = below FROM @lots WHERE seq = @k;

        -- Lô: sao từ Lô mẫu, bỏ mã GradeAI (cột này duy nhất) và không có bên bao tiêu cam kết.
        SET @sql = N'INSERT INTO dbo.batch (batch_code, gradeai_prefix, ' + @cols + N') SELECT @code, NULL, ' + @cols + N' FROM dbo.batch WHERE batch_id = @template;';
        EXEC sp_executesql @sql, N'@code VARCHAR(20), @template BIGINT', @code = @code, @template = @templateBatchId;
        SELECT @newBatch = batch_id FROM dbo.batch WHERE batch_code = @code;
        UPDATE dbo.batch SET title = N'Cua gạch test ' + @code, offtake_buyer_party_id = NULL WHERE batch_id = @newBatch;

        INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, valid_from, valid_to, created_at)
        SELECT 'Offer', @newBatch, spec_id, price_per_kg, conversion_weight_g, offered_quantity, valid_from, valid_to, SYSDATETIMEOFFSET()
        FROM dbo.offer_record WHERE batch_id = @templateBatchId AND record_type = 'Offer';

        SET @i = 1;
        WHILE @i <= @good + @below
        BEGIN
            SET @isBelow = CASE WHEN @i > @good THEN 1 ELSE 0 END;
            SET @crabCode = 'WS' + CAST(@n AS VARCHAR(1)) + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3);
            SET @decisionNo = 'GDWS' + CAST(@n AS VARCHAR(1)) + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3);

            INSERT INTO dbo.crab_unit (crab_code, batch_id, supply_lot_id, goods_receipt_id, species, sex, maturity,
                received_weight_g, condition, inventory_status, replaces_crab_unit_id, received_at, created_at, updated_at, gradeai_tag, is_grading_test)
            SELECT @crabCode, @newBatch, supply_lot_id, goods_receipt_id, species, sex, maturity,
                received_weight_g, condition, 'Graded', NULL, received_at, created_at, updated_at, NULL, 0
            FROM dbo.crab_unit WHERE crab_unit_id = @templateCrabId;

            -- Cua loại 2 là cua Chưa đạt: cùng khoảng cân, hạng BELOW, đánh dấu dưới chuẩn.
            INSERT INTO dbo.grade_decision (decision_no, crab_unit_id, batch_id, measurement_session_id, rule_set_id, version_no,
                status, weight_g, carapace_length_cm, c_index, edge_band_mm, proposed_size, proposed_c_level, proposed_sensory, proposed_grade, hold_reasons,
                final_size, final_grade, spec_id, is_substandard, live_status, food_safety, sensory_note, reason, photo_uri, photo_sha256,
                decided_by, decided_at, held_by, held_at, second_qc_id, second_confirmed_at, qc_inspection_id, supersedes_decision_id,
                is_current, created_at, updated_at, roe_assessment)
            SELECT @decisionNo, (SELECT crab_unit_id FROM dbo.crab_unit WHERE crab_code = @crabCode), @newBatch, measurement_session_id, rule_set_id, version_no,
                'Approved', weight_g, carapace_length_cm, c_index, edge_band_mm, proposed_size,
                CASE WHEN @isBelow = 1 THEN 'BELOW' ELSE proposed_c_level END, proposed_sensory,
                CASE WHEN @isBelow = 1 THEN 'BELOW' ELSE 'G1' END, NULL,
                final_size, CASE WHEN @isBelow = 1 THEN 'BELOW' ELSE 'G1' END, spec_id, @isBelow,
                live_status, food_safety, NULL, NULL, NULL, NULL,
                decided_by, decided_at, NULL, NULL, NULL, NULL, qc_inspection_id, NULL,
                1, created_at, updated_at, roe_assessment
            FROM dbo.grade_decision WHERE grade_decision_id = @templateDecisionId;

            SET @i = @i + 1;
        END

        SET @k = @k + 1;
    END

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT b.batch_code, b.status, d.final_grade, d.is_substandard, COUNT(*) AS crabs
FROM dbo.batch b
JOIN dbo.crab_unit c ON c.batch_id = b.batch_id
JOIN dbo.grade_decision d ON d.crab_unit_id = c.crab_unit_id AND d.is_current = 1
WHERE b.batch_code IN ('CS-2612-WF5', 'CS-2612-WF6', 'CS-2612-WF7')
GROUP BY b.batch_code, b.status, d.final_grade, d.is_substandard
ORDER BY b.batch_code, d.final_grade;
