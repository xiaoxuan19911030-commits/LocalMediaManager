-- User favorites for actors, genres (synced tags), studios, and directors.
-- Kept in a separate table so metadata re-sync / NFO import never overwrites user favorites.
CREATE TABLE IF NOT EXISTS UserEntityFavorites (
    EntityType TEXT NOT NULL CHECK (EntityType IN ('actor', 'genre', 'studio', 'director')),
    EntityId INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    PRIMARY KEY (EntityType, EntityId)
);
CREATE INDEX IF NOT EXISTS IX_UserEntityFavorites_Type_CreatedAt
    ON UserEntityFavorites(EntityType, CreatedAt DESC);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '45')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
