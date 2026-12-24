/*
    POS retail (piece/strip) sale: snapshot of the piece settings on the invoice line.
    - Three nullable columns on InvoiceLine, filled only for a line that contains pieces.
    - NULL = old line or a line without pieces; the application then uses the unit's current settings.
    - No existing row is changed.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.InvoiceLine', N'RetailPartsPerUnitSnapshot') IS NULL
    ALTER TABLE dbo.InvoiceLine ADD RetailPartsPerUnitSnapshot decimal(18,6) NULL;

IF COL_LENGTH(N'dbo.InvoiceLine', N'RetailPiecePriceSnapshot') IS NULL
    ALTER TABLE dbo.InvoiceLine ADD RetailPiecePriceSnapshot decimal(18,6) NULL;

IF COL_LENGTH(N'dbo.InvoiceLine', N'RetailPieceCostSnapshot') IS NULL
    ALTER TABLE dbo.InvoiceLine ADD RetailPieceCostSnapshot decimal(18,6) NULL;

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.precision, c.scale, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.InvoiceLine')
  AND c.name LIKE N'Retail%Snapshot'
ORDER BY c.column_id;
