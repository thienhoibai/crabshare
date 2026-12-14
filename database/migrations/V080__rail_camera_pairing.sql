/* V080 — Camera chạy dàn ghép nối bằng mã mở + kích thước phần cứng + ràng buộc một camera/dàn. */

ALTER TABLE dbo.device ALTER COLUMN operator_id BIGINT NULL;
GO

ALTER TABLE dbo.device ADD
    hardware_tiers SMALLINT NULL,
    hardware_columns SMALLINT NULL,
    pairing_code_hash CHAR(64) NULL,
    pairing_code_expires_at DATETIMEOFFSET(3) NULL,
    paired_at DATETIMEOFFSET(3) NULL,
    paired_by BIGINT NULL CONSTRAINT fk_device_paired_by REFERENCES dbo.app_user (user_id);
GO

ALTER TABLE dbo.device DROP CONSTRAINT ck_device_status;
ALTER TABLE dbo.device ADD CONSTRAINT ck_device_status
    CHECK (status IN ('PendingPairing', 'Active', 'Offline', 'Removed'));
GO

ALTER TABLE dbo.device DROP CONSTRAINT ck_device_scope;
ALTER TABLE dbo.device ADD CONSTRAINT ck_device_scope CHECK (
    (device_type = 'Camera' AND operator_id IS NOT NULL AND scope_type = 'Box' AND scope_slot_id IS NOT NULL) OR
    (device_type = 'RailCamera' AND scope_type = 'Rack' AND (
        (status = 'PendingPairing' AND operator_id IS NULL AND scope_rack_code IS NULL AND hardware_tiers > 0 AND hardware_columns > 0) OR
        (status = 'Removed') OR
        (status IN ('Active', 'Offline') AND operator_id IS NOT NULL AND scope_rack_code IS NOT NULL)
    )) OR
    (device_type = 'WaterSensor' AND operator_id IS NOT NULL AND scope_type = 'Holding' AND scope_holding_id IS NOT NULL) OR
    (device_type = 'Station' AND operator_id IS NOT NULL AND scope_type = 'QcStation' AND scope_site_id IS NOT NULL)
);
GO

ALTER TABLE dbo.device ADD CONSTRAINT ck_device_hardware_dims CHECK (
    (hardware_tiers IS NULL AND hardware_columns IS NULL) OR
    (hardware_tiers BETWEEN 1 AND 20 AND hardware_columns BETWEEN 1 AND 50)
);
GO

CREATE UNIQUE INDEX ux_device_railcam_rack
    ON dbo.device (operator_id, scope_rack_code)
    WHERE device_type = 'RailCamera' AND status <> 'Removed' AND operator_id IS NOT NULL AND scope_rack_code IS NOT NULL;
GO

CREATE UNIQUE INDEX ux_device_pairing_hash
    ON dbo.device (pairing_code_hash)
    WHERE pairing_code_hash IS NOT NULL AND status = 'PendingPairing';
GO
