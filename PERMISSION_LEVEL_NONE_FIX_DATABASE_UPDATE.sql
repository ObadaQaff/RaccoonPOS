/*
    Permissions fix: allow "No access" (Level = 0) rows in PermissionGroupPermissions.
    - The new permissions screen saves an explicit "No access" row for a screen or report,
      so it does not inherit its parent's level. The old constraint allowed 1..3 only,
      which made saving any group with a "No access" section fail.
    - Replaces any CHECK constraint on [Level] with CHECK ([Level] BETWEEN 0 AND 3).
    - No row is changed. Safe to run more than once. Take a backup first.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.PermissionGroupPermissions', N'U') IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'';

    SELECT @sql += N'ALTER TABLE dbo.PermissionGroupPermissions DROP CONSTRAINT ' + QUOTENAME(cc.name) + N';'
    FROM sys.check_constraints cc
    WHERE cc.parent_object_id = OBJECT_ID(N'dbo.PermissionGroupPermissions')
      AND cc.definition LIKE N'%Level%'
      AND cc.name <> N'CK_PermissionGroupPermissions_Level_0_3';

    IF LEN(@sql) > 0 EXEC sys.sp_executesql @sql;

    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE name = N'CK_PermissionGroupPermissions_Level_0_3'
                     AND parent_object_id = OBJECT_ID(N'dbo.PermissionGroupPermissions'))
        ALTER TABLE dbo.PermissionGroupPermissions
            ADD CONSTRAINT CK_PermissionGroupPermissions_Level_0_3 CHECK ([Level] BETWEEN 0 AND 3);
END;

COMMIT TRANSACTION;
GO

-- Review: should show one constraint: ([Level]>=(0) AND [Level]<=(3))
SELECT name, definition
FROM sys.check_constraints
WHERE parent_object_id = OBJECT_ID(N'dbo.PermissionGroupPermissions');
