-- V099: WF-02 / WF-04 — quy tắc bán hàng dùng chung, phản hồi thiếu size 24 giờ (3A),
-- thanh lý sớm xuyên suốt (Lỗi 4), phạm vi quyết định bán dư có cấu trúc & đối soát hóa đơn ngoài sàn (Lỗi 5–6),
-- hạn đóng bán 14 ngày & hạn nhận tối đa 48 giờ cho đơn sỉ (Lỗi 7).

-- 1. Tham số nền tảng mới
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SurplusAdminReviewHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SurplusAdminReviewHours', 24, '2026-01-01T00:00:00+07:00', N'Hạn Admin xử lý hồ sơ phần dư khi biểu quyết bị bác hoặc không có phiếu (giờ)');
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'ShortageReplyHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('ShortageReplyHours', 24, '2026-01-01T00:00:00+07:00', N'Hạn nhà đầu tư bao tiêu phản hồi thiếu size sau QC (giờ)');
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'WholesaleMaxReceiveHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('WholesaleMaxReceiveHours', 48, '2026-01-01T00:00:00+07:00', N'Hạn nhận hàng tối đa kể từ lúc tạo đơn sỉ gốc (giờ)');
GO

-- 2. Mở rộng dbo.batch cho thanh lý sớm và hồ sơ Admin xử lý phần dư
IF COL_LENGTH('dbo.batch', 'liquidation_previous_status') IS NULL
    ALTER TABLE dbo.batch ADD liquidation_previous_status VARCHAR(30) NULL;
IF COL_LENGTH('dbo.batch', 'liquidation_decision_id') IS NULL
    ALTER TABLE dbo.batch ADD liquidation_decision_id BIGINT NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_case_status') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_case_status VARCHAR(30) NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_case_at') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_case_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_due_at') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_due_at DATETIMEOFFSET(3) NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_owner_id') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_owner_id BIGINT NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_note') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_note NVARCHAR(500) NULL;
IF COL_LENGTH('dbo.batch', 'surplus_admin_decision_id') IS NULL
    ALTER TABLE dbo.batch ADD surplus_admin_decision_id BIGINT NULL;
GO

-- 3. Mở rộng dbo.batch_record cho phạm vi có cấu trúc của CollectiveDecision
IF COL_LENGTH('dbo.batch_record', 'scope_version') IS NULL
    ALTER TABLE dbo.batch_record ADD scope_version INT NULL;
IF COL_LENGTH('dbo.batch_record', 'scope_summary_json') IS NULL
    ALTER TABLE dbo.batch_record ADD scope_summary_json NVARCHAR(MAX) NULL;
IF COL_LENGTH('dbo.batch_record', 'scope_locked_at') IS NULL
    ALTER TABLE dbo.batch_record ADD scope_locked_at DATETIMEOFFSET(3) NULL;
GO

-- 4. Mở rộng dbo.sales_order cho hóa đơn ngoài sàn gắn quyết định, chứng từ và đối soát
IF COL_LENGTH('dbo.sales_order', 'decision_id') IS NULL
    ALTER TABLE dbo.sales_order ADD decision_id BIGINT NULL;
IF COL_LENGTH('dbo.sales_order', 'delivery_evidence_id') IS NULL
    ALTER TABLE dbo.sales_order ADD delivery_evidence_id BIGINT NULL;
IF COL_LENGTH('dbo.sales_order', 'weighing_evidence_id') IS NULL
    ALTER TABLE dbo.sales_order ADD weighing_evidence_id BIGINT NULL;
IF COL_LENGTH('dbo.sales_order', 'price_variance_note') IS NULL
    ALTER TABLE dbo.sales_order ADD price_variance_note NVARCHAR(300) NULL;
IF COL_LENGTH('dbo.sales_order', 'reconciliation_status') IS NULL
    ALTER TABLE dbo.sales_order ADD reconciliation_status VARCHAR(30) NULL;
IF COL_LENGTH('dbo.sales_order', 'delivered_recorded_at') IS NULL
    ALTER TABLE dbo.sales_order ADD delivered_recorded_at DATETIMEOFFSET(3) NULL;
GO

-- 5. Bảng phạm vi cua theo quyết định (EarlyLiquidation / SurplusSale)
IF OBJECT_ID('dbo.decision_crab_scope', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.decision_crab_scope (
        scope_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_decision_crab_scope PRIMARY KEY,
        decision_id BIGINT NOT NULL,
        batch_id BIGINT NOT NULL,
        crab_unit_id BIGINT NOT NULL,
        scope_status VARCHAR(25) NOT NULL CONSTRAINT df_decision_crab_scope_status DEFAULT 'Eligible',
        locked_at DATETIMEOFFSET(3) NOT NULL,
        updated_at DATETIMEOFFSET(3) NOT NULL,
        CONSTRAINT ck_decision_crab_scope_status CHECK (scope_status IN ('Eligible', 'Reserved', 'Sold', 'Excluded', 'Released')),
        CONSTRAINT uq_decision_crab_scope UNIQUE (decision_id, crab_unit_id)
    );
    CREATE INDEX ix_decision_crab_scope_batch_crab ON dbo.decision_crab_scope (batch_id, crab_unit_id);
END
GO

-- 6. Bảng phản hồi thiếu size 24 giờ cho bao tiêu (Việc 3A)
IF OBJECT_ID('dbo.shortage_response', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.shortage_response (
        shortage_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_shortage_response PRIMARY KEY,
        batch_id BIGINT NOT NULL,
        order_id BIGINT NOT NULL,
        tranche_id BIGINT NOT NULL,
        line_id BIGINT NOT NULL,
        version INT NOT NULL CONSTRAINT df_shortage_response_version DEFAULT 1,
        ordered_crabs INT NOT NULL,
        allocated_crabs INT NOT NULL,
        missing_crabs INT NOT NULL,
        estimated_refund_accept DECIMAL(18,0) NOT NULL,
        estimated_refund_cancel DECIMAL(18,0) NOT NULL,
        status VARCHAR(25) NOT NULL,
        issued_at DATETIMEOFFSET(3) NOT NULL,
        expires_at DATETIMEOFFSET(3) NOT NULL,
        responded_at DATETIMEOFFSET(3) NULL,
        responded_by BIGINT NULL,
        note NVARCHAR(300) NULL,
        refund_amount DECIMAL(18,0) NOT NULL CONSTRAINT df_shortage_response_refund DEFAULT 0,
        refund_instruction_id BIGINT NULL,
        idempotency_key VARCHAR(120) NULL,
        CONSTRAINT ck_shortage_response_status CHECK (status IN ('Pending', 'AcceptedPartial', 'CancelledByBuyer', 'Expired', 'AutoCancelledZero'))
    );
    CREATE UNIQUE INDEX ux_shortage_response_pending ON dbo.shortage_response (tranche_id, line_id) WHERE status = 'Pending';
    CREATE INDEX ix_shortage_response_order ON dbo.shortage_response (order_id, status);
    CREATE INDEX ix_shortage_response_batch ON dbo.shortage_response (batch_id, status);
END
GO

-- 7. Chặn mở lại biểu quyết SurplusSale sau khi đã có kết quả (Passed/Rejected) trên cùng một lô
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'ux_decision_surplus_final' AND object_id = OBJECT_ID('dbo.batch_record'))
BEGIN
    CREATE UNIQUE INDEX ux_decision_surplus_final
        ON dbo.batch_record (batch_id, decision_kind)
        WHERE record_type = 'CollectiveDecision' AND decision_kind = 'SurplusSale' AND status IN ('Open', 'Passed', 'Rejected');
END
GO
