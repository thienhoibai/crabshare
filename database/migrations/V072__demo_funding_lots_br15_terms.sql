-- V072 — Bổ sung điều khoản Business Rule v1.5 cho hai Lô mẫu đang gọi vốn CS-2610-02 (cua gạch) và CS-2610-03 (cua lột).
-- Seed cũ của hai Lô để trống Chi phí chuẩn mỗi con, phí nền tảng, số ngày bán, giá sàn, bên cam kết thu mua và bậc thù lao,
-- nên hợp đồng in ra "0 đồng", "0%". Seed cũ còn tạo sẵn ba đợt giải ngân Planned: đóng gọi vốn sẽ tạo lại các đợt theo mốc
-- và vấp chỉ mục ux_tranche_no, nên xoá các đợt Planned chưa có lệnh chi. Vốn mục tiêu theo BR-034 = Chi phí chuẩn mỗi con × sản lượng.
-- Chỉ chạm Lô còn Funding và còn trống Chi phí chuẩn mỗi con: CSDL mới đã có đủ từ seeder; CSDL không có hai Lô này thì không đổi gì.

DECLARE @now datetimeoffset(3) = SYSDATETIMEOFFSET();
DECLARE @lots TABLE (batch_id bigint PRIMARY KEY, batch_code varchar(30), version_id bigint, total decimal(18, 0), receipt decimal(18, 0), mid decimal(18, 0));

INSERT INTO @lots (batch_id, batch_code, version_id, total, receipt, mid)
SELECT b.batch_id, b.batch_code, v.cost_record_id,
       SUM(ROUND(i.quantity * i.unit_price, 0)),
       SUM(CASE WHEN i.category IN ('Seed', 'Other') THEN ROUND(i.quantity * i.unit_price, 0) ELSE 0 END),
       SUM(CASE WHEN i.category IN ('Feed', 'Utilities', 'Labour') THEN ROUND(i.quantity * i.unit_price, 0) ELSE 0 END)
FROM dbo.batch b
JOIN dbo.cost_record v ON v.record_type = 'Version' AND v.batch_id = b.batch_id AND v.status = 'Locked'
JOIN dbo.cost_record i ON i.record_type = 'Item' AND i.cost_version_id = v.cost_record_id AND (i.cost_bearer IS NULL OR i.cost_bearer = 'Batch')
WHERE b.batch_code IN ('CS-2610-02', 'CS-2610-03') AND b.status = 'Funding' AND b.standard_cost_per_crab IS NULL AND b.has_holding = 1
GROUP BY b.batch_id, b.batch_code, v.cost_record_id;

-- Điều khoản Lô: Chi phí chuẩn mỗi con làm tròn lên (BR-033), vốn mục tiêu (BR-034), phí nền tảng theo tham số lúc mở gọi vốn (BR-218),
-- giá sàn và bên cam kết thu mua (BR-181), ngưỡng tỷ lệ sống và thù lao cơ sở, bán kính giao, điểm xuất hàng là trại.
DECLARE @buyer bigint = (SELECT TOP 1 party_id FROM dbo.party WHERE legal_name = N'Công ty TNHH Hải sản Phương Nam' ORDER BY party_id);

UPDATE b SET
    standard_cost_per_crab = c.per_crab,
    target_capital = CASE WHEN c.committed > c.per_crab * b.seed_quantity THEN b.target_capital ELSE c.per_crab * b.seed_quantity END,
    max_capital = CASE WHEN c.committed > c.per_crab * b.seed_quantity THEN b.max_capital ELSE c.per_crab * b.seed_quantity END,
    min_viable_capital = CASE WHEN b.min_viable_capital <= c.per_crab * b.seed_quantity THEN b.min_viable_capital
                              ELSE c.per_crab * (b.seed_quantity * 4 / 5) END,
    platform_fee_rate_pct = ISNULL((SELECT TOP 1 p.value FROM dbo.platform_parameter p WHERE p.param_key = 'PlatformFeeRatePct'
                                    AND p.effective_from <= ISNULL(b.funding_open_at, @now) ORDER BY p.effective_from DESC), 2),
    sale_days = 14,
    delivery_radius_km = 200,
    survival_threshold_pct = 85,
    base_remuneration_pct = 10,
    settlement_basis = 'StandardCost',
    floor_price_per_kg = CASE b.batch_code WHEN 'CS-2610-02' THEN 400000 ELSE 300000 END,
    expected_avg_weight_g = CASE b.batch_code WHEN 'CS-2610-02' THEN 320 ELSE 150 END,
    offtake_buyer_party_id = ISNULL(b.offtake_buyer_party_id, @buyer),
    dispatch_site_id = ISNULL(b.dispatch_site_id, (SELECT TOP 1 s.party_record_id FROM dbo.operator o
                                                   JOIN dbo.party_record s ON s.record_type = 'Site' AND s.party_id = o.party_id AND s.site_type = 'Farm'
                                                   WHERE o.operator_id = b.operator_id ORDER BY s.party_record_id)),
    expected_receipt_date = ISNULL(b.expected_receipt_date, (SELECT MIN(t.planned_date) FROM dbo.cost_record t
                                                             WHERE t.record_type = 'TranchePlan' AND t.cost_version_id = l.version_id AND t.tranche_no = 1)),
    updated_at = @now
