-- V108: Admin chỉ rõ phần nào của Lô sai (kế hoạch, chi phí, giá bán, chia lời) kèm góp ý từng phần.
-- rejection_reason vẫn giữ câu tóm tắt; Lô bị trả về trước đây không có góp ý từng phần nên để trống.
ALTER TABLE dbo.batch ADD review_issues NVARCHAR(MAX) NULL
    CONSTRAINT ck_batch_review_issues CHECK (review_issues IS NULL OR ISJSON(review_issues) = 1);
GO
