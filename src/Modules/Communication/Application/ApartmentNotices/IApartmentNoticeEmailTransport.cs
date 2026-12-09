namespace PropFlow.Modules.Communication.Application.ApartmentNotices;

public sealed record ApartmentNoticeEmail(Guid DeliveryId, string Address, string UnitNumber, int FloorNumber,
    string Title, string Content, string SenderName, DateTimeOffset PublishedAt, string TimeZoneId);
public sealed record ApartmentNoticeEmailOutcome(string Status, string? Reason = null);
public interface IApartmentNoticeEmailTransport
{
    Task<ApartmentNoticeEmailOutcome> SendAsync(ApartmentNoticeEmail email, CancellationToken ct);
}
