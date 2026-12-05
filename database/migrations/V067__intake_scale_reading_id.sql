ALTER TABLE dbo.qc_record ADD intake_reading_id uniqueidentifier NULL;
GO
CREATE UNIQUE INDEX ux_qc_intake_reading ON dbo.qc_record(intake_reading_id) WHERE intake_reading_id IS NOT NULL;
GO
