using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Contracts;

namespace PropFlow.IntegrationTests;

public sealed partial class OwnEmailChangeHttpTests
{
    [Theory]
    [InlineData("ADMIN")]
    [InlineData("MANAGER")]
    [InlineData("STAFF")]
    [InlineData("ACCOUNTANT")]
    [InlineData("RESIDENT")]
    public async Task Verified_email_change_routes_new_otp_to_new_mailbox_and_rejects_old_mailbox_code(string role)
    {
        var (client, account) = await Login(role);
        using var owner = client;
        const string purpose = "REMOTE_ONLINE_SIGN";
        var binding = new string('A', 64);
        using var otpScope = database.Factory.Services.CreateScope();
        var otp = otpScope.ServiceProvider.GetRequiredService<IPrivilegedActionOtp>();
        var before = await otp.RequestAsync(account.Id, purpose, binding, default);
        var oldCode = database.Factory.Mail.Codes[account.Email!];
        var target = Target();

        if (role == "RESIDENT")
        {
            var (managerClient, _) = await Login("MANAGER");
            using var manager = managerClient;
            var linked = await LinkResidentAsync(account.Id);
            using var begin = await Post(manager, RequestPath(linked.Id), ManagedRequest(target));
            Assert.Equal(HttpStatusCode.NoContent, begin.StatusCode);
            var pending = await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<ResidentEmailChangePending>(owner, PendingPath);
            using var complete = await Post(owner, VerifyPath, new VerifyResidentEmailChange(
                pending!.ChallengeId!.Value, target, Password, database.Factory.Mail.Codes[target]));
            Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        }
        else
        {
            var pending = await Request(owner, target);
            using var complete = await Post(owner, "email/verify", new VerifyEmailChangeRequest(
                pending.ChallengeId, target, database.Factory.Mail.Codes[target]));
            Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        }

        // Use the same service scope: a tracked account must not keep an old email usable.
        var rejected = await Assert.ThrowsAsync<AuthFailure>(() => otp.VerifyAsync(
            account.Id, before.ChallengeId, purpose, binding, oldCode, default));
        Assert.Equal("invalid_challenge", rejected.Code);
        var priorOffset = database.Factory.Clock.Offset;
        try
        {
        database.Factory.Clock.Offset = priorOffset + TimeSpan.FromSeconds(61);
        var after = await otp.RequestAsync(account.Id, purpose, binding, default);
        Assert.Equal(oldCode, database.Factory.Mail.Codes[account.Email!]);
        Assert.True(database.Factory.Mail.Codes.ContainsKey(target.ToUpperInvariant()));
        Assert.EndsWith(target[(target.IndexOf('@') - 1)..].ToUpperInvariant(), after.MaskedEmail);
        await otp.VerifyAsync(account.Id, after.ChallengeId, purpose, binding,
            database.Factory.Mail.Codes[target.ToUpperInvariant()], default);
        }
        finally { database.Factory.Clock.Offset = priorOffset; }
    }
}
