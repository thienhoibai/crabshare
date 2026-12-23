/* V103 — Hệ thống chọn hộp cho QC thăm trại giữa vụ (20% số hộp đang nuôi, tối thiểu 5 hộp).
   sample_seed: chuỗi ngẫu nhiên của lần phân công, để bốc lại luôn ra đúng các hộp đã giao.
   missing_box_codes: hộp QC mở ra không thấy cua; NULL với biên bản cũ, khi đó lần sau kiểm lại mọi hộp của biên bản.
   box_codes nới rộng vì 20% của lô lớn dài quá 400 ký tự. */
ALTER TABLE dbo.qc_record ADD sample_seed VARCHAR(32) NULL, missing_box_codes VARCHAR(4000) NULL;
GO
ALTER TABLE dbo.qc_record ALTER COLUMN box_codes VARCHAR(4000) NULL;
GO
