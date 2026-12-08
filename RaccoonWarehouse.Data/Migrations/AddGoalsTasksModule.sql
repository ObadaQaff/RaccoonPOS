/* MANUAL ONLY. Apply to a TEST database first. The application never runs this script.
   Creates only Goals & Tasks tables; preserves existing app data.
   Module remains disabled. Review the target database before executing.
   If this database uses EF migration history, use the EF migration instead of this standalone script.
*/
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.Employees', N'U') IS NULL OR OBJECT_ID(N'dbo.AppSettings', N'U') IS NULL
        OR OBJECT_ID(N'dbo.PermissionGroups', N'U') IS NULL OR OBJECT_ID(N'dbo.PermissionGroupPermissions', N'U') IS NULL
        THROW 51000, 'Employees, AppSettings and permission tables must exist before installing Goals & Tasks.', 1;
IF OBJECT_ID(N'dbo.WorkGoals', N'U') IS NULL
BEGIN
CREATE TABLE [WorkGoals] (
    [Id] int NOT NULL IDENTITY,
    [Title] nvarchar(200) NOT NULL,
    [Description] nvarchar(4000) NULL,
    [SuccessCriteria] nvarchar(2000) NULL,
    [OwnerEmployeeId] int NOT NULL,
    [DueDate] datetime2 NULL,
    [Priority] int NOT NULL,
    [Measurement] int NOT NULL,
    [TargetValue] decimal(18,6) NULL,
    [CurrentValue] decimal(18,6) NULL,
    [IsArchived] bit NOT NULL,
    [Version] uniqueidentifier NOT NULL,
    [CreatedDate] datetime2 NOT NULL,
    [UpdatedDate] datetime2 NOT NULL,
    CONSTRAINT [PK_WorkGoals] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_WorkGoals_Employees_OwnerEmployeeId] FOREIGN KEY ([OwnerEmployeeId]) REFERENCES [Employees] ([Id]) ON DELETE NO ACTION
);
END;

IF OBJECT_ID(N'dbo.WorkTasks', N'U') IS NULL
BEGIN
CREATE TABLE [WorkTasks] (
    [Id] int NOT NULL IDENTITY,
    [Title] nvarchar(200) NOT NULL,
    [Description] nvarchar(4000) NULL,
    [GoalId] int NULL,
    [ParentTaskId] int NULL,
    [AssignedEmployeeId] int NOT NULL,
    [ReviewerEmployeeId] int NULL,
    [Status] int NOT NULL,
    [Priority] int NOT NULL,
    [DueDate] datetime2 NULL,
    [Version] uniqueidentifier NOT NULL,
    [CreatedDate] datetime2 NOT NULL,
    [UpdatedDate] datetime2 NOT NULL,
    CONSTRAINT [PK_WorkTasks] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_WorkTasks_Employees_AssignedEmployeeId] FOREIGN KEY ([AssignedEmployeeId]) REFERENCES [Employees] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_WorkTasks_Employees_ReviewerEmployeeId] FOREIGN KEY ([ReviewerEmployeeId]) REFERENCES [Employees] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_WorkTasks_WorkGoals_GoalId] FOREIGN KEY ([GoalId]) REFERENCES [WorkGoals] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_WorkTasks_WorkTasks_ParentTaskId] FOREIGN KEY ([ParentTaskId]) REFERENCES [WorkTasks] ([Id]) ON DELETE NO ACTION
);
END;

IF OBJECT_ID(N'dbo.WorkTaskEntries', N'U') IS NULL
BEGIN
CREATE TABLE [WorkTaskEntries] (
    [Id] int NOT NULL IDENTITY,
    [TaskId] int NOT NULL,
    [AuthorUserId] int NOT NULL,
    [Kind] int NOT NULL,
    [Text] nvarchar(4000) NOT NULL,
    [FileName] nvarchar(255) NULL,
    [FileContent] varbinary(max) NULL,
    [CreatedDate] datetime2 NOT NULL,
    [UpdatedDate] datetime2 NOT NULL,
    CONSTRAINT [PK_WorkTaskEntries] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_WorkTaskEntries_WorkTasks_TaskId] FOREIGN KEY ([TaskId]) REFERENCES [WorkTasks] ([Id]) ON DELETE NO ACTION
);
END;

