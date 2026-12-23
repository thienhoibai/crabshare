-- V103 — Giờ xe của trại tới điểm hẹn. Trại tự giao: bấm "Đã tới điểm hẹn" rồi mới cân lần hai và lập biên bản nghiệm thu.
ALTER TABLE dbo.delivery_record ADD arrived_at DATETIMEOFFSET(3) NULL;
GO
ALTER TABLE dbo.delivery_record ADD CONSTRAINT ck_shipment_arrived_at CHECK (arrived_at IS NULL OR (record_type = 'Shipment' AND dispatched_at IS NOT NULL AND arrived_at >= dispatched_at));
GO
-- Chuyến đã có biên bản trước khi có nút này: lấy giờ trại lập biên bản để không phải bấm lại.
UPDATE s SET arrived_at = a.operator_recorded_at
FROM dbo.delivery_record s JOIN dbo.delivery_record a ON a.record_type = 'Acceptance' AND a.shipment_id = s.delivery_record_id
WHERE s.record_type = 'Shipment' AND s.dispatched_at IS NOT NULL AND a.operator_recorded_at >= s.dispatched_at;
GO
