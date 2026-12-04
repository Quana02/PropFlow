using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PropFlow.Modules.Administration.Contracts;
using System.Data.Common;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Infrastructure;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Presentation;

namespace PropFlow.IntegrationTests;

public sealed partial class OwnEmailChangeHttpTests
{
    [Fact]
    public async Task Failed_audit_rolls_back_profile_email_request_and_sends_no_code()
    {
        var (managerClient, managerAccount) = await Login("MANAGER");
        using var manager = managerClient;
        var (residentClient, resident) = await Login("RESIDENT");
        using var owner = residentClient;
        var linked = await LinkResidentAsync(resident.Id);
        using var scope = database.Factory.Services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var profile = await profiles.Residents.AsNoTracking().SingleAsync(x => x.Id == linked.Id);
        await using var failing = database.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISystemAuditWriter>();
            services.AddSingleton<ISystemAuditWriter>(new FailingEmailAudit());
        }));
        using var client = failing.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var login = await Post(client, "login", new LoginRequest(managerAccount.Username, Password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.AccessToken);
        var target = Target();
        var update = new UpdateResidentRequest("Không lưu khi audit lỗi", new DateOnly(1990, 1, 1), "Nam", "Việt Nam", profile.IdentityType,
            profile.IdentityNumber, null, null, profile.PhoneNumber, target, null, true);
        using var response = await client.PutAsJsonAsync($"api/v1/residents/{linked.Id}", update);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var after = await profiles.Residents.AsNoTracking().SingleAsync(x => x.Id == linked.Id);
        Assert.Equal(profile.FullName, after.FullName);
        Assert.Equal(profile.Email, after.Email);
        Assert.False(await auth.PrivilegedActionChallenges.AnyAsync(x => x.UserId == resident.Id));
        Assert.False(database.Factory.Mail.Codes.ContainsKey(target));
    }

    private sealed class FailingEmailAudit : ISystemAuditWriter
    {
        public Task AppendAsync(SystemAuditEvent entry, CancellationToken ct) => Task.CompletedTask;
        public Task AppendInTransactionAsync(SystemAuditEvent entry, DbConnection connection, DbTransaction? transaction, CancellationToken ct) =>
            throw new InvalidOperationException("Fixture audit failure");
    }

    [Fact]
    public async Task Profile_put_creates_one_pending_change_and_verification_atomically_updates_profile_account_and_notice()
    {
        var (managerClient, _) = await Login("MANAGER");
        using var manager = managerClient;
        var (residentClient, resident) = await Login("RESIDENT");
        using var owner = residentClient;
        var linked = await LinkResidentAsync(resident.Id);
        using var scope = database.Factory.Services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var profile = await profiles.Residents.AsNoTracking().SingleAsync(x => x.Id == linked.Id);
        var target = Target();
        var update = new UpdateResidentRequest(profile.FullName, new DateOnly(1990, 1, 1), "Nam", "Việt Nam", profile.IdentityType,
            profile.IdentityNumber, null, null, profile.PhoneNumber, target, "Thông tin chỉnh sửa cùng email", true);
        using var requested = await manager.PutAsJsonAsync($"api/v1/residents/{linked.Id}", update);
        Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        Assert.Equal(resident.Email, await auth.UserAccounts.AsNoTracking().Where(x => x.Id == resident.Id).Select(x => x.Email).SingleAsync());
        Assert.Equal(resident.Email!.ToLowerInvariant(), await profiles.Residents.AsNoTracking().Where(x => x.Id == linked.Id).Select(x => x.Email).SingleAsync());
        var pending = (await owner.GetFromJsonAsync<ResidentEmailChangePending>(PendingPath))!;
        Assert.False(await auth.EmailChangeNotices.AnyAsync(x => x.SourceId == pending.ChallengeId));
        Assert.Equal(target.ToUpperInvariant(), pending.NewEmail);
        using var completed = await Post(owner, VerifyPath, new VerifyResidentEmailChange(pending.ChallengeId!.Value,
            pending.NewEmail!, Password, database.Factory.Mail.Codes[target]));
        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);
        Assert.Equal(target.ToUpperInvariant(), await auth.UserAccounts.AsNoTracking().Where(x => x.Id == resident.Id).Select(x => x.Email).SingleAsync());
        Assert.Equal(target.ToLowerInvariant(), await profiles.Residents.AsNoTracking().Where(x => x.Id == linked.Id).Select(x => x.Email).SingleAsync());
        var notice = await auth.EmailChangeNotices.AsNoTracking().SingleAsync(x => x.SourceId == pending.ChallengeId);
        var payload = JsonSerializer.Deserialize<AccountEmailDetached>(notice.Payload)!;
        Assert.Equal(resident.Email, payload.Address);
        Assert.Equal(resident.Username, payload.Username);
    }

    [Fact]
    public async Task Profile_conflict_rolls_back_all_profile_edits_and_creates_no_challenge_or_notice()
    {
        var (managerClient, _) = await Login("MANAGER");
        using var manager = managerClient;
        var (residentClient, resident) = await Login("RESIDENT");
        using var owner = residentClient;
        var linked = await LinkResidentAsync(resident.Id);
        var occupied = Target();
        await database.SeedRegistrationResidentAsync(occupied, currentOwnership: true);
        using var scope = database.Factory.Services.CreateScope();
        var profiles = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var profile = await profiles.Residents.AsNoTracking().SingleAsync(x => x.Id == linked.Id);
        var update = new UpdateResidentRequest("Không được lưu tên này", new DateOnly(1990, 1, 1), "Nam", "Việt Nam", profile.IdentityType,
            profile.IdentityNumber, null, null, profile.PhoneNumber, occupied, null, true);
        using var response = await manager.PutAsJsonAsync($"api/v1/residents/{linked.Id}", update);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(profile.FullName, await profiles.Residents.AsNoTracking().Where(x => x.Id == linked.Id).Select(x => x.FullName).SingleAsync());
        Assert.Equal(profile.Email, await profiles.Residents.AsNoTracking().Where(x => x.Id == linked.Id).Select(x => x.Email).SingleAsync());
        Assert.False(await auth.PrivilegedActionChallenges.AnyAsync(x => x.UserId == resident.Id));
        Assert.False(database.Factory.Mail.Codes.ContainsKey(occupied));
    }
}
