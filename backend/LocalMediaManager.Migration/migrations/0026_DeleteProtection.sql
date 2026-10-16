-- Durable state for existing DeleteMedia tasks; no independent queue.
CREATE TABLE DeleteProtections (
 ProtectionKey TEXT PRIMARY KEY,
 MovieId INTEGER UNIQUE,
 ResourceId INTEGER UNIQUE REFERENCES RetainedResources(Id) ON DELETE RESTRICT,
 TaskId INTEGER NOT NULL REFERENCES Tasks(Id) ON DELETE RESTRICT,
 PlanJson TEXT NOT NULL CHECK(json_valid(PlanJson)),
 BackupPath TEXT NOT NULL,
 CreatedAt TEXT NOT NULL,
 CHECK((MovieId IS NOT NULL) <> (ResourceId IS NOT NULL))
);
CREATE INDEX IX_DeleteProtections_Task ON DeleteProtections(TaskId);
CREATE TABLE DeleteProtectedPaths (
 Path TEXT PRIMARY KEY,
 ProtectionKey TEXT NOT NULL REFERENCES DeleteProtections(ProtectionKey) ON DELETE CASCADE
);
CREATE INDEX IX_DeleteProtectedPaths_Movie ON DeleteProtectedPaths(ProtectionKey);
CREATE TRIGGER DeleteProtection_TaskDelete BEFORE DELETE ON Tasks
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE TaskId=OLD.Id)
BEGIN SELECT RAISE(ABORT,'Unfinished deletion: retain task and recovery evidence'); END;
CREATE TRIGGER DeleteProtection_TaskPlan BEFORE UPDATE OF PayloadJson,TaskType ON Tasks
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE TaskId=OLD.Id)
BEGIN SELECT RAISE(ABORT,'Unfinished deletion: immutable confirmed plan'); END;
CREATE TRIGGER DeleteProtection_Movies_INSERT BEFORE INSERT ON Movies
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.Id) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.NfoPath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_Movies_UPDATE BEFORE UPDATE ON Movies
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.Id) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.NfoPath) OR EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.Id) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.NfoPath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_Movies_DELETE BEFORE DELETE ON Movies
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.Id) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.NfoPath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_MediaFiles_INSERT BEFORE INSERT ON MediaFiles
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_MediaFiles_UPDATE BEFORE UPDATE OF MovieId,FilePath,NormalizedPath ON MediaFiles
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath) OR EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_MediaFiles_DELETE BEFORE DELETE ON MediaFiles
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_Images_INSERT BEFORE INSERT ON Images
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_Images_UPDATE BEFORE UPDATE ON Images
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath) OR EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_Images_DELETE BEFORE DELETE ON Images
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_NfoDocuments_INSERT BEFORE INSERT ON NfoDocuments
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_NfoDocuments_UPDATE BEFORE UPDATE ON NfoDocuments
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath) OR EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_NfoDocuments_DELETE BEFORE DELETE ON NfoDocuments
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.FilePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_ImageCacheEntries_INSERT BEFORE INSERT ON ImageCacheEntries
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.CachePath) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.SourceImagePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_ImageCacheEntries_UPDATE BEFORE UPDATE OF MovieId,CachePath,SourceImagePath ON ImageCacheEntries
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.CachePath) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.SourceImagePath) OR EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=NEW.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.CachePath) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=NEW.SourceImagePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;
CREATE TRIGGER DeleteProtection_ImageCacheEntries_DELETE BEFORE DELETE ON ImageCacheEntries
WHEN EXISTS(SELECT 1 FROM DeleteProtections WHERE MovieId=OLD.MovieId) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.CachePath) OR EXISTS(SELECT 1 FROM DeleteProtectedPaths WHERE Path=OLD.SourceImagePath)
BEGIN SELECT RAISE(ABORT,'Resource protected by unfinished DeleteMedia task'); END;

