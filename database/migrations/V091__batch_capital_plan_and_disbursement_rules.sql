-- V091: Kế hoạch sử dụng vốn, chính sách giải ngân theo loại cua, thu mua đa đợt và quỹ dự phòng sự cố khoá Escrow.
-- Mục tiêu kép:
--   1) Chặn Operator ôm tiền chạy: 0% chi trước khi QC kiểm nhận; loại Công nuôi/Phí trại RAS khỏi vốn NĐT; dự phòng chưa dùng hoàn 100% NĐT.
--   2) Đảm bảo đủ tiền mua cua & nuôi: hỗ trợ trả thẳng NCC (DirectToSupplier) hoặc hoàn ứng xoay vòng nhiều đợt (CreditReimburseOperator),
--      giải ngân 50% vận hành ngay sau khi thả hộp (ops_m1_share_pct) và so sánh kịch bản quy mô tối thiểu / mục tiêu.

-- 1) Chính sách giải ngân & định mức theo từng loại cua (append-only theo effective_from, BR-218).
CREATE TABLE dbo.batch_capital_policy (
    policy_id                     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_batch_capital_policy PRIMARY KEY,
    crab_type                     VARCHAR(20) NOT NULL,
    min_viable_ratio_min_pct      DECIMAL(5,2) NOT NULL,
    min_viable_ratio_default_pct  DECIMAL(5,2) NOT NULL,
    min_viable_ratio_max_pct      DECIMAL(5,2) NOT NULL,
    contingency_max_pct           DECIMAL(5,2) NOT NULL,
    ops_m1_share_pct              DECIMAL(5,2) NOT NULL,
    allow_direct_supplier_payout  BIT NOT NULL CONSTRAINT df_bcp_allow_direct DEFAULT (1),
    allow_credit_reimburse_payout BIT NOT NULL CONSTRAINT df_bcp_allow_credit DEFAULT (1),
    max_sourcing_lots             TINYINT NOT NULL CONSTRAINT df_bcp_max_lots DEFAULT (4),
    feed_pct_default_per_day      DECIMAL(5,2) NOT NULL,
    feed_pct_hard_cap_per_day     DECIMAL(5,2) NOT NULL,
    feed_unit_price_ref_vnd       DECIMAL(18,0) NOT NULL,
    feed_unit_price_hard_max_vnd  DECIMAL(18,0) NOT NULL,
    utilities_rate_default_vnd    DECIMAL(18,0) NOT NULL,
    utilities_rate_hard_max_vnd   DECIMAL(18,0) NOT NULL,
    effective_from                DATETIMEOFFSET(3) NOT NULL,
    created_by                    BIGINT NULL CONSTRAINT fk_batch_capital_policy_user REFERENCES dbo.app_user (user_id),
    created_at                    DATETIMEOFFSET(3) NOT NULL CONSTRAINT df_batch_capital_policy_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT ck_bcp_crab_type CHECK (crab_type IN ('FatteningMudCrab', 'RoeCrab', 'YoungFemaleCrab', 'OilRoeCrab')),
    CONSTRAINT ck_bcp_min_viable_range CHECK (
        min_viable_ratio_min_pct >= 50 AND
        min_viable_ratio_min_pct <= min_viable_ratio_default_pct AND
        min_viable_ratio_default_pct <= min_viable_ratio_max_pct AND
        min_viable_ratio_max_pct <= 100
    ),
    CONSTRAINT ck_bcp_contingency_max CHECK (contingency_max_pct >= 0 AND contingency_max_pct <= 20),
    CONSTRAINT ck_bcp_ops_m1_share CHECK (ops_m1_share_pct >= 20 AND ops_m1_share_pct <= 80),
    CONSTRAINT ck_bcp_max_lots CHECK (max_sourcing_lots >= 1 AND max_sourcing_lots <= 10),
    CONSTRAINT ck_bcp_feed_pct CHECK (feed_pct_default_per_day > 0 AND feed_pct_default_per_day <= feed_pct_hard_cap_per_day),
    CONSTRAINT ck_bcp_feed_price CHECK (feed_unit_price_ref_vnd > 0 AND feed_unit_price_ref_vnd <= feed_unit_price_hard_max_vnd),
    CONSTRAINT ck_bcp_utilities_rate CHECK (utilities_rate_default_vnd >= 0 AND utilities_rate_default_vnd <= utilities_rate_hard_max_vnd)
);
GO

CREATE INDEX ix_batch_capital_policy_crab_effective
    ON dbo.batch_capital_policy (crab_type, effective_from DESC);
GO

INSERT INTO dbo.batch_capital_policy (
    crab_type, min_viable_ratio_min_pct, min_viable_ratio_default_pct, min_viable_ratio_max_pct,
    contingency_max_pct, ops_m1_share_pct, allow_direct_supplier_payout, allow_credit_reimburse_payout,
    max_sourcing_lots, feed_pct_default_per_day, feed_pct_hard_cap_per_day,
    feed_unit_price_ref_vnd, feed_unit_price_hard_max_vnd,
    utilities_rate_default_vnd, utilities_rate_hard_max_vnd, effective_from
)
VALUES
    ('FatteningMudCrab', 70.00, 80.00, 95.00, 10.00, 50.00, 1, 1, 4, 5.00, 10.00, 35000, 120000, 1000, 5000, '2026-01-01T00:00:00+07:00'),
    ('RoeCrab',          70.00, 80.00, 95.00, 10.00, 50.00, 1, 1, 4, 5.00, 10.00, 35000, 120000, 1000, 5000, '2026-01-01T00:00:00+07:00'),
    ('YoungFemaleCrab',  70.00, 80.00, 95.00, 10.00, 50.00, 1, 1, 4, 5.00, 10.00, 35000, 120000, 1000, 5000, '2026-01-01T00:00:00+07:00');
