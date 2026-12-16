namespace PropFlow.Modules.Communication.Domain.ApartmentNotices;

public sealed class ApartmentNotice
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public Guid ApartmentId { get; set; }
    public string UnitNumber { get; set; } = "";
    public int FloorNumber { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public Guid SenderUserId { get; set; }
    public string SenderName { get; set; } = "";
    public Guid RequestId { get; set; }
    public string PayloadHash { get; set; } = "";
    public string SnapshotJson { get; set; } = "";
    public string TimeZoneId { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class ApartmentNoticeRecipient
{
    public Guid Id { get; set; }
    public Guid NoticeId { get; set; }
    public Guid ResidentId { get; set; }
    public Guid UserId { get; set; }
    public Guid NotificationId { get; set; }
    public string ProtectedEmail { get; set; } = "";
    public string EmailHash { get; set; } = "";
    public string EmailStatus { get; set; } = "PENDING";
    public string? EmailReason { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}
