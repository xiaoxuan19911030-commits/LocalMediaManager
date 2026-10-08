-- Supports the exact lower(trim(...)) duplicate predicates used by ProductReader.
-- This migration only creates indexes; it does not rewrite or remove user data.
CREATE INDEX IF NOT EXISTS IX_Movies_NormalizedCodeExpression
    ON Movies(lower(trim(Code)));

CREATE INDEX IF NOT EXISTS IX_MediaFiles_NormalizedFileHashExpression
    ON MediaFiles(lower(trim(FileHash)));
