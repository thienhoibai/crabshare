-- V117 — Trả thẳng tiền cua cho nhà cung cấp (chủ dự án chốt 25/12/2026): QC nhận cua xong thì tiền cua đi từ tài khoản của Lô
-- thẳng tới tài khoản nhà cung cấp, người nuôi chỉ nhận phần vận hành.
-- Số V113–V115 dành cho nhánh hạn mức nhà đầu tư đang dở.

-- 1) Tài khoản nhận tiền của đối tác (nhà cung cấp): người nuôi khai, Admin xác minh.
--    Vừa khai: status 'Locked' + name_match_status 'Pending'. Xác minh: 'Active' + 'Matched'. Không đạt: 'Locked' + 'Mismatched' kèm review_note.
ALTER TABLE dbo.user_record ADD
    owner_party_id BIGINT NULL CONSTRAINT fk_payout_account_owner_party_id REFERENCES dbo.party (party_id),
    review_note    NVARCHAR(300) NULL;
GO
ALTER TABLE dbo.user_record DROP CONSTRAINT ck_payout_owner;
GO
ALTER TABLE dbo.user_record ADD CONSTRAINT ck_payout_owner CHECK (record_type <> 'PayoutAccount' OR (
    CASE WHEN owner_user_id IS NULL THEN 0 ELSE 1 END
    + CASE WHEN owner_operator_id IS NULL THEN 0 ELSE 1 END
    + CASE WHEN owner_party_id IS NULL THEN 0 ELSE 1 END = 1));
CREATE INDEX ix_payout_account_owner_party_id ON dbo.user_record (owner_party_id) WHERE record_type = 'PayoutAccount' AND owner_party_id IS NOT NULL;
CREATE UNIQUE INDEX ux_payout_active_party ON dbo.user_record (owner_party_id) WHERE record_type = 'PayoutAccount' AND status = 'Active' AND owner_party_id IS NOT NULL;
GO

-- 2) Lệnh chi trả nhà cung cấp gắn với đơn mua; mỗi đơn mua chỉ có một lệnh còn hiệu lực.
ALTER TABLE dbo.payment_record ADD
    procurement_order_id BIGINT NULL CONSTRAINT fk_payment_instruction_procurement_order_id REFERENCES dbo.supply_record (supply_record_id),
    approved_by          BIGINT NULL CONSTRAINT fk_payment_instruction_approved_by REFERENCES dbo.app_user (user_id);
GO
CREATE UNIQUE INDEX ux_payment_instruction_procurement_order ON dbo.payment_record (procurement_order_id)
    WHERE record_type = 'Instruction' AND procurement_order_id IS NOT NULL AND status <> 'Cancelled';
GO

-- 3) Lô đã gửi duyệt hoặc đang chạy giữ cách chi cũ. Trước đây 'DirectToSupplier' chỉ là nhãn, tiền vẫn về hộ nuôi.
UPDATE dbo.batch SET seed_payout_mode = 'CreditReimburseOperator'
WHERE seed_payout_mode = 'DirectToSupplier' AND status NOT IN ('Draft', 'NeedsRevision');
GO

-- 4) Lô mới không còn mua chịu: ban hành phiên bản chính sách mới cho từng loại cua, giữ nguyên các mức khác.
--    Admin vẫn bật lại được ở trang Chính sách vốn.
INSERT INTO dbo.batch_capital_policy (
    crab_type, min_viable_ratio_min_pct, min_viable_ratio_default_pct, min_viable_ratio_max_pct,
    contingency_max_pct, ops_m1_share_pct, allow_direct_supplier_payout, allow_credit_reimburse_payout,
    max_sourcing_lots, feed_pct_default_per_day, feed_pct_hard_cap_per_day,
    feed_unit_price_ref_vnd, feed_unit_price_hard_max_vnd,
    utilities_rate_default_vnd, utilities_rate_hard_max_vnd, effective_from)
SELECT p.crab_type, p.min_viable_ratio_min_pct, p.min_viable_ratio_default_pct, p.min_viable_ratio_max_pct,
    p.contingency_max_pct, p.ops_m1_share_pct, 1, 0,
    p.max_sourcing_lots, p.feed_pct_default_per_day, p.feed_pct_hard_cap_per_day,
    p.feed_unit_price_ref_vnd, p.feed_unit_price_hard_max_vnd,
    p.utilities_rate_default_vnd, p.utilities_rate_hard_max_vnd, '2026-12-25T00:00:00+07:00'
FROM (
    SELECT *, ROW_NUMBER() OVER (PARTITION BY crab_type ORDER BY effective_from DESC, policy_id DESC) AS rn
    FROM dbo.batch_capital_policy WHERE effective_from <= '2026-12-25T00:00:00+07:00'
) p WHERE p.rn = 1;
UPDATE dbo.batch_capital_policy SET allow_direct_supplier_payout = 1, allow_credit_reimburse_payout = 0
WHERE effective_from > '2026-12-25T00:00:00+07:00';
GO
