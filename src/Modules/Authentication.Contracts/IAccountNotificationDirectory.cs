namespace PropFlow.Modules.Authentication.Contracts;

public sealed record NotificationAccount(Guid Id, string DisplayName, string Status, string? Role,
    string? Email, bool EmailVerified, DateTimeOffset UpdatedAt);

/// <summary>Read-only authoritative account contacts; clients cannot provide delivery addresses.</summary>
public interface IAccountNotificationDirectory
{
    Task<IReadOnlyDictionary<Guid, NotificationAccount>> ReadAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}
