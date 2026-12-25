/*
    Cost center of a warehouse: revenue and expense lines of the automatic entries of a
    warehouse's documents are recorded on this center.
    - One nullable column on Warehouse. NULL = no center; entries stay as they are today.
    - No existing row is changed.
    SQL Server compatible and safe to run more than once.
    The application also adds this column at startup when it is missing.
    Undo: WAREHOUSE_COST_CENTER_DATABASE_UNDO.sql
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.Warehouse', N'CostCenterId') IS NULL
    ALTER TABLE dbo.Warehouse ADD CostCenterId int NULL;

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.Warehouse')
  AND c.name = N'CostCenterId';
