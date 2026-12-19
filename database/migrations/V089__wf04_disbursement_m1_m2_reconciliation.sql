-- V089: Sửa giải ngân M1/M2 và đối soát tiền mua cua WF-04 (1A, 2A, 3A, 4B):
-- 1) Theo dõi yêu cầu giải trình mốc chi, phản hồi mới, ảnh bổ sung và leo thang quá hạn 72 giờ.
-- 2) Cho phép huỷ lệnh chi Disbursement ở trạng thái Created khi lô thanh lý/dừng trước khi gửi.
-- 3) Liên kết giao dịch tiền vào (ProviderTransaction Direction='In') với khoản thu hồi tiết kiệm tiền mua cua của quyết toán.
-- 4) Lưu dữ liệu đối soát tiết kiệm mua cua (B, N, K, X, C gốc, thu hồi, cấn trừ, đã trả, còn thiếu, trạng thái đối soát) trên quyết toán.
-- 5) Lưu ảnh chụp số hộp đã kiểm / số hộp dự kiến có cua tại thời điểm QC thăm trại.
-- 6) Liên kết trực tiếp Evidence -> DeviceImage và Evidence -> mốc chi M1 đã phát hành.
-- 7) Lưu quyết định xử lý cảnh báo nghiêm trọng (Continue / Stop) trên Alert.

ALTER TABLE dbo.payment_record ADD
    explanation_requested_at         DATETIMEOFFSET(3) NULL,
    explanation_submitted_at         DATETIMEOFFSET(3) NULL,
    explanation_note                 NVARCHAR(1000) NULL,
    explanation_evidence_id          BIGINT NULL CONSTRAINT fk_tranche_explanation_evidence REFERENCES dbo.evidence_record (evidence_record_id),
    explanation_expired_escalated_at DATETIMEOFFSET(3) NULL,
    cancelled_at                     DATETIMEOFFSET(3) NULL,
    cancel_reason                    NVARCHAR(300) NULL,
    reconciliation_purpose           VARCHAR(30) NULL,
    reconciliation_settlement_id     BIGINT NULL CONSTRAINT fk_txn_reconciliation_settlement REFERENCES dbo.settlement_record (settlement_record_id);
GO

ALTER TABLE dbo.payment_record DROP CONSTRAINT ck_payment_instruction_status;
GO
ALTER TABLE dbo.payment_record ADD CONSTRAINT ck_payment_instruction_status CHECK (
    record_type <> 'Instruction' OR status IN ('Created', 'Sent', 'Succeeded', 'Failed', 'Disputed', 'Cancelled')
);
GO

ALTER TABLE dbo.payment_record ADD CONSTRAINT ck_txn_reconciliation_purpose CHECK (
    record_type <> 'Transaction' OR reconciliation_purpose IS NULL OR reconciliation_purpose IN ('SeedSavingsRecovery')
);
GO

CREATE INDEX ix_txn_reconciliation_settlement
    ON dbo.payment_record (reconciliation_settlement_id)
    WHERE record_type = 'Transaction' AND reconciliation_settlement_id IS NOT NULL;
GO

ALTER TABLE dbo.settlement_record ADD
    seed_budget_vnd               DECIMAL(18,0) NULL,
    actual_seed_obligation_vnd    DECIMAL(18,0) NULL,
    seed_savings_vnd              DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_savings DEFAULT (0),
    seed_overage_vnd              DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_overage DEFAULT (0),
    base_standard_cost_deductible DECIMAL(18,0) NULL,
    seed_recovery_required_vnd    DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_rec_req DEFAULT (0),
    seed_recovery_offset_vnd      DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_rec_off DEFAULT (0),
    seed_recovery_paid_vnd        DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_rec_paid DEFAULT (0),
    seed_recovery_outstanding_vnd DECIMAL(18,0) NOT NULL CONSTRAINT df_settlement_seed_rec_out DEFAULT (0),
    reconciliation_status         VARCHAR(30) NULL;
GO

ALTER TABLE dbo.settlement_record ADD CONSTRAINT ck_settlement_reconciliation_status CHECK (
    record_type <> 'Settlement' OR reconciliation_status IS NULL OR reconciliation_status IN (
        'NotRequired', 'PendingData', 'AwaitingRecovery', 'Reconciled'
    )
);
GO

ALTER TABLE dbo.settlement_record ADD CONSTRAINT ck_settlement_seed_recovery_nonneg CHECK (
    record_type <> 'Settlement' OR (
        seed_savings_vnd >= 0 AND seed_overage_vnd >= 0 AND
        seed_recovery_required_vnd >= 0 AND seed_recovery_offset_vnd >= 0 AND
        seed_recovery_paid_vnd >= 0 AND seed_recovery_outstanding_vnd >= 0
    )
);
GO

ALTER TABLE dbo.qc_record ADD
    checked_boxes_count           INT NULL,
    expected_occupied_boxes_count INT NULL;
GO

ALTER TABLE dbo.evidence_record ADD
    source_device_image_id  BIGINT NULL CONSTRAINT fk_evidence_source_device_image REFERENCES dbo.device_record (device_record_id),
    released_for_tranche_id BIGINT NULL CONSTRAINT fk_evidence_released_tranche REFERENCES dbo.payment_record (payment_record_id);
GO

CREATE INDEX ix_evidence_source_device_image
    ON dbo.evidence_record (source_device_image_id)
    WHERE record_type = 'Evidence' AND source_device_image_id IS NOT NULL;
GO

CREATE INDEX ix_evidence_released_for_tranche
    ON dbo.evidence_record (released_for_tranche_id)
    WHERE record_type = 'Evidence' AND released_for_tranche_id IS NOT NULL;
GO

ALTER TABLE dbo.care_record ADD
    resolution_decision VARCHAR(30) NULL;
GO

ALTER TABLE dbo.care_record ADD CONSTRAINT ck_alert_resolution_decision CHECK (
    record_type <> 'Alert' OR resolution_decision IS NULL OR resolution_decision IN ('Continue', 'Stop')
);
GO
