-- ĐẶT LẠI DỮ LIỆU THỬ Ở MÁY: xoá mọi Lô của HTX Nuôi cua Long Bình rồi tạo bộ Lô mới khớp luật về thời gian, cân cua và tiền.
-- Không phải migration, không chạy trên môi trường thật. Giữ nguyên tài khoản, mật khẩu, địa chỉ, tham số, luật phân hạng và Lô của chín trại khác.
-- Vòng đời một Lô: gọi vốn 7 ngày, mua cua 2 ngày, nuôi 35 ngày (có nhật ký từng ngày), kiểm phẩm, mở bán tối đa 14 ngày.
-- Cua thả 205-303 g, thu hoạch nặng thêm 45 g. Chi phí 100.000-120.000 đ/con; giá bán 380.000 đ/kg (250-300 g) và 450.000 đ/kg (300-350 g).
-- Cần một Lô mẫu đã có cua phân hạng, đơn bao tiêu và một quyết định loại cua có ảnh. Các bước giao hàng, biểu quyết, quyết toán do WS04 chạy tiếp qua API.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CrabShareDev' AND DB_NAME() NOT LIKE N'CrabShare%Test%'
    THROW 51000, 'Local reset is only allowed on CrabShareDev or a CrabShare*Test* database.', 1;

BEGIN TRANSACTION;
DECLARE @now DATETIMEOFFSET(3) = SYSDATETIMEOFFSET();
DECLARE @today DATETIME2 = CAST(CAST(SWITCHOFFSET(@now, '+07:00') AS DATE) AS DATETIME2);

-- Thêm ba nhà đầu tư, cùng mật khẩu với investor4.
DECLARE @u INT = 5, @src BIGINT = (SELECT user_id FROM dbo.app_user WHERE email = 'investor4@crabshare.local'), @uid BIGINT, @pid BIGINT, @name NVARCHAR(200), @mail VARCHAR(100);
WHILE @u <= 7
BEGIN
    SET @mail = 'investor' + CAST(@u AS VARCHAR(1)) + '@crabshare.local';
    SET @name = CASE @u WHEN 5 THEN N'Đỗ Văn Đầu Tư' WHEN 6 THEN N'Bùi Thị Góp Vốn' ELSE N'Ngô Minh Hợp Tác' END;
    IF NOT EXISTS (SELECT 1 FROM dbo.app_user WHERE email = @mail)
    BEGIN
        INSERT INTO dbo.party (legal_name, party_type, phone, verification_status, is_platform, registered_at, verified_at, created_at, updated_at)
        SELECT @name, party_type, '090900000' + CAST(@u AS VARCHAR(1)), 'Verified', 0, DATEADD(DAY, -75, @now), DATEADD(DAY, -74, @now), DATEADD(DAY, -75, @now), DATEADD(DAY, -74, @now)
        FROM dbo.party WHERE party_id = (SELECT party_id FROM dbo.app_user WHERE user_id = @src);
        SET @pid = SCOPE_IDENTITY();
        INSERT INTO dbo.app_user (email, phone, full_name, password_hash, status, created_at, updated_at, party_id, customer_profile_completed_at)
        SELECT @mail, '090900000' + CAST(@u AS VARCHAR(1)), @name, password_hash, 'Active', DATEADD(DAY, -75, @now), DATEADD(DAY, -75, @now), @pid, customer_profile_completed_at FROM dbo.app_user WHERE user_id = @src;
        SET @uid = SCOPE_IDENTITY();
        INSERT INTO dbo.investor (user_id, investor_kind, verification_status, verified_at, created_at) VALUES (@uid, 'Individual', 'Verified', DATEADD(DAY, -74, @now), DATEADD(DAY, -75, @now));
        INSERT INTO dbo.user_record (record_type, user_id, role_code, granted_at, created_at) VALUES ('Role', @uid, 'Investor', DATEADD(DAY, -75, @now), DATEADD(DAY, -75, @now)), ('Role', @uid, 'Customer', DATEADD(DAY, -75, @now), DATEADD(DAY, -75, @now));
        INSERT INTO dbo.party_record (record_type, party_id, role_type, status, valid_from, created_at, updated_at)
        VALUES ('Role', @pid, 'Investor', 'Active', DATEADD(DAY, -74, @now), DATEADD(DAY, -74, @now), DATEADD(DAY, -74, @now)), ('Role', @pid, 'Customer', 'Active', DATEADD(DAY, -74, @now), DATEADD(DAY, -74, @now), DATEADD(DAY, -74, @now));
        INSERT INTO dbo.contract_record (record_type, investor_id, risk_disclosure_id, acknowledged_at, scrolled_to_end, created_at)
        SELECT TOP (1) 'RiskAcknowledgement', @uid, risk_disclosure_id, DATEADD(DAY, -74, @now), 1, DATEADD(DAY, -74, @now) FROM dbo.contract_record WHERE record_type = 'RiskAcknowledgement' AND investor_id = @src ORDER BY contract_record_id DESC;
    END
    SET @u += 1;
