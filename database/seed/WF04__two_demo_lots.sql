-- DỮ LIỆU DEMO WF-04 Ở MÁY: xoá MỌI Lô (mọi trại) rồi tạo đúng ba Lô, giờ hẹn giao tính theo lúc chạy script.
-- Không phải migration, không chạy trên môi trường thật. Giữ nguyên tài khoản, mật khẩu, địa chỉ, tham số, luật phân hạng, hộp nuôi.
-- CS-2611-DM1: luồng chuẩn. 118 con: 110 Đạt 300-<350 g, 5 chết, 3 bị loại. Bao tiêu 40 con, còn 70 con bán sỉ.
-- CS-2611-DM2: ngoại lệ thiếu cua. 118 con: 40 Đạt 300-<350 g (vừa đủ đơn bao tiêu 40 con), 60 Đạt 250-<300 g, 10 Loại 2, 5 chết, 3 bị loại.
-- CS-2611-DM3: đủ điều kiện quyết toán. 118 con: 110 Đạt, 5 chết, 3 bị loại. Đã giao hết 40 con bao tiêu và 70 con bán sỉ, thu đủ tiền, hết hạn đổi trả.
-- Chỉ thêm Lô còn thiếu, không đụng Lô đang có: chạy WF04__add_missing_lots.sql. Lô mẫu là Lô DM1 đang có.
-- Chạy lại lúc nào cũng được để về trạng thái ban đầu. Chạy trước 16 giờ: hẹn giao tối nay; sau 16 giờ: hẹn tối mai.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CrabShareDev' AND DB_NAME() NOT LIKE N'CrabShare%Test%'
    THROW 51000, 'Local reset is only allowed on CrabShareDev or a CrabShare*Test* database.', 1;

BEGIN TRANSACTION;
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
DECLARE @addOnly BIT = COALESCE(TRY_CAST(SESSION_CONTEXT(N'wf04_add_only') AS BIT), 0);
DECLARE @today DATETIME2 = CAST(CAST(SWITCHOFFSET(@now, '+07:00') AS DATE) AS DATETIME2);

DECLARE @evening INT = CASE WHEN DATEPART(HOUR, SWITCHOFFSET(@now, '+07:00')) < 16 THEN 0 ELSE 24 END;

-- note: Lô dùng để thử việc gì (tên hiện trên web là tên thường). stage: Funding (đang gọi vốn), InProduction (đang nuôi), Harvesting (đang kiểm phẩm), Selling (đã mở bán).
-- good, below, pending, dead, rejected: loại 1, loại 2, chờ duyệt, chết, bị loại; small_*: số con thuộc khoảng 250-<300 g.
-- stocked_ago: số ngày từ lúc thả; graded_ago: số ngày từ lúc bắt đầu kiểm phẩm (8 giờ sáng); promised: giờ hẹn nhận bao tiêu tính từ 0 giờ hôm nay.
DECLARE @lots TABLE (seq INT IDENTITY PRIMARY KEY, code VARCHAR(20) UNIQUE, tag CHAR(2), note NVARCHAR(200), stage VARCHAR(20), good INT, below INT, pending INT, dead INT, rejected INT, small_good INT, small_below INT,
    want INT, unit_cost INT, stocked_ago INT, graded_ago INT, step INT, open_after INT, promised INT, gn INT, forfeit NVARCHAR(200));
INSERT INTO @lots (code, tag, note, stage, good, below, pending, dead, rejected, small_good, small_below, want, unit_cost, stocked_ago, graded_ago, step, open_after, promised, gn, forfeit) VALUES
    ('CS-2611-DM1', 'DA', N'Luồng chuẩn: bao tiêu 40 con, còn 70 con bán sỉ', 'Selling', 110, 0, 0, 5, 3, 0, 0, 40, 110000, 38, 2, 3, 7, 20 + @evening, NULL, NULL),
    ('CS-2611-DM2', 'DB', N'Ngoại lệ: vừa đủ cua cho đơn, chết một con là thiếu', 'Selling', 100, 10, 0, 5, 3, 60, 3, 40, 110000, 38, 2, 3, 7, 19 + @evening, NULL, NULL),
    ('CS-2611-DM3', 'DC', N'Đã giao hết, thu đủ tiền, chờ Admin tính quyết toán', 'Selling', 110, 0, 0, 5, 3, 0, 0, 40, 110000, 45, 9, 3, 7, -158, NULL, NULL);
IF @addOnly = 1
BEGIN
    DELETE l FROM @lots l JOIN dbo.batch b ON b.batch_code = l.code;
    IF NOT EXISTS (SELECT 1 FROM @lots) THROW 51005, 'Every demo lot already exists; nothing to add.', 1;
END
-- Phần vốn của từng nhà đầu tư (investor1..7), theo phần trăm vốn của Lô. Lô đang gọi vốn chỉ ghi phần đã góp.
DECLARE @split TABLE (code VARCHAR(20), inv INT, pct INT);
INSERT INTO @split VALUES ('CS-2611-DM1', 1, 40), ('CS-2611-DM1', 2, 30), ('CS-2611-DM1', 3, 30), ('CS-2611-DM2', 1, 55), ('CS-2611-DM2', 2, 45), ('CS-2611-DM3', 1, 40), ('CS-2611-DM3', 2, 35), ('CS-2611-DM3', 3, 25);

DECLARE @tb BIGINT = (SELECT TOP (1) b.batch_id FROM dbo.batch b WHERE EXISTS (SELECT 1 FROM dbo.sales_order o WHERE o.batch_id = b.batch_id AND o.order_type = 'PreOrder' AND o.sale_reason IS NULL AND o.delivery_basis IS NOT NULL) AND EXISTS (SELECT 1 FROM dbo.grade_decision g WHERE g.batch_id = b.batch_id AND g.is_current = 1 AND g.status = 'Approved' AND g.final_grade = 'G1' AND g.final_size = 'L')
    AND EXISTS (SELECT 1 FROM dbo.cost_record c WHERE c.batch_id = b.batch_id AND c.status = 'Locked') AND EXISTS (SELECT 1 FROM dbo.supply_record s WHERE s.batch_id = b.batch_id AND s.record_type = 'GoodsReceipt') ORDER BY CASE b.batch_code WHEN 'CS-2611-BT1' THEN 0 WHEN 'CS-2611-DM1' THEN 1 ELSE 2 END, b.batch_id);
DECLARE @td BIGINT = (SELECT TOP (1) grade_decision_id FROM dbo.grade_decision WHERE batch_id = @tb AND is_current = 1 AND status = 'Approved' AND final_grade = 'G1' AND final_size = 'L' ORDER BY grade_decision_id DESC);
DECLARE @tc BIGINT = (SELECT crab_unit_id FROM dbo.grade_decision WHERE grade_decision_id = @td);
DECLARE @to BIGINT = (SELECT TOP (1) order_id FROM dbo.sales_order WHERE batch_id = @tb AND order_type = 'PreOrder' AND sale_reason IS NULL AND delivery_basis IS NOT NULL ORDER BY order_id);
DECLARE @photo NVARCHAR(500), @sha VARCHAR(64);
SELECT TOP (1) @photo = photo_uri, @sha = photo_sha256 FROM dbo.grade_decision WHERE status = 'Rejected' AND photo_uri IS NOT NULL ORDER BY grade_decision_id;
IF @td IS NULL OR @to IS NULL OR @photo IS NULL THROW 51002, 'A lot with a graded crab and an offtake order, and one rejected decision with a photo, are required.', 1;

DECLARE @bCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.batch') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_code', 'gradeai_prefix'));
DECLARE @oCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.sales_order') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('order_no', 'batch_id', 'trace_code'));
DECLARE @pCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.payment_record') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_id', 'legacy_id'));
DECLARE @sCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.supply_record') AND is_identity = 0 AND is_computed = 0
    AND name NOT IN ('batch_id', 'legacy_id', 'po_no', 'lot_code', 'receipt_no', 'procurement_order_id', 'supply_lot_id'));
