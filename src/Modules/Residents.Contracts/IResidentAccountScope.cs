namespace PropFlow.Modules.Residents.Contracts;

public sealed record ResidentAccountScopeItem(Guid ResidentId, Guid? UserId, string ResidentCode, string FullName,
    string? ContactEmail, bool IsActive, IReadOnlyList<string> Apartments);

public sealed record ResidentAccountScopePage(IReadOnlyList<ResidentAccountScopeItem> Items, int TotalCount, int PageIndex);

public sealed class ResidentEmailChangeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IResidentAccountScope
{
    Task<ResidentAccountScopePage> SearchAsync(string? search, int pageIndex, int pageSize, CancellationToken ct);
    // Batch read boundary for callers that must display an already-linked
    // resident or filter a page of candidates without per-row database calls.
    Task<IReadOnlyDictionary<Guid, ResidentAccountScopeItem>> GetByAccountIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
    Task<Guid?> FindActiveAccountAsync(Guid residentId, CancellationToken ct);
    Task<Guid?> GetAccountLinkAsync(Guid residentId, CancellationToken ct);

    // Cross-module callers that receive an authenticated user id must not infer
    // resident eligibility from a role assignment alone. Residents owns the link
    // between that account and an active resident profile.
    Task<bool> IsActiveAccountAsync(Guid userId, CancellationToken ct);

    // Called inside the account mutation transaction so the link and status cannot change before commit.
    Task<bool> LockActiveLinkAsync(Guid residentId, Guid userId, CancellationToken ct);

    // Join Authentication's account transaction while retaining profile ownership.
    Task<string?> ValidateEmailChangeAsync(Guid residentId, Guid userId, string newEmail, CancellationToken ct);
    Task UpdateVerifiedEmailAsync(Guid residentId, Guid userId, string? expectedEmail, string newEmail,
        bool checkExpectedEmail, Guid actorId, DateTimeOffset now, CancellationToken ct);
}