END

-- note: Lô dùng để thử việc gì (tên hiện trên web là tên thường). stage: Funding (đang gọi vốn), InProduction (đang nuôi), Harvesting (đang kiểm phẩm), Selling (đã mở bán).
-- good, below, pending, dead, rejected: loại 1, loại 2, chờ duyệt, chết, bị loại; small_*: số con thuộc khoảng 250-<300 g.
-- stocked_ago: số ngày từ lúc thả; graded_ago: số ngày từ lúc bắt đầu kiểm phẩm (8 giờ sáng); promised: giờ hẹn nhận bao tiêu tính từ 0 giờ hôm nay.
DECLARE @lots TABLE (seq INT IDENTITY PRIMARY KEY, code VARCHAR(20) UNIQUE, tag CHAR(2), note NVARCHAR(200), stage VARCHAR(20), good INT, below INT, pending INT, dead INT, rejected INT, small_good INT, small_below INT,
    want INT, unit_cost INT, stocked_ago INT, graded_ago INT, step INT, open_after INT, promised INT, gn INT, forfeit NVARCHAR(200));
INSERT INTO @lots (code, tag, note, stage, good, below, pending, dead, rejected, small_good, small_below, want, unit_cost, stocked_ago, graded_ago, step, open_after, promised, gn, forfeit) VALUES
    ('CS-2612-GV1', 'GA', N'Cua thịt vụ Tết, mới mở gọi vốn', 'Funding', 0, 0, 100, 0, 0, 0, 0, 0, 110000, -9, NULL, 0, 0, NULL, NULL, NULL),
    ('CS-2612-GV2', 'GB', N'Cua thịt rằm tháng Giêng, gọi vốn được 60%', 'Funding', 0, 0, 80, 0, 0, 0, 0, 0, 115000, -5, NULL, 0, 0, NULL, NULL, NULL),
    ('CS-2612-GV3', 'GC', N'Cua thịt đầu xuân, gọi vốn được 80%', 'Funding', 0, 0, 60, 0, 0, 0, 0, 0, 110000, -3, NULL, 0, 0, NULL, NULL, NULL),
    ('CS-2612-ND1', 'NA', N'Cua thịt lứa đầu tháng 12, đang nuôi', 'InProduction', 0, 0, 58, 2, 0, 0, 0, 25, 110000, 18, NULL, 0, 0, 442, NULL, NULL),
    ('CS-2612-GN1', 'DA', N'Cua thịt mới thả, chờ duyệt giải ngân đợt 1', 'InProduction', 0, 0, 40, 0, 0, 0, 0, 0, 110000, 2, NULL, 0, 0, NULL, 1, NULL),
    ('CS-2612-GN2', 'DB', N'Cua thịt mới thả, trại cần giải trình đợt 1', 'InProduction', 0, 0, 40, 0, 0, 0, 0, 0, 112000, 3, NULL, 0, 0, NULL, 2, NULL),
    ('CS-2612-GN3', 'DC', N'Cua thịt mới thả, đợt 1 chờ chuyển tiền', 'InProduction', 0, 0, 40, 0, 0, 0, 0, 0, 114000, 4, NULL, 0, 0, NULL, 3, NULL),
    ('CS-2612-GN4', 'DD', N'Cua thịt mới thả, đợt 1 bị dừng chi', 'InProduction', 0, 0, 40, 0, 0, 0, 0, 0, 116000, 5, NULL, 0, 0, NULL, 4, NULL),
    ('CS-2612-GN5', 'DE', N'Cua thịt mới thả, trại chưa xin đợt 1', 'InProduction', 0, 0, 40, 0, 0, 0, 0, 0, 118000, 1, NULL, 0, 0, NULL, 5, NULL),
    ('CS-2611-PB1', 'PA', N'Phân bổ bao tiêu: còn 6 con chờ kiểm phẩm duyệt', 'Harvesting', 17, 4, 6, 2, 1, 0, 1, 15, 110000, 37, 1, 7, 0, 82, NULL, NULL),
    ('CS-2611-PB2', 'PB', N'Phân bổ bao tiêu: thiếu cua cho đơn', 'Harvesting', 11, 12, 1, 3, 3, 0, 4, 15, 112000, 37, 1, 7, 0, 86, NULL, NULL),
    ('CS-2611-BT1', 'TA', N'Bao tiêu 20 con, hẹn giao 15 giờ hôm nay', 'Selling', 31, 5, 0, 3, 1, 6, 2, 20, 110000, 38, 2, 7, 6, 15, NULL, NULL),
    ('CS-2611-BT2', 'TB', N'Lô 500 con: bao tiêu 200 con, còn lại bán sỉ', 'Selling', 410, 70, 0, 15, 5, 120, 25, 200, 100000, 37, 1, 1, 9, 58, NULL, NULL),
    ('CS-2611-BT3', 'TC', N'Bao tiêu 18 con, hẹn giao 28/12', 'Selling', 28, 6, 0, 2, 0, 5, 2, 18, 113000, 37, 1, 6, 6, 130, NULL, NULL),
    ('CS-2611-DG1', 'VA', N'Đang giao: xe đã tới, chờ khách nhập số cân', 'Selling', 27, 5, 0, 3, 1, 4, 1, 16, 110000, 38, 2, 7, 6, -5, NULL, NULL),
    ('CS-2611-DG2', 'VB', N'Đang giao: khách đã nhập cân, chờ trại đồng ý', 'Selling', 29, 4, 0, 2, 1, 5, 1, 17, 111000, 38, 2, 6, 6, -4, NULL, NULL),
    ('CS-2611-DG3', 'VC', N'Đã giao: chờ nhà đầu tư trả phần còn lại', 'Selling', 26, 6, 0, 2, 2, 4, 2, 15, 112000, 38, 2, 8, 6, -4, NULL, NULL),
    ('CS-2611-SI1', 'SA', N'Bán sỉ loại 1 và loại 2, không có bao tiêu', 'Selling', 52, 14, 0, 3, 1, 18, 5, 0, 108000, 39, 3, 5, 7, NULL, NULL, NULL),
    ('CS-2611-SI2', 'SB', N'Bán sỉ: đã có khách đặt cọc', 'Selling', 44, 10, 0, 4, 2, 14, 4, 0, 109000, 40, 4, 5, 6, NULL, NULL, NULL),
    ('CS-2610-BE1', 'EA', N'Ế hàng, cần biểu quyết: 2 nhà đầu tư', 'Selling', 21, 5, 0, 3, 1, 6, 1, 0, 115000, 51, 15, 8, 6, NULL, NULL, NULL),
    ('CS-2610-BE2', 'EB', N'Ế hàng, cần biểu quyết: 5 nhà đầu tư, không ai quá bán', 'Selling', 33, 7, 0, 4, 1, 9, 2, 0, 116000, 51, 15, 6, 6, NULL, NULL, NULL),
    ('CS-2610-BE3', 'EC', N'Ế hàng, cần biểu quyết: 4 nhà đầu tư, vốn chia đều', 'Selling', 27, 8, 0, 3, 2, 7, 3, 0, 117000, 52, 16, 7, 6, NULL, NULL, NULL),
    ('CS-2610-SL1', 'LA', N'Đã biểu quyết đồng ý bán ngoài web', 'Selling', 24, 6, 0, 4, 1, 8, 2, 0, 114000, 53, 17, 7, 6, NULL, NULL, NULL),
    ('CS-2611-BC1', 'CA', N'Bao tiêu bỏ cọc: nhà đầu tư huỷ đơn', 'Selling', 26, 4, 0, 2, 0, 5, 1, 15, 112000, 39, 3, 6, 6, 34, NULL, N'Nhà đầu tư huỷ đơn bao tiêu sau khi Lô đã mở'),
    ('CS-2611-BC2', 'CB', N'Bao tiêu bỏ cọc: không nhận hàng khi trại giao', 'Selling', 30, 5, 0, 4, 1, 7, 2, 18, 113000, 40, 4, 6, 6, -13, NULL, N'Nhà đầu tư không nhận hàng khi trại giao'),
    ('CS-2610-QT1', 'QA', N'Đã quyết toán xong và chi trả', 'Selling', 46, 9, 0, 4, 1, 12, 3, 25, 105000, 57, 21, 5, 6, -446, NULL, NULL),
    ('CS-2611-QT2', 'QB', N'Đang quyết toán, chờ góp ý', 'Selling', 41, 8, 0, 5, 1, 10, 2, 24, 106000, 45, 9, 5, 6, -158, NULL, NULL),
    ('CS-2611-QT3', 'QC', N'Bán hết, chờ quyết toán', 'Selling', 38, 7, 0, 4, 1, 9, 2, 22, 107000, 43, 7, 5, 6, -110, NULL, NULL);
