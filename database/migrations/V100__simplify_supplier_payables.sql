-- V100: Tinh giản công nợ nhà cung cấp (chính sách V2: biên bản QC điện tử, một hạn chung, một báo trả tổng cho nhiều GR).
-- Không sửa migration cũ (V082/V084/V087). Dữ liệu lô cũ giữ payable_policy_version = 1 và đầy đủ điều khoản cũ.

IF COL_LENGTH('dbo.batch', 'payable_policy_version') IS NULL
BEGIN
    ALTER TABLE dbo.batch ADD
        payable_policy_version TINYINT NOT NULL CONSTRAINT df_batch_payable_policy_version DEFAULT (1);
END
GO

IF OBJECT_ID('dbo.ck_supply_record_record_type', 'C') IS NOT NULL
    ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_record_type;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_record_type CHECK (
    record_type IN (
        'SupplyLot', 'ProcurementOrder', 'GoodsReceipt',
        'SupplierPayable', 'SupplierPayment', 'SupplierPaymentReport',
        'PayableAdjustment', 'SupplierDocument', 'IntakeException'
    )
);
GO

IF COL_LENGTH('dbo.supply_record', 'payable_policy_version') IS NULL
    ALTER TABLE dbo.supply_record ADD payable_policy_version TINYINT NULL;
IF COL_LENGTH('dbo.supply_record', 'due_date_status') IS NULL
    ALTER TABLE dbo.supply_record ADD due_date_status VARCHAR(25) NULL;
IF COL_LENGTH('dbo.supply_record', 'intake_finalized_at') IS NULL
    ALTER TABLE dbo.supply_record ADD intake_finalized_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.supply_record', 'common_original_due_date') IS NULL
    ALTER TABLE dbo.supply_record ADD common_original_due_date DATE NULL;
IF COL_LENGTH('dbo.supply_record', 'common_effective_due_date') IS NULL
    ALTER TABLE dbo.supply_record ADD common_effective_due_date DATE NULL;
IF COL_LENGTH('dbo.supply_record', 'qc_minutes_ref') IS NULL
    ALTER TABLE dbo.supply_record ADD qc_minutes_ref VARCHAR(40) NULL;
IF COL_LENGTH('dbo.supply_record', 'qc_minutes_snapshot') IS NULL
    ALTER TABLE dbo.supply_record ADD qc_minutes_snapshot NVARCHAR(MAX) NULL;
IF COL_LENGTH('dbo.supply_record', 'payment_report_id') IS NULL
    ALTER TABLE dbo.supply_record ADD payment_report_id BIGINT NULL;
IF COL_LENGTH('dbo.supply_record', 'request_fingerprint') IS NULL
    ALTER TABLE dbo.supply_record ADD request_fingerprint VARCHAR(64) NULL;
IF COL_LENGTH('dbo.supply_record', 'short_close_reason') IS NULL
    ALTER TABLE dbo.supply_record ADD short_close_reason NVARCHAR(500) NULL;
IF COL_LENGTH('dbo.supply_record', 'short_close_approved_by') IS NULL
    ALTER TABLE dbo.supply_record ADD short_close_approved_by BIGINT NULL;
IF COL_LENGTH('dbo.supply_record', 'short_close_approved_at') IS NULL
    ALTER TABLE dbo.supply_record ADD short_close_approved_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.supply_record', 'admin_case_due_at') IS NULL
    ALTER TABLE dbo.supply_record ADD admin_case_due_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.supply_record', 'admin_case_escalated_at') IS NULL
    ALTER TABLE dbo.supply_record ADD admin_case_escalated_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.supply_record', 'adjustment_scope') IS NULL
    ALTER TABLE dbo.supply_record ADD adjustment_scope VARCHAR(20) NULL;
GO

IF OBJECT_ID('dbo.ck_supply_record_payable_required', 'C') IS NOT NULL
    ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_payable_required;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_payable_required CHECK (
    record_type <> 'SupplierPayable' OR (
        payable_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND related_supply_record_id IS NOT NULL AND
        batch_id IS NOT NULL AND supplier_party_id IS NOT NULL AND accepted_count IS NOT NULL AND accepted_count > 0 AND
        accepted_weight_exact_g IS NOT NULL AND accepted_weight_exact_g > 0 AND unit_price IS NOT NULL AND unit_price > 0 AND
        principal_amount_vnd IS NOT NULL AND principal_amount_vnd > 0 AND completed_at IS NOT NULL AND
        credit_days IS NOT NULL AND credit_days > 0 AND created_at IS NOT NULL AND
        (
            (original_due_date IS NOT NULL AND effective_due_date IS NOT NULL)
            OR (payable_policy_version >= 2 AND due_date_status = 'Provisional')
        )
    )
);
GO

IF OBJECT_ID('dbo.ck_supply_record_payment_report_required', 'C') IS NOT NULL
    ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_payment_report_required;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_payment_report_required CHECK (
    record_type <> 'SupplierPaymentReport' OR (
        payment_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND batch_id IS NOT NULL AND
        supplier_party_id IS NOT NULL AND amount_vnd IS NOT NULL AND amount_vnd > 0 AND paid_at IS NOT NULL AND
        payment_method IS NOT NULL AND review_status IS NOT NULL AND submitted_by IS NOT NULL AND created_at IS NOT NULL
    )
);
GO

IF OBJECT_ID('dbo.ck_supplier_payment_report_review_status', 'C') IS NOT NULL
    ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supplier_payment_report_review_status;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payment_report_review_status CHECK (
    record_type <> 'SupplierPaymentReport' OR review_status IN ('PendingReview', 'Verified', 'Rejected')
);
GO

IF OBJECT_ID('dbo.ck_supplier_payment_report_method', 'C') IS NOT NULL
    ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supplier_payment_report_method;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payment_report_method CHECK (
    record_type <> 'SupplierPaymentReport' OR payment_method IN ('BankTransfer', 'Cash', 'Other')
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'ux_supplier_payment_report_no' AND object_id = OBJECT_ID('dbo.supply_record'))
    CREATE UNIQUE INDEX ux_supplier_payment_report_no
        ON dbo.supply_record (payment_no)
        WHERE record_type = 'SupplierPaymentReport';
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'ux_supplier_payment_report_idempotency' AND object_id = OBJECT_ID('dbo.supply_record'))
    CREATE UNIQUE INDEX ux_supplier_payment_report_idempotency
        ON dbo.supply_record (batch_id, supplier_party_id, idempotency_key)
        WHERE record_type = 'SupplierPaymentReport' AND idempotency_key IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'ix_supplier_payment_report_id' AND object_id = OBJECT_ID('dbo.supply_record'))
    CREATE INDEX ix_supplier_payment_report_id
        ON dbo.supply_record (payment_report_id)
        WHERE record_type = 'SupplierPayment' AND payment_report_id IS NOT NULL;
GO
