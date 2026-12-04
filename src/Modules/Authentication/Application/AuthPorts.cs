using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Domain.Users;
using PropFlow.Modules.Authentication.Domain.Tokens;
using PropFlow.Modules.Authentication.Domain.ResidentVerifications;
using PropFlow.Modules.Authentication.Domain.PrivilegedActions;

namespace PropFlow.Modules.Authentication.Application;

public sealed record ResidentAccountSummary(Guid Id, string Username, string? Email, AccountStatus Status,
    bool EmailVerified, DateTimeOffset? LockoutUntil, string? PendingEmail = null, DateTimeOffset? PendingEmailExpiresAt = null);

public interface IAuthStore
{
    Task<T> SerializedAsync<T>(string key, Func<Task<T>> action, CancellationToken ct);
    Task<UserAccount?> UserAsync(Guid id, CancellationToken ct);
    Task<UserAccount?> UserForUpdateAsync(Guid id, CancellationToken ct);
    Task<List<ResidentAccountSummary>> ReadResidentAccountSummariesAsync(Guid[] ids, CancellationToken ct);
    Task<UserAccount?> UsernameAsync(string username, CancellationToken ct);
    Task<UserAccount?> EmailAsync(string email, CancellationToken ct);
    Task<bool> PhoneInUseAsync(string phone, Guid? except, CancellationToken ct);
    Task<ResidentVerification?> VerificationAsync(Guid id, CancellationToken ct);
    Task<List<ResidentVerification>> VerificationsAsync(Guid userId, CancellationToken ct);
    Task<ResidentVerification?> PendingRegistrationAsync(string username, CancellationToken ct);
    Task<List<ResidentVerification>> RegistrationAttemptsAsync(string username, string email, CancellationToken ct);
    Task<PasswordResetToken?> RecoveryAsync(Guid id, CancellationToken ct);
    Task<List<PasswordResetToken>> RecoveriesAsync(Guid userId, CancellationToken ct);
    Task<RefreshToken?> RefreshAsync(string hash, CancellationToken ct);
    Task<RefreshToken?> CurrentRefreshAsync(Guid userId, Guid sessionId, CancellationToken ct);
    Task<List<RefreshToken>> SessionsAsync(Guid userId, CancellationToken ct);
    Task<PrivilegedActionChallenge?> PrivilegedChallengeAsync(Guid id, CancellationToken ct);
    Task<List<PrivilegedActionChallenge>> PrivilegedChallengesAsync(Guid userId, string purpose, CancellationToken ct);
    void Add(UserAccount value);
    void Add(ResidentVerification value);
    void Add(PasswordResetToken value);
    void Add(RefreshToken value);
    void Add(PrivilegedActionChallenge value);
    Task SaveAsync(CancellationToken ct);
    void AddEmailChangeNotice(Guid changeId, string oldEmail, string username, DateTimeOffset now);
}

public interface IAuthSecrets
{
    string HashPassword(UserAccount user, string password);
    bool VerifyPassword(UserAccount? user, string password);
    string HashRegistrationPassword(string username, string password);
    bool VerifyRegistrationPassword(string username, string? passwordHash, string password);
    string NewToken();
    string NewOtp();
    string HashToken(string value);
    string HashOtp(string code);
    bool MatchesOtp(string code, string hash);
    string BindOtp(string code, string binding);
    bool IsOtpBoundTo(string hash, string binding);
    bool MatchesBoundOtp(string code, string hash, string binding);
    SessionResponse Issue(AccountResponse user, DateTimeOffset now, Guid? sessionId = null);
}
public interface IAuthEmail
{
    Task SendCodeAsync(string email, string code, bool recovery, int expiryMinutes, CancellationToken ct);
    Task SendPrivilegedActionCodeAsync(string email, string code, int expiryMinutes, CancellationToken ct);
    Task SendPrivilegedActionCodeAsync(string email, string code, int expiryMinutes, string purpose, PrivilegedActionEmailContext? context, CancellationToken ct) =>
        SendPrivilegedActionCodeAsync(email, code, expiryMinutes, ct);
    Task SendEmailChangeCodeAsync(string email, string code, int expiryMinutes, CancellationToken ct);
}
public sealed class AuthFailure(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
public sealed record SessionIssue(SessionResponse Response, string RefreshToken, DateTimeOffset RefreshExpiresAt);
