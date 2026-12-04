using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Domain.Users;
using PropFlow.Modules.Authentication.Domain.Tokens;
using PropFlow.Modules.Authentication.Domain.ResidentVerifications;
using PropFlow.Modules.Authentication.Domain.PrivilegedActions;

namespace PropFlow.Modules.Authentication.Infrastructure.Persistence;

public sealed class AuthStore(AuthenticationDbContext db, TimeProvider clock) : IAuthStore
{
    public async Task<T> SerializedAsync<T>(string key, Func<Task<T>> action, CancellationToken ct)
    {
        // The host already shares an explicit transaction for Administration writes and audit.
        if (db.Database.CurrentTransaction is not null)
            return await LockAndSaveAsync(key, action, ct);

        // All participating contexts use the same database and sequential operations.
        // Npgsql reuses the ambient enlisted connection between contexts.
        using var transaction = new TransactionScope(TransactionScopeOption.Required,
            new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted }, TransactionScopeAsyncFlowOption.Enabled);
        var result = await LockAndSaveAsync(key, action, ct);
        transaction.Complete();
        return result;
    }

    private async Task<T> LockAndSaveAsync<T>(string key, Func<Task<T>> action, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        db.ChangeTracker.Clear();
        try
        {
            var result = await action();
            await db.SaveChangesAsync(ct);
            return result;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres)
        {
            throw ConflictFor(postgres.ConstraintName);
        }
    }
    private static AuthFailure ConflictFor(string? constraintName)
    {
        if (constraintName?.Contains("username", StringComparison.OrdinalIgnoreCase) == true)
            return new(409, "username_conflict", "Tên đăng nhập đã được sử dụng.");
        if (constraintName?.Contains("email", StringComparison.OrdinalIgnoreCase) == true)
            return new(409, "email_conflict", "Email đã được sử dụng.");
        if (constraintName?.Contains("phone", StringComparison.OrdinalIgnoreCase) == true)
            return new(409, "phone_conflict", "Số điện thoại đã được sử dụng.");
        return new(409, "account_conflict", "Thông tin tài khoản không thể sử dụng. Vui lòng kiểm tra lại.");
    }
    public Task<UserAccount?> UserAsync(Guid id, CancellationToken ct) => db.UserAccounts.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<UserAccount?> UserForUpdateAsync(Guid id, CancellationToken ct) =>
        db.UserAccounts.FromSqlInterpolated($"SELECT * FROM auth.users WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
    public Task<List<ResidentAccountSummary>> ReadResidentAccountSummariesAsync(Guid[] ids, CancellationToken ct) =>
        db.UserAccounts.Where(user => ids.Contains(user.Id)).Select(user => new ResidentAccountSummary(
            user.Id, user.Username, user.Email, user.Status, user.EmailVerified, user.LockoutUntil,
            db.PrivilegedActionChallenges.Where(c => c.UserId == user.Id && c.Purpose == "MANAGED_RESIDENT_EMAIL_CHANGE"
                && c.UsedAt == null && c.ExpiresAt > clock.GetUtcNow()).OrderByDescending(c => c.CreatedAt).Select(c => c.TargetEmail).FirstOrDefault(),
            db.PrivilegedActionChallenges.Where(c => c.UserId == user.Id && c.Purpose == "MANAGED_RESIDENT_EMAIL_CHANGE"
                && c.UsedAt == null && c.ExpiresAt > clock.GetUtcNow()).OrderByDescending(c => c.CreatedAt).Select(c => (DateTimeOffset?)c.ExpiresAt).FirstOrDefault())).ToListAsync(ct);
    public Task<UserAccount?> UsernameAsync(string username, CancellationToken ct) => db.UserAccounts.SingleOrDefaultAsync(x => x.Username == username, ct);
    public Task<UserAccount?> EmailAsync(string email, CancellationToken ct) => db.UserAccounts.SingleOrDefaultAsync(x => x.Email == email, ct);
    public Task<bool> PhoneInUseAsync(string phone, Guid? except, CancellationToken ct) => db.UserAccounts.AnyAsync(x => x.PhoneNumber == phone && x.Id != except, ct);
    public Task<ResidentVerification?> VerificationAsync(Guid id, CancellationToken ct) => db.ResidentVerifications.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<List<ResidentVerification>> VerificationsAsync(Guid id, CancellationToken ct) => db.ResidentVerifications.Where(x => x.UserId == id).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    public Task<ResidentVerification?> PendingRegistrationAsync(string username, CancellationToken ct) => db.ResidentVerifications
        .Where(x => x.RegistrationUsername == username && x.Status == VerificationStatus.PENDING)
        .OrderByDescending(x => x.CreatedAt)
        .FirstOrDefaultAsync(ct);
    public Task<List<ResidentVerification>> RegistrationAttemptsAsync(string username, string email, CancellationToken ct) => db.ResidentVerifications
        .Where(x => x.RegistrationUsername == username || x.RegistrationEmail == email)
        .OrderByDescending(x => x.CreatedAt)
        .ToListAsync(ct);
    public Task<PasswordResetToken?> RecoveryAsync(Guid id, CancellationToken ct) => db.PasswordResetTokens.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<List<PasswordResetToken>> RecoveriesAsync(Guid id, CancellationToken ct) => db.PasswordResetTokens.Where(x => x.UserId == id).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    public Task<RefreshToken?> RefreshAsync(string hash, CancellationToken ct) => db.RefreshTokens.SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
    public Task<RefreshToken?> CurrentRefreshAsync(Guid userId, Guid sessionId, CancellationToken ct) =>
        db.RefreshTokens.SingleOrDefaultAsync(token => token.UserId == userId && token.SessionId == sessionId
            && token.RevokedAt == null, ct);
    public Task<List<RefreshToken>> SessionsAsync(Guid id, CancellationToken ct) => db.RefreshTokens.Where(x => x.UserId == id && x.RevokedAt == null).ToListAsync(ct);
    public Task<PrivilegedActionChallenge?> PrivilegedChallengeAsync(Guid id, CancellationToken ct) => db.PrivilegedActionChallenges.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<List<PrivilegedActionChallenge>> PrivilegedChallengesAsync(Guid userId, string purpose, CancellationToken ct) => db.PrivilegedActionChallenges
        .Where(x => x.UserId == userId && x.Purpose == purpose)
        .OrderByDescending(x => x.CreatedAt)
        .ToListAsync(ct);
    public void Add(UserAccount value) => db.Add(value);
    public void Add(ResidentVerification value) => db.Add(value);
    public void Add(PasswordResetToken value) => db.Add(value);
    public void Add(RefreshToken value) => db.Add(value);
    public void Add(PrivilegedActionChallenge value) => db.Add(value);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
    public void AddEmailChangeNotice(Guid changeId, string oldEmail, string username, DateTimeOffset now) =>
        db.EmailChangeNotices.Add(new PropFlow.Shared.Messaging.OutboxEvent("AccountEmailDetached", changeId,
            System.Text.Json.JsonSerializer.Serialize(new AccountEmailDetached(oldEmail, username)), now));
}
