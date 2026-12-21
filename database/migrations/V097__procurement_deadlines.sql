-- V097: WF-02 (chốt vốn -> nhận cua lần đầu) cho lô P một nhà cung cấp V2.
-- Bổ sung snapshot chính sách đóng băng trên lô, các mốc H/D7/D10 và bằng chứng giao lần đầu trên đơn mua,
-- lịch sử điều khoản PO bất biến, hạn chế tạo lô theo từng sự cố, khoá chống trùng idempotency và nghĩa vụ hoàn tiền.

-- 1. Tham số cấu hình mặc định (chạy lại an toàn).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementScheduleHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementScheduleHours', 48, '2026-01-01T00:00:00+07:00', N'Thời hạn tối đa người nuôi chọn lịch giao cua lần đầu sau chốt vốn (giờ)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementDeliveryDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementDeliveryDays', 7, '2026-01-01T00:00:00+07:00', N'Thời hạn giao cua lần đầu tính từ lúc chốt vốn (ngày thực = 24 giờ/ngày)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementExtensionDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementExtensionDays', 3, '2026-01-01T00:00:00+07:00', N'Thời gian gia hạn tối đa một lần cho giao cua lần đầu (ngày thực)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementAdminRemindHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementAdminRemindHours', 12, '2026-01-01T00:00:00+07:00', N'Mốc nhắc Admin phụ trách hồ sơ mua nguồn chưa xử lý (giờ)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementAdminReviewHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementAdminReviewHours', 24, '2026-01-01T00:00:00+07:00', N'Mốc quá SLA và chuyển cấp hồ sơ mua nguồn (giờ)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementAdminFallbackHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementAdminFallbackHours', 48, '2026-01-01T00:00:00+07:00', N'Mốc xét dự phòng sau hạn giao lần đầu khi chưa giao hàng (giờ)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementDryRunMode')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementDryRunMode', 0, '2026-01-01T00:00:00+07:00', N'Chế độ chỉ báo cáo của job mua nguồn (0 = Tắt, 1 = Chỉ ghi log không thay đổi dữ liệu)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ProcurementAutoReconcileEnabled')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ProcurementAutoReconcileEnabled', 0, '2026-01-01T00:00:00+07:00', N'Cho phép đưa hồ sơ sạch quá mốc dự phòng vào chờ đối soát tự động (0 = Tắt, 1 = Bật)');
GO

-- 2. Snapshot chính sách mua nguồn đóng băng trên dbo.batch.
ALTER TABLE dbo.batch ADD
    proc_policy_version INT NULL,
    proc_schedule_hours INT NULL,
    proc_delivery_days INT NULL,
    proc_extension_days INT NULL,
    proc_admin_remind_hours INT NULL,
    proc_admin_review_hours INT NULL,
    proc_admin_fallback_hours INT NULL,
    proc_auto_reconcile_allowed BIT NOT NULL CONSTRAINT df_batch_proc_auto_reconcile DEFAULT (0);
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_proc_policy_positive CHECK (
    (proc_schedule_hours IS NULL OR proc_schedule_hours >= 1)
    AND (proc_delivery_days IS NULL OR proc_delivery_days >= 1)
    AND (proc_extension_days IS NULL OR proc_extension_days >= 1)
    AND (proc_admin_remind_hours IS NULL OR proc_admin_remind_hours >= 1)
    AND (proc_admin_review_hours IS NULL OR proc_admin_review_hours >= 1)
    AND (proc_admin_fallback_hours IS NULL OR proc_admin_fallback_hours >= 1)
);
GO

