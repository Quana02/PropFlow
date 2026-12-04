using System.Reflection;
using System.Security.Cryptography;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Application.PrivilegedActions;
using PropFlow.Modules.Authentication.Domain.PrivilegedActions;
using PropFlow.Modules.Authentication.Domain.Users;
using PropFlow.Modules.Authentication.Infrastructure;
using static PropFlow.UnitTests.AccountAvatarTests;

namespace PropFlow.UnitTests;

public sealed class PrivilegedActionOtpEmailTests
{
    [Fact]
    public async Task Otp_checks_user_purpose_payload_and_single_use()
    {
        using var test = new Scenario();
        var first = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        var code = test.Mail.Deliveries.Single().Code;
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(Guid.NewGuid(), first.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, code, default));
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
            "OTHER_PURPOSE", test.Payload, code, default));
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
            "REMOTE_ONLINE_SIGN", new string('B', 64), code, default));
        await test.Otp.VerifyAsync(test.User.Id, first.ChallengeId, "REMOTE_ONLINE_SIGN", test.Payload, code, default);
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, code, default));
    }

    [Fact]
    public async Task Otp_attempt_limit_expiry_and_resend_invalidate_old_codes()
    {
        using var test = new Scenario();
        var first = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        var code = test.Mail.Deliveries.Single().Code;
        var wrong = code == "000000" ? "111111" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
                "REMOTE_ONLINE_SIGN", test.Payload, wrong, default));
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, code, default));
        test.Clock.Now = test.Clock.Now.AddMinutes(1);
        var second = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        var secondCode = test.Mail.Deliveries.Last().Code;
        test.Clock.Now = test.Clock.Now.AddMinutes(1);
        var third = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, second.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, secondCode, default));
        test.Clock.Now = third.ExpiresAt;
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, third.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, test.Mail.Deliveries.Last().Code, default));
    }

    [Fact]
    public async Task Old_mailbox_otp_is_rejected_after_verified_email_change_and_new_otp_uses_new_mailbox()
    {
        using var test = new Scenario();
        var first = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        var oldCode = test.Mail.Deliveries.Single().Code;
        test.User.ChangeEmail("new@example.invalid", test.User.Id, test.Clock.Now);
        test.User.MarkEmailVerified(test.Clock.Now);
        var failure = await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(
            test.User.Id, first.ChallengeId, "REMOTE_ONLINE_SIGN", test.Payload, oldCode, default));
        Assert.Equal("invalid_challenge", failure.Code);
        test.Clock.Now = test.Clock.Now.AddMinutes(1);
        var next = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        Assert.Equal(new[] { "OLD@EXAMPLE.INVALID", "NEW@EXAMPLE.INVALID" }, test.Mail.Deliveries.Select(x => x.Email));
        await test.Otp.VerifyAsync(test.User.Id, next.ChallengeId, "REMOTE_ONLINE_SIGN", test.Payload,
            test.Mail.Deliveries.Last().Code, default);
    }

    [Theory]
    [InlineData("unverified")]
    [InlineData("locked")]
    [InlineData("disabled")]
    public async Task Pending_otp_is_rejected_when_account_is_no_longer_eligible(string state)
    {
        using var test = new Scenario();
        var first = await test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default);
        if (state == "unverified") test.User.ChangeEmail("new@example.invalid", null, test.Clock.Now);
        if (state == "locked") test.User.Lock(null, test.Clock.Now);
        if (state == "disabled") test.User.Disable(null, test.Clock.Now);
        await Assert.ThrowsAsync<AuthFailure>(() => test.Otp.VerifyAsync(test.User.Id, first.ChallengeId,
            "REMOTE_ONLINE_SIGN", test.Payload, test.Mail.Deliveries.Single().Code, default));
    }

    [Fact]
    public async Task Failed_delivery_does_not_leave_an_active_challenge()
    {
        using var test = new Scenario();
        test.Mail.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => test.Otp.RequestAsync(test.User.Id, "REMOTE_ONLINE_SIGN", test.Payload, default));
        Assert.All(test.Challenges, c => Assert.False(c.IsActiveAt(test.Clock.Now)));
    }

    private sealed class Scenario : IDisposable
    {
        public Clock Clock { get; } = new();
        public UserAccount User { get; }
        public Mail Mail { get; } = new();
        public List<PrivilegedActionChallenge> Challenges { get; } = [];
        public string Payload { get; } = new('A', 64);
        public PrivilegedActionOtp Otp { get; }
        private readonly AuthSecrets secrets;
        public Scenario()
        {
            User = new("resident", "hash", "Cư dân", Clock.Now, "old@example.invalid", status: AccountStatus.ACTIVE, emailVerified: true);
            using var rsa = RSA.Create(2048);
            var policy = new AuthPolicy { PrivateKeyPem = rsa.ExportRSAPrivateKeyPem(), OtpHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) };
            secrets = new(policy);
            var store = Proxy.Make<IAuthStore>((method, args) => method.Name switch
            {
                "UserAsync" or "UserForUpdateAsync" => Task.FromResult<UserAccount?>((Guid)args![0]! == User.Id ? User : null),
                "SerializedAsync" => typeof(Scenario).GetMethod(nameof(Serialize), BindingFlags.Instance | BindingFlags.NonPublic)!
                    .MakeGenericMethod(method.GetGenericArguments()).Invoke(this, [args![1]])!,
                "PrivilegedChallengesAsync" => Task.FromResult(Challenges.Where(c => c.UserId == (Guid)args![0]! && c.Purpose == (string)args[1]!).OrderByDescending(c => c.CreatedAt).ToList()),
                "PrivilegedChallengeAsync" => Task.FromResult(Challenges.SingleOrDefault(c => c.Id == (Guid)args![0]!)),
                "Add" => Add((PrivilegedActionChallenge)args![0]!),
                _ => throw new NotSupportedException(method.Name)
            });
            Otp = new(store, secrets, Mail, policy, Clock);
        }
        private object? Add(PrivilegedActionChallenge challenge) { Challenges.Add(challenge); return null; }
        private Task<T> Serialize<T>(Func<Task<T>> action) => action();
        public void Dispose() => secrets.Dispose();
    }
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 7, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Mail : IAuthEmail
    {
        public List<(string Email, string Code)> Deliveries { get; } = [];
        public bool Fail;
        public Task SendPrivilegedActionCodeAsync(string email, string code, int minutes, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("Test delivery failure");
            Deliveries.Add((email, code)); return Task.CompletedTask;
        }
        public Task SendCodeAsync(string email, string code, bool recovery, int minutes, CancellationToken ct) => throw new NotSupportedException();
        public Task SendEmailChangeCodeAsync(string email, string code, int minutes, CancellationToken ct) => throw new NotSupportedException();
    }
}
