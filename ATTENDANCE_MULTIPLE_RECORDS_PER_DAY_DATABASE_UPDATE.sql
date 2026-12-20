/*
    Attendance: allow more than one record per employee per day
    (logout ends the record; a new login on the same day opens a new record).
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that opens a new record per login.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.AttendanceRecords', N'U') IS NULL
    THROW 51000, 'dbo.AttendanceRecords does not exist. Stop and verify the database.', 1;

-- 1) Drop every UNIQUE index whose key is exactly (EmployeeId, WorkDate), whatever its name.
DECLARE @IndexName sysname;
DECLARE @Sql nvarchar(max);

DECLARE unique_indexes CURSOR LOCAL FAST_FORWARD FOR
    SELECT i.name
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.AttendanceRecords')
      AND i.is_unique = 1
      AND i.is_primary_key = 0
      AND i.is_unique_constraint = 0
      AND (SELECT COUNT(*) FROM sys.index_columns ic
           WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0) = 2
      AND EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 AND c.name = N'EmployeeId')
      AND EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0 AND c.name = N'WorkDate');

OPEN unique_indexes;
FETCH NEXT FROM unique_indexes INTO @IndexName;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'DROP INDEX ' + QUOTENAME(@IndexName) + N' ON dbo.AttendanceRecords;';
    EXEC sys.sp_executesql @Sql;
    PRINT N'Dropped unique index: ' + @IndexName;
    FETCH NEXT FROM unique_indexes INTO @IndexName;
END
CLOSE unique_indexes;
DEALLOCATE unique_indexes;

-- 2) Recreate it as a normal (non-unique) index for fast lookups.
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_AttendanceRecords_EmployeeId_WorkDate'
                 AND object_id = OBJECT_ID(N'dbo.AttendanceRecords'))
    EXEC(N'CREATE INDEX IX_AttendanceRecords_EmployeeId_WorkDate
           ON dbo.AttendanceRecords (EmployeeId, WorkDate);');

COMMIT TRANSACTION;
GO

-- Check: the index must now show is_unique = 0.
SELECT i.name AS IndexName, i.is_unique
FROM sys.indexes i
WHERE i.object_id = OBJECT_ID(N'dbo.AttendanceRecords')
  AND i.name IS NOT NULL
ORDER BY i.name;
