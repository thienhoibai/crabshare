-- V082: Nhập cua mua chịu theo phương án A (WF-04 và mốc nhận cua WF-02).
-- Dùng bảng gộp dbo.supply_record (TPH) để thêm công nợ theo phiếu nhận (SupplierPayable),
-- báo trả ngoài hệ thống (SupplierPayment), gia hạn / điều chỉnh (PayableAdjustment),
-- chứng từ đối tác/trả nợ (SupplierDocument) và hồ sơ ngoại lệ chết thiếu ảnh thả (IntakeException).

-- 1. Chính sách mua nguồn theo lô (Legacy giữ hành vi cũ; CreditA1 áp dụng cho lô P nuôi hộp RAS mới).
ALTER TABLE dbo.batch ADD
    sourcing_policy VARCHAR(20) NOT NULL CONSTRAINT df_batch_sourcing_policy DEFAULT ('Legacy');
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_sourcing_policy
    CHECK (sourcing_policy IN ('Legacy', 'CreditA1'));
GO

-- 2. Liên kết một-một giữa chi phí thực tế Seed (ActualCost) và phiếu nghiệm thu / công nợ (chống ghi trùng hai lần).
ALTER TABLE dbo.cost_record ADD
    source_supply_record_id BIGINT NULL CONSTRAINT fk_cost_actual_source_supply REFERENCES dbo.supply_record (supply_record_id);
GO

CREATE UNIQUE INDEX ux_cost_actual_source_supply
    ON dbo.cost_record (source_supply_record_id)
    WHERE record_type = 'Actual' AND source_supply_record_id IS NOT NULL;
GO

