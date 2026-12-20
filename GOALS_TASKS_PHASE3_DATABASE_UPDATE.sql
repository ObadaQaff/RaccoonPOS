/*
    Goals & Tasks phase 3.
    - WorkGoals.StartDate      : start of the goal period (used for goal health and sales goals).
    - WorkTasks.CompletedDate  : when the task was completed (used for on-time and performance reports).
      Completed tasks get the date of their last "moved to Done" activity, else their last update.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.WorkGoals', N'U') IS NULL OR OBJECT_ID(N'dbo.WorkTasks', N'U') IS NULL
    THROW 51000, 'Goals & Tasks tables must exist first.', 1;

IF COL_LENGTH(N'dbo.WorkGoals', N'StartDate') IS NULL
    ALTER TABLE dbo.WorkGoals ADD StartDate datetime2 NULL;

IF COL_LENGTH(N'dbo.WorkTasks', N'CompletedDate') IS NULL
    ALTER TABLE dbo.WorkTasks ADD CompletedDate datetime2 NULL;

COMMIT TRANSACTION;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

UPDATE t
SET CompletedDate = ISNULL(
        (SELECT MAX(e.CreatedDate)
         FROM dbo.WorkTaskEntries e
         WHERE e.TaskId = t.Id AND e.Kind = 1 AND e.Text LIKE N'Status:%:Done'),
        t.UpdatedDate)
FROM dbo.WorkTasks t
WHERE t.Status = 4 AND t.CompletedDate IS NULL;

COMMIT TRANSACTION;
GO
