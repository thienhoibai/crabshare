-- V054 — Phán quyết gạch cua của Nhân viên kiểm phẩm theo thang giai đoạn buồng trứng
-- (Huang et al., Fishes 2026 DOI 10.3390/fishes11070388 & Animals 2026 DOI 10.3390/ani16223674):
-- None = Không có gạch (Giai đoạn I-II: chưa phát triển),
-- Low  = Gạch ít / Đang phát triển (Giai đoạn III-IV: chưa thành thục thương mại),
-- High = Gạch nhiều / Đầy gạch (Giai đoạn V: thành thục thương mại).
-- Chỉ thêm cột nullable, giữ nguyên toàn bộ dữ liệu quyết định phân hạng cũ.

ALTER TABLE dbo.grade_decision
    ADD roe_assessment VARCHAR(20) NULL;
GO

ALTER TABLE dbo.grade_decision
    ADD CONSTRAINT ck_grade_decision_roe_assessment
    CHECK (roe_assessment IS NULL OR roe_assessment IN ('None', 'Low', 'High'));
GO