DECLARE @rCols NVARCHAR(MAX) = (SELECT STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), ',') FROM sys.columns WHERE object_id = OBJECT_ID('dbo.batch_record') AND is_identity = 0 AND is_computed = 0 AND name NOT IN ('batch_id', 'legacy_id'));
DECLARE @n INT = 1, @sql NVARCHAR(MAX), @code VARCHAR(20), @title NVARCHAR(200), @good INT, @pending INT, @dead INT, @rejected INT, @crabs INT, @b BIGINT, @acc BIGINT;
DECLARE @i INT, @kind VARCHAR(8), @tag VARCHAR(12), @w DECIMAL(9,1), @len DECIMAL(9,2), @at DATETIMEOFFSET(3), @graded DATETIMEOFFSET(3), @crab BIGINT;
DECLARE @op BIGINT = (SELECT operator_id FROM dbo.batch WHERE batch_id = @tb), @farmer BIGINT = (SELECT TOP (1) received_by FROM dbo.supply_record WHERE batch_id = @tb AND record_type = 'GoodsReceipt');
DECLARE @qc BIGINT = (SELECT decided_by FROM dbo.grade_decision WHERE grade_decision_id = @td), @tCrabs INT = (SELECT seed_quantity FROM dbo.batch WHERE batch_id = @tb);
DECLARE @station BIGINT = (SELECT TOP (1) device_id FROM dbo.device WHERE operator_id = @op AND device_type = 'Station' ORDER BY device_id);
DECLARE @payout BIGINT = (SELECT TOP (1) user_record_id FROM dbo.user_record WHERE owner_operator_id = @op AND record_type = 'PayoutAccount' AND status = 'Active' ORDER BY user_record_id);
IF @payout IS NULL THROW 51003, 'The farm needs an active payout account.', 1;
DECLARE @cap DECIMAL(18,0), @po BIGINT, @lot BIGINT, @gr BIGINT, @ver BIGINT, @slot BIGINT, @ses BIGINT, @ins BIGINT, @stock DATETIMEOFFSET(3), @req BIGINT, @txn BIGINT, @x BIGINT, @amt DECIMAL(18,0), @d INT, @key VARCHAR(12), @t DATETIMEOFFSET(3), @pct DECIMAL(9,2);
DECLARE @o BIGINT, @no VARCHAR(20), @line BIGINT, @tr BIGINT, @dep DECIMAL(18,0), @placed DATETIMEOFFSET(3);
DECLARE @promised DATETIMEOFFSET(3), @stage VARCHAR(20), @tagp CHAR(2), @gn INT, @forfeit NVARCHAR(200), @end DATETIMEOFFSET(3), @investor1 BIGINT = (SELECT user_id FROM dbo.app_user WHERE email = 'investor1@crabshare.local');
DECLARE @below INT, @smallGood INT, @smallBelow INT, @want INT, @unit INT, @inStep INT, @step INT, @openAfter INT, @j INT, @m INT, @specM BIGINT = (SELECT offer_record_id FROM dbo.offer_record WHERE spec_code = 'FAT-M-G1');
CREATE TABLE #free (rn INT PRIMARY KEY, slot_id BIGINT);
CREATE TABLE #gone (batch_id BIGINT PRIMARY KEY);

-- Xoá mọi Lô cũ, chừa Lô mẫu tới khi tạo xong. Trình kích hoạt chống sửa và khoá ngoại tắt trong lúc xoá rồi bật lại, kiểm tra lại toàn bộ.
IF @addOnly = 0
BEGIN
EXEC sp_MSforeachtable 'ALTER TABLE ? DISABLE TRIGGER ALL';
EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';
INSERT INTO #gone SELECT batch_id FROM dbo.batch WHERE batch_id <> @tb;
DECLARE @clean NVARCHAR(MAX) = N'', @orphan NVARCHAR(MAX) = N'';
SELECT @clean += N'DELETE x FROM dbo.' + QUOTENAME(t.name) + N' x JOIN #gone g ON g.batch_id = x.' + QUOTENAME(c.name) + N';' FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE c.name IN ('batch_id', 'revenue_batch_id') AND t.name <> 'batch';
SET @clean += N'DELETE x FROM dbo.batch x JOIN #gone g ON g.batch_id = x.batch_id;';
-- Dòng con mồ côi (chi tiết của thứ vừa xoá): lặp tới khi hết.
SELECT @orphan += N'DELETE c FROM dbo.' + QUOTENAME(OBJECT_NAME(f.parent_object_id)) + N' c WHERE c.' + QUOTENAME(cc.name) + N' IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.' + QUOTENAME(OBJECT_NAME(f.referenced_object_id)) + N' p WHERE p.' + QUOTENAME(pc.name) + N' = c.' + QUOTENAME(cc.name) + N'); SET @hit += @@ROWCOUNT;'
FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id JOIN sys.columns cc ON cc.object_id = k.parent_object_id AND cc.column_id = k.parent_column_id JOIN sys.columns pc ON pc.object_id = k.referenced_object_id AND pc.column_id = k.referenced_column_id
WHERE (SELECT COUNT(*) FROM sys.foreign_key_columns z WHERE z.constraint_object_id = f.object_id) = 1;
DECLARE @hit INT = 1;
EXEC sp_executesql @clean;
WHILE @hit > 0 BEGIN SET @hit = 0; EXEC sp_executesql @orphan, N'@hit INT OUTPUT', @hit OUTPUT; END
DELETE FROM dbo.user_record WHERE record_type = 'Notification';
UPDATE p SET status = 'Available', updated_at = @now FROM dbo.physical_slot p WHERE p.status = 'Occupied' AND NOT EXISTS (SELECT 1 FROM dbo.slot_allocation a WHERE a.slot_id = p.slot_id AND a.released_at IS NULL)
    AND NOT EXISTS (SELECT 1 FROM dbo.inventory_record i WHERE i.slot_id = p.slot_id AND i.record_type = 'BoxAssignment' AND i.left_at IS NULL);
UPDATE dbo.batch SET batch_code = 'TEMPLATE', gradeai_prefix = NULL WHERE batch_id = @tb;
UPDATE dbo.sales_order SET order_no = CONCAT('TMP', order_id) WHERE batch_id = @tb;
UPDATE dbo.payment_record SET reference_code = CONCAT('T', payment_record_id) WHERE reference_code IS NOT NULL AND batch_account_id IN (SELECT batch_record_id FROM dbo.batch_record WHERE batch_id = @tb);
UPDATE dbo.crab_unit SET crab_code = CONCAT('T', crab_unit_id) WHERE batch_id = @tb;
UPDATE dbo.grade_decision SET decision_no = CONCAT('T', grade_decision_id) WHERE batch_id = @tb;
EXEC sp_MSforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';
END

