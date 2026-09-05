ALTER TABLE RemotePairingRequests ADD COLUMN ConfirmationCode TEXT;
CREATE INDEX IF NOT EXISTS IX_RemotePairingRequests_Recent ON RemotePairingRequests(CreatedAt DESC, Status);
INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '22') ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
