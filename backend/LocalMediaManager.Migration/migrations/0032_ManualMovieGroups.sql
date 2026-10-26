-- Manual movie groups keep Movie rows and MediaFiles intact.  The relation is
-- purely for presentation/selection and is deliberately separate from the
-- duplicate-delete workflow.
CREATE TABLE MovieGroups (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    CanonicalMovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE RESTRICT,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE TABLE MovieGroupMembers (
    GroupId INTEGER NOT NULL REFERENCES MovieGroups(Id) ON DELETE CASCADE,
    MovieId INTEGER NOT NULL UNIQUE REFERENCES Movies(Id) ON DELETE RESTRICT,
    SortOrder INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    PRIMARY KEY(GroupId, MovieId)
);

CREATE INDEX IX_MovieGroupMembers_Group ON MovieGroupMembers(GroupId, SortOrder, MovieId);
CREATE INDEX IX_MovieGroups_Canonical ON MovieGroups(CanonicalMovieId);

INSERT INTO DatabaseMetadata(Key, Value)
VALUES('SchemaVersion', '32')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
