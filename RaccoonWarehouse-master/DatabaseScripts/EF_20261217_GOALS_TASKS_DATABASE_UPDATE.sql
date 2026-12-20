/*
    EF migrations:
      20261217120000_AddMultipleGoalTaskAssignees
      20261217130000_AddGoalTaskCounter
    Same logic as the EF migrations. Safe to run more than once.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261217120000_AddMultipleGoalTaskAssignees')
BEGIN
    IF OBJECT_ID(N'dbo.WorkGoalOwners', N'U') IS NULL
    BEGIN
        CREATE TABLE [WorkGoalOwners] (
            [GoalId] int NOT NULL,
            [EmployeeId] int NOT NULL,
            [Id] int NOT NULL,
            [CreatedDate] datetime2 NOT NULL,
            [UpdatedDate] datetime2 NOT NULL,
            CONSTRAINT [PK_WorkGoalOwners] PRIMARY KEY ([GoalId], [EmployeeId]),
            CONSTRAINT [FK_WorkGoalOwners_WorkGoals_GoalId] FOREIGN KEY ([GoalId]) REFERENCES [WorkGoals] ([Id]) ON DELETE CASCADE,
            CONSTRAINT [FK_WorkGoalOwners_Employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [Employees] ([Id]) ON DELETE NO ACTION
        );
        INSERT INTO [WorkGoalOwners] ([GoalId], [EmployeeId], [Id], [CreatedDate], [UpdatedDate])
        SELECT [Id], [OwnerEmployeeId], 0, [CreatedDate], [UpdatedDate] FROM [WorkGoals];
    END;

    IF OBJECT_ID(N'dbo.WorkTaskAssignees', N'U') IS NULL
    BEGIN
        CREATE TABLE [WorkTaskAssignees] (
            [TaskId] int NOT NULL,
            [EmployeeId] int NOT NULL,
            [Id] int NOT NULL,
            [CreatedDate] datetime2 NOT NULL,
            [UpdatedDate] datetime2 NOT NULL,
            CONSTRAINT [PK_WorkTaskAssignees] PRIMARY KEY ([TaskId], [EmployeeId]),
            CONSTRAINT [FK_WorkTaskAssignees_WorkTasks_TaskId] FOREIGN KEY ([TaskId]) REFERENCES [WorkTasks] ([Id]) ON DELETE CASCADE,
            CONSTRAINT [FK_WorkTaskAssignees_Employees_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [Employees] ([Id]) ON DELETE NO ACTION
        );
        INSERT INTO [WorkTaskAssignees] ([TaskId], [EmployeeId], [Id], [CreatedDate], [UpdatedDate])
        SELECT [Id], [AssignedEmployeeId], 0, [CreatedDate], [UpdatedDate] FROM [WorkTasks];
    END;

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261217120000_AddMultipleGoalTaskAssignees', N'9.0.6');
END;

IF NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261217130000_AddGoalTaskCounter')
BEGIN
    IF COL_LENGTH(N'dbo.WorkTasks', N'IsGoalCounter') IS NULL
        ALTER TABLE [WorkTasks] ADD [IsGoalCounter] bit NOT NULL DEFAULT CAST(0 AS bit);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_WorkTasks_GoalCounter' AND object_id = OBJECT_ID(N'dbo.WorkTasks'))
        EXEC(N'CREATE UNIQUE INDEX [IX_WorkTasks_GoalCounter] ON [WorkTasks] ([GoalId]) WHERE [IsGoalCounter] = 1 AND [GoalId] IS NOT NULL;');

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261217130000_AddGoalTaskCounter', N'9.0.6');
END;

COMMIT TRANSACTION;
GO
