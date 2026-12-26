-- Dữ liệu thử ở máy, không phải migration và không chạy trên môi trường thật.
--   CS-2612-BE1..BE3: bán ế, đã quá 14 ngày bán. API chạy lên sẽ tự mở biểu quyết bán phần dư và báo cho nhà đầu tư.
--   CS-2612-SL1..SL2: nhà đầu tư đã thông qua bán phần dư, người nuôi bán ngoài sàn được ngay.
--   CS-2612-BC1..BC2: nhà đầu tư bao tiêu bỏ cọc, 10 con của đơn được bán lại giảm 20%.
--   CS-2612-GN1..GN5: đợt giải ngân 1 ở các trạng thái chờ duyệt, chờ giải trình, đã duyệt, bị dừng, chưa xin.
-- Sao từ Lô CS-2612-KT1 và đơn bao tiêu của Lô đó, nên cần có sẵn hai thứ này. Lô đã tồn tại thì script dừng, không ghi gì.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CrabShareDev' AND DB_NAME() NOT LIKE N'CrabShare%Test%'
    THROW 51000, 'Demo lots may only be added to CrabShareDev or a CrabShare*Test* database.', 1;

BEGIN TRANSACTION;
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
DECLARE @lots TABLE (seq INT IDENTITY(1,1) PRIMARY KEY, code VARCHAR(20), kind CHAR(2), n INT, title NVARCHAR(200), crabs INT);
INSERT INTO @lots (code, kind, n, title, crabs) VALUES
    ('CS-2612-BE1', 'BE', 1, N'Cua thịt bán ế, cần biểu quyết (1)', 12),
    ('CS-2612-BE2', 'BE', 2, N'Cua thịt bán ế, cần biểu quyết (2)', 15),
    ('CS-2612-BE3', 'BE', 3, N'Cua thịt bán ế, cần biểu quyết (3)', 18),
    ('CS-2612-SL1', 'SL', 1, N'Cua thịt bán phần dư đã được thông qua (1)', 14),
    ('CS-2612-SL2', 'SL', 2, N'Cua thịt bán phần dư đã được thông qua (2)', 11),
    ('CS-2612-BC1', 'BC', 1, N'Cua thịt có đơn bao tiêu bỏ cọc (1)', 16),
    ('CS-2612-BC2', 'BC', 2, N'Cua thịt có đơn bao tiêu bỏ cọc (2)', 20),
    ('CS-2612-GN1', 'GN', 1, N'Giải ngân đợt 1, chờ quản trị duyệt', 13),
    ('CS-2612-GN2', 'GN', 2, N'Giải ngân đợt 1, chờ người nuôi giải trình', 13),
    ('CS-2612-GN3', 'GN', 3, N'Giải ngân đợt 1, đã duyệt chờ chuyển tiền', 13),
    ('CS-2612-GN4', 'GN', 4, N'Giải ngân đợt 1, đã bị dừng chi', 13),
    ('CS-2612-GN5', 'GN', 5, N'Giải ngân đợt 1, người nuôi chưa xin', 13);
IF EXISTS (SELECT 1 FROM dbo.batch WHERE batch_code IN (SELECT code FROM @lots))
    THROW 51001, 'Demo lots already exist; nothing was added.', 1;

DECLARE @tb BIGINT = (SELECT batch_id FROM dbo.batch WHERE batch_code = 'CS-2612-KT1');
DECLARE @td BIGINT = (SELECT TOP (1) grade_decision_id FROM dbo.grade_decision WHERE batch_id = @tb AND is_current = 1 AND status = 'Approved' AND final_grade = 'G1' ORDER BY grade_decision_id DESC);
DECLARE @tc BIGINT = (SELECT crab_unit_id FROM dbo.grade_decision WHERE grade_decision_id = @td);
DECLARE @to BIGINT = (SELECT TOP (1) order_id FROM dbo.sales_order WHERE batch_id = @tb AND order_type = 'PreOrder' ORDER BY order_id);
IF @td IS NULL OR @to IS NULL THROW 51002, 'Lot CS-2612-KT1 with a graded crab and an offtake order is required.', 1;
DECLARE @owner BIGINT = (SELECT TOP (1) m.user_id FROM dbo.operator_member m JOIN dbo.batch b ON b.operator_id = m.operator_id WHERE b.batch_id = @tb AND m.member_role = 'Owner');
DECLARE @payout BIGINT = (SELECT TOP (1) r.user_record_id FROM dbo.user_record r JOIN dbo.batch b ON b.operator_id = r.owner_operator_id WHERE b.batch_id = @tb AND r.record_type = 'PayoutAccount' AND r.status = 'Active');

