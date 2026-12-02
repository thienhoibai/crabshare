-- V060: lưu tọa độ trại chính trên dbo.operator và nhiều ảnh cơ sở nuôi (1–5 ảnh) trong bảng gộp dbo.party_record (record_type = 'FarmPhoto').
-- Không tạo thêm bảng mới (giữ nguyên 40 bảng).

ALTER TABLE dbo.operator ADD farm_latitude DECIMAL(9,6) NULL;
ALTER TABLE dbo.operator ADD farm_longitude DECIMAL(9,6) NULL;
GO

ALTER TABLE dbo.operator ADD CONSTRAINT ck_operator_farm_coords CHECK (
    (farm_latitude IS NULL AND farm_longitude IS NULL)
    OR (farm_latitude >= -90 AND farm_latitude <= 90 AND farm_longitude >= -180 AND farm_longitude <= 180)
);
GO

ALTER TABLE dbo.party_record DROP CONSTRAINT ck_party_record_record_type;
ALTER TABLE dbo.party_record ADD CONSTRAINT ck_party_record_record_type
    CHECK (record_type IN ('Site', 'Role', 'RelatedParty', 'Document', 'FarmPhoto'));
ALTER TABLE dbo.party_record ADD CONSTRAINT ck_party_record_farm_photo_required
    CHECK (record_type <> 'FarmPhoto' OR (party_id IS NOT NULL AND legacy_id IS NOT NULL AND file_uri IS NOT NULL AND uploaded_at IS NOT NULL));
GO

CREATE INDEX ix_party_record_farm_photo
    ON dbo.party_record (legacy_id, party_record_id)
    WHERE record_type = 'FarmPhoto' AND removed_at IS NULL;
GO

INSERT INTO dbo.party_record (record_type, legacy_id, party_id, file_uri, uploaded_by, uploaded_at)
SELECT 'FarmPhoto', o.operator_id, o.party_id, o.farm_photo_uri,
       (SELECT TOP 1 m.user_id FROM dbo.operator_member m WHERE m.operator_id = o.operator_id ORDER BY CASE WHEN m.member_role = 'Owner' THEN 0 ELSE 1 END, m.user_id),
       o.updated_at
FROM dbo.operator o
WHERE o.farm_photo_uri IS NOT NULL AND o.party_id IS NOT NULL;
GO