-- Phần vốn của từng nhà đầu tư (investor1..7), theo phần trăm vốn của Lô. Lô đang gọi vốn chỉ ghi phần đã góp.
DECLARE @split TABLE (code VARCHAR(20), inv INT, pct INT);
INSERT INTO @split VALUES ('CS-2612-GV2', 1, 30), ('CS-2612-GV2', 3, 30), ('CS-2612-GV3', 2, 40), ('CS-2612-GV3', 5, 40),
    ('CS-2612-ND1', 1, 40), ('CS-2612-ND1', 2, 35), ('CS-2612-ND1', 6, 25), ('CS-2611-BT2', 1, 45), ('CS-2611-BT2', 2, 30), ('CS-2611-BT2', 7, 25),
    ('CS-2610-BE1', 1, 60), ('CS-2610-BE1', 2, 40), ('CS-2610-BE2', 1, 25), ('CS-2610-BE2', 2, 25), ('CS-2610-BE2', 5, 20), ('CS-2610-BE2', 6, 20), ('CS-2610-BE2', 7, 10),
    ('CS-2610-BE3', 1, 25), ('CS-2610-BE3', 5, 25), ('CS-2610-BE3', 6, 25), ('CS-2610-BE3', 7, 25), ('CS-2610-SL1', 1, 55), ('CS-2610-SL1', 3, 45),
    ('CS-2610-QT1', 1, 50), ('CS-2610-QT1', 2, 30), ('CS-2610-QT1', 5, 20), ('CS-2611-QT2', 1, 45), ('CS-2611-QT2', 3, 30), ('CS-2611-QT2', 6, 25);