IF OBJECT_ID(N'dbo.WorkTaskNotifications', N'U') IS NULL
BEGIN
CREATE TABLE [WorkTaskNotifications] (
    [Id] int NOT NULL IDENTITY,
    [TaskId] int NOT NULL,
    [RecipientUserId] int NOT NULL,
    [Message] nvarchar(250) NOT NULL,
    [IsRead] bit NOT NULL,
    [CreatedDate] datetime2 NOT NULL,
    [UpdatedDate] datetime2 NOT NULL,
    CONSTRAINT [PK_WorkTaskNotifications] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_WorkTaskNotifications_WorkTasks_TaskId] FOREIGN KEY ([TaskId]) REFERENCES [WorkTasks] ([Id]) ON DELETE NO ACTION
);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkGoals') AND name = N'IX_WorkGoals_OwnerEmployeeId_IsArchived')
CREATE INDEX [IX_WorkGoals_OwnerEmployeeId_IsArchived] ON [WorkGoals] ([OwnerEmployeeId], [IsArchived]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTaskEntries') AND name = N'IX_WorkTaskEntries_TaskId_CreatedDate')
CREATE INDEX [IX_WorkTaskEntries_TaskId_CreatedDate] ON [WorkTaskEntries] ([TaskId], [CreatedDate]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTaskNotifications') AND name = N'IX_WorkTaskNotifications_RecipientUserId_IsRead')
CREATE INDEX [IX_WorkTaskNotifications_RecipientUserId_IsRead] ON [WorkTaskNotifications] ([RecipientUserId], [IsRead]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTaskNotifications') AND name = N'IX_WorkTaskNotifications_TaskId')
CREATE INDEX [IX_WorkTaskNotifications_TaskId] ON [WorkTaskNotifications] ([TaskId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTasks') AND name = N'IX_WorkTasks_AssignedEmployeeId_Status_DueDate')
CREATE INDEX [IX_WorkTasks_AssignedEmployeeId_Status_DueDate] ON [WorkTasks] ([AssignedEmployeeId], [Status], [DueDate]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTasks') AND name = N'IX_WorkTasks_GoalId')
CREATE INDEX [IX_WorkTasks_GoalId] ON [WorkTasks] ([GoalId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTasks') AND name = N'IX_WorkTasks_ParentTaskId')
CREATE INDEX [IX_WorkTasks_ParentTaskId] ON [WorkTasks] ([ParentTaskId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkTasks') AND name = N'IX_WorkTasks_ReviewerEmployeeId')
CREATE INDEX [IX_WorkTasks_ReviewerEmployeeId] ON [WorkTasks] ([ReviewerEmployeeId]);

IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'EnableGoalsTasksModule')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'EnableGoalsTasksModule', N'False', N'Enable or disable Goals and Tasks.', SYSUTCDATETIME(), SYSUTCDATETIME());

INSERT INTO dbo.PermissionGroupPermissions (PermissionGroupId, AreaKey, [Level], CreatedDate, UpdatedDate)
SELECT g.Id, a.AreaKey, 3, SYSUTCDATETIME(), SYSUTCDATETIME()
FROM dbo.PermissionGroups g
CROSS JOIN (VALUES (N'GoalsTasks'), (N'GoalsTasks.Goals'), (N'GoalsTasks.TeamTasks'), (N'GoalsTasks.MyTasks')) a(AreaKey)
WHERE g.IsProtectedAdministrator = 1 AND g.IsActive = 1
AND NOT EXISTS (SELECT 1 FROM dbo.PermissionGroupPermissions p WHERE p.PermissionGroupId = g.Id AND p.AreaKey = a.AreaKey);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
