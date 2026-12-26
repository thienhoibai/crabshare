-- Nhà đầu tư báo chưa nhận cua được chia và Admin xác nhận báo đúng: trại đền bằng tiền đúng giá trị phần cua,
-- chuyển vào tài khoản Lô; quyết toán cộng khoản này cho nhà đầu tư đó.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_payment_request_purpose')
    ALTER TABLE dbo.payment_record DROP CONSTRAINT ck_payment_request_purpose;
GO
ALTER TABLE dbo.payment_record ADD CONSTRAINT ck_payment_request_purpose CHECK (record_type <> 'Request' OR ([purpose]='OfftakePayment' OR [purpose]='OfftakeDeposit'
    OR [purpose]='PreOrderBalance' OR [purpose]='PreOrderDeposit' OR [purpose]='OrderPayment' OR [purpose]='Contribution' OR [purpose]='DistributionTopUp'
    OR [purpose]='Compensation'));
GO
