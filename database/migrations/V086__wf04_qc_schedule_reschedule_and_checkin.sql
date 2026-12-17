-- V086: WF-04 V2 — Đề nghị đổi lịch có QC xác nhận (giữ lịch cũ khi đổi thất bại), giới hạn 1 lượt đổi/giao dịch,
-- chống gửi trùng Idempotency-Key, QC xác nhận có mặt tại trại (check-in), và hạn giao bù mới khi Admin duyệt giao muộn.

ALTER TABLE dbo.supply_record ADD
    pending_schedule_date            DATE NULL,
    pending_schedule_slot_code       VARCHAR(20) NULL,
    pending_schedule_site_id         BIGINT NULL CONSTRAINT fk_supply_record_pending_sched_site REFERENCES dbo.party_record (party_record_id),
    pending_schedule_qc_user_id      BIGINT NULL CONSTRAINT fk_supply_record_pending_sched_qc REFERENCES dbo.app_user (user_id),
    pending_schedule_reason_code     VARCHAR(40) NULL,
    pending_schedule_reason          NVARCHAR(300) NULL,
    pending_schedule_requested_at    DATETIMEOFFSET(3) NULL,
    pending_schedule_expires_at      DATETIMEOFFSET(3) NULL,
    pending_schedule_status          VARCHAR(30) NULL,
    pending_schedule_idempotency_key VARCHAR(80) NULL,
    schedule_idempotency_key         VARCHAR(80) NULL,
    operator_reschedule_count        INT NOT NULL CONSTRAINT df_supply_record_op_reschedule_count DEFAULT (0),
    schedule_arrived_at              DATETIMEOFFSET(3) NULL,
    schedule_arrived_by              BIGINT NULL CONSTRAINT fk_supply_record_schedule_arrived_by REFERENCES dbo.app_user (user_id),
    late_delivery_due_at             DATETIMEOFFSET(3) NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_pending_slot_code CHECK (
    pending_schedule_slot_code IS NULL OR pending_schedule_slot_code IN ('S06_08', 'S08_10', 'S10_12', 'S14_16', 'S16_18')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_po_pending_schedule_reason_code CHECK (
    record_type <> 'ProcurementOrder' OR pending_schedule_reason_code IS NULL OR pending_schedule_reason_code IN (
        'SupplierRescheduled', 'TransportDelayed', 'FarmNotReady', 'Other'
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_po_pending_schedule_status CHECK (
    record_type <> 'ProcurementOrder' OR pending_schedule_status IS NULL OR pending_schedule_status IN (
        'PendingQcResponse', 'Accepted', 'Declined', 'Expired', 'Cancelled'
    )
);
GO