INSERT INTO @split SELECT l.code, v.inv, v.pct FROM @lots l CROSS JOIN (VALUES (1, 60), (2, 40)) v(inv, pct) WHERE l.code <> 'CS-2612-GV1' AND NOT EXISTS (SELECT 1 FROM @split s WHERE s.code = l.code);

DECLARE @tb BIGINT = (SELECT TOP (1) b.batch_id FROM dbo.batch b WHERE EXISTS (SELECT 1 FROM dbo.sales_order o WHERE o.batch_id = b.batch_id AND o.order_type = 'PreOrder' AND o.sale_reason IS NULL AND o.delivery_basis IS NOT NULL) AND EXISTS (SELECT 1 FROM dbo.grade_decision g WHERE g.batch_id = b.batch_id AND g.is_current = 1 AND g.status = 'Approved' AND g.final_grade = 'G1' AND g.final_size = 'L')
    AND EXISTS (SELECT 1 FROM dbo.cost_record c WHERE c.batch_id = b.batch_id AND c.status = 'Locked') AND EXISTS (SELECT 1 FROM dbo.supply_record s WHERE s.batch_id = b.batch_id AND s.record_type = 'GoodsReceipt') ORDER BY CASE b.batch_code WHEN 'CS-2612-KT1' THEN 0 ELSE 1 END, b.batch_id);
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

