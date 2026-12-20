/*
    HR phase 5A: payroll from attendance - rules and review storage.
    - New table dbo.PayrollAttendanceReviews: the manager's monthly decision per employee
      (approved overtime, late deduction confirmed or cancelled).
    - dbo.EmployeePayrolls: new column LateDeduction (default 0).
    - AppSettings: 7 payroll rules with their defaults. Existing settings are left unchanged.
        HR.Payroll.MonthDivisorDays      = 30    (daily rate = salary / 30)
        HR.Payroll.FallbackDailyHours    = 8     (hours per day when the day has no shift)
        HR.Payroll.OvertimeRate          = 1.25  (normal working day)
        HR.Payroll.HolidayOvertimeRate   = 1.5   (public holiday or rest day)
        HR.Payroll.LateDeductionEnabled  = 1     (late minutes proposed as a deduction; the manager confirms or cancels)
        HR.Payroll.AutoAbsenceDeduction  = 1     (absent days deducted automatically)
        HR.Payroll.ProrateEnabled        = 1     (prorated salary for joiners and leavers)
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new table and column.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1) Monthly attendance review per employee
IF OBJECT_ID(N'dbo.PayrollAttendanceReviews', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PayrollAttendanceReviews
    (
        Id                             int IDENTITY(1,1) NOT NULL,
        EmployeeId                     int            NOT NULL,
        PeriodMonth                    datetime2      NOT NULL,
        ApprovedOvertimeMinutes        int            NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_ApprovedOvertimeMinutes DEFAULT (0),
        ApprovedHolidayOvertimeMinutes int            NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_ApprovedHolidayOvertimeMinutes DEFAULT (0),
        OvertimeApproved               bit            NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_OvertimeApproved DEFAULT (0),
        LateDecision                   int            NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_LateDecision DEFAULT (0),
        OvertimeAmount                 decimal(18,6)  NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_OvertimeAmount DEFAULT (0),
        LateDeductionAmount            decimal(18,6)  NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_LateDeductionAmount DEFAULT (0),
        Note                           nvarchar(max)  NULL,
        ReviewedBy                     int            NULL,
        ReviewedAt                     datetime2      NULL,
        CreatedDate                    datetime2      NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_CreatedDate DEFAULT (SYSDATETIME()),
        UpdatedDate                    datetime2      NOT NULL CONSTRAINT DF_PayrollAttendanceReviews_UpdatedDate DEFAULT (SYSDATETIME()),
        CONSTRAINT PK_PayrollAttendanceReviews PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_PayrollAttendanceReviews_Employees_EmployeeId FOREIGN KEY (EmployeeId) REFERENCES dbo.Employees (Id) ON DELETE CASCADE,
        CONSTRAINT CK_PayrollAttendanceReviews_LateDecision CHECK (LateDecision IN (0, 1, 2))
    );
    PRINT N'Created table dbo.PayrollAttendanceReviews';
END
ELSE
    PRINT N'dbo.PayrollAttendanceReviews already exists';

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_PayrollAttendanceReviews_EmployeeId_PeriodMonth'
                 AND object_id = OBJECT_ID(N'dbo.PayrollAttendanceReviews'))
    EXEC(N'CREATE UNIQUE INDEX IX_PayrollAttendanceReviews_EmployeeId_PeriodMonth
           ON dbo.PayrollAttendanceReviews (EmployeeId, PeriodMonth);');

-- 2) Confirmed late deduction on the payroll row
IF COL_LENGTH(N'dbo.EmployeePayrolls', N'LateDeduction') IS NULL
    ALTER TABLE dbo.EmployeePayrolls ADD LateDeduction decimal(18,6) NOT NULL CONSTRAINT DF_EmployeePayrolls_LateDeduction DEFAULT (0);

-- 3) Organization-wide payroll rules (defaults only when the setting does not exist yet)
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.MonthDivisorDays')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.MonthDivisorDays', N'30', N'Payroll: days the monthly salary is divided by to get the daily rate.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.FallbackDailyHours')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.FallbackDailyHours', N'8', N'Payroll: hours per day used for the hourly rate when the day has no shift.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.OvertimeRate')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.OvertimeRate', N'1.25', N'Payroll: overtime multiplier on a normal working day.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.HolidayOvertimeRate')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.HolidayOvertimeRate', N'1.5', N'Payroll: overtime multiplier on a public holiday or rest day.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.LateDeductionEnabled')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.LateDeductionEnabled', N'1', N'Payroll: 1 = late/early-leave minutes are proposed as a deduction for the manager to confirm.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.AutoAbsenceDeduction')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.AutoAbsenceDeduction', N'1', N'Payroll: 1 = absent days are deducted automatically.', SYSDATETIME(), SYSDATETIME());
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WHERE [Key] = N'HR.Payroll.ProrateEnabled')
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES (N'HR.Payroll.ProrateEnabled', N'1', N'Payroll: 1 = salary is prorated for employees who join or leave during the month.', SYSDATETIME(), SYSDATETIME());

COMMIT TRANSACTION;
GO

-- 4) Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.PayrollAttendanceReviews')
ORDER BY c.column_id;

SELECT COL_LENGTH(N'dbo.EmployeePayrolls', N'LateDeduction') AS LateDeductionColumnBytes;

SELECT [Key], [Value] FROM dbo.AppSettings WHERE [Key] LIKE N'HR.Payroll.%' ORDER BY [Key];
