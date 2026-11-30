-- Email is committed with the quote/order, then delivered asynchronously.
CREATE TABLE dbo.preorder_delivery_quote_email (
    email_id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_delivery_quote_email PRIMARY KEY,
    quote_id bigint NOT NULL REFERENCES dbo.sales_record(sales_record_id),
    event_type nvarchar(20) NOT NULL,
    recipient_user_id bigint NOT NULL REFERENCES dbo.app_user(user_id),
    recipient_email nvarchar(256) NOT NULL,
    subject nvarchar(250) NOT NULL,
    html_body nvarchar(max) NOT NULL,
    text_body nvarchar(max) NOT NULL,
    status nvarchar(12) NOT NULL DEFAULT 'Pending',
    attempts int NOT NULL DEFAULT 0,
    next_attempt_at datetimeoffset NOT NULL,
    lease_until datetimeoffset NULL,
    lease_token uniqueidentifier NULL,
    last_error nvarchar(120) NULL,
    created_at datetimeoffset NOT NULL,
    sent_at datetimeoffset NULL,
    CONSTRAINT UQ_delivery_quote_email_event UNIQUE(quote_id,event_type,recipient_user_id),
    CONSTRAINT CK_delivery_quote_email_status CHECK(status IN ('Pending','Sending','Retry','Sent','Skipped','Failed')),
    CONSTRAINT CK_delivery_quote_email_event CHECK(event_type IN ('Requested','Offered','Declined','Accepted'))
);
CREATE INDEX IX_delivery_quote_email_dispatch ON dbo.preorder_delivery_quote_email(status,next_attempt_at,lease_until);
GO