-- Inventory survives movie cascades and task cleanup. It is not a live movie.
CREATE TABLE RetainedResources (
 Id INTEGER PRIMARY KEY AUTOINCREMENT,
 OriginalMovieId INTEGER,
 SourceTaskId INTEGER,
 Kind TEXT NOT NULL,
 Path TEXT,
 PathKey TEXT NOT NULL UNIQUE,
 ExpectedHash TEXT,
 MetadataJson TEXT,
 Size INTEGER NOT NULL DEFAULT 0,
 IdentityTicket TEXT,
 Classification TEXT NOT NULL DEFAULT 'PendingScan',
 Reason TEXT,
 ScanTaskId INTEGER,
 UpdatedAt TEXT NOT NULL
);
CREATE INDEX IX_RetainedResources_Scan ON RetainedResources(ScanTaskId,Classification,Kind);
CREATE TABLE OrphanResourceScan (
 Id INTEGER PRIMARY KEY CHECK(Id=1),
 Status TEXT NOT NULL DEFAULT 'Never',
 LastTaskId INTEGER,
 CompletedTaskId INTEGER,
 StartedAt TEXT,
 CompletedAt TEXT,
 Total INTEGER NOT NULL DEFAULT 0,
 Confirmed INTEGER NOT NULL DEFAULT 0,
 Possible INTEGER NOT NULL DEFAULT 0,
 Unknown INTEGER NOT NULL DEFAULT 0,
 EstimatedBytes INTEGER NOT NULL DEFAULT 0,
 Revision INTEGER NOT NULL DEFAULT 0,
 ScanRevision INTEGER NOT NULL DEFAULT -1,
 IsStale INTEGER NOT NULL DEFAULT 1
);
INSERT INTO OrphanResourceScan(Id) VALUES(1);
CREATE TABLE OrphanResourceScanItems (
 ScanTaskId INTEGER NOT NULL REFERENCES Tasks(Id) ON DELETE CASCADE,
 ResourceId INTEGER NOT NULL REFERENCES RetainedResources(Id) ON DELETE CASCADE,
 Classification TEXT NOT NULL,
 Reason TEXT NOT NULL,
 Size INTEGER NOT NULL,
 IdentityTicket TEXT,
 PRIMARY KEY(ScanTaskId,ResourceId)
);
CREATE INDEX IX_OrphanResourceScanItems_Page ON OrphanResourceScanItems(ScanTaskId,Classification,ResourceId);
CREATE TRIGGER OrphanResourceScan_KeepLatest BEFORE DELETE ON Tasks
WHEN EXISTS(SELECT 1 FROM OrphanResourceScan WHERE CompletedTaskId=OLD.Id)
BEGIN SELECT RAISE(ABORT,'Latest orphan resource snapshot is still in use'); END;
CREATE INDEX IF NOT EXISTS IX_DeleteReference_Images ON Images(FilePath);
CREATE INDEX IF NOT EXISTS IX_DeleteReference_Nfo ON NfoDocuments(FilePath);
CREATE INDEX IF NOT EXISTS IX_DeleteReference_CacheSource ON ImageCacheEntries(SourceImagePath);
CREATE INDEX IF NOT EXISTS IX_DeleteReference_MovieNfo ON Movies(NfoPath);
CREATE INDEX IF NOT EXISTS IX_DeleteReference_Media ON MediaFiles(FilePath);
CREATE TRIGGER OrphanResourceStale_Movies_INSERT AFTER INSERT ON Movies
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_Movies_UPDATE AFTER UPDATE ON Movies
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_Movies_DELETE AFTER DELETE ON Movies
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_MediaFiles_INSERT AFTER INSERT ON MediaFiles
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_MediaFiles_UPDATE AFTER UPDATE ON MediaFiles
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_MediaFiles_DELETE AFTER DELETE ON MediaFiles
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_Images_INSERT AFTER INSERT ON Images
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_Images_UPDATE AFTER UPDATE ON Images
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_Images_DELETE AFTER DELETE ON Images
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_NfoDocuments_INSERT AFTER INSERT ON NfoDocuments
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_NfoDocuments_UPDATE AFTER UPDATE ON NfoDocuments
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_NfoDocuments_DELETE AFTER DELETE ON NfoDocuments
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_ImageCacheEntries_INSERT AFTER INSERT ON ImageCacheEntries
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_ImageCacheEntries_UPDATE AFTER UPDATE ON ImageCacheEntries
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
CREATE TRIGGER OrphanResourceStale_ImageCacheEntries_DELETE AFTER DELETE ON ImageCacheEntries
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;

CREATE TRIGGER OrphanResourceStale_Tasks AFTER UPDATE OF Status ON Tasks
WHEN OLD.Status<>NEW.Status AND NEW.TaskType IN ('Sync','Screenshot','GIF','Organizer','DeleteMedia','DeleteResources','MetadataCompletion','GeneratedCover')
BEGIN UPDATE OrphanResourceScan SET Revision=Revision+1,IsStale=1 WHERE Id=1; END;
