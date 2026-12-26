-- Dữ liệu thử ở máy cho kịch bản WF-04 bắt đầu từ bước phân bổ bao tiêu; không phải migration, không chạy trên môi trường thật.
--   CS-2612-BT1: Lô chính, đã phân hạng xong. 32 con: 2 chết, 2 bị loại, 28 đạt; 10 con đã giữ cho đơn bao tiêu, 18 con còn lại bán sỉ.
--   CS-2612-BT2: đơn bao tiêu 10 con mới giữ được 7, còn 4 con chờ kiểm phẩm duyệt. Duyệt 3 con đầu thì đủ đơn, con thứ tư vào tồn; duyệt hết thì Lô mở bán.
--   CS-2612-BT3: thiếu cua. Đơn bao tiêu 10 con nhưng chỉ có 8 con đạt; duyệt con cuối thì hệ thống báo thiếu cho người bao tiêu.
--   CS-2612-BT4: Lô 500 con, chi phí 100.000 đ/con. 15 chết, 5 bị loại, 410 loại 1, 70 loại 2; 200 con loại 1 đã giữ cho đơn bao tiêu, còn 280 con bán sỉ gồm cả loại 1 và loại 2, hai khoảng cân.
-- Mỗi Lô có đủ dữ liệu của các bên: hai nhà đầu tư góp vốn và chuyển khoản, chi phí đã khoá, đơn mua cua và phiếu nhận, hộp nuôi, nhật ký hằng ngày,
-- giải ngân đợt 1 và 2 đã chi, số đo từ trạm, biên bản kiểm phẩm, đơn bao tiêu đã cọc.
-- Sao từ Lô CS-2612-KT1 và đơn bao tiêu của Lô đó, ảnh cua bị loại lấy từ một quyết định loại có sẵn, nên cần có trước các thứ này. Lô đã tồn tại thì bỏ qua, chỉ tạo Lô còn thiếu.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CrabShareDev' AND DB_NAME() NOT LIKE N'CrabShare%Test%'
    THROW 51000, 'Demo lots may only be added to CrabShareDev or a CrabShare*Test* database.', 1;

BEGIN TRANSACTION;
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
-- Thứ tự cua trong Lô: loại 1 đã duyệt (good), loại 2 đã duyệt (below), chờ duyệt (pending), chết (dead), bị loại (rejected).
-- small_good, small_below: số con thuộc khoảng 250–<300 g trong loại 1 và loại 2. want: số con của đơn bao tiêu. unit_cost: chi phí một con.
-- in_step, step: số phút giữa hai con lúc kiểm nhận và lúc kiểm phẩm; graded_ago: giờ từ lúc bắt đầu kiểm phẩm đến nay; open_after: giờ từ lúc đó đến lúc mở bán.
DECLARE @lots TABLE (n INT PRIMARY KEY, title NVARCHAR(200), good INT, pending INT, dead INT, rejected INT, below INT, small_good INT, small_below INT, want INT, unit_cost INT, in_step INT, step INT, graded_ago INT, open_after INT);
INSERT INTO @lots VALUES
    (1, N'Lô chính WF-04: phân bổ bao tiêu', 28, 0, 2, 2, 0, 0, 0, 10, 400000, 3, 5, 5, 3),
    (2, N'WF-04: còn 4 con chờ kiểm phẩm duyệt', 7, 4, 2, 2, 0, 0, 0, 10, 400000, 3, 5, 5, 3),
    (3, N'WF-04: thiếu cua cho đơn bao tiêu', 7, 1, 2, 2, 0, 0, 0, 10, 400000, 3, 5, 5, 3),
    (4, N'WF-04: Lô 500 con, bao tiêu và bán sỉ loại 1, loại 2', 410, 0, 15, 5, 70, 120, 25, 200, 100000, 1, 3, 31, 27);
IF (SELECT COUNT(*) FROM dbo.batch WHERE batch_code LIKE 'CS-2612-BT[1-4]') = 4
    THROW 51001, 'Demo lots already exist; nothing was added.', 1;

DECLARE @tb BIGINT = (SELECT batch_id FROM dbo.batch WHERE batch_code = 'CS-2612-KT1');
DECLARE @td BIGINT = (SELECT TOP (1) grade_decision_id FROM dbo.grade_decision WHERE batch_id = @tb AND is_current = 1 AND status = 'Approved' AND final_grade = 'G1' ORDER BY grade_decision_id DESC);
DECLARE @tc BIGINT = (SELECT crab_unit_id FROM dbo.grade_decision WHERE grade_decision_id = @td);
DECLARE @to BIGINT = (SELECT TOP (1) order_id FROM dbo.sales_order WHERE batch_id = @tb AND order_type = 'PreOrder' ORDER BY order_id);
DECLARE @photo NVARCHAR(500), @sha VARCHAR(64);
SELECT TOP (1) @photo = photo_uri, @sha = photo_sha256 FROM dbo.grade_decision WHERE status = 'Rejected' AND photo_uri IS NOT NULL ORDER BY grade_decision_id;
IF @td IS NULL OR @to IS NULL OR @photo IS NULL THROW 51002, 'Lot CS-2612-KT1 with a graded crab and an offtake order, and one rejected decision with a photo, are required.', 1;

