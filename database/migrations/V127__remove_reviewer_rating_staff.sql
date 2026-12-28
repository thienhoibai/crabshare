-- V127 — Bỏ quyền Evidence reviewer (Admin xét ảnh thay), bỏ đánh giá đơn (BR-176) và bỏ nhân viên trại (BR-007).
-- XOÁ DỮ LIỆU KHÔNG LẤY LẠI ĐƯỢC: dòng đánh giá, quyền EvidenceReviewer, thành viên Staff cùng quyền OperatorMember của họ.
-- Trước khi chạy: đếm bằng database/reference/V127_count_affected_rows.sql.
-- Không xoá tài khoản, nhật ký, ảnh hay kết luận do các tài khoản đó đã tạo; không đụng audit_log.

-- 1. Quyền EvidenceReviewer
DELETE FROM dbo.user_record WHERE record_type = 'Role' AND role_code = 'EvidenceReviewer';
ALTER TABLE dbo.user_record DROP CONSTRAINT ck_app_user_role_role_code;
ALTER TABLE dbo.user_record ADD CONSTRAINT ck_app_user_role_role_code CHECK (record_type <> 'Role' OR role_code IN ('Investor', 'Customer', 'OperatorMember', 'PlatformAdmin', 'QcInspector'));
GO

-- 2. Đánh giá đơn. Cột stars và comment chỉ phục vụ loại bản ghi Rating.
DELETE FROM dbo.sales_record WHERE record_type = 'Rating';
DROP INDEX ux_order_rating_key ON dbo.sales_record;
ALTER TABLE dbo.sales_record DROP CONSTRAINT ck_sales_record_rating_required, ck_order_rating_stars, ck_sales_record_record_type;
ALTER TABLE dbo.sales_record ADD CONSTRAINT ck_sales_record_record_type CHECK (record_type IN ('Line', 'Claim', 'Revenue', 'DeliveryQuote'));
GO
ALTER TABLE dbo.sales_record DROP COLUMN stars, comment;
GO

-- 3. Nhân viên trại. Gỡ luôn quyền OperatorMember, giống thao tác gỡ nhân viên trước đây.
DELETE r FROM dbo.user_record r
JOIN dbo.operator_member m ON m.user_id = r.user_id AND m.member_role = 'Staff'
WHERE r.record_type = 'Role' AND r.role_code = 'OperatorMember';
DELETE FROM dbo.operator_member WHERE member_role = 'Staff';
-- Không đặt mặc định mới: thêm thành viên phải ghi rõ vai trò.
ALTER TABLE dbo.operator_member DROP CONSTRAINT df_operator_member_member_role, ck_operator_member_member_role;
ALTER TABLE dbo.operator_member ADD CONSTRAINT ck_operator_member_member_role CHECK (member_role = 'Owner');
GO
