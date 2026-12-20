/*
    Cashier session -> employee link
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads CashierSession.EmployeeId.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.CashierSession', N'U') IS NULL
    THROW 51000, 'dbo.CashierSession does not exist. Stop and verify the database.', 1;

IF OBJECT_ID(N'dbo.Employees', N'U') IS NULL
    THROW 51001, 'dbo.Employees does not exist. Stop and verify the database.', 1;

IF COL_LENGTH(N'dbo.CashierSession', N'EmployeeId') IS NULL
    ALTER TABLE dbo.CashierSession ADD EmployeeId int NULL;

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys
               WHERE name = N'FK_CashierSession_Employees_EmployeeId'
                 AND parent_object_id = OBJECT_ID(N'dbo.CashierSession'))
    EXEC(N'ALTER TABLE dbo.CashierSession
           ADD CONSTRAINT FK_CashierSession_Employees_EmployeeId
           FOREIGN KEY (EmployeeId) REFERENCES dbo.Employees (Id);');

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_CashierSession_EmployeeId'
                 AND object_id = OBJECT_ID(N'dbo.CashierSession'))
    EXEC(N'CREATE INDEX IX_CashierSession_EmployeeId
           ON dbo.CashierSession (EmployeeId);');

-- Fill existing sessions from the current employee-user link.
EXEC(N'UPDATE s
       SET s.EmployeeId = e.Id
       FROM dbo.CashierSession s
       JOIN dbo.Employees e ON e.UserId = s.CashierId
       WHERE s.EmployeeId IS NULL;');

COMMIT TRANSACTION;
GO

-- Check: sessions of users without an employee file (e.g. the default admin) stay unlinked.
SELECT
    SUM(CASE WHEN EmployeeId IS NOT NULL THEN 1 ELSE 0 END) AS LinkedSessions,
    SUM(CASE WHEN EmployeeId IS NULL THEN 1 ELSE 0 END) AS UnlinkedSessions
FROM dbo.CashierSession;
