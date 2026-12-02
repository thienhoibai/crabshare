CREATE TABLE dbo.incoming_gradeai_assessment (
    incoming_assessment_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_incoming_gradeai PRIMARY KEY,
    receipt_id BIGINT NOT NULL CONSTRAINT fk_incoming_gradeai_receipt REFERENCES dbo.supply_record(supply_record_id),
    crab_number INT NOT NULL,
    session_no VARCHAR(64) NOT NULL CONSTRAINT uq_incoming_gradeai_session UNIQUE,
    crab_tag VARCHAR(40) NOT NULL,
    station_device_id BIGINT NULL CONSTRAINT fk_incoming_gradeai_device REFERENCES dbo.device(device_id),
    status VARCHAR(12) NOT NULL,
    opened_at DATETIMEOFFSET(3) NOT NULL,
    expires_at DATETIMEOFFSET(3) NOT NULL,
    captured_at DATETIMEOFFSET(3) NULL,
    message_id UNIQUEIDENTIFIER NULL,
    weight_g DECIMAL(7,1) NULL,
    camera_height_mm INT NULL,
    carapace_length_cm DECIMAL(6,2) NULL,
    c_index DECIMAL(14,4) NULL,
    proposed_size VARCHAR(8) NULL,
    proposed_grade VARCHAR(8) NULL,
    hold_reasons VARCHAR(200) NULL,
    white_image_uri NVARCHAR(500) NULL,
    white_sha256 CHAR(64) NULL,
    red_image_uri NVARCHAR(500) NULL,
    red_sha256 CHAR(64) NULL,
    is_demo BIT NOT NULL,
    inspection_id BIGINT NULL CONSTRAINT fk_incoming_gradeai_inspection REFERENCES dbo.qc_record(qc_record_id),
    review_action VARCHAR(12) NULL,
    reviewed_grade VARCHAR(8) NULL,
    roe_assessment VARCHAR(8) NULL,
    review_reason NVARCHAR(300) NULL,
    CONSTRAINT ck_incoming_gradeai_status CHECK (status IN ('Open','Received','Ready','Cancelled')),
    CONSTRAINT ck_incoming_gradeai_number CHECK (crab_number > 0),
    CONSTRAINT ck_incoming_gradeai_source CHECK (is_demo = 1 OR station_device_id IS NOT NULL)
);
GO
CREATE UNIQUE INDEX ux_incoming_gradeai_crab ON dbo.incoming_gradeai_assessment(receipt_id, crab_number)
    WHERE status <> 'Cancelled';
CREATE UNIQUE INDEX ux_incoming_gradeai_open_station ON dbo.incoming_gradeai_assessment(station_device_id)
    WHERE status = 'Open' AND station_device_id IS NOT NULL;
CREATE UNIQUE INDEX ux_incoming_gradeai_inspection ON dbo.incoming_gradeai_assessment(inspection_id)
    WHERE inspection_id IS NOT NULL;
GO
