-- Đơn đặt trước mất cọc khi còn nợ phần còn lại: phụ phí giao xa nằm trong khoản nợ chưa thu thì không trả cho đơn vị thực hiện lúc
-- quyết toán. Ghi phần phí chưa thu của từng biên bản nghiệm thu tại lúc mất cọc (cố định, không đổi theo bù trừ khiếu nại về sau).
ALTER TABLE dbo.delivery_record ADD uncollected_delivery_fee DECIMAL(18,0) NULL;
GO
ALTER TABLE dbo.delivery_record ADD CONSTRAINT ck_delivery_record_uncollected_fee
    CHECK (uncollected_delivery_fee IS NULL OR (record_type = 'Acceptance' AND uncollected_delivery_fee >= 0));
