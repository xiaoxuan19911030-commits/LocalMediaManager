PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS HealthCheckSnapshots (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    StartedAt TEXT NOT NULL,
    FinishedAt TEXT,
    IsFull INTEGER NOT NULL DEFAULT 0 CHECK (IsFull IN (0,1)),
    Status TEXT NOT NULL,
    CurrentCheck TEXT,
    CompletedChecks INTEGER NOT NULL DEFAULT 0,
    TotalChecks INTEGER NOT NULL DEFAULT 0,
    ResultsJson TEXT NOT NULL DEFAULT '[]',
    ErrorMessage TEXT
);
CREATE INDEX IF NOT EXISTS IX_HealthCheckSnapshots_Started ON HealthCheckSnapshots(StartedAt DESC, Id DESC);

INSERT OR IGNORE INTO AutomationPlans(PlanKey,Name,Description,TaskType,IsBuiltIn,IsEnabled,SortOrder,PayloadJson,CreatedAt,UpdatedAt)
SELECT 'health_check','媒体库健康检查','每天增量检查，周日凌晨执行全量检查；只记录问题，不自动修复。','HealthCheck',1,0,
       COALESCE(MAX(SortOrder)+1,0),'{}',datetime('now'),datetime('now') FROM AutomationPlans;
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'incremental','增量健康检查','HealthCheck',0,'daily','01:30',127,'{"mode":"incremental"}',0,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='health_check';
INSERT OR IGNORE INTO AutomationPlanSchedules(PlanId,ScheduleKey,Name,TaskType,IsEnabled,ScheduleKind,RunAt,DaysOfWeekMask,PayloadJson,SortOrder,CreatedAt,UpdatedAt)
SELECT Id,'full','全量健康检查','HealthCheck',0,'weekly','01:30',64,'{"mode":"full"}',1,datetime('now'),datetime('now') FROM AutomationPlans WHERE PlanKey='health_check';
