using System.ComponentModel.DataAnnotations;

namespace PropFlow.Modules.Communication.Contracts;

public sealed record ApartmentNoticePerson(Guid ResidentId, string ResidentCode, string FullName, string[] Relationships,
    string ResidentStatus, Guid? UserId, string? AccountStatus, bool ReceivesInApp, string EmailStatus,
    string? MaskedEmail, string? ExclusionReason);
public sealed record ApartmentNoticeHousehold(Guid ResidencyId, Guid ResidentId, Guid? HeadResidencyId,
    string HouseholdRole, string ResidencyType, string? RelationshipToHead, DateOnly StartDate, DateOnly? EndDate);
public sealed record ApartmentNoticeOwner(Guid OwnershipId, Guid ResidentId, string FullName, DateOnly StartDate);
public sealed record ApartmentNoticeContext(Guid ApartmentId, string UnitNumber, int FloorNumber, string ApartmentStatus,
    string TimeZoneId, string Revision, IReadOnlyList<ApartmentNoticePerson> People,
    IReadOnlyList<ApartmentNoticeHousehold> Households, IReadOnlyList<ApartmentNoticeOwner> Owners);
public sealed record SendApartmentNotice(
    Guid RequestId, [Required, StringLength(200)] string Title, [Required, StringLength(10000)] string Content,
    [Required, StringLength(64, MinimumLength = 64)] string ContextRevision);
public sealed record ApartmentNoticeRecipientView(Guid ResidentId, Guid? DeliveryId, string FullName, string[] Relationships,
    string? AccountStatus, Guid? NotificationId, bool IsRead, DateTimeOffset? ReadAt,
    string EmailStatus, string? MaskedEmail, string? EmailReason, int Attempts, DateTimeOffset? AcceptedAt);
public sealed record ApartmentNoticeDetail(Guid Id, string Code, Guid ApartmentId, string UnitNumber, int FloorNumber,
    string Title, string Content, string SenderName, DateTimeOffset PublishedAt, string TimeZoneId,
    ApartmentNoticeContext? Context, IReadOnlyList<ApartmentNoticeRecipientView> Recipients);
public sealed record ApartmentNoticeSummary(Guid Id, string Code, string Title, string SenderName,
    DateTimeOffset PublishedAt, string TimeZoneId, int InAppCount, int EmailAcceptedCount, int EmailPendingCount, int EmailBlockedCount);
public sealed record ApartmentNoticeHistory(IReadOnlyList<ApartmentNoticeSummary> Items, int Total, int Page, int PageSize);
