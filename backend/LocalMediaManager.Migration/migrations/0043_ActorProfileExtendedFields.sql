-- Add extended actor profile fields: measurements (B/W/H), blood type, debut date, and source homepage URL.
ALTER TABLE Actors ADD COLUMN Measurements TEXT;
ALTER TABLE Actors ADD COLUMN BloodType TEXT;
ALTER TABLE Actors ADD COLUMN DebutDate TEXT;
ALTER TABLE Actors ADD COLUMN SourceUrl TEXT;

INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '43')
ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