DECLARE @bCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.batch') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_code', 'gradeai_prefix'));
DECLARE @oCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.sales_order') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('order_no', 'batch_id', 'trace_code'));
DECLARE @pCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.payment_record') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_id', 'legacy_id'));
DECLARE @sCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.supply_record') AND is_identity = 0 AND is_computed = 0
    AND name NOT IN ('batch_id', 'legacy_id', 'po_no', 'lot_code', 'receipt_no', 'procurement_order_id', 'supply_lot_id'));
DECLARE @rCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.batch_record') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_id', 'legacy_id'));
DECLARE @n INT = 1, @sql NVARCHAR(MAX), @code VARCHAR(20), @title NVARCHAR(200), @good INT, @pending INT, @dead INT, @rejected INT, @crabs INT, @b BIGINT, @acc BIGINT;
DECLARE @i INT, @kind VARCHAR(8), @tag VARCHAR(12), @w DECIMAL(9,1), @len DECIMAL(9,2), @at DATETIMEOFFSET(3), @graded DATETIMEOFFSET(3) = DATEADD(HOUR, -5, @now), @crab BIGINT;
DECLARE @op BIGINT = (SELECT operator_id FROM dbo.batch WHERE batch_id = @tb), @farmer BIGINT = (SELECT TOP (1) received_by FROM dbo.supply_record WHERE batch_id = @tb AND record_type = 'GoodsReceipt');
DECLARE @qc BIGINT = (SELECT decided_by FROM dbo.grade_decision WHERE grade_decision_id = @td), @tCrabs INT = (SELECT seed_quantity FROM dbo.batch WHERE batch_id = @tb);
DECLARE @station BIGINT = (SELECT TOP (1) device_id FROM dbo.device WHERE operator_id = @op AND device_type = 'Station' ORDER BY device_id);
DECLARE @payout BIGINT = (SELECT TOP (1) i.payout_account_id FROM dbo.payment_record i JOIN dbo.batch_record a ON a.batch_record_id = i.batch_account_id JOIN dbo.batch x ON x.batch_id = a.batch_id
    WHERE i.record_type = 'Instruction' AND i.instruction_type = 'Disbursement' AND x.operator_id = @op AND i.payout_account_id IS NOT NULL ORDER BY i.payment_record_id);
IF @payout IS NULL THROW 51003, 'A disbursement instruction of the same farm (seed WS02) is required for the payout account.', 1;
DECLARE @cap DECIMAL(18,0), @po BIGINT, @lot BIGINT, @gr BIGINT, @ver BIGINT, @slot BIGINT, @ses BIGINT, @ins BIGINT, @stock DATETIMEOFFSET(3) = DATEADD(DAY, -36, @now), @req BIGINT, @txn BIGINT, @x BIGINT, @amt DECIMAL(18,0), @d INT, @key VARCHAR(12), @t DATETIMEOFFSET(3), @pct DECIMAL(9,2);
DECLARE @o BIGINT, @no VARCHAR(20), @line BIGINT, @tr BIGINT, @dep DECIMAL(18,0), @placed DATETIMEOFFSET(3);
-- Giờ hẹn nhận: 10:00 sáng, sáu ngày sau, để còn đủ thời gian thử.
DECLARE @promised DATETIMEOFFSET(3) = TODATETIMEOFFSET(DATEADD(HOUR, 10, CAST(DATEADD(DAY, 6, CAST(SWITCHOFFSET(@now, '+07:00') AS DATE)) AS DATETIME2)), '+07:00');

DECLARE @below INT, @smallGood INT, @smallBelow INT, @want INT, @unit INT, @inStep INT, @step INT, @openAfter INT, @j INT, @m INT, @specM BIGINT = (SELECT offer_record_id FROM dbo.offer_record WHERE spec_code = 'FAT-M-G1');
DECLARE @free TABLE (rn INT IDENTITY PRIMARY KEY, slot_id BIGINT);

