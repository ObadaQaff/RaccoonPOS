/*
    HR phase 4A2: configurable leave rules.
    - LeaveTypes: CountHolidays, CountRestDays, AllowHalfDay (all default 0 = off)
    - LeaveRequests: IsHalfDay (default 0)
    - AppSettings: HR.DefaultRestDays = '5' (Friday; DayOfWeek numbers 0 = Sunday ... 6 = Saturday, comma separated)
                   HR.PendingReservesLeaveBalance = '1' (pending requests reserve the balance)
      Existing settings are left unchanged.
    Run LEAVE_BALANCES_DATABASE_UPDATE.sql (phase 4A) first.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) LeaveTypes columns
IF COL_LENGTH(N'dbo.LeaveTypes', N'CountHolidays') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD CountHolidays bit NOT NULL CONSTRAINT DF_LeaveTypes_CountHolidays DEFAULT (0);
IF COL_LENGTH(N'dbo.LeaveTypes', N'CountRestDays') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD CountRestDays bit NOT NULL CONSTRAINT DF_LeaveTypes_CountRestDays DEFAULT (0);
IF COL_LENGTH(N'dbo.LeaveTypes', N'AllowHalfDay') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD AllowHalfDay bit NOT NULL CONSTRAINT DF_LeaveTypes_AllowHalfDay DEFAULT (0);

-- 2) LeaveRequests column
IF COL_LENGTH(N'dbo.LeaveRequests', N'IsHalfDay') IS NULL
    ALTER TABLE dbo.LeaveRequests ADD IsHalfDay bit NOT NULL CONSTRAINT DF_LeaveRequests_IsHalfDay DEFAULT (0);

-- 3) Organization-wide leave rules
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.DefaultRestDays')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.DefaultRestDays', N'5', N'Rest days for employees with no roster (DayOfWeek numbers, 0 = Sunday, comma separated).', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.PendingReservesLeaveBalance')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.PendingReservesLeaveBalance', N'1', N'1 = pending leave requests reserve the leave balance.', SYSDATETIME(), SYSDATETIME());

COMMIT TRANSACTION;
GO

-- 4) Review
SELECT Id, Name, DeductsBalance, CountHolidays, CountRestDays, AllowHalfDay, IsActive FROM dbo.LeaveTypes ORDER BY Id;
SELECT [Key], [Value] FROM dbo.AppSettings WHERE [Key] IN (N'HR.DefaultRestDays', N'HR.PendingReservesLeaveBalance');
