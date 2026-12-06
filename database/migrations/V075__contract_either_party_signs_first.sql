-- V075 — Hợp đồng góp vốn: bên nào ký trước cũng được.
-- Thêm trạng thái InvestorSigned (nhà đầu tư đã ký, còn chờ chủ hộ nuôi ký) vào CHECK của dòng Contract trong dbo.contract_record.
-- Chữ ký giữ nguyên: signing_order vẫn là ô ký (Operator = 1, Investor = 2, ck_signature_order), thứ tự ký thật xem signed_at.
-- Không đổi dữ liệu: các hợp đồng đang có vẫn là Draft, OperatorSigned, FullySigned hoặc Void.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'ck_investment_contract_status' AND parent_object_id = OBJECT_ID('dbo.contract_record'))
    ALTER TABLE dbo.contract_record DROP CONSTRAINT ck_investment_contract_status;
GO

ALTER TABLE dbo.contract_record ADD CONSTRAINT ck_investment_contract_status CHECK (record_type <> 'Contract'
    OR ([status]='Void' OR [status]='FullySigned' OR [status]='InvestorSigned' OR [status]='OperatorSigned' OR [status]='Draft'));
GO
