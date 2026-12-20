/*
    Permissions phase A: per-operation grants.
    - New table PermissionGroupOperations: one row per (group, area, operation).
      Operation: 1 = View, 2 = Create, 3 = Edit, 4 = Delete, 5 = Post, 6 = Print, 7 = Export.
      IsGranted: 1 = allowed, 0 = explicitly not allowed.
    - The table starts empty. With no row, the existing None/View/Manage/Admin level
      still decides, so no user gains or loses access.
    - No existing table or row is changed.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new table.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.PermissionGroupOperations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PermissionGroupOperations
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PermissionGroupOperations PRIMARY KEY,
        PermissionGroupId int NOT NULL,
        AreaKey nvarchar(128) NOT NULL,
        Operation int NOT NULL,
        IsGranted bit NOT NULL CONSTRAINT DF_PermissionGroupOperations_IsGranted DEFAULT (0),
        CreatedDate datetime2 NOT NULL,
        UpdatedDate datetime2 NOT NULL,
        CONSTRAINT FK_PermissionGroupOperations_PermissionGroups_PermissionGroupId
            FOREIGN KEY (PermissionGroupId) REFERENCES dbo.PermissionGroups (Id) ON DELETE CASCADE
    );

    CREATE UNIQUE INDEX IX_PermissionGroupOperations_PermissionGroupId_AreaKey_Operation
        ON dbo.PermissionGroupOperations (PermissionGroupId, AreaKey, Operation);
END;

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.max_length, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.PermissionGroupOperations')
ORDER BY c.column_id;

SELECT COUNT(*) AS OperationRows FROM dbo.PermissionGroupOperations;