-- 3. Theo dõi hạn H/D7/D10, bằng chứng giao lần đầu và hồ sơ mua nguồn trên dbo.supply_record.
ALTER TABLE dbo.supply_record ADD
    case_version INT NOT NULL CONSTRAINT df_supply_record_case_version DEFAULT (0),
    farm_restricted BIT NOT NULL CONSTRAINT df_supply_record_farm_restricted DEFAULT (0),
    schedule_due_at DATETIMEOFFSET(3) NULL,
    scheduling_overdue_at DATETIMEOFFSET(3) NULL,
    first_delivery_evidence_at DATETIMEOFFSET(3) NULL,
    first_delivery_evidence_source VARCHAR(40) NULL,
    first_delivery_receipt_no VARCHAR(30) NULL,
    original_initial_delivery_due_at DATETIMEOFFSET(3) NULL,
    initial_delivery_due_at DATETIMEOFFSET(3) NULL,
    extension_limit_at DATETIMEOFFSET(3) NULL,
    extension_approved_at DATETIMEOFFSET(3) NULL,
    extension_approved_by BIGINT NULL CONSTRAINT fk_supply_record_ext_approved_by REFERENCES dbo.app_user (user_id),
    supplier_changed_at DATETIMEOFFSET(3) NULL,
    supplier_changed_by BIGINT NULL CONSTRAINT fk_supply_record_sup_changed_by REFERENCES dbo.app_user (user_id),
    procurement_case_status VARCHAR(40) NULL,
    procurement_case_at DATETIMEOFFSET(3) NULL,
    procurement_review_due_at DATETIMEOFFSET(3) NULL,
    procurement_escalated_at DATETIMEOFFSET(3) NULL,
    procurement_case_owner_id BIGINT NULL CONSTRAINT fk_supply_record_case_owner REFERENCES dbo.app_user (user_id),
    procurement_blocked_reason NVARCHAR(500) NULL,
    procurement_request NVARCHAR(MAX) NULL,
    procurement_notice_stage INT NULL,
    reconciliation_version INT NOT NULL CONSTRAINT df_supply_record_recon_version DEFAULT (0),
    reconciliation_snapshot NVARCHAR(MAX) NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_case_status CHECK (
    record_type <> 'ProcurementOrder'
    OR procurement_case_status IS NULL
    OR procurement_case_status IN (
        'ScheduleAssistance', 'SchedulingOverdue', 'MissedDelivery', 'Requested',
        'DeliveryOverdue', 'VerifyArrival', 'Reconciliation', 'ManualReview', 'Closed'
    )
);
GO

CREATE INDEX ix_supply_record_initial_due
    ON dbo.supply_record (initial_delivery_due_at, batch_id)
    WHERE record_type = 'ProcurementOrder' AND initial_delivery_due_at IS NOT NULL;
CREATE INDEX ix_supply_record_proc_case
    ON dbo.supply_record (procurement_case_status, procurement_case_at)
    WHERE record_type = 'ProcurementOrder' AND procurement_case_status IS NOT NULL;
GO

-- 4. Lịch sử điều khoản PO bất biến (bản vựa gốc v1 và bản thay thế v2).
CREATE TABLE dbo.procurement_terms_history (
    history_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_procurement_terms_history PRIMARY KEY,
    po_id BIGINT NOT NULL CONSTRAINT fk_proc_terms_hist_po REFERENCES dbo.supply_record (supply_record_id),
    batch_id BIGINT NOT NULL CONSTRAINT fk_proc_terms_hist_batch REFERENCES dbo.batch (batch_id),
    terms_version_no INT NOT NULL,
    supplier_party_id BIGINT NOT NULL CONSTRAINT fk_proc_terms_hist_supplier REFERENCES dbo.party (party_id),
    unit_price DECIMAL(18,0) NOT NULL,
    credit_days INT NOT NULL,
    replacement_window_hours INT NOT NULL,
    min_weight_g INT NULL,
    max_weight_g INT NULL,
    price_valid_until DATE NULL,
    agreement_doc_id BIGINT NULL CONSTRAINT fk_proc_terms_hist_doc REFERENCES dbo.supply_record (supply_record_id),
    reason NVARCHAR(500) NULL,
    requested_by BIGINT NULL CONSTRAINT fk_proc_terms_hist_req_by REFERENCES dbo.app_user (user_id),
    approved_by BIGINT NULL CONSTRAINT fk_proc_terms_hist_app_by REFERENCES dbo.app_user (user_id),
    effective_at DATETIMEOFFSET(3) NOT NULL,
    is_active BIT NOT NULL CONSTRAINT df_proc_terms_hist_active DEFAULT (1),
    CONSTRAINT ux_procurement_terms_history_po_ver UNIQUE (po_id, terms_version_no),
    CONSTRAINT ck_proc_terms_hist_positive CHECK (unit_price > 0 AND credit_days >= 1 AND replacement_window_hours >= 1)
);
GO

