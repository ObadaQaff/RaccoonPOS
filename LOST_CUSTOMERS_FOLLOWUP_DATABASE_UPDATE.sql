/*
    Lost customers: follow-up and lost-sales value.
    - Adds to dbo.LostCustomers:
        CustomerName, CustomerPhone   optional contact so the customer can be called back
        UnitPrice                     sale price when the record was written (lost value = Quantity * UnitPrice)
        Status                        0 = new, 1 = ordered, 2 = customer notified, 3 = closed
        PurchaseRequestId             purchase request created from the record
        StatusUpdatedDate, StatusUpdatedByName
    - Existing rows keep their data and get Status = 0 (new). Nothing is deleted or changed.
    - New reasons (3 price too high, 4 alternative refused, 5 no prescription, 6 long wait)
      are values of the existing Reason column; no schema change is needed for them.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.LostCustomers', N'U') IS NULL
BEGIN
    RAISERROR(N'Table dbo.LostCustomers was not found. Run the main database update first.', 16, 1);
    ROLLBACK TRANSACTION;
    RETURN;
END;

IF COL_LENGTH(N'dbo.LostCustomers', N'CustomerName') IS NULL
    ALTER TABLE dbo.LostCustomers ADD CustomerName nvarchar(200) NULL;

IF COL_LENGTH(N'dbo.LostCustomers', N'CustomerPhone') IS NULL
    ALTER TABLE dbo.LostCustomers ADD CustomerPhone nvarchar(50) NULL;

IF COL_LENGTH(N'dbo.LostCustomers', N'UnitPrice') IS NULL
    ALTER TABLE dbo.LostCustomers ADD UnitPrice decimal(18,6) NULL;

IF COL_LENGTH(N'dbo.LostCustomers', N'Status') IS NULL
    ALTER TABLE dbo.LostCustomers ADD [Status] int NOT NULL
        CONSTRAINT DF_LostCustomers_Status DEFAULT (0);

IF COL_LENGTH(N'dbo.LostCustomers', N'PurchaseRequestId') IS NULL
    ALTER TABLE dbo.LostCustomers ADD PurchaseRequestId int NULL;

IF COL_LENGTH(N'dbo.LostCustomers', N'StatusUpdatedDate') IS NULL
    ALTER TABLE dbo.LostCustomers ADD StatusUpdatedDate datetime2 NULL;

IF COL_LENGTH(N'dbo.LostCustomers', N'StatusUpdatedByName') IS NULL
    ALTER TABLE dbo.LostCustomers ADD StatusUpdatedByName nvarchar(200) NULL;

COMMIT TRANSACTION;
GO

IF COL_LENGTH(N'dbo.LostCustomers', N'Status') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = N'IX_LostCustomers_Status' AND object_id = OBJECT_ID(N'dbo.LostCustomers'))
    CREATE INDEX IX_LostCustomers_Status ON dbo.LostCustomers ([Status]);
GO

-- Review: the columns, and the records per status.
SELECT c.name AS ColumnName, t.name AS TypeName, c.max_length, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.LostCustomers')
ORDER BY c.column_id;

SELECT [Status], COUNT(*) AS Records
FROM dbo.LostCustomers
GROUP BY [Status]
ORDER BY [Status];
