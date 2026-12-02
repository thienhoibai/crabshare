ALTER TABLE dbo.crab_unit DROP CONSTRAINT ck_crab_unit_sex;
ALTER TABLE dbo.crab_unit ADD CONSTRAINT ck_crab_unit_sex CHECK (sex IN ('Male', 'Female', 'Unknown'));
GO
