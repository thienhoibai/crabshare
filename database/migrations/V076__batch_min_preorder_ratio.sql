-- V076 — Tỷ lệ đặt trước tối thiểu theo từng Lô (BR-077).
-- Trước đây mọi Lô dùng chung tham số nền tảng MinPreorderRatioPct (30%). Giờ người nuôi khai tỷ lệ này cho từng Lô P
-- ở form Lô (bắt buộc), Admin xem khi duyệt, hợp đồng góp vốn ghi đúng tỷ lệ của Lô, và job chốt vốn dùng tỷ lệ của Lô.
-- Lô T, A không gọi vốn nên để NULL. Lô P đang có lấy đúng giá trị tham số đang hiệu lực lúc Lô mở gọi vốn
-- (chưa mở thì lấy giá trị hiện hành), nên kết quả chốt vốn của các Lô cũ không đổi.
ALTER TABLE dbo.batch ADD min_preorder_ratio_pct DECIMAL(5,2) NULL;
GO

ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_min_preorder_ratio_pct
    CHECK (min_preorder_ratio_pct IS NULL OR (min_preorder_ratio_pct >= 0 AND min_preorder_ratio_pct <= 100));
GO

UPDATE b SET min_preorder_ratio_pct = ISNULL((
        SELECT TOP (1) p.value FROM dbo.platform_parameter p
        WHERE p.param_key = 'MinPreorderRatioPct' AND p.effective_from <= ISNULL(b.funding_open_at, SYSDATETIMEOFFSET())
        ORDER BY p.effective_from DESC), 30)
FROM dbo.batch b
WHERE b.batch_mode = 'P';
GO
