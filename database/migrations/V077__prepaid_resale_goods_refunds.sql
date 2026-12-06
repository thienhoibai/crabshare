-- Phân biệt hoàn tiền hàng đã ghi doanh thu và hoàn khoản chuyển thừa, hoặc hỗ trợ ngoài giá hàng.
ALTER TABLE dbo.payment_record ADD refunds_resale_goods bit NOT NULL
    CONSTRAINT df_payment_record_refunds_resale_goods DEFAULT (0);
GO

-- Khôi phục ý nghĩa các lệnh cũ từ liên kết khiếu nại hoặc đúng nội dung do SalesLedger tạo.
UPDATE i SET refunds_resale_goods = 1
FROM dbo.payment_record i
JOIN dbo.sales_order o ON o.order_id = i.order_id
WHERE i.record_type = 'Instruction' AND i.instruction_type = 'Refund'
  AND o.order_type = 'InvoicedSale' AND o.sale_reason = 'ForfeitResale'
  AND o.delivery_site_id IS NOT NULL AND o.hold_expires_at IS NOT NULL AND o.paid_at IS NOT NULL
  AND (EXISTS (SELECT 1 FROM dbo.sales_record c WHERE c.record_type = 'Claim' AND c.order_id = o.order_id AND c.refund_instruction_id = i.payment_record_id)
    OR i.beneficiary_note = CONCAT(N'Hoàn cọc đợt giao thiếu của đơn ', o.order_no)
    OR i.beneficiary_note = CONCAT(N'Hoàn phần cọc chưa trừ vào tiền hàng của đơn ', o.order_no, N' (BR-160, BR-167)')
    OR EXISTS (SELECT 1 FROM dbo.delivery_record t WHERE t.record_type = 'Tranche' AND t.order_id = o.order_id
        AND i.beneficiary_note = CONCAT(N'Hoàn cọc đợt ', t.seq, N' do trại trễ lịch đơn ', o.order_no)));
GO
