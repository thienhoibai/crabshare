-- Thêm Lô demo WF-04 còn thiếu (theo WF04__two_demo_lots.sql), giữ nguyên các Lô đang có. Chạy bằng sqlcmd trong thư mục database/seed.
EXEC sp_set_session_context N'wf04_add_only', 1;
GO
:r WF04__two_demo_lots.sql
