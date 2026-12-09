using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;

namespace PropFlow.Modules.Authentication.Infrastructure;

public sealed class AccountNotificationDirectory(AuthenticationDbContext db, IAccountAccess access) : IAccountNotificationDirectory
{
    public async Task<IReadOnlyDictionary<Guid, NotificationAccount>> ReadAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        var rows = await db.UserAccounts.AsNoTracking().Where(x => ids.Contains(x.Id)).ToArrayAsync(ct);
        var grants = await access.GetManyAsync(ids, ct);
        return rows.ToDictionary(x => x.Id, x => new NotificationAccount(x.Id, x.DisplayName, x.Status.ToString(),
            grants.GetValueOrDefault(x.Id)?.Role, x.Email, x.EmailVerified, x.UpdatedAt));
    }
}
