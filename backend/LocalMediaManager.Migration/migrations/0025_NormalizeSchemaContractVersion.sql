-- Migration 0024 had two shipped historical bodies. Normalize their independent
-- schema contract marker without changing the migration history or user data.
INSERT INTO DatabaseMetadata(Key, Value)
VALUES('SchemaVersion', '23')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
