-- V110 — Chỉ mục cho các danh sách có phân trang và tìm kiếm. Trước đây các truy vấn này phải quét cả bảng dùng chung.

-- Đơn của khách, mới nhất trước; thay chỉ mục cũ chỉ có customer_id.
CREATE INDEX ix_sales_order_customer_placed ON dbo.sales_order (customer_id, placed_at DESC, order_id DESC) INCLUDE ([status], order_type);
DROP INDEX ix_sales_order_customer_id ON dbo.sales_order;
GO

-- Khiếu nại theo thứ tự nhận; số con đã đặt trước của một Lô.
CREATE INDEX ix_claim_created ON dbo.sales_record (created_at DESC, sales_record_id DESC) INCLUDE ([status], order_id) WHERE record_type = 'Claim';
CREATE INDEX ix_sales_order_line_batch ON dbo.sales_record (batch_id) INCLUDE (order_id, converted_crabs) WHERE record_type = 'Line';
GO

-- Đơn mua, lô nguồn và phiếu nhận của một Lô.
CREATE INDEX ix_procurement_order_batch ON dbo.supply_record (batch_id, [status]) WHERE record_type = 'ProcurementOrder';
CREATE INDEX ix_supply_lot_order ON dbo.supply_record (procurement_order_id) WHERE record_type = 'SupplyLot';
CREATE INDEX ix_goods_receipt_batch ON dbo.supply_record (batch_id, [status]) WHERE record_type = 'GoodsReceipt';
CREATE INDEX ix_goods_receipt_lot ON dbo.supply_record (supply_lot_id) WHERE record_type = 'GoodsReceipt';
GO

-- Hàng chờ Admin duyệt: ca loại cua, báo trả tiền vựa, điều chỉnh công nợ.
CREATE INDEX ix_supply_record_review_queue ON dbo.supply_record (record_type, review_status, created_at DESC, supply_record_id DESC)
    WHERE record_type IN ('IntakeException', 'SupplierPaymentReport', 'SupplierPayment', 'PayableAdjustment');
GO

-- Lịch sử hộp của một con cua; số con thả bù của một Lô.
CREATE INDEX ix_box_assignment_crab ON dbo.inventory_record (crab_unit_id, assigned_at) WHERE record_type = 'BoxAssignment';
CREATE INDEX ix_box_assignment_batch ON dbo.inventory_record (batch_id, box_reason) INCLUDE (left_at, slot_id, crab_unit_id) WHERE record_type = 'BoxAssignment';
GO

-- Đợt giải ngân, lệnh chi theo trạng thái; tiền vào chưa khớp.
CREATE INDEX ix_tranche_status ON dbo.payment_record ([status], batch_id) WHERE record_type = 'Disbursement';
CREATE INDEX ix_payment_instruction_status ON dbo.payment_record ([status], payment_record_id DESC) INCLUDE (instruction_type, amount) WHERE record_type = 'Instruction';
CREATE INDEX ix_provider_transaction_unmatched ON dbo.payment_record (payment_record_id DESC) INCLUDE (direction, match_status) WHERE record_type = 'Transaction' AND match_status <> 'Matched';
GO

-- Chi phí thực tế của một Lô; thiết bị của một hộ nuôi.
CREATE INDEX ix_cost_actual_batch ON dbo.cost_record (batch_id, cost_item_id) INCLUDE (amount) WHERE record_type = 'Actual';
CREATE INDEX ix_device_operator ON dbo.device (operator_id, [status]);
GO