SET @n = (SELECT MIN(seq) FROM @lots);
WHILE @n <= (SELECT MAX(seq) FROM @lots)
BEGIN
    SELECT @code = code, @tagp = tag, @title = note, @stage = stage, @good = good, @pending = pending, @dead = dead, @rejected = rejected, @crabs = good + below + pending + dead + rejected,
        @below = below, @smallGood = small_good, @smallBelow = small_below, @want = want, @unit = unit_cost, @inStep = CASE WHEN good + below > 300 THEN 1 ELSE 3 END, @step = step, @openAfter = open_after, @gn = gn, @forfeit = forfeit,
        @stock = TODATETIMEOFFSET(DATEADD(MINUTE, 480 + seq * 7 % 45, DATEADD(DAY, -stocked_ago, @today)), '+07:00'),
        @graded = CASE WHEN graded_ago IS NOT NULL THEN TODATETIMEOFFSET(DATEADD(MINUTE, 480 + seq * 11 % 40, DATEADD(DAY, -graded_ago, @today)), '+07:00') END,
        @promised = CASE WHEN promised IS NOT NULL THEN TODATETIMEOFFSET(DATEADD(HOUR, promised, @today), '+07:00') END FROM @lots WHERE seq = @n;
    -- Lô đang gọi vốn: ngày thả là ngày dự kiến, chưa có mốc nào sau lúc mở gọi vốn.
    SET @cap = @crabs * @unit;

    SET @sql = N'INSERT INTO dbo.batch (batch_code, gradeai_prefix, ' + @bCols + N') SELECT @code, NULL, ' + @bCols + N' FROM dbo.batch WHERE batch_id = @tb;';
    EXEC sp_executesql @sql, N'@code VARCHAR(20), @tb BIGINT', @code, @tb;
    SELECT @b = batch_id FROM dbo.batch WHERE batch_code = @code;
    UPDATE dbo.batch SET title = CONCAT(CASE WHEN @stage = 'Funding' THEN N'Cua thịt Long Bình, dự kiến thả ' ELSE N'Cua thịt Long Bình, thả ' END, FORMAT(@stock, 'dd/MM'), N' (', @crabs, N' con)'), offtake_buyer_party_id = NULL, seed_quantity = @crabs, funded_quantity = CASE WHEN @stage <> 'Funding' THEN @crabs END, has_holding = 1, cycle_days = 35,
        target_capital = @cap, max_capital = @cap, total_confirmed_capital = CASE WHEN @stage <> 'Funding' THEN @cap END, min_viable_capital = @cap * 85 / 100, standard_cost_per_crab = @unit,
        expected_avg_weight_g = 320, expected_output_kg = @crabs * 0.32 * 0.95, expected_receipt_date = CAST(@stock AS DATE), expected_harvest_date = CAST(DATEADD(DAY, 35, @stock) AS DATE), preorder_deadline = NULL,
        status = @stage, selling_started_at = CASE WHEN @stage = 'Selling' THEN DATEADD(HOUR, @openAfter, @graded) END, closed_at = NULL, awaiting_settlement_at = NULL, liquidation_started_at = NULL,
        funding_open_at = DATEADD(DAY, -9, @stock), funding_deadline = DATEADD(DAY, -2, @stock), capital_closed_at = CASE WHEN @stage <> 'Funding' THEN DATEADD(DAY, -2, @stock) END,
        sourcing_started_at = CASE WHEN @stage <> 'Funding' THEN DATEADD(DAY, -2, @stock) END, stocked_at = CASE WHEN @stage <> 'Funding' THEN @stock END, harvest_started_at = DATEADD(HOUR, -1, @graded),
        approved_at = DATEADD(DAY, -9, @stock), created_at = DATEADD(DAY, -11, @stock), updated_at = COALESCE(DATEADD(HOUR, @openAfter, @graded), CASE WHEN @stage = 'Funding' THEN DATEADD(DAY, -9, @stock) ELSE @stock END)
    WHERE batch_id = @b;
    SET @key = CAST(@b AS VARCHAR(12));

    SET @sql = N'INSERT INTO dbo.batch_record (batch_id, ' + @rCols + N') SELECT @b, ' + @rCols + N' FROM dbo.batch_record WHERE batch_id = @tb AND (record_type = ''RemunerationTier'' OR record_type = ''Participant'' AND participant_role = ''Executor'');';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT', @b, @tb;
    UPDATE dbo.batch_record SET joined_at = DATEADD(DAY, -11, @stock), created_at = DATEADD(DAY, -11, @stock) WHERE batch_id = @b AND record_type IN ('Participant', 'RemunerationTier');
    INSERT INTO dbo.batch_record (record_type, batch_id, party_id, participant_role, joined_at, approval_status, created_at)
    SELECT 'Participant', @b, u.party_id, r.role, DATEADD(HOUR, s.inv * 5, DATEADD(DAY, -8, @stock)), 'Approved', DATEADD(HOUR, s.inv * 5, DATEADD(DAY, -8, @stock))
    FROM @split s JOIN dbo.app_user u ON u.email = CONCAT('investor', s.inv, '@crabshare.local') CROSS JOIN (VALUES ('Investor'), ('Customer')) r(role) WHERE s.code = @code AND (r.role = 'Investor' OR s.inv = 1 AND @want > 0);
    INSERT INTO dbo.batch_record (record_type, batch_id, status, created_at, holding_code, method, stocked_at, expected_end_date, responsible_user_id)
    SELECT 'HoldingOperation', @b, CASE WHEN @graded IS NULL THEN 'Active' ELSE 'Closed' END, @stock, 'HOWS04' + @key, method, @stock, CAST(DATEADD(DAY, 35, @stock) AS DATE), responsible_user_id FROM dbo.batch_record WHERE batch_id = @tb AND record_type = 'HoldingOperation' AND @stage <> 'Funding';
    INSERT INTO dbo.batch_record (record_type, batch_id, provider_name, provider_account_no, status, opened_at, created_at, updated_at)
    SELECT 'Account', @b, provider_name, 'SBXWS04' + @key, 'Open', DATEADD(DAY, -9, @stock), DATEADD(DAY, -9, @stock), DATEADD(DAY, -9, @stock) FROM dbo.batch_record WHERE batch_id = @tb AND record_type = 'Account';
    SET @acc = SCOPE_IDENTITY();
    IF @stage <> 'Funding'
        INSERT INTO dbo.capital_share (batch_id, investor_id, confirmed_amount, snapshotted_at, created_at)
        SELECT @b, u.user_id, @cap * s.pct / 100, DATEADD(DAY, -2, @stock), DATEADD(DAY, -2, @stock) FROM @split s JOIN dbo.app_user u ON u.email = CONCAT('investor', s.inv, '@crabshare.local') WHERE s.code = @code;
    INSERT INTO dbo.contribution (batch_id, investor_id, amount, status, reserved_at, expires_at, confirmed_at, created_at, updated_at)
    SELECT @b, u.user_id, @cap * s.pct / 100, 'Confirmed', x.at, DATEADD(MINUTE, 30, x.at), DATEADD(MINUTE, 6 + s.inv, x.at), x.at, DATEADD(MINUTE, 6 + s.inv, x.at)
    FROM @split s JOIN dbo.app_user u ON u.email = CONCAT('investor', s.inv, '@crabshare.local') CROSS APPLY (SELECT DATEADD(HOUR, s.inv * 5, DATEADD(DAY, -8, @stock)) AS at) x WHERE s.code = @code;
    -- Mỗi khoản góp có yêu cầu chuyển khoản, giao dịch tiền vào và lần khớp tiền.
    SET @x = 0;
    WHILE 1 = 1
    BEGIN
        SELECT TOP (1) @x = contribution_id, @amt = amount, @t = confirmed_at FROM dbo.contribution WHERE batch_id = @b AND contribution_id > @x ORDER BY contribution_id;
        IF @@ROWCOUNT = 0 BREAK;
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, contribution_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
        VALUES ('Request', @acc, @amt, @x, 'Paid', DATEADD(MINUTE, -5, @t), @t, 'GVWS04' + CAST(@x AS VARCHAR(12)), 'Contribution', DATEADD(MINUTE, 25, @t), 0);
        SET @req = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
        VALUES ('Transaction', @acc, @amt, 'DEMO-WS04-GV' + CAST(@x AS VARCHAR(12)), 'In', 'GVWS04' + CAST(@x AS VARCHAR(12)), @req, 'Matched', @t, @t, 0);
        SET @txn = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @amt, 'Applied', @txn, 'Contribution', @x, @t, 0);
    END

    -- Bản chi phí: khoản cua giống theo số con, các khoản khác theo tỷ lệ số con; ghi nháp rồi mới khoá vì bản đã khoá không sửa được.
    INSERT INTO dbo.cost_record (record_type, batch_id, version_no, status, submitted_at, created_at, updated_at) VALUES ('Version', @b, 1, 'Draft', DATEADD(DAY, -11, @stock), DATEADD(DAY, -11, @stock), DATEADD(DAY, -11, @stock));
    SET @ver = SCOPE_IDENTITY();
    INSERT INTO dbo.cost_record (record_type, created_at, cost_version_id, category, description, quantity, unit, unit_price, basis, cost_bearer)
    SELECT 'Item', DATEADD(DAY, -11, @stock), @ver, i.category, CASE i.category WHEN 'Seed' THEN N'Cua giống ' + CAST(@crabs AS NVARCHAR(5)) + N' con' ELSE i.description END,
        CASE i.category WHEN 'Seed' THEN @crabs ELSE i.quantity END, i.unit, CASE i.category WHEN 'Seed' THEN @unit * 0.625 WHEN 'Feed' THEN @cap * 0.15 WHEN 'Utilities' THEN @cap * 0.10 WHEN 'Labour' THEN @cap * 0.075 ELSE @cap * 0.05 END, i.basis, i.cost_bearer
    FROM dbo.cost_record i JOIN dbo.cost_record v ON v.cost_record_id = i.cost_version_id WHERE v.batch_id = @tb AND v.status = 'Locked' AND i.record_type = 'Item';
    INSERT INTO dbo.cost_record (record_type, cost_version_id, tranche_no, unlock_condition, milestone_kind, milestone_name, pct)
    SELECT 'TranchePlan', @ver, i.tranche_no, i.unlock_condition, i.milestone_kind, i.milestone_name, i.pct
    FROM dbo.cost_record i JOIN dbo.cost_record v ON v.cost_record_id = i.cost_version_id WHERE v.batch_id = @tb AND v.status = 'Locked' AND i.record_type = 'TranchePlan';
    UPDATE dbo.cost_record SET status = 'Locked', approved_by = (SELECT approved_by FROM dbo.batch WHERE batch_id = @tb), approved_at = DATEADD(DAY, -9, @stock), locked_at = DATEADD(DAY, -9, @stock), updated_at = DATEADD(DAY, -9, @stock) WHERE cost_record_id = @ver;

    IF @stage <> 'Funding'
    BEGIN
    -- Mua cua: đơn mua, nguồn cua, phiếu nhận đã kiểm xong.
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, po_no, ' + @sCols + N') SELECT @b, ''POWS04'' + @key, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''ProcurementOrder''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @id BIGINT OUTPUT', @b, @tb, @key, @po OUTPUT;
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, lot_code, procurement_order_id, ' + @sCols + N') SELECT @b, ''LNWS04'' + @key, @po, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''SupplyLot''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @po BIGINT, @id BIGINT OUTPUT', @b, @tb, @key, @po, @lot OUTPUT;
    SET @sql = N'INSERT INTO dbo.supply_record (batch_id, receipt_no, supply_lot_id, ' + @sCols + N') SELECT @b, ''GRWS04'' + @key, @lot, ' + @sCols + N' FROM dbo.supply_record WHERE batch_id = @tb AND record_type = ''GoodsReceipt''; SET @id = SCOPE_IDENTITY();';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @key VARCHAR(12), @lot BIGINT, @id BIGINT OUTPUT', @b, @tb, @key, @lot, @gr OUTPUT;
    UPDATE dbo.supply_record SET quantity = @crabs, ordered_on = CAST(DATEADD(DAY, -2, @stock) AS DATE), created_at = DATEADD(DAY, -2, @stock), updated_at = @stock WHERE supply_record_id = @po;
    UPDATE dbo.supply_record SET declared_count = @crabs, declared_weight_kg = ROUND(@crabs * 0.272, 1), harvested_on = CAST(DATEADD(DAY, -1, @stock) AS DATE), created_at = DATEADD(DAY, -1, @stock), updated_at = @stock WHERE supply_record_id = @lot;
    UPDATE dbo.supply_record SET accepted_count = @crabs, received_at = @stock, completed_at = DATEADD(MINUTE, 60 + @inStep * @crabs, @stock), created_at = @stock, updated_at = DATEADD(MINUTE, 60 + @inStep * @crabs, @stock) WHERE supply_record_id = @gr;
    INSERT INTO dbo.qc_record (record_type, batch_id, assignment_kind, target_type, target_id, qc_user_id, assigned_at, status, completed_at)
    VALUES ('Assignment', @b, 'IncomingInspection', 'GoodsReceipt', @gr, @qc, @stock, 'Completed', DATEADD(MINUTE, 60 + @inStep * @crabs, @stock));

    END

    -- Nhật ký chăm sóc 7 giờ sáng mỗi ngày, từ ngày sau khi thả tới ngày kiểm phẩm hoặc tới hôm qua.
    SET @d = 1;
    WHILE @stage <> 'Funding' AND DATEADD(DAY, @d, @stock) < COALESCE(@graded, TODATETIMEOFFSET(@today, '+07:00'))
    BEGIN
        SET @t = TODATETIMEOFFSET(DATEADD(MINUTE, 420 + (@d * 13 + @n) % 40, DATEADD(DAY, @d, CAST(CAST(@stock AS DATE) AS DATETIME2))), '+07:00');
        INSERT INTO dbo.care_record (record_type, batch_id, created_at, log_date, water_temp_c, salinity_ppt, ph, feed_kg, source, plausibility_flag, recorded_by, received_at)
        VALUES ('Log', @b, @t, CAST(@t AS DATE), 27.5 + ((@d * 7 + @n) % 13) / 10.0, 15.0 + ((@d + @n) % 4) * 0.5, 7.8 + ((@d + @n) % 4) / 10.0, ROUND(@crabs * (0.010 + ((@d * 3 + @n) % 5) / 2000.0 + @d * 0.00008), 3), 'Manual', 'Ok', @farmer, @t);
        SET @d += 1;
    END
    INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, valid_from, valid_to, created_at, ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct)
    SELECT 'Offer', @b, spec_id, price_per_kg, conversion_weight_g, @crabs, NULL, NULL, DATEADD(DAY, -9, @stock), ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct
    FROM dbo.offer_record WHERE batch_id = @tb AND record_type = 'Offer' AND spec_id = (SELECT spec_id FROM dbo.grade_decision WHERE grade_decision_id = @td);
    INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, created_at, ref_min_price_per_kg, ref_max_price_per_kg, ref_mape_pct)
    VALUES ('Offer', @b, @specM, 380000, 275, @crabs, DATEADD(DAY, -9, @stock), 340000, 400000, 8.40);
    UPDATE dbo.offer_record SET price_per_kg = 450000, conversion_weight_g = 325 WHERE batch_id = @b AND spec_id <> @specM;
    SET @sql = N'INSERT INTO dbo.payment_record (batch_id, ' + @pCols + N') SELECT @b, ' + @pCols + N' FROM dbo.payment_record WHERE batch_id = @tb AND record_type = ''Disbursement'' AND @stage <> ''Funding'';';
    EXEC sp_executesql @sql, N'@b BIGINT, @tb BIGINT, @stage VARCHAR(20)', @b, @tb, @stage;
    -- Giải ngân: đợt nhận cua sau khi thả một ngày, đợt giữa vụ sau 18 ngày, đợt cuối chờ quyết toán.
    SET @d = 1;
    WHILE @d <= 3 AND @stage <> 'Funding'
    BEGIN
        SELECT @x = payment_record_id, @pct = pct FROM dbo.payment_record WHERE batch_id = @b AND record_type = 'Disbursement' AND tranche_no = @d;
        SET @amt = ROUND(@cap * @pct / 100, 0);
        SET @t = DATEADD(HOUR, 6, DATEADD(DAY, CASE @d WHEN 1 THEN 1 ELSE 18 END, @stock));
        SET @j = CASE WHEN @d < 3 AND @t < @now AND @gn IS NULL THEN 1 ELSE 0 END;
        UPDATE dbo.payment_record SET planned_amount = @amt, created_at = DATEADD(DAY, -2, @stock), updated_at = CASE WHEN @j = 1 THEN @t ELSE DATEADD(DAY, -2, @stock) END,
            status = CASE WHEN @j = 1 THEN 'Released' ELSE 'Planned' END, requested_at = CASE WHEN @j = 1 THEN DATEADD(HOUR, -20, @t) END, released_at = CASE WHEN @j = 1 THEN @t END WHERE payment_record_id = @x;
        IF @j = 1
        BEGIN
            INSERT INTO dbo.payment_record (record_type, batch_account_id, instruction_type, amount, payout_account_id, beneficiary_note, tranche_id, status, sent_at, completed_at, created_at, updated_at, refunds_resale_goods)
            VALUES ('Instruction', @acc, 'Disbursement', @amt, @payout, N'Giải ngân đợt ' + CAST(@d AS NVARCHAR(1)) + N' lô ' + @code, @x, 'Succeeded', @t, DATEADD(MINUTE, 3, @t), @t, DATEADD(MINUTE, 3, @t), 0);
            SET @req = SCOPE_IDENTITY();
            INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, instruction_id, match_status, occurred_at, received_at, refunds_resale_goods)
            VALUES ('Transaction', @acc, @amt, 'DEMO-WS04-CHI' + CAST(@req AS VARCHAR(12)), 'Out', 'CHI' + RIGHT('00000000' + CAST(@req AS VARCHAR(8)), 8), @req, 'Matched', DATEADD(MINUTE, 3, @t), DATEADD(MINUTE, 3, @t), 0);
        END
        SET @d += 1;
    END
    INSERT INTO dbo.qc_record (record_type, batch_id, assignment_kind, target_type, target_id, qc_user_id, assigned_at, status, completed_at)
    SELECT TOP (1) 'Assignment', @b, assignment_kind, target_type, @b, qc_user_id, DATEADD(HOUR, -20, @graded), CASE @pending WHEN 0 THEN 'Completed' ELSE 'Assigned' END,
        CASE @pending WHEN 0 THEN DATEADD(HOUR, @openAfter, @graded) END
    FROM dbo.qc_record WHERE batch_id = @tb AND record_type = 'Assignment' AND assignment_kind = 'GradingSession' AND @graded IS NOT NULL;

    -- Cua đạt cân từ 302 đến 348 g và cách nhau vài phút để dữ liệu không giống hệt nhau.
    -- Lô 500 con xáo thứ tự để loại 1, loại 2 và cua chết nằm xen nhau.
    TRUNCATE TABLE #free;
    IF @stage <> 'Funding'
    BEGIN
        INSERT INTO #free (rn, slot_id) SELECT TOP (@crabs) ROW_NUMBER() OVER (ORDER BY p.slot_code), p.slot_id FROM dbo.physical_slot p WHERE p.operator_id = @op AND p.status = 'Available'
            AND NOT EXISTS (SELECT 1 FROM dbo.slot_allocation a WHERE a.slot_id = p.slot_id) ORDER BY p.slot_code; -- mỗi Lô dùng hộp riêng, kể cả hộp của con đã chết
        IF @@ROWCOUNT < @crabs THROW 51004, 'Not enough unused boxes at the farm.', 1;
    END
    SET @i = CASE @stage WHEN 'Funding' THEN @crabs + 1 ELSE 1 END;
    WHILE @i <= @crabs
    BEGIN
        SET @j = (CAST(@i AS BIGINT) * 7919) % @crabs + 1;
        SET @kind = CASE WHEN @j <= @good THEN 'good' WHEN @j <= @good + @below THEN 'below' WHEN @j <= @good + @below + @pending THEN CASE @stage WHEN 'InProduction' THEN 'raising' ELSE 'pending' END WHEN @j <= @good + @below + @pending + @dead THEN 'dead' ELSE 'rejected' END;
        SET @m = CASE WHEN @j <= @smallGood OR @j BETWEEN @good + 1 AND @good + @smallBelow THEN 1 ELSE 0 END;
        SET @tag = @tagp + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3);
        SET @w = 301 - 50 * @m + ((@i * 17 + @n * 11) % 48) + (@i * 3 % 10) / 10.0;
        SET @len = 7.10 - 0.45 * @m + CASE @kind WHEN 'below' THEN 1.20 ELSE 0 END + ((@i * 7 + @n * 3) % 20) / 100.0;
        SET @at = CASE @kind WHEN 'dead' THEN DATEADD(MINUTE, @i * 37 % 90, DATEADD(DAY, 3 + (@i * 7) % CASE @stage WHEN 'InProduction' THEN 13 ELSE 30 END, @stock)) ELSE DATEADD(MINUTE, @step * @i, @graded) END;
        INSERT INTO dbo.crab_unit (crab_code, batch_id, supply_lot_id, goods_receipt_id, species, sex, maturity, received_weight_g, condition, inventory_status, received_at, created_at, updated_at, is_grading_test)
        SELECT @tag, @b, @lot, @gr, species, sex, maturity, @w - 40 - (@i * 5 + @n) % 11, CASE @kind WHEN 'dead' THEN 'Dead' WHEN 'rejected' THEN 'Weak' ELSE condition END,
            CASE WHEN @kind IN ('good', 'below') THEN 'Graded' WHEN @kind IN ('pending', 'raising') THEN 'Holding' WHEN @kind = 'dead' THEN 'Dead' ELSE 'Destroyed' END, @stock, @stock, CASE @kind WHEN 'raising' THEN @stock ELSE @at END, 0
        FROM dbo.crab_unit WHERE crab_unit_id = @tc;
        SET @crab = SCOPE_IDENTITY();
        -- Con cua vào hộp từ ngày thả; rời hộp khi chết hoặc bị loại. Cua đã phân hạng vẫn ở hộp tới lúc xuất hàng.
        SET @slot = (SELECT slot_id FROM #free WHERE rn = @i);
        UPDATE dbo.physical_slot SET status = CASE WHEN @kind IN ('good', 'below', 'pending', 'raising') THEN 'Occupied' ELSE 'Available' END, updated_at = @stock WHERE slot_id = @slot;
        INSERT INTO dbo.slot_allocation (batch_id, slot_id, allocated_at, released_at, created_at) VALUES (@b, @slot, @stock, CASE WHEN @kind IN ('dead', 'rejected') THEN @at END, @stock);
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, slot_id, actor_id, created_at, assigned_at, left_at, box_reason, leave_reason, is_substitution, status)
        VALUES ('BoxAssignment', @crab, @b, 1, @slot, @farmer, @stock, @stock, CASE WHEN @kind IN ('dead', 'rejected') THEN @at END, 'Stock', CASE @kind WHEN 'dead' THEN 'Died' WHEN 'rejected' THEN 'Destroyed' END, 0, 'Active');
        INSERT INTO dbo.qc_record (record_type, inspection_no, inspection_kind, batch_id, goods_receipt_id, crab_unit_id, inspector_id, inspected_at, species, sex, maturity, species_ok, alive, healthy, food_safe, weight_g, conclusion, created_at, status)
        SELECT 'Inspection', 'QN' + @key + RIGHT('000' + CAST(@i AS VARCHAR(3)), 3), 'Incoming', @b, @gr, @crab, @qc, DATEADD(MINUTE, @inStep * @i, @stock), species, sex, maturity, 1, 1, 1, 1, @w - 40 - (@i * 5 + @n) % 11, 'Accepted', DATEADD(MINUTE, @inStep * @i, @stock), 'Assigned' FROM dbo.crab_unit WHERE crab_unit_id = @crab;
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, weight_g, reason, source, slot_id, actor_id, created_at, is_substitution, status)
        SELECT 'Event', @crab, @b, e.kind, e.at, 1, e.w, e.reason, e.src, e.slot, e.actor, e.at, 0, 'Active' FROM (VALUES
            ('Received', DATEADD(MINUTE, @inStep * @i, @stock), @w - 40 - (@i * 5 + @n) % 11, NULL, 'Qc', NULL, @qc),
            ('Boxed', DATEADD(MINUTE, @inStep * @i + 1, @stock), NULL, NULL, 'App', @slot, @farmer),
            (CASE @kind WHEN 'good' THEN 'Graded' WHEN 'below' THEN 'Graded' WHEN 'dead' THEN 'Died' WHEN 'rejected' THEN 'Destroyed' END, @at, NULL, CASE @kind WHEN 'good' THEN CASE @m WHEN 1 THEN N'M G1' ELSE N'L G1' END WHEN 'below' THEN CASE @m WHEN 1 THEN N'M BELOW' ELSE N'L BELOW' END WHEN 'dead' THEN N'Phát hiện chết khi kiểm hộp buổi sáng' ELSE N'Cua yếu, không đủ điều kiện bán' END,
                CASE @kind WHEN 'dead' THEN 'App' ELSE 'Qc' END, CASE @kind WHEN 'dead' THEN @slot END, CASE @kind WHEN 'dead' THEN @farmer ELSE @qc END)) e(kind, at, w, reason, src, slot, actor)
        WHERE e.kind IS NOT NULL ORDER BY e.at;
        IF @kind NOT IN ('dead', 'raising')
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
    IF @stage <> 'Funding' UPDATE dbo.supply_record SET accepted_weight_g = (SELECT SUM(received_weight_g) FROM dbo.crab_unit WHERE batch_id = @b) WHERE supply_record_id = @gr;

    -- Đơn bao tiêu của nhà đầu tư, đã cọc và đã xác nhận từ lúc gọi vốn.
    IF @want > 0
    BEGIN
    SET @no = 'OD' + REPLACE(SUBSTRING(@code, 4, 20), '-', '') + 'BT';
    SET @placed = DATEADD(HOUR, 8, DATEADD(DAY, -8, @stock));
    SET @sql = N'INSERT INTO dbo.sales_order (order_no, batch_id, trace_code, ' + @oCols + N') SELECT @no, @b, NULL, ' + @oCols + N' FROM dbo.sales_order WHERE order_id = @to;';
    EXEC sp_executesql @sql, N'@no VARCHAR(20), @b BIGINT, @to BIGINT', @no, @b, @to;
    SELECT @o = order_id, @dep = ROUND(@want * 0.325 * 450000 * 0.2, 0) FROM dbo.sales_order WHERE order_no = @no;
    UPDATE dbo.sales_order SET status = 'Confirmed', customer_id = @investor1, total_amount = @want * 0.325 * 450000, estimated_value = @want * 0.325 * 450000, deposit_amount = @dep, deposit_rate_pct = 20, placed_at = @placed, hold_expires_at = DATEADD(MINUTE, 15, @placed), deposited_at = DATEADD(MINUTE, 6, @placed),
        confirmed_at = DATEADD(MINUTE, 6, @placed), shipped_at = NULL, delivered_at = NULL, paid_at = NULL, completed_at = NULL, cancelled_at = NULL, forfeited_at = NULL, refunded_at = NULL, return_window_ends_at = NULL, cancel_requested_at = NULL, cancel_reason = NULL, created_at = @placed, updated_at = @placed WHERE order_id = @o;
    INSERT INTO dbo.sales_record (record_type, order_id, batch_id, offer_id, spec_id, order_mode, qty_crabs, qty_kg, converted_crabs, price_per_kg, conversion_weight_g, estimated_kg, estimated_value, created_at)
    SELECT 'Line', @o, @b, (SELECT offer_record_id FROM dbo.offer_record x WHERE x.batch_id = @b AND x.spec_id = s.spec_id), spec_id, order_mode, @want, NULL, @want, 450000, 325, @want * 0.325, @want * 0.325 * 450000, @placed
    FROM (SELECT TOP (1) spec_id, 'ByCount' AS order_mode FROM dbo.grade_decision WHERE grade_decision_id = @td) s;
    SET @line = SCOPE_IDENTITY();
    INSERT INTO dbo.delivery_record (record_type, order_id, seq, due_date, status, created_at, updated_at, promised_at)
    VALUES ('Tranche', @o, 1, CAST(@promised AS DATE), CASE WHEN @good - @smallGood >= @want AND @pending = 0 THEN 'Allocated' ELSE 'Planned' END, @placed, COALESCE(DATEADD(HOUR, @openAfter, @graded), @placed), @promised);
    SET @tr = SCOPE_IDENTITY();
    INSERT INTO dbo.delivery_record (record_type, tranche_id, line_id, qty_crabs, converted_crabs) VALUES ('TrancheLine', @tr, @line, @want, @want);
    INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, order_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
    VALUES ('Request', @acc, @dep, @o, 'Paid', @placed, DATEADD(MINUTE, 6, @placed), @no, 'PreOrderDeposit', DATEADD(MINUTE, 15, @placed), 0);
    SET @req = SCOPE_IDENTITY();
    INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
    VALUES ('Transaction', @acc, @dep, 'DEMO-WS04-COC' + CAST(@req AS VARCHAR(12)), 'In', @no, @req, 'Matched', DATEADD(MINUTE, 6, @placed), DATEADD(MINUTE, 6, @placed), 0);
    SET @txn = SCOPE_IDENTITY();
    INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @dep, 'Applied', @txn, 'OrderDeposit', @o, DATEADD(MINUTE, 6, @placed), 0);
    -- Hệ thống giữ cua cho đơn theo thứ tự duyệt, tối đa đủ số con của đơn.
    INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, actor_id, created_at, order_id, line_id, tranche_id, grade_decision_id, crab_spec_id, is_substitution, status, allocated_at)
    SELECT TOP (@want) 'Allocation', crab_unit_id, @b, 1, decided_by, decided_at, @o, @line, @tr, grade_decision_id, spec_id, 0, 'Active', decided_at
    FROM dbo.grade_decision WHERE batch_id = @b AND status = 'Approved' AND spec_id = (SELECT spec_id FROM dbo.sales_record WHERE sales_record_id = @line) ORDER BY grade_decision_id;
    INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, source, actor_id, created_at, is_substitution, status)
    SELECT 'Event', crab_unit_id, @b, 'Allocated', allocated_at, 1, 'System', actor_id, allocated_at, 0, 'Active' FROM dbo.inventory_record WHERE batch_id = @b AND record_type = 'Allocation' ORDER BY inventory_record_id;

    -- Con cua đang giữ cho đơn: trạng thái và nhật ký giống lúc hệ thống tự phân bổ.
    UPDATE c SET inventory_status = 'Allocated', updated_at = i.allocated_at FROM dbo.crab_unit c JOIN dbo.inventory_record i ON i.crab_unit_id = c.crab_unit_id WHERE i.order_id = @o AND i.record_type = 'Allocation' AND i.status = 'Active' AND @forfeit IS NULL;
    IF @forfeit IS NOT NULL
    BEGIN
        SET @t = CASE WHEN @promised < @now THEN DATEADD(HOUR, 1, @promised) ELSE DATEADD(HOUR, 20, DATEADD(HOUR, @openAfter, @graded)) END;
        UPDATE dbo.sales_order SET status = 'Forfeited', cancel_reason = @forfeit, forfeited_at = @t, updated_at = @t WHERE order_id = @o;
        UPDATE dbo.delivery_record SET status = 'Cancelled', updated_at = @t WHERE delivery_record_id = @tr;
        UPDATE dbo.inventory_record SET status = 'Released', released_at = @t, release_reason = N'Mất cọc: ' + @forfeit WHERE order_id = @o AND record_type = 'Allocation';
        INSERT INTO dbo.sales_record (record_type, order_id, revenue_batch_id, source_type, amount, recognized_at, note) VALUES ('Revenue', @o, @b, 'ForfeitedDeposit', @dep, @t, N'Mất cọc đơn ' + @no);
    END
    END

    -- Giờ hẹn bao tiêu đã qua: Lô bán xong. Khách sỉ mua hết phần còn lại, hai đơn đã giao, cân hai lần, trả đủ, hết 72 giờ đổi trả. Các dòng giống dữ liệu hệ thống tự ghi khi giao thật.
    IF @want > 0 AND @forfeit IS NULL AND @promised < @now
    BEGIN
        DECLARE @buyer BIGINT = (SELECT user_id FROM dbo.app_user WHERE email = 'customer@crabshare.local'), @sellerParty BIGINT = (SELECT party_id FROM dbo.operator WHERE operator_id = @op);
        DECLARE @left INT = @good + @below - @want, @o2 BIGINT, @line2 BIGINT, @tr2 BIGINT, @kg2 DECIMAL(18,3), @total2 DECIMAL(18,0), @dep2 DECIMAL(18,0), @no2 VARCHAR(20) = 'OD' + REPLACE(SUBSTRING(@code, 4, 20), '-', '') + 'SI', @lastDone DATETIMEOFFSET(3);
        SET @placed = DATEADD(HOUR, -25, @promised);
        SELECT @total2 = ROUND(SUM(g.weight_g) / 1000 * 450000, 0), @kg2 = ROUND(SUM(g.weight_g) / 1000, 3) FROM dbo.grade_decision g JOIN dbo.crab_unit c ON c.crab_unit_id = g.crab_unit_id WHERE g.batch_id = @b AND g.is_current = 1 AND g.status = 'Approved' AND c.inventory_status = 'Graded';
        SET @dep2 = ROUND(@total2 * 0.2, 0);
        SET @sql = N'INSERT INTO dbo.sales_order (order_no, batch_id, trace_code, ' + @oCols + N') SELECT @no, @b, NULL, ' + @oCols + N' FROM dbo.sales_order WHERE order_id = @o;';
        EXEC sp_executesql @sql, N'@no VARCHAR(20), @b BIGINT, @o BIGINT', @no2, @b, @o;
        SELECT @o2 = order_id FROM dbo.sales_order WHERE order_no = @no2;
        UPDATE o SET customer_id = @buyer, customer_party_id = u.party_id, recipient_name = u.full_name, delivery_site_id = (SELECT TOP (1) party_record_id FROM dbo.party_record WHERE party_id = u.party_id AND site_type = 'DeliveryAddress' ORDER BY party_record_id),
            sale_reason = 'Surplus', total_amount = @total2, estimated_value = @total2, deposit_amount = @dep2, placed_at = @placed, hold_expires_at = DATEADD(HOUR, 2, @placed), deposited_at = DATEADD(MINUTE, 9, @placed), confirmed_at = DATEADD(MINUTE, 9, @placed), created_at = @placed
        FROM dbo.sales_order o JOIN dbo.app_user u ON u.user_id = @buyer WHERE o.order_id = @o2;
        INSERT INTO dbo.sales_record (record_type, order_id, batch_id, offer_id, spec_id, order_mode, qty_crabs, converted_crabs, price_per_kg, conversion_weight_g, estimated_kg, estimated_value, created_at)
        SELECT 'Line', @o2, batch_id, offer_id, spec_id, order_mode, @left, @left, price_per_kg, conversion_weight_g, @kg2, @total2, @placed FROM dbo.sales_record WHERE sales_record_id = @line;
        SET @line2 = SCOPE_IDENTITY();
        INSERT INTO dbo.delivery_record (record_type, order_id, seq, due_date, status, created_at, updated_at, promised_at) VALUES ('Tranche', @o2, 1, CAST(@promised AS DATE), 'Allocated', @placed, @placed, DATEADD(HOUR, 4, @promised));
        SET @tr2 = SCOPE_IDENTITY();
        INSERT INTO dbo.delivery_record (record_type, tranche_id, line_id, qty_crabs, converted_crabs) VALUES ('TrancheLine', @tr2, @line2, @left, @left);
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, actor_id, created_at, order_id, line_id, tranche_id, grade_decision_id, crab_spec_id, is_substitution, status, allocated_at)
        SELECT 'Allocation', g.crab_unit_id, @b, 1, @buyer, @placed, @o2, @line2, @tr2, g.grade_decision_id, g.spec_id, 0, 'Active', @placed
        FROM dbo.grade_decision g JOIN dbo.crab_unit c ON c.crab_unit_id = g.crab_unit_id WHERE g.batch_id = @b AND g.is_current = 1 AND g.status = 'Approved' AND c.inventory_status = 'Graded' ORDER BY g.grade_decision_id;
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, source, actor_id, created_at, is_substitution, status)
        SELECT 'Event', crab_unit_id, @b, 'Allocated', @placed, 1, 'System', @buyer, @placed, 0, 'Active' FROM dbo.inventory_record WHERE order_id = @o2 AND record_type = 'Allocation';
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, order_id, status, created_at, updated_at, reference_code, purpose, expires_at, refunds_resale_goods)
        VALUES ('Request', @acc, @dep2, @o2, 'Paid', @placed, DATEADD(MINUTE, 9, @placed), @no2, 'PreOrderDeposit', DATEADD(HOUR, 2, @placed), 0);
        SET @req = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
        VALUES ('Transaction', @acc, @dep2, 'DEMO-WF04-COC' + CAST(@req AS VARCHAR(12)), 'In', @no2, @req, 'Matched', DATEADD(MINUTE, 9, @placed), DATEADD(MINUTE, 9, @placed), 0);
        SET @txn = SCOPE_IDENTITY();
        INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @dep2, 'Applied', @txn, 'OrderDeposit', @o2, DATEADD(MINUTE, 9, @placed), 0);

        DECLARE @k INT = 1, @ko BIGINT, @kl BIGINT, @kt BIGINT, @ku BIGINT, @kc INT, @kout DECIMAL(18,3), @kin DECIMAL(18,3), @goods DECIMAL(18,0), @kdep DECIMAL(18,0), @ksfx VARCHAR(20), @kno VARCHAR(20), @kship VARCHAR(20), @ks BIGINT, @appt DATETIMEOFFSET(3), @out DATETIMEOFFSET(3), @paid DATETIMEOFFSET(3), @close DATETIMEOFFSET(3);
        WHILE @k <= 2
        BEGIN
            SELECT @ko = CASE @k WHEN 1 THEN @o ELSE @o2 END, @kl = CASE @k WHEN 1 THEN @line ELSE @line2 END, @kt = CASE @k WHEN 1 THEN @tr ELSE @tr2 END;
            SELECT @ku = customer_id, @kdep = deposit_amount, @kno = order_no, @ksfx = SUBSTRING(order_no, 3, 18) FROM dbo.sales_order WHERE order_id = @ko;
            SET @kship = 'CG' + @ksfx;
            SET @appt = (SELECT promised_at FROM dbo.delivery_record WHERE delivery_record_id = @kt);
            -- Xuất trước giờ hẹn 1 giờ, tới nơi trước 10 phút, khách nhập cân, trại đồng ý, khách trả tiền.
            SELECT @out = DATEADD(MINUTE, -60, @appt), @paid = DATEADD(MINUTE, 14, @appt), @close = DATEADD(HOUR, 72, DATEADD(MINUTE, 14, @appt));
            SELECT @kc = COUNT(*), @kout = ROUND(SUM(g.weight_g) / 1000, 1) FROM dbo.inventory_record i JOIN dbo.grade_decision g ON g.grade_decision_id = i.grade_decision_id WHERE i.order_id = @ko AND i.record_type = 'Allocation' AND i.status = 'Active';
            SET @kin = @kout - ROUND(@kout * 0.015, 1);
            SET @goods = ROUND(@kin * 450000, 0);
            INSERT INTO dbo.delivery_record (record_type, order_id, status, created_at, updated_at, tranche_id, shipment_no, batch_id, scheduled_at, dispatched_at, delivered_at, return_window_ends_at, created_by, arrived_at)
            VALUES ('Shipment', @ko, 'Accepted', DATEADD(HOUR, -5, @appt), @paid, @kt, @kship, @b, @out, @out, @paid, @close, @farmer, DATEADD(MINUTE, -10, @appt));
            SET @ks = SCOPE_IDENTITY();
            INSERT INTO dbo.delivery_record (record_type, line_id, shipment_id, dispatched_crabs, dispatched_kg, received_crabs, received_kg, accepted_crabs, accepted_kg, rejected_crabs, price_per_kg, goods_value)
            VALUES ('ShipmentLine', @kl, @ks, @kc, @kout, @kc, @kin, @kc, @kin, 0, 450000, @goods);
            INSERT INTO dbo.delivery_record (record_type, order_id, status, created_at, updated_at, tranche_id, shipment_id, accepted_crabs, accepted_kg, rejected_crabs, goods_value, operator_recorded_by, operator_recorded_at, customer_confirmed_by, customer_confirmed_at, deposit_applied, balance_due, balance_due_at, balance_paid_at, excluded_crab_codes_json)
            VALUES ('Acceptance', @ko, 'Confirmed', DATEADD(MINUTE, 5, @appt), @paid, @kt, @ks, @kc, @kin, 0, @goods, @farmer, DATEADD(MINUTE, 5, @appt), @ku, DATEADD(MINUTE, 5, @appt), @kdep, @goods - @kdep, DATEADD(MINUTE, 35, @appt), @paid, '[]');
            INSERT INTO dbo.shipment_agreement (shipment_id, stage, status, submitted_by, submitted_at, request_json, shortage_pct, support_amount, refund_deposit, reply_by, reply_at)
            VALUES (@ks, 'Receipt', 'Agreed', @ku, @appt, CONCAT('{"Receipt":{"Lines":[{"GrossKg":null,"TareKg":null,"LineId":', @kl, ',"ReceivedCrabs":', @kc, ',"ReceivedKg":', @kin, ',"AcceptedCrabs":', @kc, ',"AcceptedKg":', @kin, '}],"RejectedCrabCodes":null,"MissingCrabCodes":null,"DiscrepancyReason":null},"RefuseTranche":false}'), 0, 0, 0, @farmer, DATEADD(MINUTE, 5, @appt));
            INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, order_id, status, created_at, updated_at, reference_code, purpose, expires_at, delivery_tranche_id, refunds_resale_goods)
            VALUES ('Request', @acc, @goods - @kdep, @ko, 'Paid', DATEADD(MINUTE, 5, @appt), @paid, 'DT' + @ksfx, 'PreOrderBalance', DATEADD(MINUTE, 755, @appt), @kt, 0);
            SET @req = SCOPE_IDENTITY();
            INSERT INTO dbo.payment_record (record_type, batch_account_id, amount, provider_txn_id, direction, txn_reference_code, payment_request_id, match_status, occurred_at, received_at, refunds_resale_goods)
            VALUES ('Transaction', @acc, @goods - @kdep, 'DEMO-WF04-TRA' + CAST(@req AS VARCHAR(12)), 'In', 'DT' + @ksfx, @req, 'Matched', @paid, @paid, 0);
            SET @txn = SCOPE_IDENTITY();
            INSERT INTO dbo.payment_record (record_type, amount, status, transaction_id, target_type, target_id, applied_at, refunds_resale_goods) VALUES ('Application', @goods - @kdep, 'Applied', @txn, 'TrancheBalance', @ko, @paid, 0);
            INSERT INTO dbo.delivery_record (record_type, order_id, status, tranche_id, batch_id, invoice_no, seller_party_id, buyer_party_id, buyer_name, amount, issued_at)
            SELECT 'Invoice', @ko, 'Active', @kt, @b, 'HD' + @ksfx, @sellerParty, party_id, full_name, @goods, @paid FROM dbo.app_user WHERE user_id = @ku;
            INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, reason, source, actor_id, created_at, is_substitution, status)
            SELECT 'Event', i.crab_unit_id, @b, e.kind, e.at, 1, @kship, 'App', e.actor, e.at, 0, 'Active' FROM dbo.inventory_record i CROSS JOIN (VALUES ('Shipped', @out, @farmer), ('Delivered', @paid, @ku)) e(kind, at, actor)
            WHERE i.order_id = @ko AND i.record_type = 'Allocation' AND i.status = 'Active' ORDER BY e.at, i.inventory_record_id;
            UPDATE x SET left_at = @out, leave_reason = 'Harvested' FROM dbo.inventory_record x WHERE x.batch_id = @b AND x.record_type = 'BoxAssignment' AND x.left_at IS NULL AND x.crab_unit_id IN (SELECT crab_unit_id FROM dbo.inventory_record WHERE order_id = @ko AND record_type = 'Allocation');
            UPDATE dbo.crab_unit SET inventory_status = 'Delivered', updated_at = @paid WHERE crab_unit_id IN (SELECT crab_unit_id FROM dbo.inventory_record WHERE order_id = @ko AND record_type = 'Allocation');
            UPDATE dbo.inventory_record SET status = 'Delivered' WHERE order_id = @ko AND record_type = 'Allocation';
            UPDATE dbo.delivery_record SET status = 'Completed', updated_at = @paid WHERE delivery_record_id = @kt;
            UPDATE dbo.sales_order SET status = 'Completed', trace_code = 'QR' + @ksfx, shipped_at = @out, delivered_at = @paid, return_window_ends_at = @close, completed_at = DATEADD(MINUTE, 2, @close), updated_at = DATEADD(MINUTE, 2, @close) WHERE order_id = @ko;
            INSERT INTO dbo.sales_record (record_type, order_id, revenue_batch_id, source_type, amount, recognized_at, note) VALUES ('Revenue', @ko, @b, 'PreOrderDelivered', @goods, DATEADD(MINUTE, 2, @close), N'Đơn đặt trước ' + @kno);
            SET @lastDone = DATEADD(MINUTE, 3, @close);
            SET @k += 1;
        END
        -- Hết cua và hết hạn đổi trả thì hệ thống chuyển Lô sang chờ quyết toán và trả hộp cho trại.
        UPDATE dbo.batch SET status = 'AwaitingSettlement', awaiting_settlement_at = @lastDone, updated_at = @lastDone WHERE batch_id = @b;
        UPDATE p SET status = 'Available', updated_at = @lastDone FROM dbo.physical_slot p JOIN dbo.slot_allocation a ON a.slot_id = p.slot_id WHERE a.batch_id = @b AND a.released_at IS NULL;
        UPDATE dbo.slot_allocation SET released_at = @lastDone WHERE batch_id = @b AND released_at IS NULL;
    END

    IF @gn IS NOT NULL
    BEGIN
        SET @x = (SELECT payment_record_id FROM dbo.payment_record WHERE batch_id = @b AND record_type = 'Disbursement' AND tranche_no = 1);
        SET @t = TODATETIMEOFFSET(DATEADD(HOUR, 9 + @gn, DATEADD(DAY, -1, @today)), '+07:00');
        UPDATE dbo.payment_record SET status = CASE @gn WHEN 1 THEN 'Requested' WHEN 2 THEN 'NeedsExplanation' WHEN 3 THEN 'Released' WHEN 4 THEN 'Blocked' ELSE 'Planned' END, requested_at = CASE WHEN @gn <= 4 THEN @t END,
            explanation_requested_at = CASE @gn WHEN 2 THEN DATEADD(HOUR, 5, @t) END, explanation_deadline = CASE @gn WHEN 2 THEN DATEADD(HOUR, 77, @t) END, released_at = CASE @gn WHEN 3 THEN DATEADD(HOUR, 4, @t) END, updated_at = @t WHERE payment_record_id = @x;
        IF @gn = 3
            INSERT INTO dbo.payment_record (record_type, batch_account_id, instruction_type, amount, payout_account_id, beneficiary_note, tranche_id, status, created_at, updated_at, refunds_resale_goods)
            SELECT 'Instruction', @acc, 'Disbursement', planned_amount, @payout, N'Giải ngân đợt 1 lô ' + @code, @x, 'Created', DATEADD(HOUR, 4, @t), DATEADD(HOUR, 4, @t), 0 FROM dbo.payment_record WHERE payment_record_id = @x;
    END
    SET @n += 1;
