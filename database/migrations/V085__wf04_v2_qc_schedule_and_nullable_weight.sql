-- V085: WF-04 V2 — Phân công QC kèm lịch trước khi giao cua, nhận cua 3 trường (bỏ bắt buộc tổng kg & mã biên nhận vựa),
-- chống lặp phiếu nhận (Idempotency-Key), và bằng chứng cân ngoài.

-- 1. Đồng bộ sourcing_terms_version trên SupplyLot V2 hiện có và cho phép declared_weight_kg NULL ở V2.
UPDATE sl
SET sl.sourcing_terms_version = po.sourcing_terms_version
FROM dbo.supply_record sl
JOIN dbo.supply_record po ON po.record_type = 'ProcurementOrder' AND po.supply_record_id = sl.procurement_order_id
WHERE sl.record_type = 'SupplyLot' AND po.sourcing_terms_version = 2 AND sl.sourcing_terms_version <> 2;
GO

ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_supplylot_required;
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_lot_declared;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_supplylot_required CHECK (
    record_type <> 'SupplyLot' OR (
        lot_code IS NOT NULL AND procurement_order_id IS NOT NULL AND batch_id IS NOT NULL
        AND origin_region IS NOT NULL AND harvested_on IS NOT NULL AND declared_species IS NOT NULL
        AND declared_count IS NOT NULL
        AND (sourcing_terms_version = 2 OR declared_weight_kg IS NOT NULL)
        AND trace_status IS NOT NULL AND created_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_lot_declared CHECK (
    record_type <> 'SupplyLot' OR (declared_count > 0 AND (declared_weight_kg IS NULL OR declared_weight_kg > 0))
);
GO

-- 2. Mở rộng dbo.supply_record cho lịch QC trên đơn mua, sự cố lịch & idempotency phiếu nhận.
ALTER TABLE dbo.supply_record ADD
    scheduled_date               DATE NULL,
    scheduled_slot_code          VARCHAR(20) NULL,
    schedule_site_id             BIGINT NULL CONSTRAINT fk_supply_record_schedule_site REFERENCES dbo.party_record (party_record_id),
    schedule_version             INT NOT NULL CONSTRAINT df_supply_record_schedule_version DEFAULT (0),
    schedule_status              VARCHAR(30) NULL,
    schedule_purpose             VARCHAR(20) NULL,
    schedule_incident_note       NVARCHAR(500) NULL,
    schedule_incident_at         DATETIMEOFFSET(3) NULL,
    schedule_incident_evidence_id BIGINT NULL CONSTRAINT fk_supply_record_schedule_incident_ev REFERENCES dbo.evidence_record (evidence_record_id),
    receipt_idempotency_key      VARCHAR(80) NULL,
    source_schedule_assignment_id BIGINT NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_scheduled_slot_code CHECK (
    scheduled_slot_code IS NULL OR scheduled_slot_code IN ('S06_08', 'S08_10', 'S10_12', 'S14_16', 'S16_18')
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_schedule_status CHECK (
    record_type <> 'ProcurementOrder' OR schedule_status IS NULL OR schedule_status IN (
        'PendingQcResponse', 'Confirmed', 'WaitingForQc', 'IncidentReported', 'Completed', 'NotRequired'
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_schedule_purpose CHECK (
    record_type <> 'ProcurementOrder' OR schedule_purpose IS NULL OR schedule_purpose IN ('Initial', 'Replacement')
);
GO

CREATE UNIQUE INDEX ux_supply_record_gr_idem
    ON dbo.supply_record (batch_id, receipt_idempotency_key)
    WHERE record_type = 'GoodsReceipt' AND receipt_idempotency_key IS NOT NULL;
GO

-- 3. Mở rộng dbo.qc_record cho lịch hẹn kiểm đầu vào, phản hồi QC, khoá trùng khung giờ & lý do cân ngoài.
ALTER TABLE dbo.qc_record ADD
    scheduled_date               DATE NULL,
    scheduled_slot_code          VARCHAR(20) NULL,
    schedule_site_id             BIGINT NULL CONSTRAINT fk_qc_record_schedule_site REFERENCES dbo.party_record (party_record_id),
    schedule_version             INT NULL,
    schedule_purpose             VARCHAR(20) NULL,
    response_status              VARCHAR(20) NULL,
    responded_at                 DATETIMEOFFSET(3) NULL,
    responded_by                 BIGINT NULL CONSTRAINT fk_qc_record_responded_by REFERENCES dbo.app_user (user_id),
    change_reason                NVARCHAR(500) NULL,
    linked_po_id                 BIGINT NULL CONSTRAINT fk_qc_record_linked_po REFERENCES dbo.supply_record (supply_record_id),
    linked_receipt_id            BIGINT NULL CONSTRAINT fk_qc_record_linked_receipt REFERENCES dbo.supply_record (supply_record_id),
    external_scale_reason        NVARCHAR(300) NULL;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_record_scheduled_slot_code CHECK (
    scheduled_slot_code IS NULL OR scheduled_slot_code IN ('S06_08', 'S08_10', 'S10_12', 'S14_16', 'S16_18')
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_response_status CHECK (
    record_type <> 'Assignment' OR response_status IS NULL OR response_status IN ('Pending', 'Accepted', 'Declined')
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_schedule_purpose CHECK (
    record_type <> 'Assignment' OR schedule_purpose IS NULL OR schedule_purpose IN ('Initial', 'Replacement')
);
GO

-- Chống trùng khung giờ kiểm ở tầng CSDL cho cùng 1 QC (kể cả hai trại xác nhận đồng thời).
CREATE UNIQUE INDEX ux_qc_assignment_slot_lock
    ON dbo.qc_record (qc_user_id, scheduled_date, scheduled_slot_code)
    WHERE record_type = 'Assignment'
      AND status = 'Assigned'
      AND scheduled_date IS NOT NULL
      AND scheduled_slot_code IS NOT NULL;
GO