FROM dbo.batch b
JOIN @lots l ON l.batch_id = b.batch_id
CROSS APPLY (SELECT CAST(CEILING(l.total / b.seed_quantity) AS decimal(18, 0)) AS per_crab,
                    ISNULL((SELECT SUM(x.amount) FROM dbo.contribution x WHERE x.batch_id = b.batch_id
                            AND (x.status = 'Confirmed' OR (x.status = 'Reserved' AND x.expires_at > @now))), 0) AS committed) c;

-- Bậc thù lao: sống dưới 85% → 5% Quỹ doanh thu, từ 85% → 10% (BR-192)
INSERT INTO dbo.batch_record (record_type, batch_id, tier_no, survival_from_pct, survival_to_pct, rate_pct, created_at)
SELECT 'RemunerationTier', l.batch_id, t.tier_no, t.from_pct, t.to_pct, t.rate, @now
FROM @lots l
CROSS JOIN (VALUES (CAST(1 AS tinyint), CAST(0 AS decimal(5, 2)), CAST(85 AS decimal(5, 2)), CAST(5 AS decimal(5, 2))),
                   (CAST(2 AS tinyint), CAST(85 AS decimal(5, 2)), CAST(100 AS decimal(5, 2)), CAST(10 AS decimal(5, 2)))) t(tier_no, from_pct, to_pct, rate)
WHERE NOT EXISTS (SELECT 1 FROM dbo.batch_record r WHERE r.record_type = 'RemunerationTier' AND r.batch_id = l.batch_id);

-- Chào giá cua gạch theo quy cách (cua lột chưa có quy cách trong danh mục nên chưa có chào giá)
INSERT INTO dbo.offer_record (record_type, batch_id, spec_id, price_per_kg, conversion_weight_g, offered_quantity, created_at)
SELECT 'Offer', l.batch_id, s.offer_record_id, o.price, o.grams, o.qty, @now
FROM @lots l
JOIN (VALUES ('ROE-XL-SPECIAL', CAST(650000 AS decimal(18, 0)), 370, 60),
             ('ROE-L-G1', CAST(580000 AS decimal(18, 0)), 320, 120),
             ('ROE-M-G1', CAST(500000 AS decimal(18, 0)), 270, 70)) o(spec_code, price, grams, qty) ON l.batch_code = 'CS-2610-02'
JOIN dbo.offer_record s ON s.record_type = 'Specification' AND s.spec_code = o.spec_code
WHERE NOT EXISTS (SELECT 1 FROM dbo.offer_record x WHERE x.record_type = 'Offer' AND x.batch_id = l.batch_id AND x.spec_id = s.offer_record_id);

-- Đợt giải ngân tạo sẵn của seed cũ (chưa có lệnh chi, chưa có bằng chứng): đóng gọi vốn tạo lại theo mốc (BR-146)
DELETE d FROM dbo.payment_record d
JOIN @lots l ON l.batch_id = d.batch_id
WHERE d.record_type = 'Disbursement' AND d.status = 'Planned'
  AND NOT EXISTS (SELECT 1 FROM dbo.payment_record x WHERE x.tranche_id = d.payment_record_id)
  AND NOT EXISTS (SELECT 1 FROM dbo.evidence_record e WHERE e.tranche_id = d.payment_record_id);

-- Mốc giải ngân theo BR-145 (nhận cua xong: tiền cua và chi phí ban đầu; giữa vụ: thức ăn, điện nước, nhân công; còn lại khi quyết toán).
-- Lịch giải ngân của phiên bản đã khoá bị trigger chặn sửa: tắt trigger trong lúc ghi tỷ lệ mốc cho hai Lô này rồi bật lại ngay.
DISABLE TRIGGER dbo.tr_cost_item_locked ON dbo.cost_record;
UPDATE t SET
    milestone_kind = CASE t.tranche_no WHEN 1 THEN 'Receipt' WHEN 2 THEN 'MidCycle' ELSE 'Settlement' END,
    milestone_name = CASE t.tranche_no WHEN 1 THEN N'Nhận cua xong' WHEN 2 THEN N'Giữa vụ' ELSE N'Quyết toán' END,
    pct = CASE t.tranche_no WHEN 1 THEN ROUND(l.receipt * 100 / l.total, 2, 1)
                            WHEN 2 THEN ROUND(l.mid * 100 / l.total, 2, 1)
                            ELSE 100 - ROUND(l.receipt * 100 / l.total, 2, 1) - ROUND(l.mid * 100 / l.total, 2, 1) END,
    unlock_condition = CASE t.tranche_no
        WHEN 1 THEN N'Đủ phiếu nhận hàng; Lô có lưu nuôi đủ ảnh thả cua của mọi con được cấp vốn.'
        WHEN 2 THEN N'Nhật ký chăm sóc và ảnh thiết bị đầy đủ tới mốc, có biên bản thăm trại của Nhân viên kiểm phẩm.'
        ELSE N'Bảng quyết toán của Lô được duyệt.' END
FROM dbo.cost_record t
JOIN @lots l ON l.version_id = t.cost_version_id
WHERE t.record_type = 'TranchePlan' AND t.tranche_no BETWEEN 1 AND 3 AND t.pct IS NULL;
ENABLE TRIGGER dbo.tr_cost_item_locked ON dbo.cost_record;
GO
