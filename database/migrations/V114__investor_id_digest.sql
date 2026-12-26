-- V114: một số CCCD chỉ dùng cho một tài khoản nhà đầu tư.
-- Chỉ lưu mã băm có khoá (HMAC-SHA256, khoá nằm ngoài CSDL) và 4 số cuối, không lưu số đầy đủ.
-- Không sửa dữ liệu cũ: người đã xác minh trước đây để trống và phải xác minh lại trước khi góp vào Lô mới.
ALTER TABLE dbo.investor ADD
    id_number_digest CHAR(64) NULL,
    id_number_last4 CHAR(4) NULL;
GO

CREATE UNIQUE INDEX ux_investor_id_number_digest ON dbo.investor (id_number_digest) WHERE id_number_digest IS NOT NULL;
GO
