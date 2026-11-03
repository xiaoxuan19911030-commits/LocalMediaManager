-- Align the built-in library scan defaults with the health-check schedule.
-- Existing user enable/disable choices are preserved.
UPDATE AutomationPlanSchedules
   SET ScheduleKind='daily', IntervalMinutes=NULL, RunAt='01:30', DaysOfWeekMask=127, UpdatedAt=datetime('now')
 WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')
   AND ScheduleKey='incremental';

UPDATE AutomationPlanSchedules
   SET ScheduleKind='weekly', IntervalMinutes=NULL, RunAt='01:30', DaysOfWeekMask=64, UpdatedAt=datetime('now')
 WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')
   AND ScheduleKey='full';
