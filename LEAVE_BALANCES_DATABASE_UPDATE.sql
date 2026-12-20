/*
    HR phase 4A: leave balances.
    - LeaveTypes: DeductsBalance, SeniorAnnualBalance, SeniorAfterYears, MaxCarryOverDays
    - LeaveBalances: CarriedOverDays, IsManualEntitlement (table created if missing)
    - Seeds 3 leave types (only if a type with the same name does not exist):
        إجازة سنوية     14 days, 21 after 5 years of service, carry over up to 7 days
        إجازة مرضية     14 days, no carry over
        إجازة بدون راتب  unpaid, no balance (deducted from salary in phase 5)
    - Existing unpaid types (IsPaid = 0) are set to DeductsBalance = 0.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) LeaveTypes columns
IF COL_LENGTH(N'dbo.LeaveTypes', N'DeductsBalance') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD DeductsBalance bit NOT NULL CONSTRAINT DF_LeaveTypes_DeductsBalance DEFAULT (1);
IF COL_LENGTH(N'dbo.LeaveTypes', N'SeniorAnnualBalance') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD SeniorAnnualBalance decimal(18,6) NOT NULL CONSTRAINT DF_LeaveTypes_SeniorAnnualBalance DEFAULT (0);
IF COL_LENGTH(N'dbo.LeaveTypes', N'SeniorAfterYears') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD SeniorAfterYears int NOT NULL CONSTRAINT DF_LeaveTypes_SeniorAfterYears DEFAULT (0);
IF COL_LENGTH(N'dbo.LeaveTypes', N'MaxCarryOverDays') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD MaxCarryOverDays decimal(18,6) NOT NULL CONSTRAINT DF_LeaveTypes_MaxCarryOverDays DEFAULT (0);

-- 2) LeaveBalances table (exists from AddHrModule.sql; created here only if missing)
IF OBJECT_ID(N'dbo.LeaveBalances', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LeaveBalances
    (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeaveBalances PRIMARY KEY,
        EmployeeId INT NOT NULL,
        LeaveTypeId INT NOT NULL,
        [Year] INT NOT NULL,
        EntitledDays DECIMAL(18,6) NOT NULL CONSTRAINT DF_LeaveBalances_EntitledDays DEFAULT(0),
        UsedDays DECIMAL(18,6) NOT NULL CONSTRAINT DF_LeaveBalances_UsedDays DEFAULT(0),
        CreatedDate DATETIME2 NOT NULL CONSTRAINT DF_LeaveBalances_CreatedDate DEFAULT(SYSDATETIME()),
        UpdatedDate DATETIME2 NOT NULL CONSTRAINT DF_LeaveBalances_UpdatedDate DEFAULT(SYSDATETIME()),
        CONSTRAINT FK_LeaveBalances_Employees FOREIGN KEY(EmployeeId) REFERENCES dbo.Employees(Id) ON DELETE CASCADE,
        CONSTRAINT FK_LeaveBalances_LeaveTypes FOREIGN KEY(LeaveTypeId) REFERENCES dbo.LeaveTypes(Id),
        CONSTRAINT UQ_LeaveBalances_Employee_Type_Year UNIQUE(EmployeeId, LeaveTypeId, [Year])
    );
    PRINT N'Created table dbo.LeaveBalances';
END

-- 3) LeaveBalances columns
IF COL_LENGTH(N'dbo.LeaveBalances', N'CarriedOverDays') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD CarriedOverDays decimal(18,6) NOT NULL CONSTRAINT DF_LeaveBalances_CarriedOverDays DEFAULT (0);
IF COL_LENGTH(N'dbo.LeaveBalances', N'IsManualEntitlement') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD IsManualEntitlement bit NOT NULL CONSTRAINT DF_LeaveBalances_IsManualEntitlement DEFAULT (0);

COMMIT TRANSACTION;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 4) Unpaid types never use a balance
EXEC(N'UPDATE dbo.LeaveTypes SET DeductsBalance = 0, UpdatedDate = SYSDATETIME() WHERE IsPaid = 0 AND DeductsBalance = 1;');

-- 5) Default types (Jordan labour law)
IF NOT EXISTS (SELECT 1 FROM dbo.LeaveTypes WHERE Name = N'إجازة سنوية')
    EXEC(N'INSERT INTO dbo.LeaveTypes (Name, IsPaid, DefaultAnnualBalance, IsActive, DeductsBalance, SeniorAnnualBalance, SeniorAfterYears, MaxCarryOverDays, CreatedDate, UpdatedDate)
           VALUES (N''إجازة سنوية'', 1, 14, 1, 1, 21, 5, 7, SYSDATETIME(), SYSDATETIME());');
IF NOT EXISTS (SELECT 1 FROM dbo.LeaveTypes WHERE Name = N'إجازة مرضية')
    EXEC(N'INSERT INTO dbo.LeaveTypes (Name, IsPaid, DefaultAnnualBalance, IsActive, DeductsBalance, SeniorAnnualBalance, SeniorAfterYears, MaxCarryOverDays, CreatedDate, UpdatedDate)
           VALUES (N''إجازة مرضية'', 1, 14, 1, 1, 0, 0, 0, SYSDATETIME(), SYSDATETIME());');
IF NOT EXISTS (SELECT 1 FROM dbo.LeaveTypes WHERE Name = N'إجازة بدون راتب')
    EXEC(N'INSERT INTO dbo.LeaveTypes (Name, IsPaid, DefaultAnnualBalance, IsActive, DeductsBalance, SeniorAnnualBalance, SeniorAfterYears, MaxCarryOverDays, CreatedDate, UpdatedDate)
           VALUES (N''إجازة بدون راتب'', 0, 0, 1, 0, 0, 0, 0, SYSDATETIME(), SYSDATETIME());');

COMMIT TRANSACTION;
GO

-- 6) Review: all leave types after the update
SELECT Id, Name, IsPaid, DeductsBalance, DefaultAnnualBalance, SeniorAnnualBalance, SeniorAfterYears, MaxCarryOverDays, IsActive
FROM dbo.LeaveTypes
ORDER BY Id;
