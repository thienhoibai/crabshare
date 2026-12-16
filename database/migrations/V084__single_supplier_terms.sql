-- V083: WF-04 Phiên bản 2 — Một nhà cung cấp, một lần khai thông tin ngay khi tạo Lô.
-- Thêm tham số mặc định cấu hình được (24 giờ giao bù, 7 ngày công nợ), lưu điều khoản vựa/cỡ/giá/chứng từ
-- theo từng phiên bản trên Lô & phiên bản chi phí, khoá duy nhất một đơn mua nguồn cho lô V2,
-- và theo dõi hạn giao bù / trạng thái giao bổ sung theo giờ server.

-- 1. Tham số mặc định điều khoản nhà cung cấp (chạy lại an toàn).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SupplierReplacementWindowHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SupplierReplacementWindowHours', 24, '2026-01-01T00:00:00+07:00', N'Thời gian tối đa để vựa giao bù đủ phần còn thiếu (giờ)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SupplierCreditDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SupplierCreditDays', 7, '2026-01-01T00:00:00+07:00', N'Thời hạn trả công nợ nhà cung cấp mặc định tính từ ngày nghiệm thu từng phiếu (ngày)');
GO

-- 2. Mở rộng dbo.batch cho quy trình V2 (lô cũ mặc định version 1).
ALTER TABLE dbo.batch ADD
    sourcing_terms_version          TINYINT NOT NULL CONSTRAINT df_batch_sourcing_terms_version DEFAULT (1),
    supplier_party_id               BIGINT NULL CONSTRAINT fk_batch_supplier_party REFERENCES dbo.party (party_id),
    input_weight_bracket_id         VARCHAR(20) NULL,
    input_min_weight_g              INT NULL,
    input_max_weight_g              INT NULL,
    input_representative_weight_g   INT NULL,
    supplier_price_valid_until      DATE NULL,
    supplier_replacement_window_hours INT NULL,
    supplier_credit_days            INT NULL,
    supplier_terms_version          INT NOT NULL CONSTRAINT df_batch_supplier_terms_version DEFAULT (0),
    supplier_agreement_doc_id       BIGINT NULL CONSTRAINT fk_batch_supplier_agreement_doc REFERENCES dbo.supply_record (supply_record_id),
    supplier_agreement_status       VARCHAR(30) NULL,
    supplier_agreement_note         NVARCHAR(300) NULL,
    supplier_agreed_at              DATETIMEOFFSET(3) NULL,
    supplier_agreed_by              BIGINT NULL CONSTRAINT fk_batch_supplier_agreed_by REFERENCES dbo.app_user (user_id),
    supplier_agreement_verified_at  DATETIMEOFFSET(3) NULL,
    supplier_agreement_verified_by  BIGINT NULL CONSTRAINT fk_batch_supplier_agreement_verified_by REFERENCES dbo.app_user (user_id);
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_sourcing_terms_version
    CHECK (sourcing_terms_version IN (1, 2));
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_input_weight_bracket
    CHECK (
        (input_min_weight_g IS NULL AND input_max_weight_g IS NULL AND input_representative_weight_g IS NULL)
        OR (input_min_weight_g > 0 AND input_max_weight_g >= input_min_weight_g AND input_representative_weight_g BETWEEN input_min_weight_g AND input_max_weight_g)
    );
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_supplier_replacement_window
    CHECK (supplier_replacement_window_hours IS NULL OR (supplier_replacement_window_hours >= 1 AND supplier_replacement_window_hours <= 168));
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_supplier_credit_days
    CHECK (supplier_credit_days IS NULL OR (supplier_credit_days >= 1 AND supplier_credit_days <= 365));
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_supplier_agreement_status
    CHECK (supplier_agreement_status IS NULL OR supplier_agreement_status IN ('Draft', 'Submitted', 'Verified', 'ReconfirmationRequired'));
GO

