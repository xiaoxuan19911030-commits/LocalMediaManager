-- Issue #39: Independent lightweight deleted movie history ledger for re-download prevention
-- and browser extension code status checks (owned / deleted / not_owned).
CREATE TABLE IF NOT EXISTS DeletedMovieHistory(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    NormalizedCode TEXT NOT NULL UNIQUE,
    DisplayCode TEXT NOT NULL,
    Title TEXT NOT NULL DEFAULT '',
    Actors TEXT NOT NULL DEFAULT '',
    LastRating REAL,
    LibraryName TEXT NOT NULL DEFAULT '',
    SourceLibraryType TEXT NOT NULL DEFAULT 'Standard',
    Reason TEXT NOT NULL DEFAULT '',
    DeletedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_DeletedMovieHistory_DeletedAt
    ON DeletedMovieHistory(DeletedAt DESC, Id DESC);
CREATE INDEX IF NOT EXISTS IX_DeletedMovieHistory_DisplayCode
    ON DeletedMovieHistory(DisplayCode);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '51')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
