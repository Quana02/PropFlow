using System.Reflection;
using System.Security.Cryptography;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Domain.PrivilegedActions;
using PropFlow.Modules.Authentication.Domain.Tokens;
using PropFlow.Modules.Authentication.Domain.Users;
using PropFlow.Modules.Authentication.Infrastructure;
using PropFlow.Modules.Residents.Contracts;
using static PropFlow.UnitTests.AccountAvatarTests;

namespace PropFlow.UnitTests;

public sealed class UnifiedResidentEmailChangeTests
{
    [Theory]
    [InlineData("ADMIN")]
    [InlineData("MANAGER")]
    [InlineData("STAFF")]
    [InlineData("ACCOUNTANT")]
    public async Task Internal_roles_notify_old_mailbox_only_after_verified_email_change(string role)
    {
        using var s = new Scenario { BusinessRole = role };
        var pending = await s.Auth.RequestEmailChangeAsync(s.Resident.Id, new("new@example.invalid", Scenario.Password), default);
        Assert.Empty(s.Notices);
        await s.Auth.VerifyEmailChangeAsync(s.Resident.Id,
            new(pending.ChallengeId, "new@example.invalid", s.Codes.Single().Code), default);
        Assert.Equal("NEW@EXAMPLE.INVALID", s.Resident.Email);
        Assert.Equal("OLD@EXAMPLE.INVALID", Assert.Single(s.Notices).Address);
    }
    [Fact]
    public async Task Profile_save_requests_one_verification_and_changes_both_emails_only_after_success()
    {
        using var s = new Scenario();
        Assert.True(await s.Save("new@example.invalid"));
        Assert.Equal("old@example.invalid", s.ProfileEmail);
        Assert.Equal("OLD@EXAMPLE.INVALID", s.Resident.Email);
        Assert.Equal("NEW@EXAMPLE.INVALID", Assert.Single(s.Codes).Address);
        Assert.Empty(s.Notices);
        var pending = await s.Auth.PendingResidentEmailAsync(s.Resident.Id, default);
        Assert.Equal("NEW@EXAMPLE.INVALID", pending!.NewEmail);
        await s.Verify();
        Assert.Equal("new@example.invalid", s.ProfileEmail);
        Assert.Equal("NEW@EXAMPLE.INVALID", s.Resident.Email);
        Assert.True(s.Resident.EmailVerified);
        var notice = Assert.Single(s.Notices);
        Assert.Equal("OLD@EXAMPLE.INVALID", notice.Address);
        Assert.Equal(s.Resident.Username, notice.Username);
        await Assert.ThrowsAsync<AuthFailure>(() => s.Verify());
        Assert.Single(s.Notices);
    }

    [Fact]
    public async Task Existing_mismatch_is_reconciled_to_verified_address_while_new_address_is_pending()
    {
        using var s = new Scenario { ProfileEmail = "new@example.invalid" };
        Assert.True(await s.Save("new@example.invalid"));
        Assert.Equal("old@example.invalid", s.ProfileEmail);
        Assert.Equal("OLD@EXAMPLE.INVALID", s.Resident.Email);
        await s.Verify();
        Assert.Equal(s.Resident.Email!.ToLowerInvariant(), s.ProfileEmail);
    }

    [Fact]
    public async Task Choosing_already_verified_account_address_reconciles_profile_without_second_verification()
    {
        using var s = new Scenario { ProfileEmail = "other@example.invalid" };
        Assert.False(await s.Save("old@example.invalid", false));
        Assert.Equal("old@example.invalid", s.ProfileEmail);
        Assert.Empty(s.Codes);
        Assert.Empty(s.Notices);
    }

    [Theory]
    [InlineData("wrong-code")]
    [InlineData("wrong-password")]
    [InlineData("expired")]
    [InlineData("profile-changed")]
    [InlineData("profile-conflict")]
    public async Task Unsuccessful_verification_does_not_change_account_or_notify_old_mailbox(string reason)
    {
        using var s = new Scenario();
        await s.Save("new@example.invalid");
        if (reason == "expired") s.Clock.Now = s.Clock.Now.AddMinutes(6);
        if (reason == "profile-changed") s.ProfileEmail = "changed@example.invalid";
        if (reason == "profile-conflict") s.ProfileConflict = true;
        var code = s.Codes.Single().Code;
        if (reason == "wrong-code") code = code == "000000" ? "111111" : "000000";
        await Assert.ThrowsAsync<AuthFailure>(() => s.Verify(code, reason == "wrong-password" ? "wrong" : Scenario.Password));
        Assert.Equal("OLD@EXAMPLE.INVALID", s.Resident.Email);
        Assert.Equal(reason == "profile-changed" ? "changed@example.invalid" : "old@example.invalid", s.ProfileEmail);
        Assert.Empty(s.Notices);
    }

