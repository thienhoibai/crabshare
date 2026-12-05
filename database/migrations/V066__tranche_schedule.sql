ALTER TABLE dbo.delivery_record ADD promised_at datetimeoffset(3) NULL, proposed_at datetimeoffset(3) NULL,
    schedule_reason nvarchar(300) NULL, schedule_version uniqueidentifier NULL, schedule_refund decimal(18,0) NULL, schedule_check_at datetimeoffset(3) NULL;
