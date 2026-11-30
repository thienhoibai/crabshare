-- V055: Đặt trước ngoài bán kính kèm báo điều kiện/phụ phí của người nuôi (WF-03, WF-05).
-- Giữ nguyên tổng số bảng vật lý: gộp DeliveryQuote vào dbo.sales_record.

ALTER TABLE dbo.sales_record DROP CONSTRAINT ck_sales_record_record_type;
GO

ALTER TABLE dbo.sales_record ADD
    quote_customer_id BIGINT NULL,
    delivery_site_id BIGINT NULL,
    delivery_address NVARCHAR(500) NULL,
    latitude DECIMAL(10,7) NULL,
    longitude DECIMAL(10,7) NULL,
    distance_km DECIMAL(7,1) NULL,
    order_json NVARCHAR(MAX) NULL,
    terms NVARCHAR(500) NULL,
    fees_json NVARCHAR(MAX) NULL,
    expires_at DATETIMEOFFSET(3) NULL;
GO

ALTER TABLE dbo.sales_record ADD CONSTRAINT ck_sales_record_record_type
    CHECK (record_type IN ('Line', 'Claim', 'Rating', 'Revenue', 'DeliveryQuote'));
GO

ALTER TABLE dbo.sales_record ADD CONSTRAINT ck_sales_record_delivery_quote_required CHECK (
    record_type <> 'DeliveryQuote' OR (
        batch_id IS NOT NULL AND quote_customer_id IS NOT NULL AND delivery_site_id IS NOT NULL
        AND delivery_address IS NOT NULL AND latitude IS NOT NULL AND longitude IS NOT NULL
        AND distance_km IS NOT NULL AND order_json IS NOT NULL AND status IS NOT NULL AND created_at IS NOT NULL
    )
);
GO

ALTER TABLE dbo.sales_record ADD CONSTRAINT ck_sales_record_delivery_quote_status CHECK (
    record_type <> 'DeliveryQuote' OR status IN ('Requested', 'Offered', 'Declined', 'Used')
);
GO

CREATE INDEX ix_sales_record_delivery_quote_batch
    ON dbo.sales_record (batch_id, status, created_at)
    WHERE record_type = 'DeliveryQuote';
GO

CREATE INDEX ix_sales_record_delivery_quote_customer
    ON dbo.sales_record (quote_customer_id, batch_id, created_at)
    WHERE record_type = 'DeliveryQuote';
GO

CREATE UNIQUE INDEX ux_sales_record_delivery_quote_order
    ON dbo.sales_record (order_id)
    WHERE record_type = 'DeliveryQuote' AND order_id IS NOT NULL;
GO

ALTER TABLE dbo.sales_order ADD
    outside_radius BIT NOT NULL CONSTRAINT df_sales_order_outside_radius DEFAULT 0,
    delivery_terms NVARCHAR(500) NULL,
    delivery_fee_total DECIMAL(18,0) NULL;
GO

ALTER TABLE dbo.sales_order ADD CONSTRAINT ck_sales_order_delivery_fee_total
    CHECK (delivery_fee_total IS NULL OR delivery_fee_total >= 0);
GO

ALTER TABLE dbo.delivery_record ADD
    preorder_delivery_fee DECIMAL(18,0) NULL;
GO

ALTER TABLE dbo.delivery_record ADD CONSTRAINT ck_delivery_record_preorder_fee
    CHECK (preorder_delivery_fee IS NULL OR preorder_delivery_fee >= 0);
GO