CREATE UNIQUE INDEX ux_procurement_terms_history_active_po
    ON dbo.procurement_terms_history (po_id)
    WHERE is_active = 1;
GO

-- 5. Hạn chế tạo lô mới / kết luận trách nhiệm theo từng sự cố (hỗ trợ nhiều căn cứ độc lập và miễn trừ khách quan).
CREATE TABLE dbo.operator_creation_restriction (
    restriction_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_operator_creation_restriction PRIMARY KEY,
    operator_id BIGINT NOT NULL CONSTRAINT fk_op_restriction_operator REFERENCES dbo.operator (operator_id),
    batch_id BIGINT NOT NULL CONSTRAINT fk_op_restriction_batch REFERENCES dbo.batch (batch_id),
    po_id BIGINT NOT NULL CONSTRAINT fk_op_restriction_po REFERENCES dbo.supply_record (supply_record_id),
    status VARCHAR(20) NOT NULL,
    fault_category VARCHAR(40) NOT NULL,
    reason NVARCHAR(500) NOT NULL,
    evidence_id BIGINT NULL,
    decided_by BIGINT NOT NULL CONSTRAINT fk_op_restriction_decided_by REFERENCES dbo.app_user (user_id),
    decided_at DATETIMEOFFSET(3) NOT NULL,
    reviewed_by BIGINT NULL CONSTRAINT fk_op_restriction_reviewed_by REFERENCES dbo.app_user (user_id),
    reviewed_at DATETIMEOFFSET(3) NULL,
    review_note NVARCHAR(500) NULL,
    CONSTRAINT ck_op_restriction_status CHECK (status IN ('Active', 'Lifted', 'Exempt')),
    CONSTRAINT ck_op_restriction_fault CHECK (fault_category IN ('FarmFault', 'SupplierFault', 'QcUnavailable', 'SystemOrForceMajeure', 'Undetermined'))
);
GO

CREATE UNIQUE INDEX ux_operator_restriction_active_po
    ON dbo.operator_creation_restriction (po_id)
    WHERE status = 'Active';
CREATE INDEX ix_operator_restriction_operator_status
    ON dbo.operator_creation_restriction (operator_id, status);
GO

-- 6. Khoá chống trùng Idempotency-Key cho các thao tác hồ sơ mua nguồn.
CREATE TABLE dbo.procurement_idempotency (
    idempotency_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_procurement_idempotency PRIMARY KEY,
    scope VARCHAR(40) NOT NULL,
    target_key VARCHAR(60) NOT NULL,
    idempotency_key VARCHAR(80) NOT NULL,
    payload_hash VARCHAR(64) NOT NULL,
    response_json NVARCHAR(MAX) NOT NULL,
    created_at DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT ux_procurement_idempotency UNIQUE (scope, target_key, idempotency_key)
);
GO

-- 7. Khoá duy nhất nghĩa vụ hoàn tiền sau chốt vốn để tránh hoàn trùng khi chạy song song.
CREATE TABLE dbo.procurement_refund_obligation (
    obligation_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_procurement_refund_obligation PRIMARY KEY,
    batch_id BIGINT NOT NULL CONSTRAINT fk_proc_refund_obl_batch REFERENCES dbo.batch (batch_id),
    obligation_kind VARCHAR(30) NOT NULL,
    source_record_id BIGINT NOT NULL,
    instruction_id BIGINT NOT NULL CONSTRAINT fk_proc_refund_obl_inst REFERENCES dbo.payment_record (payment_record_id),
    amount DECIMAL(18,0) NOT NULL,
    reconciliation_version INT NOT NULL,
    created_at DATETIMEOFFSET(3) NOT NULL,
    CONSTRAINT ux_procurement_refund_obligation UNIQUE (batch_id, obligation_kind, source_record_id, reconciliation_version),
    CONSTRAINT ck_proc_refund_obl_kind CHECK (obligation_kind IN ('Contribution', 'PreOrderDeposit', 'OfftakeDeposit')),
    CONSTRAINT ck_proc_refund_obl_amount CHECK (amount > 0)
);
GO
