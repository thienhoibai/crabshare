-- V112 — Hồ sơ mốc giải ngân giữa vụ chốt tại lần gửi (quyết định 1A). Mỗi lần gửi hoặc gửi lại là một phiên bản, không sửa.
-- Số V110 và V111 dành cho hai nhánh khác đang dở (lịch thăm giữa vụ, ngoại lệ QC thu hoạch).
IF OBJECT_ID(N'dbo.tranche_dossier', N'U') IS NULL
CREATE TABLE dbo.tranche_dossier (
    dossier_id         BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_tranche_dossier PRIMARY KEY,
    payment_record_id  BIGINT NOT NULL CONSTRAINT fk_tranche_dossier_tranche REFERENCES dbo.payment_record(payment_record_id),
    batch_id           BIGINT NOT NULL CONSTRAINT fk_tranche_dossier_batch REFERENCES dbo.batch(batch_id),
    version_no         INT NOT NULL,
    submitted_by       BIGINT NOT NULL CONSTRAINT fk_tranche_dossier_user REFERENCES dbo.app_user(user_id),
    submitted_at       DATETIMEOFFSET(3) NOT NULL,
    first_submitted_at DATETIMEOFFSET(3) NOT NULL,
    source             VARCHAR(16) NOT NULL CONSTRAINT ck_tranche_dossier_source CHECK (source IN ('Submitted', 'Reconstructed')),
    snapshot_json      NVARCHAR(MAX) NOT NULL CONSTRAINT ck_tranche_dossier_json CHECK (ISJSON(snapshot_json) = 1),
    CONSTRAINT uq_tranche_dossier_version UNIQUE (payment_record_id, version_no)
);
GO
