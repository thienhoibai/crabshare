IF COL_LENGTH('dbo.physical_slot', 'rack_name') IS NULL
BEGIN
    ALTER TABLE dbo.physical_slot ADD rack_name NVARCHAR(60) NULL;
END
GO
