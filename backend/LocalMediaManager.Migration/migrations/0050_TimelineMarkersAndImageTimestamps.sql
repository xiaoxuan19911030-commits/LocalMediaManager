-- Issue #32: Image capture timestamps and player timeline markers.
ALTER TABLE Images ADD COLUMN CaptureSeconds REAL;

CREATE TABLE IF NOT EXISTS MovieTimelineMarkers(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE CASCADE,
    MediaFileId INTEGER REFERENCES MediaFiles(Id) ON DELETE SET NULL,
    PositionSeconds REAL NOT NULL CHECK(PositionSeconds >= 0),
    Label TEXT NOT NULL DEFAULT '',
    Color TEXT NOT NULL DEFAULT '',
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_MovieTimelineMarkers_MovieId_Position
    ON MovieTimelineMarkers(MovieId, PositionSeconds, Id);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '50')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
