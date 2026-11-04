-- Reconcile legacy hourly library scans with the current built-in defaults.
-- Keep all execution history; only repair the durable schedule definition and
-- discard a stale next-run value so the scheduler recalculates it.
UPDATE AutomationPlanSchedules
   SET ScheduleKind='daily', IntervalMinutes=NULL, RunAt='01:30', DaysOfWeekMask=127,
       NextRunAt=NULL, UpdatedAt=datetime('now')
 WHERE ScheduleKey='incremental'
   AND TaskType='LibraryScan';

UPDATE AutomationPlanSchedules
   SET ScheduleKind='weekly', IntervalMinutes=NULL, RunAt='01:30', DaysOfWeekMask=64,
       NextRunAt=NULL, UpdatedAt=datetime('now')
 WHERE ScheduleKey='full'
   AND TaskType='LibraryScan';

UPDATE DatabaseMetadata SET Value='36' WHERE Key='SchemaVersion';
