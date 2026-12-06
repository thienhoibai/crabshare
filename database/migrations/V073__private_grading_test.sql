ALTER TABLE dbo.batch DROP CONSTRAINT ck_batch_status, ck_batch_batch_mode;
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_status CHECK (status IN (
    'Draft', 'PendingApproval', 'NeedsRevision', 'Rejected', 'Funding', 'Cancelled',
    'Sourcing', 'Stocked', 'InProduction', 'Harvesting', 'Selling', 'ClosingNoStock',
    'Liquidating', 'AwaitingSettlement', 'Settling', 'Settlement', 'Closed', 'GradingTest'));
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_batch_mode CHECK (batch_mode IN ('P','T','A','X'));
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_grading_test CHECK (
    (batch_mode = 'X' AND status = 'GradingTest' AND approved_at IS NULL)
    OR (batch_mode <> 'X' AND status <> 'GradingTest'));
CREATE UNIQUE INDEX ux_batch_grading_test_farm ON dbo.batch(operator_id) WHERE batch_mode = 'X';

ALTER TABLE dbo.crab_unit DROP CONSTRAINT fk_crab_unit_lot, fk_crab_unit_receipt, ck_crab_unit_weight;
ALTER TABLE dbo.crab_unit ALTER COLUMN supply_lot_id BIGINT NULL;
ALTER TABLE dbo.crab_unit ALTER COLUMN goods_receipt_id BIGINT NULL;
ALTER TABLE dbo.crab_unit ALTER COLUMN received_weight_g DECIMAL(7,1) NULL;
ALTER TABLE dbo.crab_unit ADD is_grading_test BIT NOT NULL CONSTRAINT df_crab_unit_grading_test DEFAULT 0;
GO
ALTER TABLE dbo.crab_unit ADD CONSTRAINT fk_crab_unit_lot FOREIGN KEY(supply_lot_id) REFERENCES dbo.supply_record(supply_record_id);
ALTER TABLE dbo.crab_unit ADD CONSTRAINT fk_crab_unit_receipt FOREIGN KEY(goods_receipt_id) REFERENCES dbo.supply_record(supply_record_id);
ALTER TABLE dbo.crab_unit ADD CONSTRAINT ck_crab_unit_source_weight CHECK (
    (is_grading_test = 0 AND supply_lot_id IS NOT NULL AND goods_receipt_id IS NOT NULL
        AND received_weight_g IS NOT NULL AND received_weight_g > 0)
    OR (is_grading_test = 1 AND supply_lot_id IS NULL AND goods_receipt_id IS NULL AND received_weight_g IS NULL));