-- 3. Bản chụp điều khoản nguồn theo phiên bản chi phí (truy vết chính xác khi gửi / khoá duyệt).
ALTER TABLE dbo.cost_record ADD
    sourcing_terms_version_no       INT NULL,
    input_weight_bracket_id         VARCHAR(20) NULL,
    input_min_weight_g              INT NULL,
    input_max_weight_g              INT NULL,
    input_representative_weight_g   INT NULL,
    supplier_party_id               BIGINT NULL CONSTRAINT fk_cost_record_supplier_party REFERENCES dbo.party (party_id),
    supplier_price_per_kg           DECIMAL(18, 0) NULL,
    supplier_replacement_window_hours INT NULL,
    supplier_credit_days            INT NULL,
    supplier_price_valid_until      DATE NULL,
    supplier_agreement_doc_id       BIGINT NULL CONSTRAINT fk_cost_record_supplier_agreement_doc REFERENCES dbo.supply_record (supply_record_id);
GO

-- 4. Cho phép lưu chứng từ thoả thuận vựa trước khi có đơn mua và thêm theo dõi V2 trên dbo.supply_record.
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_supplier_doc_required;
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supplier_doc_kind;
GO

ALTER TABLE dbo.supply_record ADD
    sourcing_terms_version          TINYINT NOT NULL CONSTRAINT df_supply_record_sourcing_terms_version DEFAULT (1),
    terms_version_no                INT NULL,
    replacement_window_hours        INT NULL,
    shortage_started_at             DATETIMEOFFSET(3) NULL,
    replacement_due_at              DATETIMEOFFSET(3) NULL,
    shortage_incident_status        VARCHAR(30) NULL,
    shortage_incident_note          NVARCHAR(500) NULL,
    shortage_incident_resolved_by   BIGINT NULL CONSTRAINT fk_supply_record_shortage_resolved_by REFERENCES dbo.app_user (user_id),
    shortage_incident_resolved_at   DATETIMEOFFSET(3) NULL,
    confirm_idempotency_key         VARCHAR(80) NULL,
    is_replacement_delivery         BIT NOT NULL CONSTRAINT df_supply_record_is_replacement_delivery DEFAULT (0),
    verified_delivered_at           DATETIMEOFFSET(3) NULL,
    delivery_timeliness             VARCHAR(25) NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supplier_doc_kind CHECK (
    record_type <> 'SupplierDocument'
    OR doc_kind IN ('HandoverReceipt', 'PaymentProof', 'AdjustmentProof', 'SupplierConfirmation', 'PriceQuote', 'SupplierAgreement')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_supplier_doc_required CHECK (
    record_type <> 'SupplierDocument' OR (
        (doc_kind = 'SupplierAgreement' OR parent_supply_record_id IS NOT NULL)
        AND batch_id IS NOT NULL AND doc_kind IS NOT NULL AND file_uri IS NOT NULL AND content_type IS NOT NULL
        AND file_size_bytes IS NOT NULL AND file_size_bytes > 0 AND sha256 IS NOT NULL AND uploaded_by IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_sourcing_terms_version
    CHECK (sourcing_terms_version IN (1, 2));
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_replacement_window
    CHECK (record_type <> 'ProcurementOrder' OR replacement_window_hours IS NULL OR (replacement_window_hours >= 1 AND replacement_window_hours <= 168));
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_shortage_status
    CHECK (record_type <> 'ProcurementOrder' OR shortage_incident_status IS NULL OR shortage_incident_status IN ('None', 'WithinWindow', 'Overdue', 'AdminLateApproved', 'InfeasibleEscalated', 'Resolved'));
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_goods_receipt_delivery_timeliness
    CHECK (record_type <> 'GoodsReceipt' OR delivery_timeliness IS NULL OR delivery_timeliness IN ('OnTime', 'Late', 'AdminLateApproved'));
GO

-- Khoá cứng duy nhất 1 đơn mua nguồn cho mỗi lô V2 (không loại trừ Cancelled để chặn huỷ rồi tạo vựa khác).
CREATE UNIQUE INDEX ux_supply_record_single_po_v2
    ON dbo.supply_record (batch_id)
    WHERE record_type = 'ProcurementOrder' AND sourcing_terms_version = 2;

CREATE UNIQUE INDEX ux_supply_record_po_confirm_idem
    ON dbo.supply_record (batch_id, confirm_idempotency_key)
    WHERE record_type = 'ProcurementOrder' AND confirm_idempotency_key IS NOT NULL;
GO
