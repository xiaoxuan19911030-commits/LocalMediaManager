-- Add independent categories for user-managed custom actors.
-- Additive migration: preserves all existing Actors and MovieActors rows.
CREATE TABLE IF NOT EXISTS ActorCategories (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    NormalizedName TEXT NOT NULL COLLATE NOCASE UNIQUE,
    SortOrder INTEGER NOT NULL DEFAULT 0,
    IsSystem INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

ALTER TABLE Actors ADD COLUMN Source TEXT NOT NULL DEFAULT 'Scraper';
ALTER TABLE Actors ADD COLUMN CategoryId INTEGER REFERENCES ActorCategories(Id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS IX_Actors_CategoryId ON Actors(CategoryId);
CREATE INDEX IF NOT EXISTS IX_Actors_Source_CategoryId ON Actors(Source, CategoryId);

INSERT OR IGNORE INTO ActorCategories(Name, NormalizedName, SortOrder, IsSystem, CreatedAt, UpdatedAt) VALUES
    ('国产网红 / 博主', '国产网红 / 博主', 0, 0, datetime('now'), datetime('now')),
    ('探花 / 厂牌', '探花 / 厂牌', 1, 0, datetime('now'), datetime('now')),
    ('欧美博主 / 演员', '欧美博主 / 演员', 2, 0, datetime('now'), datetime('now')),
    ('其他', '其他', 3, 0, datetime('now'), datetime('now'));

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '40')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
