-- V074 — Kiểm đầu vào từ xa (Remote Intake) cho phiếu nhận hàng nhỏ lẻ / bổ sung / thả bù.
-- 1. Tham số chống lách bằng cách chia nhỏ phiếu (trần từng phiếu, tỷ lệ tối thiểu kiểm trực tiếp trước khi mở kiểm từ xa,
--    trần cộng dồn theo Lô, và hạn SLA QC duyệt từ xa).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'RemoteIntakeMaxPerReceipt')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('RemoteIntakeMaxPerReceipt', 10, '2026-01-01T00:00:00+07:00', N'Số con tối đa mỗi phiếu kiểm đầu vào từ xa');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'RemoteIntakeMinOnSitePct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('RemoteIntakeMinOnSitePct', 80, '2026-01-01T00:00:00+07:00', N'Tỷ lệ tối thiểu đã kiểm trực tiếp OnSite trước khi mở kiểm từ xa (%)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'RemoteIntakeMaxBatchPct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('RemoteIntakeMaxBatchPct', 10, '2026-01-01T00:00:00+07:00', N'Trần cộng dồn kiểm đầu vào từ xa của Lô (% số con cấp vốn)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'RemoteIntakeSlaHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('RemoteIntakeSlaHours', 24, '2026-01-01T00:00:00+07:00', N'Hạn QC duyệt phiếu kiểm đầu vào từ xa (giờ)');
GO

-- 2. Mở rộng dbo.supply_record cho GoodsReceipt (inspection_mode, remote_submitted_at, remote_review_due_at, remote_review_note).
ALTER TABLE dbo.supply_record ADD
    inspection_mode      VARCHAR(20) NULL,
    remote_submitted_at  DATETIMEOFFSET(3) NULL,
    remote_review_due_at DATETIMEOFFSET(3) NULL,
    remote_review_note   NVARCHAR(500) NULL;
GO

UPDATE dbo.supply_record
SET inspection_mode = 'OnSite'
WHERE record_type = 'GoodsReceipt' AND inspection_mode IS NULL;
GO

ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_goodsreceipt_required;
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_goods_receipt_status;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_goodsreceipt_required CHECK (
    record_type <> 'GoodsReceipt' OR (
        receipt_no IS NOT NULL AND supply_lot_id IS NOT NULL AND batch_id IS NOT NULL AND received_at IS NOT NULL
        AND received_by IS NOT NULL AND accepted_count IS NOT NULL AND rejected_count IS NOT NULL
        AND accepted_weight_g IS NOT NULL AND status IS NOT NULL AND created_at IS NOT NULL AND inspection_mode IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_goods_receipt_inspection_mode CHECK (
    record_type <> 'GoodsReceipt' OR inspection_mode IN ('OnSite', 'Remote')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_goods_receipt_status CHECK (
    record_type <> 'GoodsReceipt' OR status IN ('Inspecting', 'PendingVerification', 'Flagged', 'Completed', 'Cancelled')
);
GO

-- 3. Mở rộng trạng thái cua chờ duyệt từ xa (PendingVerification).
ALTER TABLE dbo.crab_unit DROP CONSTRAINT ck_crab_unit_inventory;
GO

ALTER TABLE dbo.crab_unit ADD CONSTRAINT ck_crab_unit_inventory CHECK (
    inventory_status IN ('PendingVerification', 'Received', 'Holding', 'Graded', 'Allocated', 'Shipped', 'Delivered', 'Sold', 'Dead', 'Destroyed', 'Returned')
);
GO

-- 4. Gắn bằng chứng ảnh chụp trong app cho từng con kiểm đầu vào từ xa trên dbo.qc_record.
ALTER TABLE dbo.qc_record ADD intake_evidence_id BIGINT NULL;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT fk_qc_inspection_intake_evidence
    FOREIGN KEY (intake_evidence_id) REFERENCES dbo.evidence_record (evidence_record_id);
GO
