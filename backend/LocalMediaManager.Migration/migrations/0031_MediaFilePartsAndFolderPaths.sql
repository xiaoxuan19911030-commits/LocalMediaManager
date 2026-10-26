-- Persist scan-time media semantics without changing existing movie identity.
-- LibraryType remains Standard/Local for backward compatibility; IsFolder
-- distinguishes the new folder browsing mode from the existing Local mode.
ALTER TABLE Libraries ADD COLUMN IsFolder INTEGER NOT NULL DEFAULT 0
    CHECK (IsFolder IN (0,1));

ALTER TABLE MediaFiles ADD COLUMN PartIndex INTEGER
    CHECK (PartIndex IS NULL OR PartIndex >= 1);
ALTER TABLE MediaFiles ADD COLUMN Edition TEXT;
ALTER TABLE MediaFiles ADD COLUMN FolderRelativePath TEXT;

CREATE INDEX IF NOT EXISTS IX_MediaFiles_MovieId_PartIndex
    ON MediaFiles(MovieId, PartIndex, Id);
CREATE INDEX IF NOT EXISTS IX_MediaFiles_FolderRelativePath
    ON MediaFiles(LibraryId, FolderRelativePath COLLATE NOCASE);

INSERT INTO DatabaseMetadata(Key, Value)
VALUES('SchemaVersion', '31')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
