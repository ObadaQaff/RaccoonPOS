/*
    HR phase 3B: public holidays calendar.
    A day (or range, e.g. Eid) in this table is never counted as an absence.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads dbo.PublicHolidays.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) Table
IF OBJECT_ID(N'dbo.PublicHolidays', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PublicHolidays
    (
        Id          int IDENTITY(1,1) NOT NULL,
        Name        nvarchar(max)     NOT NULL,
        StartDate   datetime2         NOT NULL,
        EndDate     datetime2         NOT NULL,
        Notes       nvarchar(max)     NULL,
        IsActive    bit               NOT NULL CONSTRAINT DF_PublicHolidays_IsActive DEFAULT (1),
        CreatedDate datetime2         NOT NULL CONSTRAINT DF_PublicHolidays_CreatedDate DEFAULT (SYSDATETIME()),
        UpdatedDate datetime2         NOT NULL CONSTRAINT DF_PublicHolidays_UpdatedDate DEFAULT (SYSDATETIME()),
        CONSTRAINT PK_PublicHolidays PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT CK_PublicHolidays_Range CHECK (EndDate >= StartDate)
    );
    PRINT N'Created table dbo.PublicHolidays';
END
ELSE
    PRINT N'dbo.PublicHolidays already exists';

-- 2) Index for the date-range lookups
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_PublicHolidays_StartDate_EndDate'
                 AND object_id = OBJECT_ID(N'dbo.PublicHolidays'))
    EXEC(N'CREATE INDEX IX_PublicHolidays_StartDate_EndDate
           ON dbo.PublicHolidays (StartDate, EndDate);');

COMMIT TRANSACTION;
GO

-- Check: table columns and index.
SELECT c.name AS ColumnName, t.name AS TypeName, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.PublicHolidays')
ORDER BY c.column_id;

SELECT i.name AS IndexName, i.is_unique
FROM sys.indexes i
WHERE i.object_id = OBJECT_ID(N'dbo.PublicHolidays')
  AND i.name IS NOT NULL;