WHILE @n <= 4
BEGIN
    SELECT @title = title, @good = good, @pending = pending, @dead = dead, @rejected = rejected, @crabs = good + below + pending + dead + rejected,
        @below = below, @smallGood = small_good, @smallBelow = small_below, @want = want, @unit = unit_cost, @inStep = in_step, @step = step, @openAfter = open_after, @graded = DATEADD(HOUR, -graded_ago, @now) FROM @lots WHERE n = @n;
    SET @code = 'CS-2612-BT' + CAST(@n AS VARCHAR(1));
    IF EXISTS (SELECT 1 FROM dbo.batch WHERE batch_code = @code) BEGIN SET @n += 1; CONTINUE; END
    SET @cap = @crabs * @unit;

    SET @sql = N'INSERT INTO dbo.batch (batch_code, gradeai_prefix, ' + @bCols + N') SELECT @code, NULL, ' + @bCols + N' FROM dbo.batch WHERE batch_id = @tb;';
    EXEC sp_executesql @sql, N'@code VARCHAR(20), @tb BIGINT', @code, @tb;
    SELECT @b = batch_id FROM dbo.batch WHERE batch_code = @code;
    UPDATE dbo.batch SET title = @title, offtake_buyer_party_id = NULL, seed_quantity = @crabs, funded_quantity = @crabs,
        target_capital = @cap, max_capital = @cap, total_confirmed_capital = @cap, min_viable_capital = @cap * 85 / 100, standard_cost_per_crab = @unit, expected_avg_weight_g = CASE @n WHEN 4 THEN 310 ELSE expected_avg_weight_g END, expected_output_kg = @crabs * CASE @n WHEN 4 THEN 0.31 ELSE 0.42 END, expected_receipt_date = CAST(@stock AS DATE),
        status = CASE @pending WHEN 0 THEN 'Selling' ELSE 'Harvesting' END, selling_started_at = CASE @pending WHEN 0 THEN DATEADD(HOUR, @openAfter, @graded) END,
        funding_open_at = DATEADD(DAY, -45, @now), funding_deadline = DATEADD(DAY, -38, @now), capital_closed_at = DATEADD(DAY, -38, @now),
        sourcing_started_at = DATEADD(DAY, -38, @now), stocked_at = @stock, harvest_started_at = DATEADD(HOUR, -3, @graded),
        approved_at = DATEADD(DAY, -45, @now), created_at = DATEADD(DAY, -46, @now), updated_at = @now
    WHERE batch_id = @b;
    SET @key = CAST(@b AS VARCHAR(12));

    SET @sql = N'INSERT INTO dbo.batch_record (batch_id, ' + @rCols + N') SELECT @b, ' + @rCols + N' FROM dbo.batch_record WHERE batch_id = @tb AND (record_type = ''RemunerationTier'' OR record_type = ''Participant'' AND participant_role <> ''OfftakeBuyer'');';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT', @b, @tb;
    UPDATE dbo.batch_record SET joined_at = DATEADD(DAY, -40, @now) WHERE batch_id = @b AND record_type = 'Participant';
    INSERT INTO dbo.batch_record (record_type, batch_id, status, created_at, holding_code, method, stocked_at, expected_end_date, responsible_user_id)
    SELECT 'HoldingOperation', @b, status, @stock, 'HOWS03' + @key, method, @stock, CAST(@now AS DATE), responsible_user_id FROM dbo.batch_record WHERE batch_id = @tb AND record_type = 'HoldingOperation';
    INSERT INTO dbo.batch_record (record_type, batch_id, provider_name, provider_account_no, status, opened_at, created_at, updated_at)
    SELECT 'Account', @b, provider_name, 'SBXWS03' + @key, 'Open', DATEADD(DAY, -45, @now), DATEADD(DAY, -45, @now), @now FROM dbo.batch_record WHERE batch_id = @tb AND record_type = 'Account';
    SET @acc = SCOPE_IDENTITY();
    INSERT INTO dbo.capital_share (batch_id, investor_id, confirmed_amount, snapshotted_at, created_at)
    SELECT @b, investor_id, confirmed_amount * @cap / (@tCrabs * 400000), DATEADD(DAY, -38, @now), DATEADD(DAY, -38, @now) FROM dbo.capital_share WHERE batch_id = @tb;
    INSERT INTO dbo.contribution (batch_id, investor_id, amount, status, reserved_at, expires_at, confirmed_at, created_at, updated_at)
    SELECT @b, investor_id, amount * @cap / (@tCrabs * 400000), status, DATEADD(DAY, -40, @now), DATEADD(DAY, -39, @now), DATEADD(DAY, -40, @now), DATEADD(DAY, -40, @now), DATEADD(DAY, -40, @now)
    FROM dbo.contribution WHERE batch_id = @tb AND status = 'Confirmed';
    -- Mỗi khoản góp có yêu cầu chuyển khoản, giao dịch tiền vào và lần khớp tiền.
    SET @x = 0;
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @x = contribution_id, @amt = amount, @t = confirmed_at FROM dbo.contribution WHERE batch_id = @b AND contribution_id > @x ORDER BY contribution_id;
        IF @@ROWCOUNT = 0 BREAK;
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, contribution_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
        VALUES ('Request', @acc, @amt, @x, 'Paid', DATEADD(MINUTE, -5, @t), @t, 'GVWS03' + CAST(@x AS VARCHAR(12)), 'Contribution', DATEADD(MINUTE, 25, @t), 0);
        SET @req = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
        VALUES ('Transaction', @acc, @amt, 'DEMO-WS03-GV' + CAST(@x AS VARCHAR(12)), 'In', 'GVWS03' + CAST(@x AS VARCHAR(12)), @req, 'Matched', @t, @t, 0);
        SET @txn = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @amt, 'Applied', @txn, 'Contribution', @x, @t, 0);
    END

    -- Bản chi phí: khoản cua giống theo số con, các khoản khác theo tỷ lệ số con; ghi nháp rồi mới khoá vì bản đã khoá không sửa được.
    INSERT INTO dbo.cost_record (record_type, batch_id, version_no, status, submitted_at, created_at, updated_at) VALUES ('Version', @b, 1, 'Draft', DATEADD(DAY, -46, @now), DATEADD(DAY, -46, @now), DATEADD(DAY, -46, @now));
    SET @ver = SCOPE_IDENTITY();
    INSERT INTO dbo.cost_record (record_type, created_at, cost_version_id, category, description, quantity, unit, unit_price, basis, cost_bearer)
    SELECT 'Item', DATEADD(DAY, -46, @now), @ver, i.category, CASE i.category WHEN 'Seed' THEN N'Cua giống ' + CAST(@crabs AS NVARCHAR(5)) + N' con' ELSE i.description END,
        CASE i.category WHEN 'Seed' THEN @crabs ELSE i.quantity END, i.unit, CASE i.category WHEN 'Seed' THEN i.unit_price * @unit / 400000 ELSE i.unit_price * @cap / (@tCrabs * 400000) END, i.basis, i.cost_bearer
    FROM dbo.cost_record i JOIN dbo.cost_record v ON v.cost_record_id = i.cost_version_id WHERE v.batch_id = @tb AND v.status = 'Locked' AND i.record_type = 'Item';
    INSERT INTO dbo.cost_record (record_type, cost_version_id, tranche_no, unlock_condition, milestone_kind, milestone_name, pct)
    SELECT 'TranchePlan', @ver, i.tranche_no, i.unlock_condition, i.milestone_kind, i.milestone_name, i.pct
    FROM dbo.cost_record i JOIN dbo.cost_record v ON v.cost_record_id = i.cost_version_id WHERE v.batch_id = @tb AND v.status = 'Locked' AND i.record_type = 'TranchePlan';
    UPDATE dbo.cost_record SET status = 'Locked', approved_by = (SELECT approved_by FROM dbo.batch WHERE batch_id = @tb), approved_at = DATEADD(DAY, -45, @now), locked_at = DATEADD(DAY, -45, @now), updated_at = DATEADD(DAY, -45, @now) WHERE cost_record_id = @ver;

    -- Mua cua: đơn mua, nguồn cua, phiếu nhận đã kiểm xong.
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, po_no, ' + @sCols + N') SELECT @b, ''POWS03'' + @key, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''ProcurementOrder''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @id BIGINT OUTPUT', @b, @tb, @key, @po OUTPUT;
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, lot_code, procurement_order_id, ' + @sCols + N') SELECT @b, ''LNWS03'' + @key, @po, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''SupplyLot''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @po BIGINT, @id BIGINT OUTPUT', @b, @tb, @key, @po, @lot OUTPUT;
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, receipt_no, supply_lot_id, ' + @sCols + N') SELECT @b, ''GRWS03'' + @key, @lot, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''GoodsReceipt''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @lot BIGINT, @id BIGINT OUTPUT', @b, @tb, @key, @lot, @gr OUTPUT;
    UPDATE dbo.supply_record SET quantity = @crabs, ordered_on = CAST(DATEADD(DAY, -38, @now) AS DATE), created_at = DATEADD(DAY, -38, @now), updated_at = @stock WHERE supply_record_id = @po;
    UPDATE dbo.supply_record SET declared_count = @crabs, declared_weight_kg = @crabs * 0.28, harvested_on = CAST(DATEADD(DAY, -37, @now) AS DATE), created_at = DATEADD(DAY, -37, @now), updated_at = @stock WHERE supply_record_id = @lot;
    UPDATE dbo.supply_record SET accepted_count = @crabs, received_at = @stock, completed_at = DATEADD(MINUTE, 60 + @inStep * @crabs, @stock), created_at = @stock, updated_at = DATEADD(MINUTE, 60 + @inStep * @crabs, @stock) WHERE supply_record_id = @gr;
    INSERT INTO dbo.qc_record (record_type, batch_id, assignment_kind, target_type, target_id, qc_user_id, assigned_at, status, completed_at)
    VALUES ('Assignment', @b, 'IncomingInspection', 'GoodsReceipt', @gr, @qc, @stock, 'Completed', DATEADD(MINUTE, 60 + @inStep * @crabs, @stock));

    -- Nhật ký chăm sóc từng ngày, từ ngày thả tới hôm qua.
    SET @d = 36;
    WHILE @d >= 1
    BEGIN
        INSERT INTO dbo.care_record (record_type, batch_id, created_at, log_date, water_temp_c, salinity_ppt, ph, feed_kg, source, plausibility_flag, recorded_by, received_at)
        VALUES ('Log', @b, DATEADD(DAY, -@d, @now), CAST(DATEADD(DAY, -@d, SWITCHOFFSET(@now, '+07:00')) AS DATE), 27.5 + (@d * 7 % 13) / 10.0, 15.0 + (@d % 3) * 0.5, 7.8 + (@d % 3) / 10.0, ROUND(@crabs * 0.012 + (36 - @d) * 0.002, 3), 'Manual', 'Ok', @farmer, DATEADD(DAY, -@d, @now));
        SET @d -= 1;
    END
    INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, valid_from, valid_to, created_at, ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct)
    SELECT 'Offer', @b, spec_id, price_per_kg, conversion_weight_g, @crabs, valid_from, valid_to, DATEADD(DAY, -45, @now), ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct
    FROM dbo.offer_record WHERE batch_id = @tb AND record_type = 'Offer';
    SET @sql = N'INSERT INTO dbo.payment_record (batch_id, ' + @pCols + N') SELECT @b, ' + @pCols + N' FROM dbo.payment_record WHERE batch_id = @tb AND record_type = ''Disbursement'';';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT', @b, @tb;
    -- Giải ngân: đợt nhận cua và đợt giữa vụ đã chi cho trại, đợt quyết toán còn chờ.
    SET @d = 1;
    WHILE @d <= 3
    BEGIN
        SELECT @x = payment_record_id, @pct = pct FROM dbo.payment_record WHERE batch_id = @b AND record_type = 'Disbursement' AND tranche_no = @d;
        SET @amt = ROUND(@cap * @pct / 100, 0);
        SET @t = CASE @d WHEN 1 THEN DATEADD(DAY, -35, @now) ELSE DATEADD(DAY, -17, @now) END;
        UPDATE dbo.payment_record SET planned_amount = @amt, created_at = DATEADD(DAY, -38, @now), updated_at = CASE WHEN @d < 3 THEN @t ELSE DATEADD(DAY, -38, @now) END,
            status = CASE WHEN @d < 3 THEN 'Released' ELSE 'Planned' END, requested_at = CASE WHEN @d < 3 THEN DATEADD(HOUR, -20, @t) END, released_at = CASE WHEN @d < 3 THEN @t END WHERE payment_record_id = @x;
        IF @d < 3
        BEGIN
            INSERT INTO dbo.payment_record (record_type, batch_account_id, instruction_type, amount, payout_account_id, beneficiary_note, tranche_id, status, sent_at, completed_at, created_at, updated_at, refunds_resale_goods)
            VALUES ('Instruction', @acc, 'Disbursement', @amt, @payout, N'Giải ngân đợt ' + CAST(@d AS NVARCHAR(1)) + N' lô ' + @code, @x, 'Succeeded', @t, DATEADD(MINUTE, 3, @t), @t, DATEADD(MINUTE, 3, @t), 0);
            SET @req = SCOPE_IDENTITY();
            INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, instruction_id, match_status, occurred_at, received_at, refunds_resale_goods)
            VALUES ('Transaction', @acc, @amt, 'DEMO-WS03-CHI' + CAST(@req AS VARCHAR(12)), 'Out', 'CHI' + RIGHT('00000000' + CAST(@req AS VARCHAR(8)), 8), @req, 'Matched', DATEADD(MINUTE, 3, @t), DATEADD(MINUTE, 3, @t), 0);
        END
        SET @d += 1;
    END
    INSERT INTO dbo.qc_record (record_type, batch_id, assignment_kind, target_type, target_id, qc_user_id, assigned_at, status, completed_at)
    SELECT TOP (1) 'Assignment', @b, assignment_kind, target_type, @b, qc_user_id, DATEADD(HOUR, -2, @graded), CASE @pending WHEN 0 THEN 'Completed' ELSE 'Assigned' END,
        CASE @pending WHEN 0 THEN DATEADD(HOUR, @openAfter, @graded) END
    FROM dbo.qc_record WHERE batch_id = @tb AND record_type = 'Assignment' AND assignment_kind = 'GradingSession';

    -- Cua đạt cân từ 302 đến 348 g và cách nhau vài phút để dữ liệu không giống hệt nhau.
    -- Lô 500 con xáo thứ tự để loại 1, loại 2 và cua chết nằm xen nhau.
    DELETE FROM @free;
    INSERT INTO @free (slot_id) SELECT TOP (@crabs) p.slot_id FROM dbo.physical_slot p WHERE p.operator_id = @op AND p.status = 'Available' AND NOT EXISTS (SELECT 1 FROM dbo.slot_allocation a WHERE a.slot_id = p.slot_id AND a.released_at IS NULL)
        AND NOT EXISTS (SELECT 1 FROM dbo.inventory_record i WHERE i.slot_id = p.slot_id) ORDER BY p.slot_code;
    IF @@ROWCOUNT < @crabs THROW 51004, 'Not enough unused boxes at the farm.', 1;
    SELECT @slot = MIN(rn) - 1 FROM @free;
    SET @x = @slot;
    SET @i = 1;
    WHILE @i <= @crabs
    BEGIN
        SET @j = CASE @n WHEN 4 THEN (@i * 177) % @crabs + 1 ELSE @i END;
        SET @kind = CASE WHEN @j <= @good THEN 'good' WHEN @j <= @good + @below THEN 'below' WHEN @j <= @good + @below + @pending THEN 'pending' WHEN @j <= @good + @below + @pending + @dead THEN 'dead' ELSE 'rejected' END;
        SET @m = CASE WHEN @j <= @smallGood OR @j BETWEEN @good + 1 AND @good + @smallBelow THEN 1 ELSE 0 END;
        SET @tag = 'BT' + CAST(@n AS VARCHAR(1)) + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3);
        SET @w = 302 - 50 * @m + ((@i * 17 + @n * 11) % 47) + CASE @n WHEN 4 THEN (@i * 3 % 10) / 10.0 ELSE 0 END;
        SET @len = 7.10 - 0.45 * @m + CASE @kind WHEN 'below' THEN 1.20 ELSE 0 END + ((@i * 7 + @n * 3) % 20) / 100.0;
        SET @at = CASE @kind WHEN 'dead' THEN DATEADD(DAY, CASE @n WHEN 4 THEN -4 - (@i * 7 % 28) ELSE -20 + 11 * (@i % 2) END, @now) ELSE DATEADD(MINUTE, @step * @i, @graded) END;
        INSERT INTO dbo.crab_unit (crab_code, batch_id, supply_lot_id, goods_receipt_id, species, sex, maturity, received_weight_g, condition, inventory_status, received_at, created_at, updated_at, is_grading_test)
        SELECT @tag, @b, @lot, @gr, species, sex, maturity, @w - 45, CASE @kind WHEN 'dead' THEN 'Dead' WHEN 'rejected' THEN 'Weak' ELSE condition END,
            CASE WHEN @kind IN ('good', 'below') THEN 'Graded' WHEN @kind = 'pending' THEN 'Holding' WHEN @kind = 'dead' THEN 'Dead' ELSE 'Destroyed' END, @stock, @stock, @at, 0
        FROM dbo.crab_unit WHERE crab_unit_id = @tc;
        SET @crab = SCOPE_IDENTITY();
        -- Con cua vào hộp từ ngày thả; rời hộp khi chết hoặc khi kiểm phẩm chốt hạng.
        SET @slot = (SELECT slot_id FROM @free WHERE rn = @x + @i);
        UPDATE dbo.physical_slot SET status = 'Occupied', updated_at = @stock WHERE slot_id = @slot;
        INSERT INTO dbo.slot_allocation (batch_id, slot_id, allocated_at, created_at) VALUES (@b, @slot, @stock, @stock);
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, slot_id, actor_id, created_at, assigned_at, left_at, box_reason, leave_reason, is_substitution, status)
        VALUES ('BoxAssignment', @crab, @b, 1, @slot, @farmer, @stock, @stock, CASE @kind WHEN 'pending' THEN NULL ELSE @at END, 'Stock', CASE @kind WHEN 'good' THEN 'Harvested' WHEN 'below' THEN 'Harvested' WHEN 'dead' THEN 'Died' WHEN 'rejected' THEN 'Destroyed' END, 0, 'Active');
        INSERT INTO dbo.qc_record (record_type, inspection_no, inspection_kind, batch_id, goods_receipt_id, crab_unit_id, inspector_id, inspected_at, species, sex, maturity, species_ok, alive, healthy, food_safe, weight_g, conclusion, created_at, status)
        SELECT 'Inspection', 'QN' + @key + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3), 'Incoming', @b, @gr, @crab, @qc, DATEADD(MINUTE, @inStep * @i, @stock), species, sex, maturity, 1, 1, 1, 1, @w - 45, 'Accepted', DATEADD(MINUTE, @inStep * @i, @stock), 'Assigned' FROM dbo.crab_unit WHERE crab_unit_id = @crab;
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, weight_g, reason, source, slot_id, actor_id, created_at, is_substitution, status)
        SELECT 'Event', @crab, @b, e.kind, e.at, 1, e.w, e.reason, e.src, e.slot, e.actor, e.at, 0, 'Active' FROM (VALUES
            ('Received', DATEADD(MINUTE, @inStep * @i, @stock), @w - 45, NULL, 'Qc', NULL, @qc),
            ('Boxed', DATEADD(MINUTE, @inStep * @i + 1, @stock), NULL, NULL, 'App', @slot, @farmer),
            (CASE @kind WHEN 'good' THEN 'Graded' WHEN 'below' THEN 'Graded' WHEN 'dead' THEN 'Died' WHEN 'rejected' THEN 'Destroyed' END, @at, NULL, CASE @kind WHEN 'good' THEN CASE @m WHEN 1 THEN N'M G1' ELSE N'L G1' END WHEN 'below' THEN CASE @m WHEN 1 THEN N'M BELOW' ELSE N'L BELOW' END WHEN 'dead' THEN N'Phát hiện chết khi kiểm hộp buổi sáng' ELSE N'Cua yếu, không đủ điều kiện bán' END,
                CASE @kind WHEN 'dead' THEN 'App' ELSE 'Qc' END, CASE @kind WHEN 'dead' THEN @slot END, CASE @kind WHEN 'dead' THEN @farmer ELSE @qc END)) e(kind, at, w, reason, src, slot, actor)
        WHERE e.kind IS NOT NULL ORDER BY e.at;
        IF @kind <> 'dead'
        BEGIN
            -- Trạm đo cân và đo mai mười phút trước khi kiểm phẩm chốt; con chờ duyệt cũng đã đo xong.
            SET @t = DATEADD(MINUTE, -10, @at);
            INSERT INTO dbo.measurement_record (record_type, session_no, batch_id, crab_unit_id, station_device_id, measure_procedure, opened_by, opened_at, status, captured_at, received_at, weight_g, created_at, updated_at, is_simulated, verification_status)
            VALUES ('Session', 'MS' + @key + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3), @b, @crab, @station, CASE WHEN @station IS NULL THEN 'Manual' ELSE 'Station' END, @farmer, @t, 'Measured', @t, @t, @w, @t, @t, 0, 'Unverified');
            SET @ses = SCOPE_IDENTITY();
            INSERT INTO dbo.measurement_record (record_type, measure_procedure, updated_at, measurement_session_id, is_simulated, metric, value, unit, method, verification_status, recorded_by, recorded_at)
            VALUES ('Value', 'Station', @t, @ses, 0, 'WeightG', @w, 'g', CASE WHEN @station IS NULL THEN 'ManualScale' ELSE 'Scale' END, 'Unverified', @farmer, @t),
                ('Value', 'Station', @t, @ses, 0, 'CarapaceLengthCm', @len, 'cm', CASE WHEN @station IS NULL THEN 'Caliper' ELSE 'AI' END, 'Unverified', @farmer, @t);
            SET @ins = NULL;
            IF @kind <> 'pending'
            BEGIN
                INSERT INTO dbo.qc_record (record_type, inspection_no, inspection_kind, batch_id, crab_unit_id, inspector_id, inspected_at, species, sex, maturity, species_ok, alive, healthy, food_safe, weight_g, conclusion, reject_reason, created_at, status)
                SELECT 'Inspection', 'QG' + @key + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3), 'Grading', @b, @crab, @qc, @at, species, sex, maturity, 1, 1, CASE @kind WHEN 'rejected' THEN 0 ELSE 1 END, 1, @w,
                    CASE @kind WHEN 'rejected' THEN 'Rejected' ELSE 'Accepted' END, CASE @kind WHEN 'rejected' THEN N'Cua yếu, không đủ điều kiện bán' END, @at, 'Assigned' FROM dbo.crab_unit WHERE crab_unit_id = @crab;
                SET @ins = SCOPE_IDENTITY();
            END
            INSERT INTO dbo.grade_decision (decision_no, crab_unit_id, batch_id, measurement_session_id, rule_set_id, version_no, status, weight_g, carapace_length_cm, c_index, edge_band_mm,
                proposed_size, proposed_c_level, proposed_sensory, proposed_grade, final_size, final_grade, spec_id, is_substandard, live_status, food_safety, reason, photo_uri, photo_sha256, decided_by, decided_at, qc_inspection_id, is_current, created_at, updated_at, roe_assessment)
            SELECT 'GD' + @tag, @crab, @b, @ses, rule_set_id, version_no, CASE @kind WHEN 'pending' THEN 'Draft' WHEN 'rejected' THEN 'Rejected' ELSE status END, @w, @len, ROUND(@w / (@len * @len * @len), 4), edge_band_mm,
                CASE @m WHEN 1 THEN 'M' ELSE proposed_size END, CASE @kind WHEN 'below' THEN 'BELOW' ELSE proposed_c_level END, proposed_sensory, CASE @kind WHEN 'below' THEN 'BELOW' ELSE proposed_grade END,
                CASE WHEN @kind IN ('good', 'below') THEN CASE @m WHEN 1 THEN 'M' ELSE final_size END END, CASE @kind WHEN 'good' THEN final_grade WHEN 'below' THEN 'BELOW' END, CASE @kind WHEN 'good' THEN CASE @m WHEN 1 THEN @specM ELSE spec_id END END, CASE @kind WHEN 'below' THEN 1 ELSE 0 END,
                CASE @kind WHEN 'good' THEN live_status WHEN 'below' THEN live_status WHEN 'rejected' THEN 'Weak' END, CASE @kind WHEN 'pending' THEN NULL ELSE food_safety END, CASE @kind WHEN 'rejected' THEN N'Cua yếu, không đủ điều kiện bán' END, CASE @kind WHEN 'rejected' THEN @photo END, CASE @kind WHEN 'rejected' THEN @sha END,
                CASE @kind WHEN 'pending' THEN NULL ELSE decided_by END, CASE @kind WHEN 'pending' THEN NULL ELSE @at END, @ins, 1, @t, @at, CASE WHEN @kind IN ('good', 'below') THEN roe_assessment END
            FROM dbo.grade_decision WHERE grade_decision_id = @td;
        END
        SET @i += 1;
    END
    UPDATE dbo.supply_record SET accepted_weight_g = (SELECT SUM(received_weight_g) FROM dbo.crab_unit WHERE batch_id = @b) WHERE supply_record_id = @gr;

    -- Đơn bao tiêu của nhà đầu tư, đã cọc và đã xác nhận từ lúc gọi vốn.
    SET @no = 'ODBAOTIEU000' + CAST(@n AS VARCHAR(1));
    SET @placed = DATEADD(DAY, -40, @now);
    SET @sql = N'INSERT INTO dbo.sales_order (order_no, batch_id, trace_code, ' + @oCols + N') SELECT @no, @b, NULL, ' + @oCols + N' FROM dbo.sales_order WHERE order_id = @to;';
    EXEC sp_executesql @sql, N'@no VARCHAR(20), @b BIGINT, @to BIGINT', @no, @b, @to;
    SELECT @o = order_id, @dep = deposit_amount * @want / 10 FROM dbo.sales_order WHERE order_no = @no;
    UPDATE dbo.sales_order SET status = 'Confirmed', total_amount = total_amount * @want / 10, estimated_value = estimated_value * @want / 10, deposit_amount = deposit_amount * @want / 10, placed_at = @placed, hold_expires_at = DATEADD(MINUTE, 15, @placed), deposited_at = DATEADD(MINUTE, 6, @placed),
        confirmed_at = DATEADD(MINUTE, 6, @placed), shipped_at = NULL, created_at = @placed, updated_at = @placed WHERE order_id = @o;
    INSERT INTO dbo.sales_record (record_type, order_id, batch_id, offer_id, spec_id, order_mode, qty_crabs, qty_kg, converted_crabs, price_per_kg, conversion_weight_g, estimated_kg, estimated_value, created_at)
    SELECT 'Line', @o, @b, (SELECT offer_record_id FROM dbo.offer_record x WHERE x.batch_id = @b AND x.spec_id = s.spec_id), spec_id, order_mode, qty_crabs * @want / 10, qty_kg * @want / 10, converted_crabs * @want / 10, price_per_kg, conversion_weight_g, estimated_kg * @want / 10, estimated_value * @want / 10, @placed
    FROM dbo.sales_record s WHERE order_id = @to AND record_type = 'Line';
    SET @line = SCOPE_IDENTITY();
    INSERT INTO dbo.delivery_record (record_type, order_id, seq, due_date, status, created_at, updated_at, promised_at)
    VALUES ('Tranche', @o, 1, CAST(@promised AS DATE), CASE WHEN @good >= @want AND @pending = 0 THEN 'Allocated' ELSE 'Planned' END, @placed, @now, @promised);
    SET @tr = SCOPE_IDENTITY();
    INSERT INTO dbo.delivery_record (record_type, tranche_id, line_id, qty_crabs, converted_crabs) VALUES ('TrancheLine', @tr, @line, @want, @want);
    INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, order_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
    VALUES ('Request', @acc, @dep, @o, 'Paid', @placed, DATEADD(MINUTE, 6, @placed), @no, 'PreOrderDeposit', DATEADD(MINUTE, 15, @placed), 0);
    SET @req = SCOPE_IDENTITY();
    INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
    VALUES ('Transaction', @acc, @dep, 'DEMO-WS03-COC' + CAST(@req AS VARCHAR(12)), 'In', @no, @req, 'Matched', DATEADD(MINUTE, 6, @placed), DATEADD(MINUTE, 6, @placed), 0);
    SET @txn = SCOPE_IDENTITY();
    INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @dep, 'Applied', @txn, 'OrderDeposit', @o, DATEADD(MINUTE, 6, @placed), 0);
    -- Hệ thống giữ cua cho đơn theo thứ tự duyệt, tối đa đủ số con của đơn.
    INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, actor_id, created_at, order_id, line_id, tranche_id, grade_decision_id, crab_spec_id, is_substitution, status, allocated_at)
    SELECT TOP (@want) 'Allocation', crab_unit_id, @b, 1, decided_by, decided_at, @o, @line, @tr, grade_decision_id, spec_id, 0, 'Active', decided_at
    FROM dbo.grade_decision WHERE batch_id = @b AND status = 'Approved' AND spec_id = (SELECT spec_id FROM dbo.sales_record WHERE sales_record_id = @line) ORDER BY grade_decision_id;
    INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, source, actor_id, created_at, is_substitution, status)
    SELECT 'Event', crab_unit_id, @b, 'Allocated', allocated_at, 1, 'System', actor_id, allocated_at, 0, 'Active' FROM dbo.inventory_record WHERE batch_id = @b AND record_type = 'Allocation' ORDER BY inventory_record_id;
    SET @n += 1;
END
COMMIT TRANSACTION;

SELECT b.batch_code, b.status, b.title, o.order_no, o.status AS order_status,
    (SELECT COUNT(*) FROM dbo.crab_unit c WHERE c.batch_id = b.batch_id) AS crabs,
    (SELECT COUNT(*) FROM dbo.grade_decision d WHERE d.batch_id = b.batch_id AND d.status = 'Approved') AS passed,
    (SELECT COUNT(*) FROM dbo.grade_decision d WHERE d.batch_id = b.batch_id AND d.status = 'Draft') AS waiting,
    (SELECT COUNT(*) FROM dbo.inventory_record i WHERE i.batch_id = b.batch_id AND i.record_type = 'Allocation' AND i.status = 'Active') AS held
FROM dbo.batch b JOIN dbo.sales_order o ON o.batch_id = b.batch_id WHERE b.batch_code LIKE 'CS-2612-BT[1-4]' ORDER BY b.batch_code;
