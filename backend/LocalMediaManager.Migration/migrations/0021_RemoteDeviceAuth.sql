CREATE TABLE IF NOT EXISTS RemoteDevices (
    DeviceId TEXT PRIMARY KEY,
    DeviceName TEXT NOT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Active','Revoked')),
    CreatedAt TEXT NOT NULL,
    LastUsedAt TEXT,
    RevokedAt TEXT
);

CREATE TABLE IF NOT EXISTS RemotePairingRequests (
    PairingId TEXT PRIMARY KEY,
    DeviceCodeHash TEXT NOT NULL UNIQUE,
    UserCodeHash TEXT NOT NULL UNIQUE,
    DeviceName TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    ExpiresAt TEXT NOT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Pending','Approved','Rejected','Completed','Expired')),
    ApprovedAt TEXT,
    RejectedAt TEXT,
    CompletedAt TEXT,
    DeviceId TEXT REFERENCES RemoteDevices(DeviceId)
);

CREATE TABLE IF NOT EXISTS RemoteTokenFamilies (
    FamilyId TEXT PRIMARY KEY,
    DeviceId TEXT NOT NULL REFERENCES RemoteDevices(DeviceId) ON DELETE CASCADE,
    CreatedAt TEXT NOT NULL,
    RevokedAt TEXT
);

CREATE TABLE IF NOT EXISTS RemoteRefreshTokens (
    TokenId TEXT PRIMARY KEY,
    FamilyId TEXT NOT NULL REFERENCES RemoteTokenFamilies(FamilyId) ON DELETE CASCADE,
    TokenHash TEXT NOT NULL UNIQUE,
    CreatedAt TEXT NOT NULL,
    ExpiresAt TEXT NOT NULL,
    UsedAt TEXT,
    RevokedAt TEXT
);

CREATE TABLE IF NOT EXISTS RemoteAccessTokens (
    TokenId TEXT PRIMARY KEY,
    FamilyId TEXT NOT NULL REFERENCES RemoteTokenFamilies(FamilyId) ON DELETE CASCADE,
    DeviceId TEXT NOT NULL REFERENCES RemoteDevices(DeviceId) ON DELETE CASCADE,
    TokenHash TEXT NOT NULL UNIQUE,
    CreatedAt TEXT NOT NULL,
    ExpiresAt TEXT NOT NULL,
    RevokedAt TEXT
);

CREATE INDEX IF NOT EXISTS IX_RemotePairingRequests_Status ON RemotePairingRequests(Status, ExpiresAt);
CREATE INDEX IF NOT EXISTS IX_RemoteAccessTokens_Hash ON RemoteAccessTokens(TokenHash);
CREATE INDEX IF NOT EXISTS IX_RemoteRefreshTokens_Hash ON RemoteRefreshTokens(TokenHash);
CREATE INDEX IF NOT EXISTS IX_RemoteTokenFamilies_Device ON RemoteTokenFamilies(DeviceId);
INSERT INTO DatabaseMetadata(Key, Value) VALUES('SchemaVersion', '21') ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
