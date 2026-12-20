/*
    Cashier sessions: one active session per cashier and per employee.
    Active = Status Open (0) or Closing (3). Forgotten (4) and Closed (1) are not active.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this AFTER building the application version that knows the Forgotten status (4).
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.CashierSession', N'U') IS NULL
    THROW 51000, 'dbo.CashierSession does not exist. Stop and verify the database.', 1;

IF COL_LENGTH(N'dbo.CashierSession', N'EmployeeId') IS NULL
    THROW 51001, 'dbo.CashierSession.EmployeeId does not exist. Run CASHIER_SESSION_EMPLOYEE_DATABASE_UPDATE.sql first.', 1;

-- The server clock is UTC; the app stores Jordan local time (UTC+3).
DECLARE @LocalNow datetime2 = DATEADD(HOUR, 3, SYSUTCDATETIME());

-- 0) Before: active duplicates that will be marked Forgotten (newest active session is kept).
SELECT s.Id, s.CashierId, s.EmployeeId, s.OpenedAt, s.Status, N'will be marked Forgotten' AS Action
FROM dbo.CashierSession s
WHERE s.Status IN (0, 3)
  AND (EXISTS (SELECT 1 FROM dbo.CashierSession n
               WHERE n.CashierId = s.CashierId AND n.Status IN (0, 3)
                 AND (n.OpenedAt > s.OpenedAt OR (n.OpenedAt = s.OpenedAt AND n.Id > s.Id)))
    OR (s.EmployeeId IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.CashierSession n
               WHERE n.EmployeeId = s.EmployeeId AND n.Status IN (0, 3)
                 AND (n.OpenedAt > s.OpenedAt OR (n.OpenedAt = s.OpenedAt AND n.Id > s.Id)))));

-- 1) Mark older active duplicates (same cashier) as Forgotten.
UPDATE s
SET s.Status = 4,
    s.ClosingNotes = LEFT(CONCAT(s.ClosingNotes, CASE WHEN s.ClosingNotes IS NULL THEN N'' ELSE N' | ' END,
                                 N'Marked forgotten: duplicate active session'), 4000),
    s.UpdatedDate = @LocalNow
FROM dbo.CashierSession s
WHERE s.Status IN (0, 3)
  AND EXISTS (SELECT 1 FROM dbo.CashierSession n
              WHERE n.CashierId = s.CashierId AND n.Status IN (0, 3)
                AND (n.OpenedAt > s.OpenedAt OR (n.OpenedAt = s.OpenedAt AND n.Id > s.Id)));

-- 2) Mark older active duplicates (same employee) as Forgotten.
UPDATE s
SET s.Status = 4,
    s.ClosingNotes = LEFT(CONCAT(s.ClosingNotes, CASE WHEN s.ClosingNotes IS NULL THEN N'' ELSE N' | ' END,
                                 N'Marked forgotten: duplicate active session'), 4000),
    s.UpdatedDate = @LocalNow
FROM dbo.CashierSession s
WHERE s.Status IN (0, 3)
  AND s.EmployeeId IS NOT NULL
  AND EXISTS (SELECT 1 FROM dbo.CashierSession n
              WHERE n.EmployeeId = s.EmployeeId AND n.Status IN (0, 3)
                AND (n.OpenedAt > s.OpenedAt OR (n.OpenedAt = s.OpenedAt AND n.Id > s.Id)));

-- 3) Filtered unique indexes: at most one active session per cashier and per employee.
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'UX_CashierSession_CashierId_Active'
                 AND object_id = OBJECT_ID(N'dbo.CashierSession'))
    EXEC(N'CREATE UNIQUE INDEX UX_CashierSession_CashierId_Active
           ON dbo.CashierSession (CashierId)
           WHERE [Status] IN (0, 3);');

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'UX_CashierSession_EmployeeId_Active'
                 AND object_id = OBJECT_ID(N'dbo.CashierSession'))
    EXEC(N'CREATE UNIQUE INDEX UX_CashierSession_EmployeeId_Active
           ON dbo.CashierSession (EmployeeId)
           WHERE [EmployeeId] IS NOT NULL AND [Status] IN (0, 3);');

COMMIT TRANSACTION;
GO

-- Check 1: both indexes exist and are unique + filtered.
SELECT i.name AS IndexName, i.is_unique, i.has_filter, i.filter_definition
FROM sys.indexes i
WHERE i.object_id = OBJECT_ID(N'dbo.CashierSession')
  AND i.name LIKE N'UX_CashierSession_%';

-- Check 2: sessions that are still active, and the forgotten ones (open longer than 16 hours shows as forgotten in the app).
DECLARE @LocalNow2 datetime2 = DATEADD(HOUR, 3, SYSUTCDATETIME());
SELECT s.Id, s.CashierId, u.Name AS CashierName, s.EmployeeId, s.OpenedAt, s.ClosedAt, s.Status, s.ClosingNotes,
       DATEDIFF(HOUR, s.OpenedAt, @LocalNow2) AS HoursOpen
FROM dbo.CashierSession s
JOIN dbo.[User] u ON u.Id = s.CashierId
WHERE s.Status IN (0, 3, 4)
ORDER BY s.OpenedAt;
