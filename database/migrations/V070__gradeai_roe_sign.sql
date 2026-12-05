IF COL_LENGTH('dbo.measurement_record', 'roe_sign') IS NULL
    ALTER TABLE dbo.measurement_record ADD roe_sign bit NULL;
IF COL_LENGTH('dbo.incoming_gradeai_assessment', 'roe_sign') IS NULL
    ALTER TABLE dbo.incoming_gradeai_assessment ADD roe_sign bit NULL;
