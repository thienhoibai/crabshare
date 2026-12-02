-- Existing delivery coordinates may be ward or province centroids. Customers confirm them once.
ALTER TABLE dbo.party_record ADD delivery_pin_confirmed bit NOT NULL
    CONSTRAINT df_party_record_delivery_pin_confirmed DEFAULT (0);
ALTER TABLE dbo.sales_order ALTER COLUMN shipping_address nvarchar(500) NOT NULL;
GO

-- Complete active quotes only when the site still has the address and coordinates it had at quotation.
-- Completed orders and quotes keep their original snapshots.
UPDATE q
SET delivery_address = CONCAT(TRIM(s.address_line), N', ', TRIM(s.province))
FROM dbo.sales_record AS q
JOIN dbo.party_record AS s ON s.party_record_id = q.delivery_site_id
WHERE q.record_type = 'DeliveryQuote' AND q.status IN ('Requested', 'Offered')
    AND s.record_type = 'Site' AND s.updated_at <= q.created_at
    AND q.latitude = s.latitude AND q.longitude = s.longitude AND q.delivery_address = s.address_line
    AND NULLIF(TRIM(s.province), N'') IS NOT NULL
    AND TRIM(RIGHT(s.address_line, CHARINDEX(N',', REVERSE(s.address_line) + N',') - 1)) <> TRIM(s.province);
GO