END

-- Bỏ Lô mẫu và các vựa cua mẫu không còn dùng, rồi bật lại mọi khoá ngoại và kiểm tra dữ liệu.
IF @addOnly = 0
BEGIN
EXEC sp_MSforeachtable 'ALTER TABLE ? DISABLE TRIGGER ALL';
DECLARE @supplier BIGINT = (SELECT TOP (1) party_id FROM dbo.party WHERE legal_name = N'Vựa cua Rạch Gốc');
UPDATE s SET supplier_party_id = @supplier FROM dbo.supply_record s JOIN dbo.batch b ON b.batch_id = s.batch_id WHERE b.operator_id = @op AND s.supplier_party_id IS NOT NULL AND @supplier IS NOT NULL;
TRUNCATE TABLE #gone; INSERT INTO #gone VALUES (@tb);
EXEC sp_executesql @clean;
SET @hit = 1;
WHILE @hit > 0 BEGIN SET @hit = 0; EXEC sp_executesql @orphan, N'@hit INT OUTPUT', @hit OUTPUT; END
UPDATE p SET status = 'Available', updated_at = @now FROM dbo.physical_slot p WHERE p.status = 'Occupied' AND NOT EXISTS (SELECT 1 FROM dbo.slot_allocation a WHERE a.slot_id = p.slot_id AND a.released_at IS NULL);
EXEC sp_MSforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';
EXEC sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
END
COMMIT TRANSACTION;

SELECT b.batch_code, b.status, b.title, (SELECT COUNT(*) FROM dbo.crab_unit c WHERE c.batch_id = b.batch_id) AS crabs, (SELECT COUNT(*) FROM dbo.inventory_record i WHERE i.batch_id = b.batch_id AND i.record_type = 'Allocation' AND i.status = 'Active') AS held,
    (SELECT COUNT(*) FROM dbo.capital_share s WHERE s.batch_id = b.batch_id) AS investors FROM dbo.batch b ORDER BY b.batch_id;
