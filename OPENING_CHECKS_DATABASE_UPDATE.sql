/*
    Opening-balance checks: checks that existed before the system was started.
    - Two nullable columns on Check, filled only for an opening check.
    - NULL = a normal check (invoice, voucher or stock-in); nothing changes for it.
    - No existing row is changed.
    SQL Server compatible and safe to run more than once.
    The application also adds these columns at startup when they are missing.
    Undo: OPENING_CHECKS_DATABASE_UNDO.sql
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.[Check]', N'OpeningDirection') IS NULL
    ALTER TABLE dbo.[Check] ADD OpeningDirection int NULL;

IF COL_LENGTH(N'dbo.[Check]', N'OpeningPartyUserId') IS NULL
    ALTER TABLE dbo.[Check] ADD OpeningPartyUserId int NULL;

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.[Check]')
  AND c.name IN (N'OpeningDirection', N'OpeningPartyUserId')
ORDER BY c.column_id;
