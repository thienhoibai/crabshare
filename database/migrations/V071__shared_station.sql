ALTER TABLE dbo.device ADD
    work_operator_id bigint NULL REFERENCES dbo.operator(operator_id),
    requires_session_identity bit NOT NULL CONSTRAINT df_device_requires_session_identity DEFAULT 0;
GO
UPDATE dbo.device SET work_operator_id = operator_id WHERE work_id IS NOT NULL;
GO
CREATE TABLE dbo.station_operator_access (
    device_id bigint NOT NULL REFERENCES dbo.device(device_id),
    operator_id bigint NOT NULL REFERENCES dbo.operator(operator_id),
    CONSTRAINT pk_station_operator_access PRIMARY KEY (device_id, operator_id)
);
GO
