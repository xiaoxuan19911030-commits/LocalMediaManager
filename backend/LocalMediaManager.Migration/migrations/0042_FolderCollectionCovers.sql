-- Persist user-selected representative episode cover for each Folder Collection.
CREATE TABLE IF NOT EXISTS FolderCollectionCovers (
    LibraryId INTEGER NOT NULL,
    FolderKey TEXT NOT NULL,
    CoverMovieId INTEGER NOT NULL,
    UpdatedAt TEXT NOT NULL,
    PRIMARY KEY (LibraryId, FolderKey),
    FOREIGN KEY (LibraryId) REFERENCES Libraries(Id) ON DELETE CASCADE,
    FOREIGN KEY (CoverMovieId) REFERENCES Movies(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS IX_FolderCollectionCovers_CoverMovieId
    ON FolderCollectionCovers(CoverMovieId);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '42')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
