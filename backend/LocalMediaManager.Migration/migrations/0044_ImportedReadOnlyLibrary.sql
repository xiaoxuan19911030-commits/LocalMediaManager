-- Add read-only sidecar library flag for pre-organized Emby/MDCX/Kodi directories.
-- LibraryType remains Standard/Local for backward schema compatibility; IsReadOnlySidecar
-- marks read-only libraries where original media files are never modified, moved, or deleted.
ALTER TABLE Libraries ADD COLUMN IsReadOnlySidecar INTEGER NOT NULL DEFAULT 0
    CHECK (IsReadOnlySidecar IN (0,1));

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '44')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
