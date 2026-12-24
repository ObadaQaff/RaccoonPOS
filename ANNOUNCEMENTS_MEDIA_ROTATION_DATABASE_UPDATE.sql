/*
    Announcements board: video direction.
    - dbo.Announcements gets MediaRotation: the degrees (0, 90, 180, 270) the video is turned clockwise when shown.
      Phones store a video sideways and note its real direction; the player in the application ignores the note.
    Existing announcements keep working: the column defaults to 0 (shown as stored).
    Run ANNOUNCEMENTS_DATABASE_UPDATE.sql and ANNOUNCEMENTS_MEDIA_DATABASE_UPDATE.sql first.
    Apply manually to the POS database after taking a backup.
    SQL Server compatible and safe to run more than once.
    Run this BEFORE starting the application build that reads the new column.
*/
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Announcements', N'U') IS NULL
BEGIN
    RAISERROR(N'Run ANNOUNCEMENTS_DATABASE_UPDATE.sql first: dbo.Announcements is missing.', 16, 1);
    RETURN;
END;

IF COL_LENGTH(N'dbo.Announcements', N'MediaRotation') IS NULL
    ALTER TABLE dbo.Announcements ADD MediaRotation int NOT NULL CONSTRAINT DF_Announcements_MediaRotation DEFAULT (0);
GO

-- Review: how many announcements carry a turned video.
SELECT COUNT(*) AS Announcements, ISNULL(SUM(CASE WHEN MediaRotation <> 0 THEN 1 ELSE 0 END), 0) AS TurnedVideos
FROM dbo.Announcements;