    [Fact]
    public async Task Profile_and_account_uniqueness_are_checked_before_sending_code()
    {
        using var s = new Scenario { ProfileConflict = true };
        var failure = await Assert.ThrowsAsync<AuthFailure>(() => s.Save("new@example.invalid"));
        Assert.Equal("email_conflict", failure.Code);
        Assert.Empty(s.Codes);
        Assert.Empty(s.Notices);
        s.ProfileConflict = false;
        s.AccountConflict = true;
        await Assert.ThrowsAsync<AuthFailure>(() => s.Save("new@example.invalid"));
        Assert.Empty(s.Codes);
    }

    [Fact]
    public async Task Identity_confirmation_is_required_only_when_changing_account_email()
    {
        using var s = new Scenario();
        var failure = await Assert.ThrowsAsync<AuthFailure>(() => s.Save("new@example.invalid", false));
        Assert.Equal("identity_check_required", failure.Code);
        Assert.False(await s.Save("old@example.invalid", false));
        Assert.Empty(s.Codes);
        Assert.Empty(s.Notices);
    }

    [Fact]
    public async Task Manager_losing_access_before_verification_cannot_complete_email_change()
    {
        using var s = new Scenario();
        await s.Save("new@example.invalid");
        s.Manager.Lock(null, s.Clock.Now);
        await Assert.ThrowsAsync<AuthFailure>(() => s.Verify());
        Assert.Equal("old@example.invalid", s.ProfileEmail);
        Assert.Equal("OLD@EXAMPLE.INVALID", s.Resident.Email);
        Assert.Empty(s.Notices);
    }

    [Fact]
    public async Task Superseding_request_invalidates_previous_code_and_only_current_change_notifies_old_address()
    {
        using var s = new Scenario();
        await s.Save("first@example.invalid");
        var first = s.Challenges.Single();
        var firstCode = s.Codes.Single().Code;
        s.Clock.Now = s.Clock.Now.AddMinutes(1);
        await s.Save("second@example.invalid");
        await Assert.ThrowsAsync<AuthFailure>(() => s.Auth.VerifyResidentEmailAsync(s.Resident.Id,
            new(first.Id, "first@example.invalid", Scenario.Password, firstCode), default));
        await s.Verify();
        Assert.Equal("SECOND@EXAMPLE.INVALID", s.Resident.Email);
        Assert.Equal("second@example.invalid", s.ProfileEmail);
        Assert.Single(s.Notices);
    }

    [Fact]
    public void Detached_notice_identifies_account_without_exposing_new_address_or_a_code()
    {
        using var mail = AccountEmailDetachedSender.CreateMessage("sender@example.invalid", new("old@example.invalid", "resident.one"));
        Assert.Equal("old@example.invalid", Assert.Single(mail.To).Address);
        Assert.Contains("không còn liên kết", mail.Subject);
        Assert.Contains("resident.one", mail.Body);
        Assert.Contains("liên hệ Ban quản lý", mail.Body);
        Assert.DoesNotContain("new@example.invalid", mail.Body);
        Assert.DoesNotMatch(@"\b\d{6}\b", mail.Body);
    }

