/* V081 — Ngày giao dự kiến cho đơn mua nguồn (ProcurementOrder trong dbo.supply_record). */

ALTER TABLE dbo.supply_record ADD
    expected_delivery_date DATE NULL;
GO

ALTER TABLE dbo.supply_record ADD CONSTRAINT ck_procurement_order_expected_delivery CHECK (
    record_type <> 'ProcurementOrder' OR expected_delivery_date IS NULL OR expected_delivery_date >= ordered_on
);
GO
