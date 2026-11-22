-- Add reverse-relation, user-state, task-queue, primary-video, and normalized-code
-- indexes to accelerate search, filtering, dashboard counts, and neighbor lookup.
-- Index-only migration: never modifies or deletes user data.
CREATE INDEX IF NOT EXISTS IX_MovieStudios_StudioId ON MovieStudios(StudioId, MovieId);
CREATE INDEX IF NOT EXISTS IX_MovieSeries_SeriesId ON MovieSeries(SeriesId, MovieId);
CREATE INDEX IF NOT EXISTS IX_MovieDirectors_DirectorId ON MovieDirectors(DirectorId, MovieId);
CREATE INDEX IF NOT EXISTS IX_UserMovieState_Rating ON UserMovieState(HasUserRating, UserRating, MovieId);
CREATE INDEX IF NOT EXISTS IX_UserMovieState_Played ON UserMovieState(PlayCount, LastPlayedAt, MovieId);
CREATE INDEX IF NOT EXISTS IX_Tasks_Status_Id ON Tasks(Status, Id);
CREATE INDEX IF NOT EXISTS IX_MediaFiles_PrimaryVideo ON MediaFiles(MovieId, ExistsState) WHERE IsPrimary=1 AND MediaType='Video';
CREATE INDEX IF NOT EXISTS IX_Movies_ImportedAt_Id ON Movies(ImportedAt DESC, Id DESC);
CREATE INDEX IF NOT EXISTS IX_Movies_NormalizedCodeCompact ON Movies(lower(replace(replace(replace(COALESCE(Code,''),'-',''),'_',''),' ','')));
INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '37') ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
