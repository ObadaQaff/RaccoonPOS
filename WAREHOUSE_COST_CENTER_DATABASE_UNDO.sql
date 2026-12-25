/*
    Undo of WAREHOUSE_COST_CENTER_DATABASE_UPDATE.sql. Run by hand only, with a build that has no warehouse cost center.
    - Removes the column and the update runner's history row.
    - Journal lines that were already posted keep their cost center; this script does not touch them.
    Note: a build that has the warehouse cost center adds the column again at startup.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.Warehouse', N'CostCenterId') IS NOT NULL
    ALTER TABLE dbo.Warehouse DROP COLUMN CostCenterId;

IF OBJECT_ID(N'dbo.__RoccoposScriptHistory', N'U') IS NOT NULL
    DELETE FROM dbo.__RoccoposScriptHistory WHERE ScriptName = N'WAREHOUSE_COST_CENTER';

COMMIT TRANSACTION;