GO

-- 2) Kế hoạch thu mua cua đầu vào đa nguồn / đa đợt theo từng phiên bản dự toán chi phí.
CREATE TABLE dbo.batch_sourcing_plan (
    sourcing_plan_id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_batch_sourcing_plan PRIMARY KEY,
    batch_id                BIGINT NOT NULL CONSTRAINT fk_batch_sourcing_plan_batch REFERENCES dbo.batch (batch_id),
    cost_version_id         BIGINT NOT NULL CONSTRAINT fk_batch_sourcing_plan_cost REFERENCES dbo.cost_record (cost_record_id),
    sequence_no             TINYINT NOT NULL,
    supplier_party_id       BIGINT NULL CONSTRAINT fk_batch_sourcing_plan_party REFERENCES dbo.party (party_id),
    supplier_name           NVARCHAR(200) NOT NULL,
    supplier_phone          VARCHAR(20) NOT NULL,
    input_weight_bracket_id VARCHAR(20) NOT NULL,
    planned_quantity        INT NOT NULL,
    planned_weight_kg       DECIMAL(12,3) NOT NULL,
    unit_price_per_kg       DECIMAL(18,0) NOT NULL,
    planned_amount_vnd      DECIMAL(18,0) NOT NULL,
    expected_offset_days    SMALLINT NOT NULL CONSTRAINT df_bsp_offset DEFAULT (0),
    payout_mode             VARCHAR(24) NOT NULL,
    note                    NVARCHAR(300) NULL,
    created_at              DATETIMEOFFSET(3) NOT NULL CONSTRAINT df_bsp_created DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT ux_batch_sourcing_plan_seq UNIQUE (cost_version_id, sequence_no),
    CONSTRAINT ck_bsp_sequence CHECK (sequence_no >= 1 AND sequence_no <= 10),
    CONSTRAINT ck_bsp_quantity CHECK (planned_quantity >= 1),
    CONSTRAINT ck_bsp_weight CHECK (planned_weight_kg > 0),
    CONSTRAINT ck_bsp_unit_price CHECK (unit_price_per_kg > 0),
    CONSTRAINT ck_bsp_amount CHECK (planned_amount_vnd > 0),
    CONSTRAINT ck_bsp_offset CHECK (expected_offset_days >= 0 AND expected_offset_days <= 30),
    CONSTRAINT ck_bsp_payout_mode CHECK (payout_mode IN ('DirectToSupplier', 'CreditReimburseOperator'))
);
GO

CREATE INDEX ix_batch_sourcing_plan_batch
    ON dbo.batch_sourcing_plan (batch_id, cost_version_id);
GO

-- 3) Mở rộng dbo.batch cho quy mô tối thiểu linh hoạt, quỹ dự phòng khoá Escrow và cơ chế chi mua cua.
ALTER TABLE dbo.batch ADD
    min_planned_quantity   INT NULL,
    contingency_budget_vnd DECIMAL(18,0) NOT NULL CONSTRAINT df_batch_contingency_budget DEFAULT (0),
    seed_payout_mode       VARCHAR(24) NULL;
GO

ALTER TABLE dbo.batch ADD
    CONSTRAINT ck_batch_min_planned_qty CHECK (min_planned_quantity IS NULL OR min_planned_quantity >= 1),
    CONSTRAINT ck_batch_contingency_nonneg CHECK (contingency_budget_vnd >= 0),
    CONSTRAINT ck_batch_seed_payout_mode CHECK (seed_payout_mode IS NULL OR seed_payout_mode IN ('DirectToSupplier', 'CreditReimburseOperator'));
GO

-- 4) Mở rộng dbo.cost_record thêm metadata chi phí & loại 'Contingency'.
ALTER TABLE dbo.cost_record ADD
    cost_behavior    VARCHAR(16) NULL,
    beneficiary_role VARCHAR(24) NULL,
    payout_mode      VARCHAR(24) NULL;
GO

ALTER TABLE dbo.cost_record DROP CONSTRAINT ck_standard_cost_item_category;
GO
ALTER TABLE dbo.cost_record ADD CONSTRAINT ck_standard_cost_item_category CHECK (
    record_type <> 'Item' OR category IN (
        'Seed', 'Feed', 'Utilities', 'Labour', 'MortalityReserve', 'Depreciation', 'Other', 'Contingency'
    )
);
GO

ALTER TABLE dbo.cost_record DROP CONSTRAINT ck_cost_plan_kind;
GO
ALTER TABLE dbo.cost_record ADD CONSTRAINT ck_cost_plan_kind CHECK (
    record_type <> 'TranchePlan' OR milestone_kind IS NULL OR milestone_kind IN (
        'Receipt', 'MidCycle', 'Settlement', 'Custom', 'Contingency'
    )
);
GO

-- 5) Mở rộng dbo.payment_record cho phép mốc 'Contingency' khoá tại tài khoản Lô.
ALTER TABLE dbo.payment_record DROP CONSTRAINT ck_tranche_kind;
GO
ALTER TABLE dbo.payment_record ADD CONSTRAINT ck_tranche_kind CHECK (
    record_type <> 'Disbursement' OR milestone_kind IS NULL OR milestone_kind IN (
        'Receipt', 'MidCycle', 'Settlement', 'Custom', 'Contingency'
    )
);
GO
