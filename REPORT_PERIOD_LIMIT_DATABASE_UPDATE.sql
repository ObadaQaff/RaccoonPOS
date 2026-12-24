/*
    Permissions: numeric limits per permission group (first use: report period limit).
    - New table PermissionGroupLimits: one row per (group, area, limit key).
      LimitKey 'ReportMaxDays': how many days back a report may show.
      Value: 0 = today only, 1 = today and yesterday, 7 = week, 14 = two weeks, 31 = month, 366 = year.
      No row = no limit.
    - The table starts empty, so no user gains or loses access.
    - No existing table or row is changed.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new table.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.PermissionGroupLimits', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PermissionGroupLimits
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PermissionGroupLimits PRIMARY KEY,
        PermissionGroupId int NOT NULL,
        AreaKey nvarchar(128) NOT NULL,
        LimitKey nvarchar(64) NOT NULL,
        [Value] int NOT NULL,
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL,
        CONSTRAINT FK_PermissionGroupLimits_PermissionGroups_PermissionGroupId
            FOREIGN KEY (PermissionGroupId) REFERENCES dbo.PermissionGroups (Id) ON DELETE CASCADE
    );

    CREATE UNIQUE INDEX IX_PermissionGroupLimits_PermissionGroupId_AreaKey_LimitKey
        ON dbo.PermissionGroupLimits (PermissionGroupId, AreaKey, LimitKey);
END;

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.max_length, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.PermissionGroupLimits')
ORDER BY c.column_id;

SELECT COUNT(*) AS LimitRows FROM dbo.PermissionGroupLimits;
