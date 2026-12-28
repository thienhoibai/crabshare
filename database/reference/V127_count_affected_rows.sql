-- CHỈ ĐỌC. Đếm dữ liệu mà V127 sẽ xoá. Chạy trước khi áp migration trên database thật.
SELECT N'Đánh giá đơn sẽ xoá' AS noi_dung, COUNT(*) AS so_dong FROM dbo.sales_record WHERE record_type = 'Rating'
UNION ALL
SELECT N'Quyền EvidenceReviewer sẽ xoá', COUNT(*) FROM dbo.user_record WHERE record_type = 'Role' AND role_code = 'EvidenceReviewer'
UNION ALL
SELECT N'Thành viên Staff sẽ xoá', COUNT(*) FROM dbo.operator_member WHERE member_role = 'Staff';

-- Các tài khoản bị ảnh hưởng và vai trò còn lại sau khi chạy (trống = không còn vai trò nào).
SELECT u.email, u.status,
       CASE WHEN EXISTS (SELECT 1 FROM dbo.user_record r WHERE r.user_id = u.user_id AND r.record_type = 'Role' AND r.role_code = 'EvidenceReviewer') THEN 1 ELSE 0 END AS mat_quyen_reviewer,
       CASE WHEN m.user_id IS NOT NULL THEN 1 ELSE 0 END AS mat_quyen_nhan_vien_trai,
       (SELECT STRING_AGG(r.role_code, ', ') FROM dbo.user_record r
        WHERE r.user_id = u.user_id AND r.record_type = 'Role' AND r.role_code <> 'EvidenceReviewer'
          AND NOT (r.role_code = 'OperatorMember' AND m.user_id IS NOT NULL)) AS vai_tro_con_lai
FROM dbo.app_user u
LEFT JOIN dbo.operator_member m ON m.user_id = u.user_id AND m.member_role = 'Staff'
WHERE m.user_id IS NOT NULL
   OR EXISTS (SELECT 1 FROM dbo.user_record r WHERE r.user_id = u.user_id AND r.record_type = 'Role' AND r.role_code = 'EvidenceReviewer')
ORDER BY u.email;
