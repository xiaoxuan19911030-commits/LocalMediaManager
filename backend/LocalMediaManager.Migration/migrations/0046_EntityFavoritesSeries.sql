-- Extend UserEntityFavorites CHECK constraint to allow 'series' while preserving all existing rows.
CREATE TABLE UserEntityFavorites_new (
    EntityType TEXT NOT NULL CHECK (EntityType IN ('actor', 'genre', 'studio', 'director', 'series')),
    EntityId INTEGER NOT NULL,
    CreatedAt TEXT NOT NULL,
    PRIMARY KEY (EntityType, EntityId)
);

INSERT OR IGNORE INTO UserEntityFavorites_new(EntityType, EntityId, CreatedAt)
SELECT EntityType, EntityId, CreatedAt
  FROM UserEntityFavorites;

DROP TABLE UserEntityFavorites;
ALTER TABLE UserEntityFavorites_new RENAME TO UserEntityFavorites;

CREATE INDEX IF NOT EXISTS IX_UserEntityFavorites_Type_CreatedAt
    ON UserEntityFavorites(EntityType, CreatedAt DESC);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '46')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
