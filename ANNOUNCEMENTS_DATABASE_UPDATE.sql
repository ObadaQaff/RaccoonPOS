/*
    Announcements board (phase 1).
    - dbo.Announcements        the announcement: text, template, audience, period, pinned / important
    - dbo.AnnouncementImages   one optional compressed image per announcement, kept apart so lists stay light
    - dbo.AnnouncementReads    who read which announcement and when (one row per user per announcement)
    Audience: 0 = everyone, 1 = one branch (AudienceId = Branches.Id), 2 = one permission group (AudienceId = PermissionGroups.Id).
    Template: 0 general, 1 employee of the month, 2 welcome, 3 circular, 4 schedule change, 5 offer, 6 product alert, 7 greeting.
    Only new tables are created. No existing table or row is changed.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new tables.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.Announcements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Announcements (
        Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Announcements PRIMARY KEY,
        Title              nvarchar(200)  NOT NULL,
        Body               nvarchar(max)  NULL,
        Template           int            NOT NULL CONSTRAINT DF_Announcements_Template DEFAULT (0),
        IsImportant        bit            NOT NULL CONSTRAINT DF_Announcements_IsImportant DEFAULT (0),
        IsPinned           bit            NOT NULL CONSTRAINT DF_Announcements_IsPinned DEFAULT (0),
        StartDate          datetime2      NOT NULL,
        EndDate            datetime2      NULL,
        Audience           int            NOT NULL CONSTRAINT DF_Announcements_Audience DEFAULT (0),
        AudienceId         int            NULL,
        FeaturedEmployeeId int            NULL,
        FeaturedName       nvarchar(200)  NULL,
        HasImage           bit            NOT NULL CONSTRAINT DF_Announcements_HasImage DEFAULT (0),
        ImageVersion       int            NOT NULL CONSTRAINT DF_Announcements_ImageVersion DEFAULT (0),
        CreatedBy          int            NULL,
        CreatedByName      nvarchar(200)  NOT NULL CONSTRAINT DF_Announcements_CreatedByName DEFAULT (N''),
        IsDeleted          bit            NOT NULL CONSTRAINT DF_Announcements_IsDeleted DEFAULT (0),
        CreatedDate        datetime2      NOT NULL,
        UpdatedDate        datetime2      NOT NULL
    );
END;

IF OBJECT_ID(N'dbo.AnnouncementImages', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AnnouncementImages (
        AnnouncementId int            NOT NULL CONSTRAINT PK_AnnouncementImages PRIMARY KEY,
        Content        varbinary(max) NOT NULL,
        CONSTRAINT FK_AnnouncementImages_Announcements FOREIGN KEY (AnnouncementId)
            REFERENCES dbo.Announcements (Id) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'dbo.AnnouncementReads', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AnnouncementReads (
        Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnnouncementReads PRIMARY KEY,
        AnnouncementId int           NOT NULL,
        UserId         int           NOT NULL,
        UserName       nvarchar(200) NOT NULL CONSTRAINT DF_AnnouncementReads_UserName DEFAULT (N''),
        ReadDate       datetime2     NOT NULL,
        CONSTRAINT FK_AnnouncementReads_Announcements FOREIGN KEY (AnnouncementId)
            REFERENCES dbo.Announcements (Id) ON DELETE CASCADE
    );
END;

COMMIT TRANSACTION;
GO

IF OBJECT_ID(N'dbo.Announcements', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = N'IX_Announcements_Active' AND object_id = OBJECT_ID(N'dbo.Announcements'))
    CREATE INDEX IX_Announcements_Active ON dbo.Announcements (IsDeleted, StartDate, EndDate);
GO

IF OBJECT_ID(N'dbo.AnnouncementReads', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE name = N'UX_AnnouncementReads_Announcement_User' AND object_id = OBJECT_ID(N'dbo.AnnouncementReads'))
    CREATE UNIQUE INDEX UX_AnnouncementReads_Announcement_User ON dbo.AnnouncementReads (AnnouncementId, UserId);
GO

-- Review: the three tables and their row counts.
SELECT t.name AS TableName, SUM(p.rows) AS Records
FROM sys.tables t
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
WHERE t.name IN (N'Announcements', N'AnnouncementImages', N'AnnouncementReads')
GROUP BY t.name
ORDER BY t.name;
