ALTER TABLE dbo.device ADD work_mode varchar(12) NULL, work_reference varchar(64) NULL, work_id uniqueidentifier NULL;
GO
CREATE UNIQUE INDEX ux_device_intake_receipt ON dbo.device(work_reference)
    WHERE work_mode = 'Intake' AND status <> 'Removed';
GO
