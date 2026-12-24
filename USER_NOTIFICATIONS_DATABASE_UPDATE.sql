/*
    Shared notifications table (notifications phase 2).
    - dbo.UserNotifications   one row per user per event, for every system except tasks (tasks keep dbo.WorkTaskNotifications)
    Category: the system that sent it ('Goals' now; other systems later). Message: a key the application translates.
    EntityId: the record to open. EventKey: the same event is never stored twice for the same user.
    CreatedDate and UpdatedDate are UTC.
    Only a new table is created. No existing table or row is changed.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new table.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.WorkGoals', N'U') IS NULL
    THROW 51000, 'dbo.WorkGoals is missing. Run the Goals and Tasks scripts first.', 1;

IF OBJECT_ID(N'dbo.UserNotifications', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.UserNotifications (
        Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_UserNotifications PRIMARY KEY,
        RecipientUserId int           NOT NULL,
        Category        nvarchar(40)  NOT NULL,
        Message         nvarchar(60)  NOT NULL,
        Title           nvarchar(200) NOT NULL,
        EntityId        int           NOT NULL,
        EventKey        nvarchar(150) NOT NULL,
        IsRead          bit           NOT NULL CONSTRAINT DF_UserNotifications_IsRead DEFAULT (0),
        CreatedDate     datetime2     NOT NULL,
        UpdatedDate     datetime2     NOT NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.UserNotifications') AND name = N'UX_UserNotifications_Recipient_EventKey')
    CREATE UNIQUE INDEX UX_UserNotifications_Recipient_EventKey ON dbo.UserNotifications (RecipientUserId, EventKey);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.UserNotifications') AND name = N'IX_UserNotifications_Recipient_IsRead')
    CREATE INDEX IX_UserNotifications_Recipient_IsRead ON dbo.UserNotifications (RecipientUserId, IsRead);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.UserNotifications') AND name = N'IX_UserNotifications_CreatedDate')
    CREATE INDEX IX_UserNotifications_CreatedDate ON dbo.UserNotifications (CreatedDate);

COMMIT TRANSACTION;
GO

-- Review
SELECT c.name AS ColumnName, t.name AS TypeName, c.max_length, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.UserNotifications')
ORDER BY c.column_id;
