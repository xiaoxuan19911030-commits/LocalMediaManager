ALTER TABLE MediaFiles ADD COLUMN RenamedByLmm INTEGER NOT NULL DEFAULT 0 CHECK (RenamedByLmm IN (0,1));
ALTER TABLE MediaFiles ADD COLUMN OriginalFileName TEXT;
ALTER TABLE MediaFiles ADD COLUMN ManagedFileName TEXT;

CREATE INDEX IF NOT EXISTS IX_MediaFiles_FileHash
    ON MediaFiles(FileHash);

CREATE INDEX IF NOT EXISTS IX_MediaFiles_ManagedFileName
    ON MediaFiles(ManagedFileName COLLATE NOCASE);

INSERT INTO DatabaseMetadata(Key, Value)
VALUES('SchemaVersion', '20')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
