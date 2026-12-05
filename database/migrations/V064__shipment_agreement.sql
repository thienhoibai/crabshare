CREATE TABLE dbo.shipment_agreement (
    shipment_id bigint NOT NULL REFERENCES dbo.delivery_record(delivery_record_id),
    stage varchar(16) NOT NULL CHECK (stage IN ('Dispatch','Receipt')),
    status varchar(20) NOT NULL CHECK (status IN ('Pending','Agreed','Disputed','Cancelled')),
    submitted_by bigint NOT NULL REFERENCES dbo.app_user(user_id),
    submitted_at datetimeoffset(3) NOT NULL,
    request_json nvarchar(max) NOT NULL CHECK (ISJSON(request_json)=1),
    shortage_pct decimal(12,6) NULL,
    support_amount decimal(18,0) NOT NULL DEFAULT 0,
    refund_deposit decimal(18,0) NOT NULL DEFAULT 0,
    reply_by bigint NULL REFERENCES dbo.app_user(user_id),
    reply_at datetimeoffset(3) NULL,
    reply_note nvarchar(300) NULL,
    CONSTRAINT pk_shipment_agreement PRIMARY KEY(shipment_id,stage)
);
GO

CREATE TABLE dbo.shipment_reweigh (
    id bigint IDENTITY PRIMARY KEY,
    shipment_id bigint NOT NULL REFERENCES dbo.delivery_record(delivery_record_id),
    crab_unit_id bigint NOT NULL REFERENCES dbo.crab_unit(crab_unit_id),
    actor_id bigint NOT NULL REFERENCES dbo.app_user(user_id),
    measured_at datetimeoffset(3) NOT NULL,
    net_g decimal(9,1) NOT NULL CHECK (net_g > 0),
    source nvarchar(100) NOT NULL,
    request_id uniqueidentifier NOT NULL,
    CONSTRAINT uq_shipment_reweigh_request UNIQUE(shipment_id, actor_id, request_id)
);
GO

ALTER TABLE dbo.delivery_record ADD excluded_crab_codes_json nvarchar(max) NULL;
GO
