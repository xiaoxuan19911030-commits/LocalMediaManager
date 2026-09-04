ALTER TABLE Libraries ADD COLUMN SourceType TEXT NOT NULL DEFAULT 'LocalStorage'
    CHECK (SourceType IN ('LocalStorage', 'RemoteMount'));

ALTER TABLE Libraries ADD COLUMN AvailabilityStatus TEXT NOT NULL DEFAULT 'Online'
    CHECK (AvailabilityStatus IN ('Online', 'Offline'));

ALTER TABLE Libraries ADD COLUMN LastAvailabilityCheckAt TEXT;
ALTER TABLE Libraries ADD COLUMN LastAvailabilityError TEXT;

CREATE INDEX IX_Libraries_SourceType_AvailabilityStatus
    ON Libraries(SourceType, AvailabilityStatus);

INSERT INTO DatabaseMetadata(Key, Value)
VALUES('SchemaVersion', '19')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
