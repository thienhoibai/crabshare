-- V068: đồng bộ các hồ sơ hộ nuôi (dbo.operator) bị lệch trạng thái khi Admin đã xác minh đối tác và bật vai trò Người nuôi trên trang Đối tác.
-- Không chạm dbo.audit_log để giữ nguyên chuỗi băm SHA-256.

UPDATE o
SET o.status = 'Approved',
    o.approved_slot_capacity = CASE WHEN o.approved_slot_capacity > 0 THEN o.approved_slot_capacity ELSE 1000000 END,
    o.approved_at = COALESCE(o.approved_at, p.verified_at, r.updated_at, SYSUTCDATETIME()),
    o.approved_by = COALESCE(o.approved_by, p.verified_by),
    o.updated_at = SYSUTCDATETIME()
FROM dbo.operator o
INNER JOIN dbo.party p ON p.party_id = o.party_id
INNER JOIN dbo.party_record r
    ON r.party_id = o.party_id
   AND r.record_type = 'Role'
   AND r.role_type = 'Farmer'
   AND r.valid_to IS NULL
   AND r.status = 'Active'
WHERE o.status = 'Submitted'
  AND p.verification_status = 'Verified';
GO

INSERT INTO dbo.party_record (
    record_type, party_id, site_code, site_type, name, address_line,
    latitude, longitude, is_default, status, created_at, updated_at
)
SELECT
    'Site', o.party_id, 'TRAI-01', 'Farm', LEFT(o.legal_name, 150), o.farm_address,
    o.farm_latitude, o.farm_longitude, 1, 'Active', SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.operator o
WHERE o.status = 'Approved'
  AND o.party_id IS NOT NULL
  AND NOT EXISTS (
      SELECT 1
      FROM dbo.party_record s
      WHERE s.party_id = o.party_id
        AND s.record_type = 'Site'
        AND ((s.site_type = 'Farm' AND s.status = 'Active') OR s.site_code = 'TRAI-01')
  );
GO

UPDATE o
SET o.status = 'Rejected',
    o.updated_at = SYSUTCDATETIME()
FROM dbo.operator o
INNER JOIN dbo.party p ON p.party_id = o.party_id
WHERE o.status = 'Submitted'
  AND p.verification_status = 'Rejected'
  AND NOT EXISTS (
      SELECT 1
      FROM dbo.party_record r
      WHERE r.party_id = o.party_id
        AND r.record_type = 'Role'
        AND r.role_type = 'Farmer'
        AND r.valid_to IS NULL
        AND r.status = 'Active'
  );
GO
