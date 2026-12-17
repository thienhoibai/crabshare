-- V087: WF-04 V2 — Tự động tạo PO chờ lịch khi chốt vốn, hạn phản hồi QC theo giờ làm việc,
-- tự phân lại tối đa 3 lượt, địa bàn tỉnh/thành QC kiểm thực địa và di trú an toàn dữ liệu cũ.

-- 1. Mở rộng dbo.supply_record cho PO AwaitingSchedule, người xác nhận lịch, nguyên nhân chờ & khoá lượt.
ALTER TABLE dbo.supply_record ADD
    creation_source                  VARCHAR(30) NULL,
    schedule_confirmed_by            BIGINT NULL CONSTRAINT fk_supply_record_sched_confirmed_by REFERENCES dbo.app_user (user_id),
    schedule_confirmed_at            DATETIMEOFFSET(3) NULL,
    schedule_waiting_reason          VARCHAR(50) NULL,
    schedule_waiting_detail          NVARCHAR(400) NULL,
    schedule_round_key               VARCHAR(40) NULL,
    schedule_idempotency_payload_hash VARCHAR(64) NULL;
GO

ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_procurement_order_status;
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_supply_record_procurementorder_required;
ALTER TABLE dbo.supply_record DROP CONSTRAINT ck_procurement_order_expected_delivery;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_status CHECK (
    record_type <> 'ProcurementOrder' OR status IN (
        'AwaitingSchedule', 'Ordered', 'PartiallyReceived', 'Received', 'Cancelled'
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_supply_record_procurementorder_required CHECK (
    record_type <> 'ProcurementOrder' OR (
        po_no IS NOT NULL AND batch_id IS NOT NULL AND supplier_party_id IS NOT NULL
        AND ordered_on IS NOT NULL AND agreed_spec IS NOT NULL AND quantity IS NOT NULL
        AND unit_price IS NOT NULL AND status IS NOT NULL
        AND (created_by IS NOT NULL OR (sourcing_terms_version = 2 AND creation_source IN ('FundingClose', 'MigrationBackfill')))
        AND created_at IS NOT NULL AND updated_at IS NOT NULL
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_expected_delivery CHECK (
    record_type <> 'ProcurementOrder'
    OR expected_delivery_date IS NULL
    OR creation_source IN ('FundingClose', 'MigrationBackfill')
    OR expected_delivery_date >= ordered_on
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_creation_source CHECK (
    record_type <> 'ProcurementOrder' OR creation_source IS NULL OR creation_source IN (
        'Manual', 'FundingClose', 'MigrationBackfill', 'LegacyConfirm'
    )
);
ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_waiting_reason CHECK (
    record_type <> 'ProcurementOrder' OR schedule_waiting_reason IS NULL OR schedule_waiting_reason IN (
        'NoEligibleQc', 'MaxAttemptsReached', 'UrgentWindow', 'InsufficientBusinessTime', 'MissingSiteProvince'
    )
);
GO

-- 2. Mở rộng dbo.qc_record cho đồng hồ hạn trả lời, nhắc giữa hạn, số lượt & trạng thái TimedOut.
ALTER TABLE dbo.qc_record ADD
    response_due_at     DATETIMEOFFSET(3) NULL,
    reminder_sent_at    DATETIMEOFFSET(3) NULL,
    attempt_no          INT NULL,
    schedule_round_key  VARCHAR(40) NULL,
    assignment_source   VARCHAR(30) NULL;
GO

ALTER TABLE dbo.qc_record DROP CONSTRAINT ck_qc_assignment_response_status;
GO

ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_response_status CHECK (
    record_type <> 'Assignment' OR response_status IS NULL OR response_status IN (
        'Pending', 'Accepted', 'Declined', 'TimedOut'
    )
);
ALTER TABLE dbo.qc_record ADD CONSTRAINT ck_qc_assignment_source CHECK (
    record_type <> 'Assignment' OR assignment_source IS NULL OR assignment_source IN (
        'AutoSchedule', 'AutoReassign', 'AdminManual', 'AdminUrgent', 'RescheduleProposal', 'RestoreAfterCancel'
    )
);
GO

CREATE INDEX ix_qc_assignment_response_due
    ON dbo.qc_record (response_due_at, reminder_sent_at)
    WHERE record_type = 'Assignment'
      AND status = 'Assigned'
      AND response_status = 'Pending'
      AND target_type = 'ProcurementOrder'
      AND response_due_at IS NOT NULL;
GO

-- 3. Địa bàn tỉnh/thành phụ trách kiểm thực địa của Nhân viên kiểm phẩm.
CREATE TABLE dbo.qc_inspector_region (
    qc_inspector_region_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_qc_inspector_region PRIMARY KEY,
    qc_user_id             BIGINT NOT NULL CONSTRAINT fk_qc_inspector_region_user REFERENCES dbo.app_user (user_id),
    province_code          VARCHAR(10) NOT NULL,
    province_name          NVARCHAR(100) NOT NULL,
    approval_status        VARCHAR(20) NOT NULL CONSTRAINT df_qc_region_status DEFAULT ('Pending'),
    submitted_at           DATETIMEOFFSET(3) NOT NULL CONSTRAINT df_qc_region_submitted_at DEFAULT (SYSDATETIMEOFFSET()),
    reviewed_at            DATETIMEOFFSET(3) NULL,
    reviewed_by            BIGINT NULL CONSTRAINT fk_qc_inspector_region_reviewer REFERENCES dbo.app_user (user_id),
    review_note            NVARCHAR(300) NULL,
    CONSTRAINT ck_qc_region_status CHECK (approval_status IN ('Pending', 'Approved', 'Rejected'))
);
GO

CREATE UNIQUE INDEX ux_qc_inspector_region_user_province
    ON dbo.qc_inspector_region (qc_user_id, province_code);
CREATE INDEX ix_qc_inspector_region_province_status
    ON dbo.qc_inspector_region (province_code, approval_status);
GO

-- 4. Tham số nền tảng cấu hình hạn trả lời QC, số lượt tối đa, giờ làm việc & công tắc lọc địa bàn.
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleResponseOver24hMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleResponseOver24hMinutes', 120, '2026-01-01T00:00:00+07:00', N'Thời gian QC trả lời lịch kiểm khi còn trên 24 giờ trước giờ hẹn (phút làm việc)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleResponse6To24hMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleResponse6To24hMinutes', 60, '2026-01-01T00:00:00+07:00', N'Thời gian QC trả lời lịch kiểm khi còn từ 6 đến đúng 24 giờ trước giờ hẹn (phút làm việc)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleResponse2To6hMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleResponse2To6hMinutes', 30, '2026-01-01T00:00:00+07:00', N'Thời gian QC trả lời lịch kiểm khi còn từ 2 đến dưới 6 giờ trước giờ hẹn (phút làm việc)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleAdminUrgentResponseMinutes')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleAdminUrgentResponseMinutes', 15, '2026-01-01T00:00:00+07:00', N'Hạn phản hồi khẩn khi Admin bố trí QC (< 2 giờ hoặc quá lượt tự động, phút thực)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleAutoAssignMaxAttempts')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleAutoAssignMaxAttempts', 3, '2026-01-01T00:00:00+07:00', N'Số lượt phân QC tự động tối đa mỗi đợt giao và khung giờ (gồm lần đầu)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleBusinessStartHourVn')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleBusinessStartHourVn', 6, '2026-01-01T00:00:00+07:00', N'Giờ bắt đầu tính đồng hồ phản hồi QC theo giờ Việt Nam (0–23)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcScheduleBusinessEndHourVn')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcScheduleBusinessEndHourVn', 18, '2026-01-01T00:00:00+07:00', N'Giờ kết thúc tính đồng hồ phản hồi QC theo giờ Việt Nam (1–24)');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'QcOnSiteRegionFilterEnabled')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('QcOnSiteRegionFilterEnabled', 0, '2026-01-01T00:00:00+07:00', N'Bật lọc QC kiểm thực địa theo tỉnh/thành (1 = Bật, 0 = Tắt)');
GO

-- 5. Chuyển đổi dữ liệu an toàn (DB01):
-- 5a. Lô P V2 đang Sourcing đã chốt vốn nhưng chưa có PO V2 -> tạo đúng 1 PO AwaitingSchedule (chỉ khi đủ dữ liệu khoá).
WITH LockedSeed AS (
    SELECT
        v.batch_id,
        v.supplier_price_per_kg,
        v.input_min_weight_g,
        v.input_max_weight_g,
        v.supplier_replacement_window_hours,
        v.supplier_credit_days,
        seed.unit_price AS seed_unit_price,
        ROW_NUMBER() OVER (PARTITION BY v.batch_id ORDER BY v.version_no DESC, v.cost_record_id DESC) AS rn
    FROM dbo.cost_record v
    LEFT JOIN dbo.cost_record seed
        ON seed.record_type = 'Item'
       AND seed.cost_version_id = v.cost_version_id
       AND seed.category = 'Seed'
    WHERE v.record_type = 'Version'
      AND v.status = 'Locked'
)
INSERT INTO dbo.supply_record (
    record_type, po_no, batch_id, supplier_party_id, ordered_on, agreed_spec, quantity, unit_price,
    expected_delivery_date, credit_days, payment_terms, planned_unit_price, min_weight_g, max_weight_g,
    sourcing_terms_version, terms_version_no, replacement_window_hours, shortage_incident_status,
    schedule_version, status, creation_source, created_by, created_at, updated_at
)
SELECT
    'ProcurementOrder',
    'POB' + RIGHT('0000000000' + CAST(b.batch_id AS VARCHAR(12)), 10),
    b.batch_id,
    b.supplier_party_id,
    CAST(SWITCHOFFSET(COALESCE(b.capital_closed_at, SYSDATETIMEOFFSET()), '+07:00') AS DATE),
    CONCAT(b.crab_type, N' · ', COALESCE(ls.input_min_weight_g, b.input_min_weight_g), N'–', COALESCE(ls.input_max_weight_g, b.input_max_weight_g), N' g/con'),
    b.funded_quantity,
    CAST(ROUND(COALESCE(ls.supplier_price_per_kg, ls.seed_unit_price, 0), 0) AS DECIMAL(18, 0)),
    b.expected_receipt_date,
    COALESCE(ls.supplier_credit_days, b.supplier_credit_days, 7),
    CONCAT(N'Mua chịu ', COALESCE(ls.supplier_credit_days, b.supplier_credit_days, 7), N' ngày sau nghiệm thu từng phiếu'),
    CAST(ROUND(COALESCE(ls.supplier_price_per_kg, ls.seed_unit_price, 0), 0) AS DECIMAL(18, 0)),
    COALESCE(ls.input_min_weight_g, b.input_min_weight_g),
    COALESCE(ls.input_max_weight_g, b.input_max_weight_g),
    2,
    b.supplier_terms_version,
    COALESCE(ls.supplier_replacement_window_hours, b.supplier_replacement_window_hours, 24),
    'None',
    0,
    'AwaitingSchedule',
    'MigrationBackfill',
    NULL,
    COALESCE(b.capital_closed_at, SYSDATETIMEOFFSET()),
    SYSDATETIMEOFFSET()
FROM dbo.batch b
JOIN LockedSeed ls ON ls.batch_id = b.batch_id AND ls.rn = 1
WHERE b.batch_mode = 'P'
  AND b.sourcing_terms_version = 2
  AND b.status = 'Sourcing'
  AND b.funded_quantity IS NOT NULL
  AND b.funded_quantity > 0
  AND b.supplier_party_id IS NOT NULL
  AND COALESCE(ls.supplier_price_per_kg, ls.seed_unit_price, 0) > 0
  AND COALESCE(ls.input_min_weight_g, b.input_min_weight_g, 0) > 0
  AND COALESCE(ls.input_max_weight_g, b.input_max_weight_g, 0) >= COALESCE(ls.input_min_weight_g, b.input_min_weight_g, 0)
  AND NOT EXISTS (
      SELECT 1 FROM dbo.supply_record po
      WHERE po.record_type = 'ProcurementOrder'
        AND po.batch_id = b.batch_id
        AND po.sourcing_terms_version = 2
  );
GO

INSERT INTO dbo.batch_record (
    record_type, batch_id, party_id, participant_role, joined_at, approval_status, created_at
)
SELECT
    'BatchParticipant',
    po.batch_id,
    po.supplier_party_id,
    'Supplier',
    po.created_at,
    'Approved',
    po.created_at
FROM dbo.supply_record po
WHERE po.record_type = 'ProcurementOrder'
  AND po.sourcing_terms_version = 2
  AND po.creation_source = 'MigrationBackfill'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.batch_record bp
      WHERE bp.record_type = 'BatchParticipant'
        AND bp.batch_id = po.batch_id
        AND bp.party_id = po.supplier_party_id
        AND bp.participant_role = 'Supplier'
  );
GO

-- 5b. Các lời mời lịch PO cũ đang chờ chưa có response_due_at: cấp hạn an toàn từ thời điểm nâng cấp, không phạt hồi tố.
UPDATE a
SET
    a.attempt_no = COALESCE(a.attempt_no, 1),
    a.schedule_round_key = COALESCE(a.schedule_round_key, CASE WHEN a.schedule_purpose = 'Replacement' THEN 'REP-0' ELSE 'INIT' END),
    a.assignment_source = COALESCE(a.assignment_source, 'AutoSchedule'),
    a.response_due_at = COALESCE(a.response_due_at, DATEADD(MINUTE, 120, SYSDATETIMEOFFSET()))
FROM dbo.qc_record a
WHERE a.record_type = 'Assignment'
  AND a.status = 'Assigned'
  AND a.response_status = 'Pending'
  AND a.target_type = 'ProcurementOrder'
  AND (a.response_due_at IS NULL OR a.attempt_no IS NULL OR a.schedule_round_key IS NULL OR a.assignment_source IS NULL);
GO
