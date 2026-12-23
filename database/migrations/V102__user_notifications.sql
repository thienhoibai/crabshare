-- Thông báo trên web của từng người dùng. Dùng lại bảng user_record (record_type = 'Notification'), không tạo bảng mới.
ALTER TABLE dbo.user_record ADD
    notice_category NVARCHAR(60) NULL,
    notice_title NVARCHAR(250) NULL,
    notice_body NVARCHAR(1500) NULL,
    notice_link VARCHAR(300) NULL,
    notice_tone VARCHAR(12) NULL,
    dedupe_key VARCHAR(150) NULL,
    read_at DATETIMEOFFSET(3) NULL;
GO
ALTER TABLE dbo.user_record DROP CONSTRAINT ck_user_record_record_type;
ALTER TABLE dbo.user_record ADD CONSTRAINT ck_user_record_record_type
    CHECK (record_type IN ('Role', 'Address', 'KycCheck', 'KycHandoff', 'PayoutAccount', 'Notification'));
ALTER TABLE dbo.user_record ADD CONSTRAINT ck_user_record_notification_required
    CHECK (record_type <> 'Notification' OR (user_id IS NOT NULL AND notice_title IS NOT NULL AND notice_body IS NOT NULL AND created_at IS NOT NULL));
GO
-- Màn hình hỏi thông báo mới mỗi 10 giây nên truy vấn đó phải đọc thẳng từ chỉ mục.
CREATE INDEX ix_notification_user ON dbo.user_record (user_id, user_record_id DESC) INCLUDE (read_at) WHERE record_type = 'Notification';
CREATE INDEX ix_notification_unread ON dbo.user_record (user_id) INCLUDE (read_at) WHERE record_type = 'Notification' AND read_at IS NULL;
-- Mỗi sự kiện chỉ báo một lần cho một người, kể cả khi thao tác được gửi lại.
CREATE UNIQUE INDEX ux_notification_dedupe ON dbo.user_record (user_id, dedupe_key) WHERE record_type = 'Notification' AND dedupe_key IS NOT NULL;
GO
