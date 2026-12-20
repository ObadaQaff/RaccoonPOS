/*
    Goals & Tasks phase 4: recurring tasks, checklists, sales goals.
    - WorkGoals.MetricBranchId / MetricUserId : what a sales goal counts (a branch, or one cashier).
    - WorkTaskTemplates (+ Assignees, Items)  : recurring tasks; one task per assignee is created on each due day.
    - WorkTaskChecklistItems                  : checklist items inside a task.
    - WorkTasks.TemplateId / OccurrenceDate   : link a generated task to its template and day.
      A unique index stops the same day's task being created twice from two terminals.
    Apply manually to the POS database after taking a backup, and after the phase 3 script.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.WorkGoals', N'U') IS NULL OR OBJECT_ID(N'dbo.WorkTasks', N'U') IS NULL
    THROW 51000, 'Goals & Tasks tables must exist first.', 1;
IF COL_LENGTH(N'dbo.WorkTasks', N'CompletedDate') IS NULL
    THROW 51001, 'Run GOALS_TASKS_PHASE3_DATABASE_UPDATE.sql first.', 1;

-- 1) Sales goals
IF COL_LENGTH(N'dbo.WorkGoals', N'MetricBranchId') IS NULL
    ALTER TABLE dbo.WorkGoals ADD MetricBranchId int NULL;
IF COL_LENGTH(N'dbo.WorkGoals', N'MetricUserId') IS NULL
    ALTER TABLE dbo.WorkGoals ADD MetricUserId int NULL;

-- 2) Recurring task templates
IF OBJECT_ID(N'dbo.WorkTaskTemplates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WorkTaskTemplates
    (
        Id int NOT NULL IDENTITY(1,1) CONSTRAINT PK_WorkTaskTemplates PRIMARY KEY,
        Title nvarchar(200) NOT NULL,
        Description nvarchar(4000) NULL,
        GoalId int NULL CONSTRAINT FK_WorkTaskTemplates_WorkGoals_GoalId REFERENCES dbo.WorkGoals (Id),
        ReviewerEmployeeId int NULL CONSTRAINT FK_WorkTaskTemplates_Employees_ReviewerEmployeeId REFERENCES dbo.Employees (Id),
        Priority int NOT NULL,
        Recurrence int NOT NULL,              -- 1 daily, 2 weekly, 3 monthly
        WeekDays int NOT NULL CONSTRAINT DF_WorkTaskTemplates_WeekDays DEFAULT (0), -- bit 0 = Sunday ... bit 6 = Saturday
        DayOfMonth int NULL,
        DueAfterDays int NOT NULL CONSTRAINT DF_WorkTaskTemplates_DueAfterDays DEFAULT (0),
        IsActive bit NOT NULL CONSTRAINT DF_WorkTaskTemplates_IsActive DEFAULT (1),
        StartDate datetime2 NOT NULL,
        EndDate datetime2 NULL,
        CreatedByUserId int NOT NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );
END

IF OBJECT_ID(N'dbo.WorkTaskTemplateAssignees', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WorkTaskTemplateAssignees
    (
        TemplateId int NOT NULL CONSTRAINT FK_WorkTaskTemplateAssignees_WorkTaskTemplates_TemplateId REFERENCES dbo.WorkTaskTemplates (Id) ON DELETE CASCADE,
        EmployeeId int NOT NULL CONSTRAINT FK_WorkTaskTemplateAssignees_Employees_EmployeeId REFERENCES dbo.Employees (Id),
        Id int NOT NULL CONSTRAINT DF_WorkTaskTemplateAssignees_Id DEFAULT (0),
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL,
        CONSTRAINT PK_WorkTaskTemplateAssignees PRIMARY KEY (TemplateId, EmployeeId)
    );
END

IF OBJECT_ID(N'dbo.WorkTaskTemplateItems', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WorkTaskTemplateItems
    (
        Id int NOT NULL IDENTITY(1,1) CONSTRAINT PK_WorkTaskTemplateItems PRIMARY KEY,
        TemplateId int NOT NULL CONSTRAINT FK_WorkTaskTemplateItems_WorkTaskTemplates_TemplateId REFERENCES dbo.WorkTaskTemplates (Id) ON DELETE CASCADE,
        Text nvarchar(300) NOT NULL,
        SortOrder int NOT NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );
END

-- 3) Checklist items of a task
IF OBJECT_ID(N'dbo.WorkTaskChecklistItems', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WorkTaskChecklistItems
    (
        Id int NOT NULL IDENTITY(1,1) CONSTRAINT PK_WorkTaskChecklistItems PRIMARY KEY,
        TaskId int NOT NULL CONSTRAINT FK_WorkTaskChecklistItems_WorkTasks_TaskId REFERENCES dbo.WorkTasks (Id) ON DELETE CASCADE,
        Text nvarchar(300) NOT NULL,
        SortOrder int NOT NULL,
        IsDone bit NOT NULL CONSTRAINT DF_WorkTaskChecklistItems_IsDone DEFAULT (0),
        DoneByUserId int NULL,
        DoneDate datetime2 NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL
    );
END

-- 4) Link generated tasks to their template and day
IF COL_LENGTH(N'dbo.WorkTasks', N'TemplateId') IS NULL
    ALTER TABLE dbo.WorkTasks ADD TemplateId int NULL
        CONSTRAINT FK_WorkTasks_WorkTaskTemplates_TemplateId REFERENCES dbo.WorkTaskTemplates (Id);
IF COL_LENGTH(N'dbo.WorkTasks', N'OccurrenceDate') IS NULL
    ALTER TABLE dbo.WorkTasks ADD OccurrenceDate date NULL;

COMMIT TRANSACTION;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTasks') AND name = N'UX_WorkTasks_Template_Occurrence')
    CREATE UNIQUE INDEX UX_WorkTasks_Template_Occurrence
        ON dbo.WorkTasks (TemplateId, OccurrenceDate, AssignedEmployeeId)
        WHERE TemplateId IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTaskChecklistItems') AND name = N'IX_WorkTaskChecklistItems_TaskId')
    CREATE INDEX IX_WorkTaskChecklistItems_TaskId ON dbo.WorkTaskChecklistItems (TaskId, SortOrder);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTaskTemplateItems') AND name = N'IX_WorkTaskTemplateItems_TemplateId')
    CREATE INDEX IX_WorkTaskTemplateItems_TemplateId ON dbo.WorkTaskTemplateItems (TemplateId, SortOrder);
GO
