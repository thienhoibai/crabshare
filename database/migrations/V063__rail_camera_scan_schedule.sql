IF COL_LENGTH('dbo.device', 'auto_scan_enabled') IS NULL
BEGIN
    ALTER TABLE dbo.device ADD auto_scan_enabled BIT NOT NULL CONSTRAINT df_device_auto_scan_enabled DEFAULT (0);
END
IF COL_LENGTH('dbo.device', 'auto_scan_times') IS NULL
BEGIN
    ALTER TABLE dbo.device ADD auto_scan_times VARCHAR(120) NULL;
END
IF COL_LENGTH('dbo.device', 'auto_scan_last_triggered_at') IS NULL
BEGIN
    ALTER TABLE dbo.device ADD auto_scan_last_triggered_at DATETIMEOFFSET(3) NULL;
END
GO
