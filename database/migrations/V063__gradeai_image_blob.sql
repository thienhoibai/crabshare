CREATE TABLE dbo.gradeai_image_blob (
    image_uri NVARCHAR(450) COLLATE Latin1_General_100_BIN2 NOT NULL
        CONSTRAINT pk_gradeai_image_blob PRIMARY KEY,
    image_bytes VARBINARY(MAX) NOT NULL,
    CONSTRAINT ck_gradeai_image_blob_size CHECK (DATALENGTH(image_bytes) BETWEEN 1 AND 15728640)
);
GO