-- 3. Bổ sung chi tiết kiểm phẩm đầu vào trên dbo.qc_record (append-only: ghi 1 lần khi kiểm).
ALTER TABLE dbo.qc_record ADD
    replaces_inspection_id BIGINT NULL CONSTRAINT fk_qc_inspection_replaces REFERENCES dbo.qc_record (qc_record_id),
    rejection_disposition  VARCHAR(20) NULL,
    weight_source          VARCHAR(20) NULL,
    tare_weight_g          DECIMAL(7, 1) NULL;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_inspection_rejection_disposition CHECK (
    record_type <> 'Inspection' OR rejection_disposition IS NULL OR rejection_disposition IN ('ReturnedToSupplier', 'Destroyed', 'ReplacedInPlace')
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_inspection_weight_source CHECK (
    record_type <> 'Inspection' OR weight_source IS NULL OR weight_source IN ('GradeAi', 'ExternalScale')
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_inspection_tare_weight CHECK (
    record_type <> 'Inspection' OR tare_weight_g IS NULL OR tare_weight_g >= 0
);
GO

-- 4. Mở rộng dbo.supply_record cho PO/Lot/Receipt và 5 record_type mới.
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_record_type;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_record_type CHECK (
    record_type IN (
        'SupplyLot', 'ProcurementOrder', 'GoodsReceipt',
        'SupplierPayable', 'SupplierPayment', 'PayableAdjustment', 'SupplierDocument', 'IntakeException'
    )
);
GO

ALTER TABLE dbo.supply_record ADD
    -- ProcurementOrder (CreditA1)
    credit_days                  INT NULL,
    agreement_ref                NVARCHAR(120) NULL,
    payment_terms                NVARCHAR(120) NULL,
    planned_unit_price           DECIMAL(18, 0) NULL,
    min_weight_g                 INT NULL,
    max_weight_g                 INT NULL,
    price_variance_reason        NVARCHAR(500) NULL,
    -- SupplyLot / GoodsReceipt
    origin_needs_review          BIT NOT NULL CONSTRAINT df_supply_record_origin_needs_review DEFAULT (0),
    replacement_delivered_count  INT NULL,
    uninspected_count            INT NULL,
    close_reason                 NVARCHAR(300) NULL,
    closed_by                    BIGINT NULL CONSTRAINT fk_supply_record_closed_by REFERENCES dbo.app_user (user_id),
    handover_ref                 NVARCHAR(120) NULL,
    accepted_weight_exact_g      DECIMAL(12, 1) NULL,
    -- Dùng chung cho công nợ / báo trả / điều chỉnh / chứng từ / ngoại lệ
    parent_supply_record_id      BIGINT NULL CONSTRAINT fk_supply_record_parent REFERENCES dbo.supply_record (supply_record_id),
    related_supply_record_id     BIGINT NULL CONSTRAINT fk_supply_record_related REFERENCES dbo.supply_record (supply_record_id),
    review_status                VARCHAR(25) NULL,
    submitted_by                 BIGINT NULL CONSTRAINT fk_supply_record_submitted_by REFERENCES dbo.app_user (user_id),
    reviewed_by                  BIGINT NULL CONSTRAINT fk_supply_record_reviewed_by REFERENCES dbo.app_user (user_id),
    reviewed_at                  DATETIMEOFFSET(3) NULL,
    review_note                  NVARCHAR(500) NULL,
    row_version                  INT NOT NULL CONSTRAINT df_supply_record_row_version DEFAULT (1),
    -- SupplierPayable
    payable_no                   VARCHAR(24) NULL,
    principal_amount_vnd         DECIMAL(18, 0) NULL,
    original_due_date            DATE NULL,
    effective_due_date           DATE NULL,
    cost_actual_id               BIGINT NULL CONSTRAINT fk_supply_record_cost_actual REFERENCES dbo.cost_record (cost_record_id),
    supplier_verified_handover   BIT NOT NULL CONSTRAINT df_supply_record_supplier_verified DEFAULT (0),
    reconciliation_flag          VARCHAR(30) NULL,
    -- SupplierPayment
    payment_no                   VARCHAR(24) NULL,
    amount_vnd                   DECIMAL(18, 0) NULL,
    paid_at                      DATETIMEOFFSET(3) NULL,
    payment_method               VARCHAR(30) NULL,
    payment_reference            NVARCHAR(120) NULL,
    idempotency_key              VARCHAR(80) NULL,
    proof_kind                   VARCHAR(30) NULL,
    is_operator_advance          BIT NOT NULL CONSTRAINT df_supply_record_operator_advance DEFAULT (0),
    -- PayableAdjustment
    adjustment_no                VARCHAR(24) NULL,
    adjustment_kind              VARCHAR(30) NULL,
    before_due_date              DATE NULL,
    after_due_date               DATE NULL,
    reason                       NVARCHAR(500) NULL,
    -- SupplierDocument
    doc_kind                     VARCHAR(30) NULL,
    file_uri                     NVARCHAR(500) NULL,
    content_type                 VARCHAR(100) NULL,
    file_size_bytes              BIGINT NULL,
    sha256                       CHAR(64) NULL,
    uploaded_by                  BIGINT NULL CONSTRAINT fk_supply_record_uploaded_by REFERENCES dbo.app_user (user_id),
    -- IntakeException
    exception_no                 VARCHAR(24) NULL,
    crab_unit_id                 BIGINT NULL CONSTRAINT fk_supply_record_crab_unit REFERENCES dbo.crab_unit (crab_unit_id),
    mortality_event_id           BIGINT NULL CONSTRAINT fk_supply_record_mortality_event REFERENCES dbo.inventory_record (inventory_record_id),
    evidence_id                  BIGINT NULL CONSTRAINT fk_supply_record_evidence REFERENCES dbo.evidence_record (evidence_record_id);
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_credit_days CHECK (
    record_type <> 'ProcurementOrder' OR credit_days IS NULL OR credit_days > 0
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_weight_bounds CHECK (
    record_type <> 'ProcurementOrder' OR (min_weight_g IS NULL AND max_weight_g IS NULL) OR (min_weight_g > 0 AND max_weight_g >= min_weight_g)
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_goods_receipt_counts_extended CHECK (
    record_type <> 'GoodsReceipt' OR (
        (replacement_delivered_count IS NULL OR replacement_delivered_count >= 0) AND
        (uninspected_count IS NULL OR uninspected_count >= 0) AND
        (accepted_weight_exact_g IS NULL OR accepted_weight_exact_g >= 0)
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_payable_required CHECK (
    record_type <> 'SupplierPayable' OR (
        payable_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND related_supply_record_id IS NOT NULL AND
        batch_id IS NOT NULL AND supplier_party_id IS NOT NULL AND accepted_count IS NOT NULL AND accepted_count > 0 AND
        accepted_weight_exact_g IS NOT NULL AND accepted_weight_exact_g > 0 AND unit_price IS NOT NULL AND unit_price > 0 AND
        principal_amount_vnd IS NOT NULL AND principal_amount_vnd > 0 AND completed_at IS NOT NULL AND
        credit_days IS NOT NULL AND credit_days > 0 AND original_due_date IS NOT NULL AND effective_due_date IS NOT NULL AND
        created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payable_reconciliation_flag CHECK (
    record_type <> 'SupplierPayable' OR reconciliation_flag IS NULL OR reconciliation_flag IN ('None', 'NeedsReconciliation', 'Disputed')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_payment_required CHECK (
    record_type <> 'SupplierPayment' OR (
        payment_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND batch_id IS NOT NULL AND
        supplier_party_id IS NOT NULL AND amount_vnd IS NOT NULL AND amount_vnd > 0 AND paid_at IS NOT NULL AND
        payment_method IS NOT NULL AND review_status IS NOT NULL AND submitted_by IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payment_method CHECK (
    record_type <> 'SupplierPayment' OR payment_method IN ('BankTransfer', 'Cash', 'Other')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payment_proof_kind CHECK (
    record_type <> 'SupplierPayment' OR proof_kind IS NULL OR proof_kind IN ('OperatorBankSlip', 'OperatorCashReceipt', 'SupplierSignedConfirmation')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_payment_review_status CHECK (
    record_type <> 'SupplierPayment' OR review_status IN ('PendingReview', 'Verified', 'Rejected')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_adjustment_required CHECK (
    record_type <> 'PayableAdjustment' OR (
        adjustment_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND batch_id IS NOT NULL AND
        supplier_party_id IS NOT NULL AND adjustment_kind IS NOT NULL AND reason IS NOT NULL AND
        review_status IS NOT NULL AND submitted_by IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_payable_adjustment_kind CHECK (
    record_type <> 'PayableAdjustment' OR adjustment_kind IN ('DueDateExtension', 'CreditNoteReduction', 'PaymentReversal', 'Dispute')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_payable_adjustment_review_status CHECK (
    record_type <> 'PayableAdjustment' OR review_status IN ('PendingReview', 'Approved', 'Rejected')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_supplier_doc_required CHECK (
    record_type <> 'SupplierDocument' OR (
        parent_supply_record_id IS NOT NULL AND batch_id IS NOT NULL AND doc_kind IS NOT NULL AND
        file_uri IS NOT NULL AND content_type IS NOT NULL AND file_size_bytes IS NOT NULL AND file_size_bytes > 0 AND
        sha256 IS NOT NULL AND uploaded_by IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_doc_kind CHECK (
    record_type <> 'SupplierDocument' OR doc_kind IN ('HandoverReceipt', 'PaymentProof', 'AdjustmentProof', 'SupplierConfirmation', 'PriceQuote')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_intake_exception_required CHECK (
    record_type <> 'IntakeException' OR (
        exception_no IS NOT NULL AND parent_supply_record_id IS NOT NULL AND batch_id IS NOT NULL AND
        crab_unit_id IS NOT NULL AND mortality_event_id IS NOT NULL AND evidence_id IS NOT NULL AND
        reason IS NOT NULL AND review_status IS NOT NULL AND submitted_by IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_intake_exception_review_status CHECK (
    record_type <> 'IntakeException' OR review_status IN ('PendingReview', 'Approved', 'Rejected')
);
GO

CREATE UNIQUE INDEX ux_supplier_payable_no
    ON dbo.supply_record (payable_no)
    WHERE record_type = 'SupplierPayable';
CREATE UNIQUE INDEX ux_supplier_payable_receipt
    ON dbo.supply_record (parent_supply_record_id)
    WHERE record_type = 'SupplierPayable';
CREATE UNIQUE INDEX ux_supplier_payment_no
    ON dbo.supply_record (payment_no)
    WHERE record_type = 'SupplierPayment';
CREATE UNIQUE INDEX ux_supplier_payment_idempotency
    ON dbo.supply_record (parent_supply_record_id, idempotency_key)
    WHERE record_type = 'SupplierPayment' AND idempotency_key IS NOT NULL;
CREATE UNIQUE INDEX ux_payable_adjustment_no
    ON dbo.supply_record (adjustment_no)
    WHERE record_type = 'PayableAdjustment';
CREATE UNIQUE INDEX ux_intake_exception_no
    ON dbo.supply_record (exception_no)
    WHERE record_type = 'IntakeException';
CREATE UNIQUE INDEX ux_intake_exception_crab_approved
    ON dbo.supply_record (crab_unit_id)
    WHERE record_type = 'IntakeException' AND review_status = 'Approved';
CREATE UNIQUE INDEX ux_intake_exception_evidence_approved
    ON dbo.supply_record (evidence_id)
    WHERE record_type = 'IntakeException' AND review_status = 'Approved' AND evidence_id IS NOT NULL;
CREATE INDEX ix_supplier_payable_batch_due
    ON dbo.supply_record (batch_id, supplier_party_id, effective_due_date)
    WHERE record_type = 'SupplierPayable';
CREATE INDEX ix_supply_record_parent_type
    ON dbo.supply_record (parent_supply_record_id, record_type, review_status)
    WHERE record_type IN ('SupplierPayment', 'PayableAdjustment', 'SupplierDocument');
CREATE INDEX ix_supplier_document_sha256
    ON dbo.supply_record (sha256)
    WHERE record_type = 'SupplierDocument';
GO

-- 5. Tham số nhắc hạn công nợ nhà cung cấp (số ngày trước hạn).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SupplierPayableReminderDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SupplierPayableReminderDays', 2, '2026-01-01T00:00:00+07:00', N'Số ngày trước hạn để cảnh báo sắp đến hạn trả công nợ vựa');
GO

-- 6. Đánh dấu lô nguồn lịch sử thiếu vùng xuất xứ hoặc từng lấy tên vựa làm xuất xứ để rà soát, không tự suy ra.
UPDATE s
SET s.origin_needs_review = 1
FROM dbo.supply_record s
LEFT JOIN dbo.supply_record po ON po.supply_record_id = s.procurement_order_id AND po.record_type = 'ProcurementOrder'
LEFT JOIN dbo.party p ON p.party_id = po.supplier_party_id
WHERE s.record_type = 'SupplyLot'
  AND (
      s.origin_region IS NULL
      OR LTRIM(RTRIM(s.origin_region)) = N''
      OR (p.legal_name IS NOT NULL AND LTRIM(RTRIM(s.origin_region)) = LTRIM(RTRIM(p.legal_name)))
  );
GO
