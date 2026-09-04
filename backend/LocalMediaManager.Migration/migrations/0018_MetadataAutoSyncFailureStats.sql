CREATE TABLE MetadataAutoSyncFailureStats (
    MovieId INTEGER PRIMARY KEY REFERENCES Movies(Id) ON DELETE CASCADE,
    AutoSyncAttemptCount INTEGER NOT NULL DEFAULT 0,
    ResourceFailureCount INTEGER NOT NULL DEFAULT 0,
    ConsecutiveFailureKind TEXT,
    ConsecutiveSameReasonCount INTEGER NOT NULL DEFAULT 0,
    LastFailureMessage TEXT,
    LastAutoSyncAt TEXT,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE INDEX IX_MetadataAutoSyncFailureStats_Suppressed
    ON MetadataAutoSyncFailureStats(ConsecutiveSameReasonCount, UpdatedAt DESC);

INSERT OR IGNORE INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES
('metadata.metatube.skipRepeatedResourceFailures','true','boolean',strftime('%Y-%m-%dT%H:%M:%fZ','now'));
