-- V055 — Khoang gia tham khao va sai so MAPE tren quy cach va chao gia (BR-039, BR-040, BR-041, F-02).
-- Chi them cot nullable tren bang gop dbo.offer_record: Specification giu goi y hien hanh, Offer luu ban chup luc dat gia.

ALTER TABLE dbo.offer_record ADD
    ref_min_price_per_kg DECIMAL(18,0) NULL,
    ref_max_price_per_kg DECIMAL(18,0) NULL,
    ref_mape_pct         DECIMAL(5,2)  NULL;
GO

ALTER TABLE dbo.offer_record ADD CONSTRAINT ck_offer_record_ref_price_range
    CHECK (
        (ref_min_price_per_kg IS NULL AND ref_max_price_per_kg IS NULL)
        OR (ref_min_price_per_kg IS NOT NULL AND ref_max_price_per_kg IS NOT NULL
            AND ref_min_price_per_kg > 0 AND ref_max_price_per_kg >= ref_min_price_per_kg)
    );
GO

ALTER TABLE dbo.offer_record ADD CONSTRAINT ck_offer_record_ref_mape
    CHECK (ref_mape_pct IS NULL OR (ref_mape_pct >= 0 AND ref_mape_pct <= 100));
GO

-- Khoang gia tham khao mua vu theo loai cua, size va hang (don vi: VND/kg nguyen, tang dan theo size va hang).
;WITH base_prices AS (
    SELECT
        offer_record_id,
        CASE crab_type
            WHEN 'FatteningMudCrab' THEN 340000
            WHEN 'YoungFemaleCrab'  THEN 420000
            WHEN 'RoeCrab'          THEN 520000
            WHEN 'OilRoeCrab'       THEN 620000
            ELSE 340000
        END
        + CASE size_code
            WHEN 'OUT' THEN -60000
            WHEN 'M'   THEN 0
            WHEN 'L'   THEN 50000
            WHEN 'XL'  THEN 110000
            ELSE 0
        END
        + CASE grade_code
            WHEN 'SPECIAL' THEN 40000
            ELSE 0
        END AS low_vnd,
        CASE crab_type
            WHEN 'FatteningMudCrab' THEN CAST(8.40 AS DECIMAL(5,2))
            WHEN 'YoungFemaleCrab'  THEN CAST(9.10 AS DECIMAL(5,2))
            WHEN 'RoeCrab'          THEN CAST(9.80 AS DECIMAL(5,2))
            WHEN 'OilRoeCrab'       THEN CAST(10.60 AS DECIMAL(5,2))
            ELSE CAST(9.00 AS DECIMAL(5,2))
        END AS mape_pct
    FROM dbo.offer_record
    WHERE record_type = 'Specification'
)
UPDATE s
SET
    s.ref_min_price_per_kg = b.low_vnd,
    s.ref_max_price_per_kg = b.low_vnd + 60000,
    s.ref_mape_pct = b.mape_pct
FROM dbo.offer_record s
JOIN base_prices b ON b.offer_record_id = s.offer_record_id;
GO

UPDATE o
SET
    o.ref_min_price_per_kg = s.ref_min_price_per_kg,
    o.ref_max_price_per_kg = s.ref_max_price_per_kg,
    o.ref_mape_pct = s.ref_mape_pct
FROM dbo.offer_record o
JOIN dbo.offer_record s ON s.offer_record_id = o.spec_id AND s.record_type = 'Specification'
WHERE o.record_type = 'Offer' AND o.ref_min_price_per_kg IS NULL;
GO
