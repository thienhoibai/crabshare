-- V107 — Nhà đầu tư bao tiêu nhận cua mà không trả phần còn lại: khoản nợ được trừ vào tiền chia của họ khi quyết toán.
-- settlement_record.debt_offset (dòng nhà đầu tư): số đã trừ; delivery_record.settlement_offset (biên bản nghiệm thu): phần nợ được cấn trừ lúc duyệt.
IF COL_LENGTH('dbo.settlement_record', 'debt_offset') IS NULL
    ALTER TABLE dbo.settlement_record ADD debt_offset DECIMAL(18,0) NULL;
IF COL_LENGTH('dbo.delivery_record', 'settlement_offset') IS NULL
    ALTER TABLE dbo.delivery_record ADD settlement_offset DECIMAL(18,0) NULL;
GO
ALTER TABLE dbo.settlement_record ADD CONSTRAINT ck_settlement_line_debt_offset
    CHECK (debt_offset IS NULL OR (record_type = 'Line' AND debt_offset >= 0));
ALTER TABLE dbo.delivery_record ADD CONSTRAINT ck_delivery_settlement_offset
    CHECK (settlement_offset IS NULL OR (record_type = 'Acceptance' AND settlement_offset >= 0));
ALTER TABLE dbo.settlement_record DROP CONSTRAINT ck_settlement_line_net;
ALTER TABLE dbo.settlement_record ADD CONSTRAINT ck_settlement_line_net
    CHECK (record_type <> 'Line' OR net_payout = capital_return + profit_share - tax_withheld - ISNULL(debt_offset, 0));
GO
