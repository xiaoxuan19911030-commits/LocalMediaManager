-- Add targeted covering and partial indexes for task logs, favorites,
-- playback history, and video size sorting.
-- Index-only migration: never modifies or deletes user data.
CREATE INDEX IF NOT EXISTS IX_TaskLogs_TaskId_Id ON TaskLogs(TaskId, Id DESC);
CREATE INDEX IF NOT EXISTS IX_UserMovieState_FavoritesUpdated ON UserMovieState(UpdatedAt DESC, MovieId DESC) WHERE HasUserRating=1 AND UserRating>=1 AND UserRating<=5;
CREATE INDEX IF NOT EXISTS IX_UserMovieState_PlayedRecent ON UserMovieState(LastPlayedAt DESC, MovieId DESC) WHERE PlayCount>0;
CREATE INDEX IF NOT EXISTS IX_MediaFiles_VideoSize ON MediaFiles(MovieId, FileSize) WHERE MediaType='Video' AND ExistsState<>'Missing';
CREATE INDEX IF NOT EXISTS IX_MovieActors_ActorId_MovieId ON MovieActors(ActorId, MovieId);
CREATE INDEX IF NOT EXISTS IX_MovieTags_TagId_MovieId ON MovieTags(TagId, MovieId);
CREATE INDEX IF NOT EXISTS IX_MovieGenres_GenreId_MovieId ON MovieGenres(GenreId, MovieId);
INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '38') ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
