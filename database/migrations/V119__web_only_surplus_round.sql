-- V119 — Chỉ bán qua web. Cua còn lại lúc hết hạn bán: nhà đầu tư biểu quyết giảm giá bán thêm hoặc chia cua.
-- Đơn chia cua (order_type = 'Distribution'): mỗi nhà đầu tư một đơn, giá trị theo giá đã giảm, không hoá đơn nên không tính doanh thu.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_sales_order_order_type')
    ALTER TABLE dbo.sales_order DROP CONSTRAINT ck_sales_order_order_type;
GO
ALTER TABLE dbo.sales_order WITH CHECK ADD CONSTRAINT ck_sales_order_order_type
    CHECK (order_type IN ('FinalOrder', 'InvoicedSale', 'Offtake', 'PreOrder', 'Retail', 'Distribution'));
GO
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SurplusVoteHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SurplusVoteHours', 48, '2026-01-01T00:00:00+07:00', N'Biểu quyết cua còn lại mở trước hạn bán bao nhiêu giờ và đóng đúng hạn bán');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SurplusDiscountPct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SurplusDiscountPct', 20, '2026-01-01T00:00:00+07:00', N'Đợt giảm giá: giảm bao nhiêu % trên giá đang bán');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SurplusDiscountDays')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SurplusDiscountDays', 7, '2026-01-01T00:00:00+07:00', N'Đợt giảm giá kéo dài bao nhiêu ngày tính từ hạn bán');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'SurplusDiscountMinCrabs')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('SurplusDiscountMinCrabs', 20, '2026-01-01T00:00:00+07:00', N'Đợt giảm giá: mỗi đơn mua ít nhất bao nhiêu con');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DistributionProposeHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DistributionProposeHours', 48, '2026-01-01T00:00:00+07:00', N'Chia cua: người nuôi hẹn giờ giao trong bao nhiêu giờ kể từ lúc chia');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DistributionRescheduleHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DistributionRescheduleHours', 24, '2026-01-01T00:00:00+07:00', N'Chia cua: nhà đầu tư được đổi giờ một lần trong bao nhiêu giờ kể từ lúc người nuôi hẹn');
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DistributionReceiveHours')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DistributionReceiveHours', 24, '2026-01-01T00:00:00+07:00', N'Chia cua: nhà đầu tư không bấm Đã nhận trong bao nhiêu giờ sau khi trại giao thì tính là đã nhận');
GO
-- Phiếu "bán phần dư" kiểu cũ hỏi có cho bán ngoài web hay không, khác nghĩa với phiếu mới (giảm giá hay chia cua).
-- Phiếu cũ của Lô còn đang bán được huỷ, không xoá; Lô qua hạn bán mà còn cua sẽ áp dụng mặc định giảm giá như khi không ai bỏ phiếu.
UPDATE d
SET d.status = 'Cancelled', d.close_reason = 'Superseded', d.decided_at = COALESCE(d.decided_at, SYSDATETIMEOFFSET())
FROM dbo.batch_record d
JOIN dbo.batch b ON b.batch_id = d.batch_id
WHERE d.record_type = 'CollectiveDecision' AND d.decision_kind = 'SurplusSale'
  AND d.status IN ('Open', 'Passed', 'Rejected') AND b.status = 'Selling';
GO

-- Nhà đầu tư nhận cua chia vượt phần theo vốn mà tiền chia ước tính không đủ bù thì trả phần thiếu trước khi nhận.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_payment_request_purpose')
    ALTER TABLE dbo.payment_record DROP CONSTRAINT ck_payment_request_purpose;
GO
ALTER TABLE dbo.payment_record ADD CONSTRAINT ck_payment_request_purpose CHECK (record_type <> 'Request' OR ([purpose]='OfftakePayment' OR [purpose]='OfftakeDeposit'
    OR [purpose]='PreOrderBalance' OR [purpose]='PreOrderDeposit' OR [purpose]='OrderPayment' OR [purpose]='Contribution' OR [purpose]='DistributionTopUp'));
GO

-- Bù tiền chia cua ở từng dòng nhà đầu tư: dương là được cộng (nhận thiếu cua), âm là bị trừ (nhận vượt). Tổng của Lô bằng số tiền trả thêm đã về.
IF COL_LENGTH('dbo.settlement_record', 'distribution_adjustment') IS NULL
    ALTER TABLE dbo.settlement_record ADD distribution_adjustment DECIMAL(18,0) NULL;
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_settlement_line_net')
    ALTER TABLE dbo.settlement_record DROP CONSTRAINT ck_settlement_line_net;
GO
ALTER TABLE dbo.settlement_record ADD CONSTRAINT ck_settlement_line_net
    CHECK (record_type <> 'Line' OR net_payout = capital_return + profit_share - tax_withheld - ISNULL(debt_offset, 0) + ISNULL(distribution_adjustment, 0));
GO