    private sealed class Scenario : IDisposable
    {
        public const string Password = "A secure passphrase 123!";
        public Clock Clock { get; } = new();
        public UserAccount Resident { get; }
        public UserAccount Manager { get; }
        public string? ProfileEmail = "old@example.invalid";
        public bool ProfileConflict, AccountConflict;
        public string BusinessRole = "RESIDENT";
        public Guid ResidentId { get; } = Guid.NewGuid();
        public List<PrivilegedActionChallenge> Challenges { get; } = [];
        public List<(string Address, string Code)> Codes { get; } = [];
        public List<AccountEmailDetached> Notices { get; } = [];
        public AuthUseCases Auth { get; }
        private readonly AuthSecrets secrets;
        public Scenario()
        {
            using var rsa = RSA.Create(2048);
            var policy = new AuthPolicy { PrivateKeyPem = rsa.ExportRSAPrivateKeyPem(), OtpHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
            secrets = new(policy);
            Resident = new("resident.one", "pending", "Cư dân", Clock.Now, "old@example.invalid", status: AccountStatus.ACTIVE, emailVerified: true);
            Resident.ChangePasswordHash(secrets.HashPassword(Resident, Password), null, Clock.Now);
            Manager = new("manager.one", "hash", "Quản lý", Clock.Now, "manager@example.invalid", status: AccountStatus.ACTIVE, emailVerified: true);
            var store = Proxy.Make<IAuthStore>((method, args) => method.Name switch
            {
                "UserForUpdateAsync" or "UserAsync" => Task.FromResult<UserAccount?>((Guid)args![0]! == Resident.Id ? Resident : (Guid)args[0]! == Manager.Id ? Manager : null),
                "EmailAsync" => Task.FromResult<UserAccount?>(AccountConflict ? Manager : null),
                "SerializedAsync" => typeof(Scenario).GetMethod(nameof(Serialized), BindingFlags.NonPublic | BindingFlags.Instance)!
                    .MakeGenericMethod(method.GetGenericArguments()).Invoke(this, [args![1]])!,
                "PrivilegedChallengesAsync" => Task.FromResult(Challenges.Where(c => c.UserId == (Guid)args![0]! && c.Purpose == (string)args[1]!).OrderByDescending(c => c.CreatedAt).ToList()),
                "PrivilegedChallengeAsync" => Task.FromResult(Challenges.SingleOrDefault(c => c.Id == (Guid)args![0]!)),
                "RecoveriesAsync" => Task.FromResult(new List<PasswordResetToken>()),
                "SessionsAsync" => Task.FromResult(new List<RefreshToken>()),
                "Add" => Add((PrivilegedActionChallenge)args![0]!),
                "AddEmailChangeNotice" => AddNotice((string)args![1]!, (string)args[2]!),
                _ => throw new NotSupportedException(method.Name)
            });
            var scope = Proxy.Make<IResidentAccountScope>((method, args) => method.Name switch
            {
                "GetAccountLinkAsync" or "FindActiveAccountAsync" => Task.FromResult<Guid?>(Resident.Id),
                "LockActiveLinkAsync" => Task.FromResult(true),
                "ValidateEmailChangeAsync" => ProfileConflict
                    ? throw new ResidentEmailChangeException("email_conflict", "Email đã được sử dụng.") : Task.FromResult(ProfileEmail),
                "UpdateVerifiedEmailAsync" => UpdateEmail(args!),
                _ => throw new NotSupportedException(method.Name)
            });
            var access = Proxy.Make<IAccountAccess>((_, args) => Task.FromResult<AccountAccess?>((Guid)args![0]! == Manager.Id
                ? new("MANAGER", [ResidentAccountPolicies.RequestEmailChange]) : new(BusinessRole, [])));
            var mail = Proxy.Make<IAuthEmail>((method, args) =>
            {
                Assert.Equal("SendEmailChangeCodeAsync", method.Name);
                Codes.Add(((string)args![0]!, (string)args[1]!)); return Task.CompletedTask;
            });
            Auth = new(store, secrets, mail, null!, scope, access, policy, Clock);
        }
        public Task<bool> Save(string target, bool checkedIdentity = true) => Auth.UpdateFromProfileAsync(Manager.Id, ResidentId,
            target, checkedIdentity, (email, _) => { ProfileEmail = email?.ToLowerInvariant(); return Task.CompletedTask; }, default);
        public Task Verify(string? code = null, string password = Password) => Auth.VerifyResidentEmailAsync(Resident.Id,
            new(Challenges.Last().Id, Codes.Last().Address, password, code ?? Codes.Last().Code), default);
        private Task UpdateEmail(object?[] args)
        {
            if ((bool)args[4]! && !string.Equals(ProfileEmail, (string?)args[2], StringComparison.OrdinalIgnoreCase))
                throw new ResidentEmailChangeException("email_change_superseded", "Hồ sơ đã thay đổi.");
            if (ProfileConflict) throw new ResidentEmailChangeException("email_conflict", "Email đã được sử dụng.");
            ProfileEmail = ((string)args[3]!).ToLowerInvariant(); return Task.CompletedTask;
        }
        private Task<T> Serialized<T>(Func<Task<T>> operation) => operation();
        private object? Add(PrivilegedActionChallenge challenge) { Challenges.Add(challenge); return null; }
        private object? AddNotice(string email, string username) { Notices.Add(new(email, username)); return null; }
        public void Dispose() => secrets.Dispose();
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 4, 7, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
