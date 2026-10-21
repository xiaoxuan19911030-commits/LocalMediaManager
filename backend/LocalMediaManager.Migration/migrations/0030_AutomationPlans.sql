PRAGMA foreign_keys = ON;

-- Four durable top-level plans. Library scanning owns two child schedules.
CREATE TABLE IF NOT EXISTS AutomationPlans (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    PlanKey TEXT NOT NULL COLLATE NOCASE UNIQUE,
    Name TEXT NOT NULL,
    Description TEXT,
    TaskType TEXT NOT NULL,
    IsBuiltIn INTEGER NOT NULL DEFAULT 0 CHECK (IsBuiltIn IN (0,1)),
    IsEnabled INTEGER NOT NULL DEFAULT 0 CHECK (IsEnabled IN (0,1)),
    SortOrder INTEGER NOT NULL DEFAULT 0,
    PayloadJson TEXT NOT NULL DEFAULT '{}',
    LastStatus TEXT,
    LastTaskId INTEGER REFERENCES Tasks(Id) ON DELETE SET NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS AutomationPlanSchedules (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    PlanId INTEGER NOT NULL REFERENCES AutomationPlans(Id) ON DELETE CASCADE,
    ScheduleKey TEXT NOT NULL COLLATE NOCASE,
    Name TEXT NOT NULL,
    TaskType TEXT NOT NULL,
    IsEnabled INTEGER NOT NULL DEFAULT 0 CHECK (IsEnabled IN (0,1)),
    ScheduleKind TEXT NOT NULL DEFAULT 'manual' CHECK (ScheduleKind IN ('interval','daily','weekly','manual')),
    IntervalMinutes INTEGER CHECK (IntervalMinutes IS NULL OR IntervalMinutes > 0),
    RunAt TEXT,
    DaysOfWeekMask INTEGER NOT NULL DEFAULT 127 CHECK (DaysOfWeekMask BETWEEN 0 AND 127),
    PayloadJson TEXT NOT NULL DEFAULT '{}',
    LastRunAt TEXT,
    NextRunAt TEXT,
    LastOccurrenceKey TEXT,
    LastStatus TEXT,
    LastTaskId INTEGER REFERENCES Tasks(Id) ON DELETE SET NULL,
    SortOrder INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    UNIQUE(PlanId,ScheduleKey)
);

CREATE INDEX IF NOT EXISTS IX_AutomationPlanSchedules_Due ON AutomationPlanSchedules(IsEnabled,NextRunAt,Id);
CREATE INDEX IF NOT EXISTS IX_AutomationPlanSchedules_Plan ON AutomationPlanSchedules(PlanId,SortOrder,Id);

CREATE TABLE IF NOT EXISTS AutomationPlanRuns (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    PlanId INTEGER NOT NULL REFERENCES AutomationPlans(Id) ON DELETE CASCADE,
    ScheduleId INTEGER NOT NULL REFERENCES AutomationPlanSchedules(Id) ON DELETE CASCADE,
    ScheduleKey TEXT NOT NULL,
    OccurrenceKey TEXT NOT NULL,
    TaskId INTEGER REFERENCES Tasks(Id) ON DELETE SET NULL,
    Attempt INTEGER NOT NULL DEFAULT 1 CHECK (Attempt = 1),
    Status TEXT NOT NULL,
    StartedAt TEXT,
    FinishedAt TEXT,
    ErrorMessage TEXT,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_AutomationPlanRuns_Plan_Created ON AutomationPlanRuns(PlanId,CreatedAt DESC,Id DESC);
CREATE INDEX IF NOT EXISTS IX_AutomationPlanRuns_Schedule_Created ON AutomationPlanRuns(ScheduleId,CreatedAt DESC,Id DESC);
CREATE UNIQUE INDEX IF NOT EXISTS UX_AutomationPlanRuns_Occurrence ON AutomationPlanRuns(ScheduleId,OccurrenceKey);

CREATE TABLE IF NOT EXISTS AutomationPlanLeases (
    ScheduleId INTEGER PRIMARY KEY REFERENCES AutomationPlanSchedules(Id) ON DELETE CASCADE,
    PlanId INTEGER NOT NULL REFERENCES AutomationPlans(Id) ON DELETE CASCADE,
    LeaseOwner TEXT NOT NULL,
    LeaseToken TEXT NOT NULL,
    AcquiredAt TEXT NOT NULL,
    ExpiresAt TEXT NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS UX_AutomationPlanLeases_Token ON AutomationPlanLeases(LeaseToken);
CREATE INDEX IF NOT EXISTS IX_AutomationPlanLeases_Expires ON AutomationPlanLeases(ExpiresAt,ScheduleId);

CREATE TRIGGER IF NOT EXISTS AutomationPlans_PreventBuiltInDelete
BEFORE DELETE ON AutomationPlans WHEN OLD.IsBuiltIn=1
BEGIN SELECT RAISE(ABORT,'Built-in automation plans cannot be deleted'); END;
CREATE TRIGGER IF NOT EXISTS AutomationPlans_PreventBuiltInDemotion
BEFORE UPDATE OF IsBuiltIn ON AutomationPlans WHEN OLD.IsBuiltIn=1 AND NEW.IsBuiltIn=0
BEGIN SELECT RAISE(ABORT,'Built-in automation plans cannot be converted to custom plans'); END;

INSERT OR IGNORE INTO AutomationPlans(PlanKey,Name,Description,TaskType,IsBuiltIn,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES
 ('library_scan','媒体库自动扫描','增量和全库扫描由同一计划管理。','LibraryScan',1,0,0,datetime('now'),datetime('now')),
 ('metadata_sync','元数据自动同步','每天同步需要更新的影片元数据。','MetadataSync',1,0,1,datetime('now'),datetime('now')),
 ('database_backup','数据库自动备份','每天创建并校验数据库备份。','DatabaseBackup',1,0,2,datetime('now'),datetime('now')),
 ('cleanup','自动清理','每天清理已达到保留期限且未被保护的临时资源。','Cleanup',1,0,3,datetime('now'),datetime('now'));

INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,IntervalMinutes,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'incremental','增量扫描','LibraryScan',0,'interval',60,NULL,127,'{"mode":"incremental"}',0,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='library_scan';
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,IntervalMinutes,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'full','全库扫描','LibraryScan',0,'daily',NULL,'03:00',127,'{"mode":"full"}',1,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='library_scan';
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,IntervalMinutes,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'default','元数据同步','MetadataSync',0,'daily',NULL,'04:00',127,'{}',0,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='metadata_sync';
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,IntervalMinutes,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'default','数据库备份','DatabaseBackup',0,'daily',NULL,'10:00',127,'{}',0,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='database_backup';
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,IntervalMinutes,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'default','自动清理','Cleanup',0,'daily',NULL,'11:00',127,'{}',0,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='cleanup';
