-- Track actor avatar fetch outcome so batch completion skips actors with no remote avatar
-- or placeholder-only images, while explicit per-actor retry remains allowed.
ALTER TABLE Actors ADD COLUMN AvatarFetchStatus TEXT NOT NULL DEFAULT 'Unknown';
ALTER TABLE Actors ADD COLUMN AvatarFetchReason TEXT;
ALTER TABLE Actors ADD COLUMN AvatarCheckedAt TEXT;

CREATE INDEX IF NOT EXISTS IX_Actors_AvatarFetchStatus ON Actors(AvatarFetchStatus);
CREATE INDEX IF NOT EXISTS IX_Tasks_CurrentMovieId_TaskType_Id ON Tasks(CurrentMovieId, TaskType, Id DESC);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '41')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
