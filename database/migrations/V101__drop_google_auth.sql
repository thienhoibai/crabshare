/* V101 — Gỡ đăng nhập Google: xoá liên kết định danh thêm ở V034. Tài khoản chưa có mật khẩu đặt lại qua "Quên mật khẩu". */
DROP INDEX ux_app_user_google_subject ON dbo.app_user;
GO
ALTER TABLE dbo.app_user DROP COLUMN google_subject;
GO
