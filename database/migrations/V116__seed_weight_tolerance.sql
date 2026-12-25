-- V116 — Sai số khối lượng cua đầu vào (±%) do người nuôi tự khai khi soạn Lô, in vào Phụ lục 1 của hợp đồng (chủ dự án chốt 25/12/2026).
-- Lô cũ để NULL: hợp đồng và màn hình của các Lô đó giữ nguyên như trước.
-- Số V113–V115 dành cho nhánh hạn mức nhà đầu tư đang dở.
ALTER TABLE dbo.cost_record ADD
    seed_weight_tolerance_pct DECIMAL(4, 1) NULL
        CONSTRAINT ck_cost_record_seed_weight_tolerance CHECK (seed_weight_tolerance_pct IS NULL OR (seed_weight_tolerance_pct > 0 AND seed_weight_tolerance_pct <= 50));
GO
