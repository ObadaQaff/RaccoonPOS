/*
    Announcements board (phase 2): audio and video.
    - dbo.Announcements gets: MediaKind (0 none, 1 audio, 2 video), MediaVersion, MediaExtension,
      MediaSeconds, MediaBytes, MediaUrl (an outside link, opened in the browser).
    - dbo.AnnouncementMedia   one optional audio / video file per announcement, kept apart so lists stay light.
    Existing announcements keep working: the new columns default to "no media".
    Run ANNOUNCEMENTS_DATABASE_UPDATE.sql first.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new columns.
*/
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Announcements', N'U') IS NULL
BEGIN
    RAISERROR(N'Run ANNOUNCEMENTS_DATABASE_UPDATE.sql first: dbo.Announcements is missing.', 16, 1);
    RETURN;
END;

BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.Announcements', N'MediaKind') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaKind int NOT NULL CONSTRAINT DF_Announcements_MediaKind DEFAULT (0);

IF COL_LENGTH(N'dbo.Announcements', N'MediaVersion') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaVersion int NOT NULL CONSTRAINT DF_Announcements_MediaVersion DEFAULT (0);

IF COL_LENGTH(N'dbo.Announcements', N'MediaExtension') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaExtension nvarchar(10) NULL;

IF COL_LENGTH(N'dbo.Announcements', N'MediaSeconds') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaSeconds int NULL;

IF COL_LENGTH(N'dbo.Announcements', N'MediaBytes') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaBytes int NOT NULL CONSTRAINT DF_Announcements_MediaBytes DEFAULT (0);

IF COL_LENGTH(N'dbo.Announcements', N'MediaUrl') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaUrl nvarchar(500) NULL;

IF OBJECT_ID(N'dbo.AnnouncementMedia', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AnnouncementMedia (
        AnnouncementId int            NOT NULL CONSTRAINT PK_AnnouncementMedia PRIMARY KEY,
        Content        varbinary(max) NOT NULL,
        CONSTRAINT FK_AnnouncementMedia_Announcements FOREIGN KEY (AnnouncementId)
            REFERENCES dbo.Announcements (Id) ON DELETE CASCADE
    );
END;

COMMIT TRANSACTION;
GO

-- Review: the new columns and the stored files.
SELECT c.name AS ColumnName, t.name AS TypeName, c.max_length, c.is_nullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.Announcements') AND c.name LIKE N'Media%'
ORDER BY c.column_id;

SELECT COUNT(*) AS MediaFiles, ISNULL(SUM(CAST(DATALENGTH(Content) AS bigint)), 0) / 1024 AS TotalKB
FROM dbo.AnnouncementMedia;
