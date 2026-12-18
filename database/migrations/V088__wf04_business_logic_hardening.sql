-- V088: Vá nghiệp vụ WF-04 (BL-01..BL-12):
-- 1) LeaveReason 'Returned' cho hộp xếp tạm từ xa bị QC từ chối (BL-03).
-- 2) Phân biệt mục đích và kết quả biên bản thăm trại (BL-02, BL-06).
-- 3) Trạng thái có cấu trúc khi phiếu từ xa bị gắn cờ, khóa danh sách gửi, xác nhận giao thiếu,
--    phục hồi PO quá hạn ngày giao dự kiến lần đầu và mở lại PO InfeasibleEscalated (BL-06..BL-11).
-- 4) Liên kết ảnh chụp lại / phiếu nhận / lượt xếp hộp và trạng thái Cancelled cho CaptureRequest (BL-04..BL-06).
-- 5) Cho phép CostActual = 0 khi công nợ được giảm trừ 100% (BL-12).

ALTER TABLE dbo.inventory_record DROP CONSTRAINT ck_box_assignment_leave;
GO
ALTER TABLE dbo.inventory_record ADD CONSTRAINT ck_box_assignment_leave CHECK (
    record_type <> 'BoxAssignment' OR leave_reason IS NULL OR leave_reason IN (
        'Moved', 'Died', 'Harvested', 'Destroyed', 'Returned'
    )
);
GO

ALTER TABLE dbo.cost_record DROP CONSTRAINT ck_cost_actual_amount;
GO
ALTER TABLE dbo.cost_record ADD CONSTRAINT ck_cost_actual_amount CHECK (
    record_type <> 'Actual' OR amount >= 0
);
GO

ALTER TABLE dbo.qc_record ADD
    visit_purpose         VARCHAR(30) NULL,
    visit_outcome         VARCHAR(30) NULL,
    site_visit_receipt_id BIGINT NULL CONSTRAINT fk_qc_record_site_visit_receipt REFERENCES dbo.supply_record (supply_record_id);
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_site_visit_report_purpose CHECK (
    record_type <> 'SiteVisitReport' OR visit_purpose IS NULL OR visit_purpose IN (
        'MidCycle', 'RemoteVerify', 'Dispute', 'General'
    )
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_site_visit_report_outcome CHECK (
    record_type <> 'SiteVisitReport' OR visit_outcome IS NULL OR visit_outcome IN (
        'Normal', 'Anomaly'
    )
);
ALTER TABLE dbo.qc_record DROP CONSTRAINT ck_qc_assignment_schedule_purpose;
GO
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_schedule_purpose CHECK (
    record_type <> 'Assignment' OR schedule_purpose IS NULL OR schedule_purpose IN (
        'Initial', 'Replacement', 'MidCycle', 'RemoteVerify'
    )
);
GO

ALTER TABLE dbo.supply_record ADD
    remote_flag_reason                   VARCHAR(30) NULL,
    remote_flag_at                       DATETIMEOFFSET(3) NULL,
    remote_flag_crab_ids                 NVARCHAR(400) NULL,
    remote_flag_site_visit_assignment_id BIGINT NULL CONSTRAINT fk_supply_record_remote_sv REFERENCES dbo.qc_record (qc_record_id),
    remote_submission_version            INT NOT NULL CONSTRAINT df_supply_record_remote_sub_ver DEFAULT (0),
    remote_list_locked_at                DATETIMEOFFSET(3) NULL,
    short_delivery_confirmed_count       INT NULL,
    short_delivery_reason                NVARCHAR(300) NULL,
    original_expected_delivery_date      DATE NULL,
    expected_delivery_updated_at         DATETIMEOFFSET(3) NULL,
    expected_delivery_updated_by         BIGINT NULL CONSTRAINT fk_supply_record_exp_deliv_by REFERENCES dbo.app_user (user_id),
    expected_delivery_change_reason      NVARCHAR(300) NULL,
    infeasible_reopened_at               DATETIMEOFFSET(3) NULL,
    infeasible_reopened_by               BIGINT NULL CONSTRAINT fk_supply_record_infeas_by REFERENCES dbo.app_user (user_id),
    infeasible_reopen_reason             NVARCHAR(300) NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_goods_receipt_remote_flag_reason CHECK (
    record_type <> 'GoodsReceipt' OR remote_flag_reason IS NULL OR remote_flag_reason IN (
        'RetakeRequired', 'OnSiteRequired'
    )
);
GO

ALTER TABLE dbo.evidence_record ADD
    parent_evidence_id BIGINT NULL CONSTRAINT fk_evidence_parent REFERENCES dbo.evidence_record (evidence_record_id),
    goods_receipt_id   BIGINT NULL CONSTRAINT fk_evidence_goods_receipt REFERENCES dbo.supply_record (supply_record_id),
    box_assignment_id  BIGINT NULL CONSTRAINT fk_evidence_box_assignment REFERENCES dbo.inventory_record (inventory_record_id);
GO

ALTER TABLE dbo.evidence_record DROP CONSTRAINT ck_capture_request_status;
GO
ALTER TABLE dbo.evidence_record ADD CONSTRAINT ck_capture_request_status CHECK (
    record_type <> 'CaptureRequest' OR status IN (
        'Open', 'Fulfilled', 'Expired', 'Cancelled'
    )
);
GO

CREATE INDEX ix_evidence_goods_receipt_id
    ON dbo.evidence_record (goods_receipt_id)
    WHERE record_type = 'Evidence' AND goods_receipt_id IS NOT NULL;
CREATE INDEX ix_evidence_box_assignment_id
    ON dbo.evidence_record (box_assignment_id)
    WHERE record_type = 'Evidence' AND box_assignment_id IS NOT NULL;
GO
