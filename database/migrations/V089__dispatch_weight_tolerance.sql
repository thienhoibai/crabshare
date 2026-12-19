-- V089 — Mức lệch cho phép (%) giữa kg xuất (cân lần một) và tổng cân lúc phân hạng của đúng các con đã phân bổ cho dòng giao.
-- Ngoài mức này hệ thống chặn xuất, để không nhập nhầm kg làm sai tiền hàng (kg chấp nhận × giá/kg) và quyết toán Lô (BR-165).
IF NOT EXISTS (SELECT 1 FROM dbo.platform_parameter WHERE param_key = 'DispatchWeightTolerancePct')
    INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note)
    VALUES ('DispatchWeightTolerancePct', 10, '2026-01-01T00:00:00+07:00', N'Mức lệch cho phép giữa kg xuất và tổng cân lúc phân hạng của các con đã phân bổ (%)');
