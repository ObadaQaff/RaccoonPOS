/*
    Undo of OPENING_CHECKS_DATABASE_UPDATE.sql. Run by hand only, with a build that has no opening checks.
    - Stops when an opening check that is not cancelled exists, so nothing is lost silently:
      cancel those checks in the application first (that also undoes their opening entries).
    - Removes the two columns and the update runner's history row.
    Note: a build that has opening checks adds the columns again at startup.
*/
SET XACT_ABORT ON;

DECLARE @openChecks int = 0;
IF COL_LENGTH(N'dbo.[Check]', N'OpeningDirection') IS NOT NULL
    EXEC sp_executesql
        N'SELECT @n = COUNT(*) FROM dbo.[Check] WHERE OpeningDirection IS NOT NULL AND [Status] <> 5',
        N'@n int OUTPUT',
        @n = @openChecks OUTPUT;

IF @openChecks > 0
BEGIN
    RAISERROR(N'%d opening check(s) are not cancelled. Cancel them in the application first.', 16, 1, @openChecks);
    RETURN;
END;

BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.[Check]', N'OpeningDirection') IS NOT NULL
    ALTER TABLE dbo.[Check] DROP COLUMN OpeningDirection;

IF COL_LENGTH(N'dbo.[Check]', N'OpeningPartyUserId') IS NOT NULL
    ALTER TABLE dbo.[Check] DROP COLUMN OpeningPartyUserId;

IF OBJECT_ID(N'dbo.__RoccoposScriptHistory', N'U') IS NOT NULL
    DELETE FROM dbo.__RoccoposScriptHistory WHERE ScriptName = N'OPENING_CHECKS';

COMMIT TRANSACTION;
