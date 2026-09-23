CREATE INDEX IF NOT EXISTS IX_MovieGenres_GenreId ON MovieGenres(GenreId);
INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '23') ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
