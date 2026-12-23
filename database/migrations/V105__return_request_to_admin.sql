-- Khách trả cả chuyến vì lỗi của trại mà trại quá hạn trả lời: chuyển Quản trị viên quyết (Escalated); không chấp nhận thì khách phải nhận hàng (ReturnDenied).
DECLARE @name sysname = (
    SELECT cc.name FROM sys.check_constraints cc
    JOIN sys.columns c ON c.object_id = cc.parent_object_id AND c.column_id = cc.parent_column_id
    WHERE cc.parent_object_id = OBJECT_ID('dbo.shipment_agreement') AND c.name = 'status');
IF @name IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(400) = N'ALTER TABLE dbo.shipment_agreement DROP CONSTRAINT ' + QUOTENAME(@name);
    EXEC sp_executesql @sql;
END
GO
ALTER TABLE dbo.shipment_agreement ADD CONSTRAINT ck_shipment_agreement_status
    CHECK (status IN ('Pending','Agreed','Disputed','Cancelled','Escalated','ReturnDenied'));
GO
