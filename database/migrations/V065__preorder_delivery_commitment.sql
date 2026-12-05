ALTER TABLE dbo.sales_order ADD delivery_basis nvarchar(max) NULL, backup_recipient_phone nvarchar(20) NULL;
ALTER TABLE dbo.sales_record ADD quote_origin_lat decimal(10,7) NULL, quote_origin_lng decimal(10,7) NULL;