-- Xoá Lô cũ của trại, chừa Lô mẫu tới khi tạo xong. Trình kích hoạt chống sửa và khoá ngoại tắt trong lúc xoá rồi bật lại, kiểm tra lại toàn bộ.
EXEC sp_MSforeachtable 'ALTER TABLE ? DISABLE TRIGGER ALL';
EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';
CREATE TABLE #gone (batch_id BIGINT PRIMARY KEY);
INSERT INTO #gone SELECT batch_id FROM dbo.batch WHERE operator_id = @op AND batch_id <> @tb AND status NOT IN ('PendingApproval', 'Sourcing');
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
UPDATE p SET status = 'Available', updated_at = @now FROM dbo.physical_slot p WHERE p.operator_id = @op AND p.status <> 'Available' AND NOT EXISTS (SELECT 1 FROM dbo.slot_allocation a WHERE a.slot_id = p.slot_id AND a.released_at IS NULL)
    AND NOT EXISTS (SELECT 1 FROM dbo.inventory_record i WHERE i.slot_id = p.slot_id);
EXEC sp_MSforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';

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
        INSERT INTO #free (rn, slot_id) SELECT TOP (@crabs) ROW_NUMBER() OVER (ORDER BY p.slot_code), p.slot_id FROM dbo.physical_slot p WHERE p.operator_id = @op AND p.status = 'Available' ORDER BY p.slot_code;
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
        -- Con cua vào hộp từ ngày thả; rời hộp khi chết hoặc khi kiểm phẩm chốt hạng.
        SET @slot = (SELECT slot_id FROM #free WHERE rn = @i);
        UPDATE dbo.physical_slot SET status = CASE WHEN @kind IN ('pending', 'raising') THEN 'Occupied' ELSE 'Available' END, updated_at = @stock WHERE slot_id = @slot;
        INSERT INTO dbo.slot_allocation (batch_id, slot_id, allocated_at, released_at, created_at) VALUES (@b, @slot, @stock, CASE WHEN @kind NOT IN ('pending', 'raising') THEN @at END, @stock);
        INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, quantity, slot_id, actor_id, created_at, assigned_at, left_at, box_reason, leave_reason, is_substitution, status)
        VALUES ('BoxAssignment', @crab, @b, 1, @slot, @farmer, @stock, @stock, CASE WHEN @kind IN ('pending', 'raising') THEN NULL ELSE @at END, 'Stock', CASE @kind WHEN 'good' THEN 'Harvested' WHEN 'below' THEN 'Harvested' WHEN 'dead' THEN 'Died' WHEN 'rejected' THEN 'Destroyed' END, 0, 'Active');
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
    INSERT INTO dbo.inventory_record (record_type, crab_unit_id, batch_id, event_type, occurred_at, quantity, source, created_at, is_substitution, status)
    SELECT 'Event', crab_unit_id, batch_id, 'Allocated', allocated_at, 1, 'System', allocated_at, 0, 'Active' FROM dbo.inventory_record WHERE order_id = @o AND record_type = 'Allocation';
    IF @forfeit IS NOT NULL
    BEGIN
        SET @t = CASE WHEN @promised < @now THEN DATEADD(HOUR, 1, @promised) ELSE DATEADD(HOUR, 20, DATEADD(HOUR, @openAfter, @graded)) END;
        UPDATE dbo.sales_order SET status = 'Forfeited', cancel_reason = @forfeit, forfeited_at = @t, updated_at = @t WHERE order_id = @o;
        UPDATE dbo.delivery_record SET status = 'Cancelled', updated_at = @t WHERE delivery_record_id = @tr;
        UPDATE dbo.inventory_record SET status = 'Released', released_at = @t, release_reason = N'Mất cọc: ' + @forfeit WHERE order_id = @o AND record_type = 'Allocation';
        INSERT INTO dbo.sales_record (record_type, order_id, revenue_batch_id, source_type, amount, recognized_at, note) VALUES ('Revenue', @o, @b, 'ForfeitedDeposit', @dep, @t, N'Mất cọc đơn ' + @no);
    END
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
EXEC sp_MSforeachtable 'ALTER TABLE ? DISABLE TRIGGER ALL';
DECLARE @supplier BIGINT = (SELECT TOP (1) party_id FROM dbo.party WHERE legal_name = N'Vựa cua Rạch Gốc');
UPDATE s SET supplier_party_id = @supplier FROM dbo.supply_record s JOIN dbo.batch b ON b.batch_id = s.batch_id WHERE b.operator_id = @op AND s.supplier_party_id IS NOT NULL AND @supplier IS NOT NULL;
TRUNCATE TABLE #gone; INSERT INTO #gone VALUES (@tb);
EXEC sp_executesql @clean;
SET @hit = 1;
WHILE @hit > 0 BEGIN SET @hit = 0; EXEC sp_executesql @orphan, N'@hit INT OUTPUT', @hit OUTPUT; END
UPDATE dbo.batch SET title = CASE status WHEN 'PendingApproval' THEN N'Cua thịt Long Bình vụ xuân' ELSE N'Cua thịt Long Bình, đang mua cua' END WHERE operator_id = @op AND title LIKE N'Demo%';
-- Chín trại khác: bổ sung nhật ký tới hôm qua.
INSERT INTO dbo.care_record (record_type, batch_id, created_at, log_date, water_temp_c, salinity_ppt, ph, feed_kg, source, plausibility_flag, recorded_by, received_at)
SELECT 'Log', l.batch_id, x.at, CAST(x.at AS DATE), l.water_temp_c + 0.1 * v.d, l.salinity_ppt, l.ph, l.feed_kg + 0.01 * v.d, 'Manual', 'Ok', l.recorded_by, x.at
FROM (SELECT c.*, ROW_NUMBER() OVER (PARTITION BY c.batch_id ORDER BY c.log_date DESC, c.care_record_id DESC) rn FROM dbo.care_record c JOIN dbo.batch b ON b.batch_id = c.batch_id WHERE c.record_type = 'Log' AND b.operator_id <> @op AND b.status = 'InProduction') l
CROSS JOIN (VALUES (1), (2), (3), (4), (5), (6), (7)) v(d) CROSS APPLY (SELECT TODATETIMEOFFSET(DATEADD(MINUTE, 391, DATEADD(DAY, v.d, CAST(l.log_date AS DATETIME2))), '+07:00') AS at) x
WHERE l.rn = 1 AND x.at < TODATETIMEOFFSET(@today, '+07:00');
EXEC sp_MSforeachtable 'ALTER TABLE ? ENABLE TRIGGER ALL';
EXEC sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
COMMIT TRANSACTION;

SELECT b.batch_code, b.status, b.title, (SELECT COUNT(*) FROM dbo.crab_unit c WHERE c.batch_id = b.batch_id) AS crabs, (SELECT COUNT(*) FROM dbo.inventory_record i WHERE i.batch_id = b.batch_id AND i.record_type = 'Allocation' AND i.status = 'Active') AS held,
    (SELECT COUNT(*) FROM dbo.capital_share s WHERE s.batch_id = b.batch_id) AS investors FROM dbo.batch b ORDER BY b.batch_id;