-- Danh sách cột để sao nguyên dòng, trừ khoá và cột duy nhất.
DECLARE @bCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.batch') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_code', 'gradeai_prefix'));
DECLARE @oCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.sales_order') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('order_no', 'batch_id', 'trace_code'));
DECLARE @pCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.payment_record') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_id', 'legacy_id'));
DECLARE @k INT = 1, @total INT = (SELECT COUNT(*) FROM @lots), @sql NVARCHAR(MAX);
DECLARE @code VARCHAR(20), @kind CHAR(2), @n INT, @title NVARCHAR(200), @crabs INT, @b BIGINT, @acc BIGINT, @i INT, @tag VARCHAR(12), @w DECIMAL(9,1), @len DECIMAL(9,2), @started DATETIMEOFFSET(3);

WHILE @k <= @total
BEGIN
    SELECT @code = code, @kind = kind, @n = n, @title = title, @crabs = crabs FROM @lots WHERE seq = @k;
    SET @started = CASE WHEN @kind IN ('BE', 'SL') THEN DATEADD(HOUR, -7 * @n, DATEADD(DAY, -15, @now)) ELSE DATEADD(HOUR, -5 * @n, DATEADD(DAY, -2, @now)) END;

    SET @sql = N'INSERT INTO dbo.batch (batch_code, gradeai_prefix, ' + @bCols + N') SELECT @code, NULL, ' + @bCols + N' FROM dbo.batch WHERE batch_id = @tb;';
    EXEC sp_executesql @sql, N'@code VARCHAR(20), @tb BIGINT', @code, @tb;
    SELECT @b = batch_id FROM dbo.batch WHERE batch_code = @code;
    UPDATE dbo.batch SET title = @title, offtake_buyer_party_id = NULL, seed_quantity = @crabs, funded_quantity = @crabs,
        status = CASE WHEN @kind = 'GN' THEN 'Harvesting' ELSE 'Selling' END,
        selling_started_at = CASE WHEN @kind = 'GN' THEN NULL ELSE @started END,
        has_holding = CASE WHEN @kind = 'GN' THEN 0 ELSE has_holding END,
        funding_open_at = DATEADD(DAY, -45, @started), funding_deadline = DATEADD(DAY, -38, @started), capital_closed_at = DATEADD(DAY, -38, @started),
        stocked_at = DATEADD(DAY, -36, @started), harvest_started_at = DATEADD(DAY, -1, @started), sourcing_started_at = DATEADD(DAY, -38, @started),
        approved_at = DATEADD(DAY, -45, @started), created_at = DATEADD(DAY, -46, @started), updated_at = @started
    WHERE batch_id = @b;

    INSERT INTO dbo.batch_record (record_type, batch_id, provider_name, provider_account_no, status, opened_at, created_at, updated_at)
    SELECT 'Account', @b, provider_name, 'SBXWS02' + REPLACE(@code, '-', ''), 'Open', @started, @started, @started FROM dbo.batch_record WHERE batch_id = @tb AND record_type = 'Account';
    SET @acc = SCOPE_IDENTITY();
    INSERT INTO dbo.capital_share (batch_id, investor_id, confirmed_amount, snapshotted_at, created_at)
    SELECT @b, investor_id, confirmed_amount, DATEADD(DAY, -38, @started), DATEADD(DAY, -38, @started) FROM dbo.capital_share WHERE batch_id = @tb;
    INSERT INTO dbo.contribution (batch_id, investor_id, amount, status, reserved_at, expires_at, confirmed_at, created_at, updated_at)
    SELECT @b, investor_id, amount, status, DATEADD(DAY, -40, @started), DATEADD(DAY, -39, @started), DATEADD(DAY, -40, @started), DATEADD(DAY, -40, @started), DATEADD(DAY, -40, @started)
    FROM dbo.contribution WHERE batch_id = @tb AND status = 'Confirmed';
    INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, valid_from, valid_to, created_at, ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct)
    SELECT 'Offer', @b, spec_id, price_per_kg, conversion_weight_g, @crabs, valid_from, valid_to, @started, ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct
    FROM dbo.offer_record WHERE batch_id = @tb AND record_type = 'Offer';
    SET @sql = N'INSERT INTO dbo.payment_record (batch_id, ' + @pCols + N') SELECT @b, ' + @pCols + N' FROM dbo.payment_record WHERE batch_id = @tb AND record_type = ''Disbursement'';';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT', @b, @tb;

    -- Cua: cân từ 302 đến 348 g, giờ phân hạng cách nhau vài phút để dữ liệu không giống hệt nhau.
    SET @i = 1;
    WHILE @i <= @crabs
    BEGIN
        SET @tag = @kind + CAST(@n AS VARCHAR(1)) + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3);
        SET @w = 302 + ((@i * 17 + @n * 11 + @k * 5) % 47);
        SET @len = 7.10 + ((@i * 7 + @k * 3) % 20) / 100.0;
        INSERT INTO dbo.crab_unit (crab_code, batch_id, supply_lot_id, goods_receipt_id, species, sex, maturity, received_weight_g, condition, inventory_status, received_at, created_at, updated_at, is_grading_test)
        SELECT @tag, @b, supply_lot_id, goods_receipt_id, species, sex, maturity, @w - 45, condition, 'Graded', DATEADD(DAY, -36, @started), DATEADD(DAY, -36, @started), DATEADD(MINUTE, 4 * @i, DATEADD(HOUR, -6, @started)), 0
        FROM dbo.crab_unit WHERE crab_unit_id = @tc;
        INSERT INTO dbo.grade_decision (decision_no, crab_unit_id, batch_id, measurement_session_id, rule_set_id, version_no, status, weight_g, carapace_length_cm, c_index, edge_band_mm,
            proposed_size, proposed_c_level, proposed_sensory, proposed_grade, final_size, final_grade, spec_id, is_substandard, live_status, food_safety, decided_by, decided_at, qc_inspection_id, is_current, created_at, updated_at, roe_assessment)
        SELECT 'GD' + @tag, SCOPE_IDENTITY(), @b, measurement_session_id, rule_set_id, version_no, status, @w, @len, ROUND(@w / (@len * @len * @len), 4), edge_band_mm,
            proposed_size, proposed_c_level, proposed_sensory, proposed_grade, final_size, final_grade, spec_id, 0, live_status, food_safety, decided_by, DATEADD(MINUTE, 4 * @i, DATEADD(HOUR, -6, @started)), qc_inspection_id, 1,
            DATEADD(MINUTE, 4 * @i, DATEADD(HOUR, -6, @started)), DATEADD(MINUTE, 4 * @i, DATEADD(HOUR, -6, @started)), roe_assessment
        FROM dbo.grade_decision WHERE grade_decision_id = @td;
        SET @i += 1;
    END

    IF @kind = 'SL'
    BEGIN
        DECLARE @cap DECIMAL(18,0) = (SELECT SUM(confirmed_amount) FROM dbo.capital_share WHERE batch_id = @b), @top BIGINT, @topCap DECIMAL(18,0), @dec BIGINT;
        SELECT TOP (1) @top = investor_id, @topCap = confirmed_amount FROM dbo.capital_share WHERE batch_id = @b ORDER BY confirmed_amount DESC;
        INSERT INTO dbo.batch_record (record_type, batch_id, decision_no, decision_kind, proposal, proposed_by, opened_at, closes_at, status, eligible_capital, yes_capital, no_capital, decided_at, scope_version, scope_summary_json, scope_locked_at)
        SELECT 'CollectiveDecision', @b, 'QDWS02SL' + CAST(@n AS VARCHAR(1)), 'SurplusSale', N'Bán phần dư ngoài sàn sau khi hết 14 ngày bán.', @owner, DATEADD(HOUR, 1, DATEADD(DAY, 14, @started)), DATEADD(HOUR, 73, DATEADD(DAY, 14, @started)), 'Passed',
            @cap, @topCap, 0, DATEADD(HOUR, 6, DATEADD(DAY, 14, @started)), 1,
            (SELECT CONCAT('{"totalCrabs":', COUNT(*), ',"totalKg":', CAST(SUM(weight_g) / 1000 AS DECIMAL(9,3)), ',"substandardCrabs":0,"sizes":[{"size":"', MAX(final_size), '","count":', COUNT(*), '}]}') FROM dbo.grade_decision WHERE batch_id = @b),
            DATEADD(HOUR, 1, DATEADD(DAY, 14, @started));
        SET @dec = SCOPE_IDENTITY();
        INSERT INTO dbo.batch_record (record_type, decision_id, investor_id, capital, choice, voted_at) VALUES ('Vote', @dec, @top, @topCap, 'Yes', DATEADD(HOUR, 6, DATEADD(DAY, 14, @started)));
        INSERT INTO dbo.decision_crab_scope (decision_id, batch_id, crab_unit_id, scope_status, locked_at, updated_at)
        SELECT @dec, @b, crab_unit_id, 'Eligible', @started, @started FROM dbo.crab_unit WHERE batch_id = @b;
    END

    IF @kind = 'BC'
    BEGIN
        DECLARE @o BIGINT, @no VARCHAR(20) = 'ODBOCOC00000' + CAST(@n AS VARCHAR(1)), @line BIGINT, @tr BIGINT, @dep DECIMAL(18,0), @placed DATETIMEOFFSET(3) = DATEADD(DAY, -41, @started);
        DECLARE @why NVARCHAR(200) = CASE @n WHEN 1 THEN N'Nhà đầu tư huỷ đơn bao tiêu sau khi đã đặt cọc' ELSE N'Nhà đầu tư không nhận hàng khi trại giao' END;
        SET @sql = N'INSERT INTO dbo.sales_order (order_no, batch_id, trace_code, ' + @oCols + N') SELECT @no, @b, NULL, ' + @oCols + N' FROM dbo.sales_order WHERE order_id = @to;';
        EXEC sp_executesql @sql, N'@no VARCHAR(20), @b BIGINT, @to BIGINT', @no, @b, @to;
        SELECT @o = order_id, @dep = deposit_amount FROM dbo.sales_order WHERE order_no = @no;
        UPDATE dbo.sales_order SET status = 'Forfeited', cancel_reason = @why, forfeited_at = @now, placed_at = @placed, hold_expires_at = DATEADD(MINUTE, 15, @placed), deposited_at = DATEADD(MINUTE, 6, @placed),
            confirmed_at = DATEADD(MINUTE, 6, @placed), shipped_at = NULL, created_at = @placed, updated_at = @now WHERE order_id = @o;
        INSERT INTO dbo.sales_record (record_type, order_id, batch_id, offer_id, spec_id, order_mode, qty_crabs, qty_kg, converted_crabs, price_per_kg, conversion_weight_g, estimated_kg, estimated_value, created_at)
        SELECT 'Line', @o, @b, (SELECT offer_record_id FROM dbo.offer_record x WHERE x.batch_id = @b AND x.spec_id = s.spec_id), spec_id, order_mode, qty_crabs, qty_kg, converted_crabs, price_per_kg, conversion_weight_g, estimated_kg, estimated_value, @placed
        FROM dbo.sales_record s WHERE order_id = @to AND record_type = 'Line';
        SET @line = SCOPE_IDENTITY();
        INSERT INTO dbo.delivery_record (record_type, order_id, seq, due_date, status, created_at, updated_at, promised_at)
        VALUES ('Tranche', @o, 1, CAST(DATEADD(DAY, 1, @started) AS DATE), 'Cancelled', @placed, @now, DATEADD(DAY, 1, @started));
        SET @tr = SCOPE_IDENTITY();
        INSERT INTO dbo.delivery_record (record_type, tranche_id, line_id, qty_crabs, converted_crabs) VALUES ('TrancheLine', @tr, @line, 10, 10);
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, order_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
        VALUES ('Request', @acc, @dep, @o, 'Paid', @placed, DATEADD(MINUTE, 6, @placed), @no, 'PreOrderDeposit', DATEADD(MINUTE, 15, @placed), 0);
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, actor_id, created_at, order_id, line_id, tranche_id, grade_decision_id, crab_spec_id, is_substitution, status, allocated_at, released_at, release_reason)
        SELECT TOP (10) 'Allocation', g.crab_unit_id, @b, 1, g.decided_by, @started, @o, @line, @tr, g.grade_decision_id, g.spec_id, 0, 'Released', @started, @now, N'Mất cọc: ' + @why
        FROM dbo.grade_decision g WHERE g.batch_id = @b ORDER BY g.grade_decision_id;
        INSERT INTO dbo.sales_record (record_type, order_id, revenue_batch_id, source_type, amount, recognized_at, note)
        VALUES ('Revenue', @o, @b, 'ForfeitedDeposit', @dep, @now, N'Mất cọc đơn ' + @no);
    END

    IF @kind = 'GN'
    BEGIN
        DECLARE @m1 BIGINT = (SELECT payment_record_id FROM dbo.payment_record WHERE batch_id = @b AND record_type = 'Disbursement' AND tranche_no = 1);
        UPDATE dbo.payment_record SET
            status = CASE @n WHEN 1 THEN 'Requested' WHEN 2 THEN 'NeedsExplanation' WHEN 3 THEN 'Released' WHEN 4 THEN 'Blocked' ELSE 'Planned' END,
            requested_at = CASE WHEN @n <= 4 THEN DATEADD(HOUR, -9 * @n, @now) END,
            explanation_requested_at = CASE WHEN @n = 2 THEN DATEADD(HOUR, -4, @now) END,
            explanation_deadline = CASE WHEN @n = 2 THEN DATEADD(HOUR, 68, @now) END,
            released_at = CASE WHEN @n = 3 THEN DATEADD(HOUR, -2, @now) END, updated_at = @now
        WHERE payment_record_id = @m1;
        IF @n = 3
            INSERT INTO dbo.payment_record (record_type, batch_account_id, instruction_type, amount, payout_account_id, beneficiary_note, tranche_id, status, created_at, updated_at, refunds_resale_goods)
            SELECT 'Instruction', @acc, 'Disbursement', planned_amount, @payout, N'Giải ngân đợt 1 lô ' + @code, @m1, 'Created', DATEADD(HOUR, -2, @now), DATEADD(HOUR, -2, @now), 0 FROM dbo.payment_record WHERE payment_record_id = @m1;
    END
    SET @k += 1;
END
COMMIT TRANSACTION;

SELECT b.batch_code, b.status, b.title, (SELECT COUNT(*) FROM dbo.crab_unit c WHERE c.batch_id = b.batch_id) AS crabs,
    (SELECT status FROM dbo.payment_record p WHERE p.batch_id = b.batch_id AND p.record_type = 'Disbursement' AND p.tranche_no = 1) AS tranche1,
    (SELECT MAX(status) FROM dbo.sales_order o WHERE o.batch_id = b.batch_id) AS order_status,
    (SELECT MAX(status) FROM dbo.batch_record d WHERE d.batch_id = b.batch_id AND d.record_type = 'CollectiveDecision') AS vote
FROM dbo.batch b WHERE b.batch_code LIKE 'CS-2612-BE_' OR b.batch_code LIKE 'CS-2612-SL_' OR b.batch_code LIKE 'CS-2612-BC_' OR b.batch_code LIKE 'CS-2612-GN_' ORDER BY b.batch_id;
