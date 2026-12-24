using RaccoonWarehouse.Domain.Base;

namespace RaccoonWarehouse.Domain.Announcements;

public enum AnnouncementTemplate
{
    General = 0, EmployeeOfMonth = 1, Welcome = 2, Circular = 3,
    ScheduleChange = 4, Offer = 5, ProductAlert = 6, Greeting = 7
}

// AudienceId: the branch for Branch, the permission group for PermissionGroup, empty for Everyone.
public enum AnnouncementAudience { Everyone = 0, Branch = 1, PermissionGroup = 2 }

public enum AnnouncementMediaKind { None = 0, Audio = 1, Video = 2 }

public sealed class Announcement : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public AnnouncementTemplate Template { get; set; }
    /// <summary>Shown once in a window after sign-in until the user confirms reading it.</summary>
    public bool IsImportant { get; set; }
    public bool IsPinned { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public AnnouncementAudience Audience { get; set; }
    public int? AudienceId { get; set; }
    // The employee the announcement is about (employee of the month, welcome, greeting).
    public int? FeaturedEmployeeId { get; set; }
    public string? FeaturedName { get; set; }
    public bool HasImage { get; set; }
    /// <summary>Grows when the image is replaced, so the copy saved on each computer is refreshed.</summary>
    public int ImageVersion { get; set; }
    public AnnouncementMediaKind MediaKind { get; set; }
    /// <summary>Grows when the file is replaced, so the copy saved on each computer is refreshed.</summary>
    public int MediaVersion { get; set; }
    // With the dot, lower case (".mp3", ".mp4"): the player picks the decoder from it.
    public string? MediaExtension { get; set; }
    public int? MediaSeconds { get; set; }
    public int MediaBytes { get; set; }
    /// <summary>Degrees (0, 90, 180, 270) the video is turned clockwise when shown; phones store it sideways.</summary>
    public int MediaRotation { get; set; }
    /// <summary>An outside link (a long video), opened in the browser.</summary>
    public string? MediaUrl { get; set; }
    public int? CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }
}

public sealed class AnnouncementImage
{
    public int AnnouncementId { get; set; }
    public byte[] Content { get; set; } = Array.Empty<byte>();
}

/// <summary>The audio / video file of an announcement, kept apart so lists stay light.</summary>
public sealed class AnnouncementMedia
{
    public int AnnouncementId { get; set; }
    public byte[] Content { get; set; } = Array.Empty<byte>();
}

public sealed class AnnouncementRead
{
    public int Id { get; set; }
    public int AnnouncementId { get; set; }
    public int UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public DateTime ReadDate { get; set; }
}

/// <summary>An announcement as one user sees it.</summary>
public sealed class AnnouncementItem
{
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Body { get; init; }
    public AnnouncementTemplate Template { get; init; }
    public bool IsImportant { get; init; }
    public bool IsPinned { get; init; }
    public DateTime StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public AnnouncementAudience Audience { get; init; }
    public int? AudienceId { get; init; }
    public int? FeaturedEmployeeId { get; init; }
    public string? FeaturedName { get; init; }
    public bool HasImage { get; init; }
    public int ImageVersion { get; init; }
    public AnnouncementMediaKind MediaKind { get; init; }
    public int MediaVersion { get; init; }
    public string? MediaExtension { get; init; }
    public int? MediaSeconds { get; init; }
    public int MediaBytes { get; init; }
    public int MediaRotation { get; init; }
    public string? MediaUrl { get; init; }
    public string CreatedByName { get; init; } = string.Empty;
    public bool IsRead { get; set; }
    public int ReadCount { get; init; }
}

/// <summary>Values of the create / edit window. Image null = keep the current image.</summary>
public sealed class AnnouncementEdit
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public AnnouncementTemplate Template { get; set; }
    public bool IsImportant { get; set; }
    public bool IsPinned { get; set; }
    public DateTime StartDate { get; set; } = DateTime.Now;
    public DateTime? EndDate { get; set; }
    public AnnouncementAudience Audience { get; set; }
    public int? AudienceId { get; set; }
    public int? FeaturedEmployeeId { get; set; }
    public string? FeaturedName { get; set; }
    public byte[]? Image { get; set; }
    public bool RemoveImage { get; set; }
    // Media null = keep the current file.
    public byte[]? Media { get; set; }
    public AnnouncementMediaKind MediaKind { get; set; }
    public string? MediaExtension { get; set; }
    public int? MediaSeconds { get; set; }
    // Empty = keep the saved direction.
    public int? MediaRotation { get; set; }
    public bool RemoveMedia { get; set; }
    public string? MediaUrl { get; set; }
}

/// <summary>A user the announcement is meant for; ReadDate empty = has not read it yet.</summary>
public sealed record AnnouncementAudienceUser(int UserId, string UserName, DateTime? ReadDate);

public sealed record AnnouncementOption(int Id, string Name);

/// <summary>Lists of the create / edit window.</summary>
public sealed record AnnouncementOptions(
    IReadOnlyList<AnnouncementOption> Branches,
    IReadOnlyList<AnnouncementOption> Groups,
    IReadOnlyList<AnnouncementOption> Employees);
