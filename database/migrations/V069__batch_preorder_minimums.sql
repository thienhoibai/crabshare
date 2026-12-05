ALTER TABLE dbo.batch ADD
    far_tranche_min_vnd bigint NOT NULL CONSTRAINT df_batch_far_tranche_min DEFAULT (0),
    allow_local_remainder bit NOT NULL CONSTRAINT df_batch_local_remainder DEFAULT (0);
GO
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_far_tranche_min CHECK (far_tranche_min_vnd >= 0);
