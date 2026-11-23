-- Add manual tag exclusion memory, manual edit locks, and recommendation feedback.
CREATE TABLE IF NOT EXISTS MovieTagExclusions (
    MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE CASCADE,
    TagId INTEGER NOT NULL REFERENCES Tags(Id) ON DELETE CASCADE,
    CreatedAt TEXT NOT NULL,
    PRIMARY KEY (MovieId, TagId)
);

CREATE INDEX IF NOT EXISTS IX_MovieTagExclusions_TagId
    ON MovieTagExclusions(TagId);

CREATE TABLE IF NOT EXISTS MovieManualEdits (
    MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE CASCADE,
    FieldName TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    PRIMARY KEY (MovieId, FieldName)
);

CREATE TABLE IF NOT EXISTS RecommendationFeedback (
    MovieId INTEGER PRIMARY KEY REFERENCES Movies(Id) ON DELETE CASCADE,
    Action TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS IX_RecommendationFeedback_Action
    ON RecommendationFeedback(Action);

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '39')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
