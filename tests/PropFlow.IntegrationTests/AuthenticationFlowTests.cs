using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Authentication.Domain.Users;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Domain.Residents;
using PropFlow.Modules.Residents.Domain.ResidentApartments;
using PropFlow.Modules.Residents.Infrastructure.Persistence;
using PropFlow.Modules.Administration.Infrastructure.Persistence;
using PropFlow.Modules.Administration.Domain.Permissions;
using PropFlow.Modules.PropertyAssets.Domain.Buildings;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.Apartments.Domain.ApartmentUnits;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Apartments.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Presentation;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Administration.Domain.UserRoleAssignments;
using PropFlow.Modules.ServiceRequests.Application.WorkAssignedServiceRequests;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Modules.ServiceRequests.Infrastructure;
using PropFlow.Modules.ServiceRequests.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

public sealed record RegistrationResidentSeed(
    Guid ResidentId,
    Guid ApartmentId,
    Guid? OwnershipId,
    Guid? ResidencyId,
    string Email,
    string PhoneNumber,
    string IdentityType,
    string IdentityNumber);

// Real HTTP handlers and PostgreSQL. Only outbound email is captured, exclusively in this test host.
public sealed class AuthTestMail : IAuthEmail
{
    private int recoveryDeliveries;
    private int registrationDeliveries;
    public int RecoveryDeliveries => Volatile.Read(ref recoveryDeliveries);
    public int RegistrationDeliveries => Volatile.Read(ref registrationDeliveries);
    public ConcurrentDictionary<string, string> Codes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool FailNext { get; set; }
    public Task SendCodeAsync(string email, string code, bool recovery, int expiryMinutes, CancellationToken ct)
    {
        if (FailNext) { FailNext = false; throw new InvalidOperationException("Test delivery failure"); }
        if (recovery) Interlocked.Increment(ref recoveryDeliveries);
        else Interlocked.Increment(ref registrationDeliveries);
        Codes[email] = code; return Task.CompletedTask;
    }
    public Task SendPrivilegedActionCodeAsync(string email, string code, int expiryMinutes, CancellationToken ct)
    {
        Codes[email] = code;
        return Task.CompletedTask;
    }
    public Task SendEmailChangeCodeAsync(string email, string code, int expiryMinutes, CancellationToken ct) =>
        SendCodeAsync(email, code, false, expiryMinutes, ct);
}
public sealed class AuthTestClock : TimeProvider
{
    public TimeSpan Offset { get; set; }
    public DateTimeOffset? Current { get; set; }
    public override DateTimeOffset GetUtcNow() => Current ?? DateTimeOffset.UtcNow.Add(Offset);
}
public sealed class AuthFlowFactory(string connection, Action<IServiceCollection>? configureFixtureServices = null) : PropFlowApiFactory(connection)
{
    public AuthTestMail Mail { get; } = new();
    public AuthTestClock Clock { get; } = new();
    internal AuthTestAvatarStorage Avatars { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:RateLimits:auth-login:PermitLimit"] = "1000",
            ["Authentication:RateLimits:auth-entry:PermitLimit"] = "1000",
            // Matrix cases share TestServer's loopback IP; exercise session rejection rather than IP throttling.
            ["Authentication:RateLimits:auth-session:PermitLimit"] = "1000"
        }));
        builder.ConfigureTestServices(services =>
        {
            foreach (var worker in services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                && d.ImplementationType == typeof(PropFlow.Modules.Authentication.Infrastructure.AuthEmailNoticeDispatcher)).ToArray())
                services.Remove(worker);
            services.RemoveAll<IAuthEmail>(); services.AddSingleton<IAuthEmail>(Mail);
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<IAccountAvatarStorage>(); services.AddSingleton<IAccountAvatarStorage>(Avatars);
            services.RemoveAll<IServiceRequestEvidenceStorage>();
            services.AddScoped<IServiceRequestEvidenceStorage, LocalServiceRequestEvidenceStorage>();
            configureFixtureServices?.Invoke(services);
        });
    }
}

public sealed class AuthDatabaseFixture : IAsyncLifetime
{
    private string databaseName = "";
    private string adminConnection = "";
    public AuthFlowFactory Factory { get; private set; } = null!;
    public Action<IServiceCollection>? ConfigureFixtureServices { get; init; }
    public async Task InitializeAsync()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PropFlow.sln"))) root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("Không tìm thấy PropFlow.sln từ thư mục kiểm thử.");
        var configured = new NpgsqlConnectionStringBuilder(TestDatabaseConfiguration.GetConnectionString());
        if (configured.Database != TestDatabaseConfiguration.GetExpectedDatabaseName())
            throw new InvalidOperationException("Auth tests require the configured whitelisted test database as the isolated test server source.");
        databaseName = "propflow_fe01_test_" + Guid.NewGuid().ToString("N");
        configured.Database = "postgres";
        adminConnection = configured.ConnectionString;
        await using (var admin = new NpgsqlConnection(adminConnection))
        {
            await admin.OpenAsync();
            await TestDatabaseSafety.CreateAsync(admin, databaseName);
        }
        configured.Database = databaseName;
        await TestDatabaseSafety.VerifyFixtureAsync(configured.ConnectionString, databaseName, TestDatabaseSafety.ProcessOwner,
            TestDatabaseConfiguration.GetConnectionString());
        Factory = new AuthFlowFactory(configured.ConnectionString, ConfigureFixtureServices);
        using var scope = Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        foreach (var context in new DbContext[] { services.GetRequiredService<AuthenticationDbContext>(), services.GetRequiredService<PropertyAssetsDbContext>(), services.GetRequiredService<ApartmentsDbContext>(), services.GetRequiredService<ResidentsDbContext>(), services.GetRequiredService<AdministrationDbContext>() })
            Assert.Equal(databaseName, context.Database.GetDbConnection().Database);
        // Initial schemas must exist before the cross-module integrity migrations run.
        await services.GetRequiredService<AuthenticationDbContext>().GetService<IMigrator>().MigrateAsync("20260914101250_CorrectAuthenticationEmailOtpVerification");
        await services.GetRequiredService<PropertyAssetsDbContext>().Database.MigrateAsync();
        var property = services.GetRequiredService<PropertyAssetsDbContext>();
        property.Buildings.Add(new Building("Chung cư kiểm thử", "Địa chỉ kiểm thử", DateTimeOffset.UtcNow, numberOfFloors: 100));
        await property.SaveChangesAsync();
        await services.GetRequiredService<ApartmentsDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<ResidentsDbContext>().GetService<IMigrator>().MigrateAsync("20260914063807_InitialResidents");
        await services.GetRequiredService<AdministrationDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<AuthenticationDbContext>().Database.MigrateAsync();
        await services.GetRequiredService<ResidentsDbContext>().Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        if (Factory != null) await Factory.DisposeAsync();
        if (Factory is null) return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(adminConnection);
        await admin.OpenAsync();
        await TestDatabaseSafety.DropAsync(admin, databaseName);
    }
    public Task<RegistrationResidentSeed> SeedResidentAsync(string email) =>
        SeedRegistrationResidentAsync(email, activeResidency: true);

    public async Task<(Guid ResidentId, Guid ApartmentId)> SeedOwnerOnlyResidentAsync(string email, Guid? apartmentId = null)
    {
        var seed = await SeedRegistrationResidentAsync(email, currentOwnership: true, apartmentId: apartmentId);
        return (seed.ResidentId, seed.ApartmentId);
    }

    public async Task<RegistrationResidentSeed> SeedRegistrationResidentAsync(
        string email,
        string phoneNumber = "0363602027",
        string identityType = "CCCD",
        string? identityNumber = null,
        bool currentOwnership = false,
        bool endedOwnership = false,
        bool activeResidency = false,
        bool endedResidency = false,
        bool inactive = false,
        bool alreadyLinked = false,
        Guid? apartmentId = null)
    {
        using var scope = Factory.Services.CreateScope();
        var now = Factory.Clock.GetUtcNow();
        var apartments = scope.ServiceProvider.GetRequiredService<ApartmentsDbContext>();
        var apartment = apartmentId.HasValue
            ? await apartments.ApartmentUnits.SingleAsync(x => x.Id == apartmentId.Value)
            : new ApartmentUnit($"O{Guid.NewGuid():N}"[..10], 1, now, await ApartmentTypeTestData.CreateAsync(apartments));
        if (!apartmentId.HasValue)
        {
            apartments.ApartmentUnits.Add(apartment);
            await apartments.SaveChangesAsync();
        }

        Guid? linkedUserId = null;
        if (alreadyLinked)
        {
            var linkedAccount = new UserAccount(
                "linked_" + Guid.NewGuid().ToString("N")[..12],
                "test-password-hash",
                "Tài khoản đã liên kết",
                now,
                $"linked-{Guid.NewGuid():N}@example.invalid",
                status: AccountStatus.ACTIVE,
                emailVerified: true);
            var authentication = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
            authentication.UserAccounts.Add(linkedAccount);
            await authentication.SaveChangesAsync();
            linkedUserId = linkedAccount.Id;
        }

        identityNumber ??= string.Concat(Enumerable.Range(0, 12).Select(_ => Random.Shared.Next(0, 10)));
        var resident = new Resident(
            Guid.NewGuid().ToString("N")[..20],
            "Cư dân đăng ký kiểm thử",
            dateOfBirth: null,
            gender: null,
            nationality: null,
            identityType,
            identityNumber,
            identityIssuedDate: null,
            identityExpiryDate: null,
            now,
            userId: linkedUserId,
            phoneNumber,
            email);
        if (inactive) resident.Deactivate(null, now);
        var residents = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        residents.Residents.Add(resident);
        await residents.SaveChangesAsync();

        Guid? ownershipId = null;
        if (currentOwnership || endedOwnership)
        {
            var ownership = new ApartmentOwnership(
                apartment.Id,
                resident.Id,
                DateOnly.FromDateTime(now.AddDays(-5).DateTime),
                now,
                null);
            if (endedOwnership)
                ownership.End(DateOnly.FromDateTime(now.AddDays(-1).DateTime), now, null);
            apartments.ApartmentOwnerships.Add(ownership);
            await apartments.SaveChangesAsync();
            ownershipId = ownership.Id;
        }

        Guid? residencyId = null;
        if (activeResidency || endedResidency)
        {
            var residency = new ResidentApartment(
                resident.Id,
                apartment.Id,
                HouseholdRole.HOUSEHOLD_HEAD,
                currentOwnership ? ResidencyType.OWNER_OCCUPIED : ResidencyType.TENANT,
                DateOnly.FromDateTime(now.AddDays(-5).DateTime),
                now);
            if (endedResidency)
                residency.EndResidency(DateOnly.FromDateTime(now.AddDays(-1).DateTime), null, now);
            residents.ResidentApartments.Add(residency);
            await residents.SaveChangesAsync();
            residencyId = residency.Id;
        }

        return new(resident.Id, apartment.Id, ownershipId, residencyId, email, phoneNumber, identityType, identityNumber);
    }

    public async Task EndOwnershipAsync(RegistrationResidentSeed seed)
    {
        Assert.NotNull(seed.OwnershipId);
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IApartmentOwnershipCommand>().EndOwnershipAsync(
            seed.ApartmentId,
            seed.OwnershipId!.Value,
            DateOnly.FromDateTime(Factory.Clock.GetLocalNow().DateTime),
            null,
            CancellationToken.None);
    }

    public async Task ChangeRegistrationMatchFieldAsync(RegistrationResidentSeed seed, string field)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        var resident = await db.Residents.SingleAsync(x => x.Id == seed.ResidentId);
        resident.UpdateProfile(resident.FullName, resident.DateOfBirth, resident.Gender, resident.Nationality,
            resident.IdentityType, field == "identity" ? "064204019999" : resident.IdentityNumber,
            resident.IdentityIssuedDate, resident.IdentityExpiryDate,
            field == "phone" ? "0399999999" : resident.PhoneNumber,
            field == "email" ? $"changed-{Guid.NewGuid():N}@example.invalid" : resident.Email,
            resident.Note, null, Factory.Clock.GetUtcNow());
        await db.SaveChangesAsync();
    }
}

[Trait("Feature", "FE-01")]
public sealed partial class AuthenticationFlowTests(AuthDatabaseFixture database, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<AuthDatabaseFixture>
{
    private AuthDatabaseFixture Database => database;
    private const string Password = "A secure passphrase 123!";
    private HttpClient Client() => database.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
    private static async Task<HttpResponseMessage> Post(HttpClient client, string path, object body, bool csrf = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/" + path) { Content = JsonContent.Create(body) };
        if (csrf) { var token = await client.GetFromJsonAsync<CsrfResponse>("api/v1/auth/csrf"); request.Headers.Add("X-CSRF-TOKEN", token!.Token); }
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Contract_signing_otp_requires_and_uses_the_signers_own_verified_email()
    {
        const string purpose = "REMOTE_ONLINE_SIGN";
        var binding = new string('A', 64);
        var now = database.Factory.Clock.GetUtcNow();
        var suffix = Guid.NewGuid().ToString("N");
        var residentEmail = $"signer-{suffix}@example.invalid";
        var adminEmail = $"creator-{suffix}@example.invalid";
        var resident = new UserAccount($"signer_{suffix}", "fixture", "Cư dân thử", now, residentEmail, status: AccountStatus.ACTIVE);
        var admin = new UserAccount($"creator_{suffix}", "fixture", "Chủ đầu tư thử", now, adminEmail, status: AccountStatus.ACTIVE, emailVerified: true);
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        accounts.UserAccounts.AddRange(resident, admin);
        await accounts.SaveChangesAsync();
        var otp = scope.ServiceProvider.GetRequiredService<IPrivilegedActionOtp>();
        var context = new PrivilegedActionEmailContext("Hợp đồng mua ô đỗ thử");

        var rejected = await Assert.ThrowsAsync<AuthFailure>(() => otp.RequestAsync(resident.Id, purpose, binding, context, default));
        Assert.Equal("verified_email_required", rejected.Code);
        Assert.DoesNotContain("Admin", rejected.Message);
        Assert.False(database.Factory.Mail.Codes.ContainsKey(residentEmail));
        Assert.False(database.Factory.Mail.Codes.ContainsKey(adminEmail));

        // The Auth store clears tracked entities when starting a serialized action.
        var signer = await accounts.UserAccounts.SingleAsync(account => account.Id == resident.Id);
        signer.MarkEmailVerified(now);
        await accounts.SaveChangesAsync();
        var challenge = await otp.RequestAsync(resident.Id, purpose, binding, context, default);
        var owner = await accounts.PrivilegedActionChallenges.AsNoTracking()
            .Where(item => item.Id == challenge.ChallengeId).Select(item => item.UserId).SingleAsync();
        Assert.Equal(resident.Id, owner);
        Assert.True(database.Factory.Mail.Codes.ContainsKey(residentEmail));
        Assert.False(database.Factory.Mail.Codes.ContainsKey(adminEmail));
    }

    [Fact]
    public async Task Logout_closes_live_websockets_for_the_current_session_and_preserves_the_other_device()
    {
        await using (var scope = database.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CommunicationDbContext>().Database.MigrateAsync();

        using var first = Client();
        using var second = Client();
        var email = $"hub-session-{Guid.NewGuid():N}@example.invalid";
        await database.SeedResidentAsync(email);
        var (username, beforeRotation) = await RegisterActivateAndLoginAsync(first, email);
        using var rotate = await Post(first, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
        var rotated = (await rotate.Content.ReadFromJsonAsync<SessionResponse>())!;
        using var login = await Post(second, "login", new LoginRequest(username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var otherDevice = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;

        HubConnection Connect(string hub, string jwt) => AuthenticationTestSessions.ConnectWebSocket(database.Factory, hub, jwt);
        await using var resident = Connect("resident-notifications", beforeRotation.AccessToken);
        await using var alias = Connect("notifications", rotated.AccessToken);
        await using var announcement = Connect("announcements", rotated.AccessToken);
        await using var requests = Connect("service-requests", rotated.AccessToken);
        await using var support = Connect("support-chat", rotated.AccessToken);
        await using var emergency = Connect("emergency-calls", rotated.AccessToken);
        await using var other = Connect("notifications", otherDevice.AccessToken);
        HubConnection[] revoked = [resident, alias, announcement, requests, support, emergency];
        var closed = revoked.Select(AuthenticationTestSessions.WhenClosed).ToArray();

        var received = System.Threading.Channels.Channel.CreateUnbounded<string>();
        var denied = System.Threading.Channels.Channel.CreateUnbounded<string>();
        using var otherSubscription = other.On<string>("SessionTestMarker", marker => received.Writer.TryWrite(marker));
        using var residentSubscription = resident.On<string>("SessionTestMarker", marker => denied.Writer.TryWrite(marker));
        foreach (var connection in revoked) await connection.StartAsync();
        await other.StartAsync();
        await support.InvokeAsync("Heartbeat");
        await emergency.InvokeAsync("Heartbeat");
        Assert.All(revoked, connection => Assert.Equal(HubConnectionState.Connected, connection.State));
        Assert.All(closed, task => Assert.False(task.IsCompleted));

        var hub = database.Factory.Services.GetRequiredService<IHubContext<ResidentNotificationHub>>();
        var recipient = rotated.User.Id.ToString();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await hub.Clients.User(recipient).SendAsync("SessionTestMarker", "before", timeout.Token);
        Assert.Equal("before", await denied.Reader.ReadAsync(timeout.Token));
        Assert.Equal("before", await received.Reader.ReadAsync(timeout.Token));

        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        using var logout = await Post(first, "logout", new { }, true);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await Task.WhenAll(closed).WaitAsync(TimeSpan.FromSeconds(2));
        output.WriteLine($"Logout HTTP và đóng {closed.Length} WebSocket cùng phiên: {elapsed.Elapsed.TotalMilliseconds:F1} ms.");

        await hub.Clients.User(recipient).SendAsync("SessionTestMarker", "after", timeout.Token);
        Assert.Equal("after", await received.Reader.ReadAsync(timeout.Token));
        Assert.False(denied.Reader.TryRead(out _));
        Assert.Equal(HubConnectionState.Connected, other.State);
    }

    [Fact]
    public async Task Session_binding_upgrade_revokes_legacy_rows_and_preserves_their_history()
    {
        using var client = Client();
        var (username, _) = await ActivatedAccount(client);
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var user = await db.UserAccounts.AsNoTracking().SingleAsync(user => user.Username == username);
        var migrator = db.GetService<IMigrator>();
        var tokenId = Guid.NewGuid();
        var legacyHash = $"synthetic-legacy-{tokenId:N}";

        await migrator.MigrateAsync("20261113075102_AddAccountAvatar");
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO auth.refresh_tokens (id, user_id, token_hash, expires_at)
                VALUES ({tokenId}, {user.Id}, {legacyHash}, {DateTimeOffset.UtcNow.AddDays(1)})
                """);
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        var record = await db.RefreshTokens.AsNoTracking().SingleAsync(token => token.Id == tokenId);
        Assert.Equal(user.Id, record.UserId);
        Assert.Equal(legacyHash, record.TokenHash);
        Assert.Null(record.SessionId);
        Assert.Null(record.AccessFingerprint);
        Assert.NotNull(record.RevokedAt);
        Assert.Equal("session_binding_upgrade", record.RevokedReason);
    }

    [Fact]
    public async Task Revocation_during_connected_emergency_call_removes_signaling_access_and_preserves_call_history()
    {
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var communication = services.GetRequiredService<CommunicationDbContext>();
        await communication.Database.MigrateAsync();
        var auth = services.GetRequiredService<AuthenticationDbContext>();
        var administration = services.GetRequiredService<AdministrationDbContext>();
        var now = DateTimeOffset.UtcNow;
        var manager = new UserAccount($"manager_call_{Guid.NewGuid():N}", "fixture", "Quản lý thử", now,
            status: AccountStatus.ACTIVE);
        auth.UserAccounts.Add(manager);
        await auth.SaveChangesAsync();
        var role = await administration.Roles.SingleAsync(item => item.Code == "MANAGER");
        administration.UserRoleAssignments.Add(new UserRoleAssignment(manager.Id, role.Id, now));
        await administration.SaveChangesAsync();
        var access = (await services.GetRequiredService<IAccountAccess>().GetAsync(manager.Id, default))!;
        var managerSession = await AuthenticationTestSessions.IssueAsync(database.Factory.Services,
            new AccountResponse(manager.Id, manager.Username, manager.DisplayName, manager.Email, null, "ACTIVE",
                manager.EmailVerified, access.Role, access.Permissions), now);
        using var managerApi = Client();
        managerApi.DefaultRequestHeaders.Authorization = new("Bearer", managerSession.AccessToken);

        using var browser = Client();
        var email = $"active-call-{Guid.NewGuid():N}@example.invalid";
        await database.SeedResidentAsync(email);
        var (_, residentSession) = await RegisterActivateAndLoginAsync(browser, email);
        browser.DefaultRequestHeaders.Authorization = new("Bearer", residentSession.AccessToken);
        await using var residentHub = AuthenticationTestSessions.ConnectWebSocket(database.Factory,
            "emergency-calls", residentSession.AccessToken, negotiate: true);
        await using var managerHub = AuthenticationTestSessions.ConnectWebSocket(database.Factory,
            "emergency-calls", managerSession.AccessToken, negotiate: true);
        var disconnected = AuthenticationTestSessions.WhenClosed(residentHub);
        await residentHub.StartAsync();
        await managerHub.StartAsync();
        await Task.WhenAll(residentHub.InvokeAsync("Heartbeat"), managerHub.InvokeAsync("Heartbeat"));
        Assert.NotNull(residentHub.ConnectionId);

        const string path = "api/v1/emergency-calls";
        var start = new StartEmergencyCall(Guid.NewGuid(), residentHub.ConnectionId);
        using var denied = await managerApi.PostAsJsonAsync(path, start);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.False(await communication.EmergencyCalls.AnyAsync(call => call.ClientRequestId == start.ClientRequestId));
        using var accepted = await browser.PostAsJsonAsync(path, start);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var call = (await accepted.Content.ReadFromJsonAsync<EmergencyCallView>())!;
        call = await AnswerRingingCall(managerApi, call, managerHub.ConnectionId!);
        await residentHub.InvokeAsync("MediaConnected", call.Id, call.Revision);
        await managerHub.InvokeAsync("MediaConnected", call.Id, call.Revision);

        var activePath = path + "/active?connectionId=" + Uri.EscapeDataString(managerHub.ConnectionId!);
        var connected = (await managerApi.GetFromJsonAsync<EmergencyActiveCall>(activePath))!.Call!;
        Assert.Equal("CONNECTED", connected.Status);
        Assert.True(connected.ResidentOnline);

        using var logout = await Post(browser, "logout", new { }, true);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await disconnected.WaitAsync(TimeSpan.FromSeconds(2));
        using var expiredMutation = await browser.PostAsync($"{path}/{call.Id}/end", null);
        Assert.Equal(HttpStatusCode.Unauthorized, expiredMutation.StatusCode);

        var stopAt = DateTime.UtcNow.AddSeconds(3);
        EmergencyCallView? afterLogout;
        do
        {
            afterLogout = (await managerApi.GetFromJsonAsync<EmergencyActiveCall>(activePath))!.Call;
            if (afterLogout?.ResidentOnline != true) break;
            await Task.Delay(40);
        } while (DateTime.UtcNow < stopAt);
        Assert.NotNull(afterLogout);
        Assert.False(afterLogout.ResidentOnline);
        Assert.Equal(call.Id, afterLogout.Id);
        var signal = new EmergencySignal(call.Id, call.Revision, "ice", """{"candidate":"test-candidate"}""");
        await Assert.ThrowsAsync<HubException>(() => managerHub.InvokeAsync("Signal", signal));
        using var ended = await managerApi.PostAsync($"{path}/{call.Id}/end", null);
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.Equal("ENDED", (await communication.EmergencyCalls.AsNoTracking().SingleAsync(item => item.Id == call.Id)).Status);
    }

    [Fact]
    public async Task Broadcast_crossing_256_connections_drops_a_revoked_session_even_when_invalidation_is_missed()
    {
        using var browser = Client();
        var email = $"batch-revoke-{Guid.NewGuid():N}@example.invalid";
        await database.SeedResidentAsync(email);
        var (username, revokedSession) = await RegisterActivateAndLoginAsync(browser, email);
        using var otherBrowser = Client();
        using var login = await Post(otherBrowser, "login", new LoginRequest(username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var current = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        var connections = Enumerable.Range(0, 257).Select(index => AuthenticationTestSessions.ConnectWebSocket(
            database.Factory, "notifications", index == 0 ? revokedSession.AccessToken : current.AccessToken)).ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try
        {
            var received = connections.Select(connection =>
            {
                var events = System.Threading.Channels.Channel.CreateUnbounded<string>();
                connection.On<string>("BatchAuditEvent", value => events.Writer.TryWrite(value));
                return events;
            }).ToArray();
            var publisher = database.Factory.Services.GetRequiredService<IHubContext<ResidentNotificationHub>>();
            foreach (var batch in connections.Take(255).Chunk(32))
                await Task.WhenAll(batch.Select(connection => connection.StartAsync(timeout.Token)));
            await VerifyDelivery(255);
            await connections[255].StartAsync(timeout.Token);
            await VerifyDelivery(256);
            await connections[256].StartAsync(timeout.Token);
            await VerifyDelivery(257);

            var close = AuthenticationTestSessions.WhenClosed(connections[0]);
            var sid = Guid.Parse(new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
                .ReadJwtToken(revokedSession.AccessToken).Claims.Single(claim => claim.Type == "sid").Value);
            await using (var scope = database.Factory.Services.CreateAsyncScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
                var token = await store.RefreshTokens.SingleAsync(item => item.SessionId == sid && item.RevokedAt == null, timeout.Token);
                token.Revoke("audit_missed_event", DateTimeOffset.UtcNow);
                await store.SaveChangesAsync(timeout.Token);
            }
            // The authoritative write deliberately bypasses the post-commit transport notification.
            await publisher.Clients.All.SendAsync("BatchAuditEvent", "after", timeout.Token);
            await close.WaitAsync(TimeSpan.FromSeconds(2), timeout.Token);
            var currentRecipients = await Task.WhenAll(received.Skip(1).Select(queue => queue.Reader.ReadAsync(timeout.Token).AsTask()));
            Assert.All(currentRecipients, message => Assert.Equal("after", message));
            Assert.False(received[0].Reader.TryRead(out _));
            output.WriteLine("255, 256 and 257 sockets / 2 sessions. The active session received 256 events after revocation.");

            async Task VerifyDelivery(int count)
            {
                var marker = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await publisher.Clients.All.SendAsync("BatchAuditEvent", marker, timeout.Token);
                var messages = await Task.WhenAll(received.Take(count).Select(queue => queue.Reader.ReadAsync(timeout.Token).AsTask()));
                Assert.All(messages, message => Assert.Equal(marker, message));
            }
        }
        finally
        {
            await Task.WhenAll(connections.Select(connection => connection.DisposeAsync().AsTask()));
        }
    }

    [Fact]
    public async Task Query_access_token_authenticates_both_resident_hubs_but_not_rest_endpoints()
    {
        using var client = Client();
        var email = $"hub-auth-{Guid.NewGuid():N}@example.invalid";
        await database.SeedResidentAsync(email);
        var (_, session) = await RegisterActivateAndLoginAsync(client, email);
        var accessToken = Uri.EscapeDataString(session.AccessToken);

        foreach (var hub in new[] { "service-requests", "announcements", "resident-notifications", "notifications", "support-chat", "emergency-calls" })
        {
            using var negotiation = await client.PostAsync($"/hubs/{hub}/negotiate?negotiateVersion=1&access_token={accessToken}", null);
            Assert.Equal(HttpStatusCode.OK, negotiation.StatusCode);
        }

        using var profile = await client.GetAsync($"api/v1/auth/me?access_token={accessToken}");
        Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
    }

    [Fact]
    public void All_SignalR_paths_keep_their_endpoint_authorization()
    {
        var expected = new (string Route, string Type, string? Role, string? Policy)[]
        {
            ("/hubs/maintenance", "MaintenanceHub", null, "maintenance.view"),
            ("/hubs/service-requests", "ServiceRequestHub", "MANAGER,STAFF,RESIDENT", null),
            ("/hubs/announcements", "AnnouncementHub", null, "announcements.access"),
            ("/hubs/resident-notifications", "ResidentNotificationHub", null, null),
            ("/hubs/notifications", "ResidentNotificationHub", null, null),
            ("/hubs/remote-online-sign", "RemoteOnlineSignHub", "ADMIN,RESIDENT", null),
            ("/hubs/support-chat", "SupportChatHub", null, "support-chat.use"),
            ("/hubs/directories", "DirectoryHub", null, "apartments.read"),
            ("/hubs/emergency-calls", "EmergencyCallHub", null, "support-chat.use")
        };
        var endpoints = database.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<HubMetadata>() is not null &&
                endpoint.RoutePattern.RawText?.EndsWith("/negotiate", StringComparison.Ordinal) == false)
            .ToDictionary(endpoint => endpoint.RoutePattern.RawText!, StringComparer.Ordinal);

        Assert.Equal(expected.Select(row => row.Route).Order(StringComparer.Ordinal), endpoints.Keys.Order(StringComparer.Ordinal));
        foreach (var row in expected)
        {
            var endpoint = endpoints[row.Route];
            Assert.Equal(row.Type, endpoint.Metadata.GetMetadata<HubMetadata>()!.HubType.Name);
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            var rules = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.NotEmpty(rules);
            if (row.Role is not null) Assert.Contains(rules, rule => rule.Roles == row.Role);
            if (row.Policy is not null) Assert.Contains(rules, rule => rule.Policy == row.Policy);
        }
    }

    private async Task<RegisterRequest> RegistrationRequestAsync(string username, string displayName, string email, string password = Password)
    {
        using var scope = database.Factory.Services.CreateScope();
        var resident = await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents.AsNoTracking()
            .Where(x => x.Email != null && x.Email.ToLower() == email.Trim().ToLower())
            .Select(x => new { x.PhoneNumber, x.IdentityType, x.IdentityNumber })
            .SingleAsync();
        return new(username, displayName, email, password, resident.PhoneNumber, resident.IdentityType, resident.IdentityNumber);
    }

    [Fact, Trait("UseCase", "FE-01.6")]
    public async Task Linked_resident_cannot_start_a_self_service_email_change()
    {
        using var client = Client();
        var contactEmail = $"resident-contact-{Guid.NewGuid():N}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(contactEmail, currentOwnership: true);
        var (_, session) = await RegisterActivateAndLoginAsync(client, contactEmail);
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.AccessToken);
        var accountEmail = $"resident-account-{Guid.NewGuid():N}@example.invalid";

        using var request = await Post(client, "email/change", new ChangeEmailRequest(accountEmail, Password), true);
        Assert.Equal(HttpStatusCode.Forbidden, request.StatusCode);
        Assert.False(database.Factory.Mail.Codes.ContainsKey(accountEmail));

        using var profile = await client.GetAsync("api/v1/residents/me");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var resident = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal(seed.ResidentId, resident.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(contactEmail, resident.RootElement.GetProperty("email").GetString());
    }

    [Fact, Trait("UseCase", "FE-01.1")]
    public async Task Registration_requires_all_four_fields_to_match_the_same_eligible_resident()
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var email = $"four-field-{token}@example.invalid";
        const string phone = "0363602027";
        const string identityType = "CCCD";
        const string identityNumber = "064204010555";
        var seed = await database.SeedRegistrationResidentAsync(email, phone, identityType, identityNumber, currentOwnership: true);

        using var wrongPhone = await Post(client, "register", new
        {
            username = "wrong_phone_" + token,
            displayName = "Sai số điện thoại",
            email,
            password = Password,
            phoneNumber = "0399999999",
            identityType,
            identityNumber
        });

        Assert.Equal(HttpStatusCode.OK, wrongPhone.StatusCode);
        var rejected = (await wrongPhone.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.Equal(Guid.Empty, rejected.ChallengeId);
        Assert.Equal("Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.", rejected.Message);
        Assert.False(database.Factory.Mail.Codes.ContainsKey(email));

        using var scope = database.Factory.Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var residents = scope.ServiceProvider.GetRequiredService<ResidentsDbContext>();
        var username = "wrong_phone_" + token;
        Assert.False(await auth.UserAccounts.AnyAsync(row => row.Username == username));
        Assert.False(await auth.ResidentVerifications.AnyAsync(row => row.ResidentId == seed.ResidentId));
        var deliveries = database.Factory.Mail.RegistrationDeliveries;
        var valid = new RegisterRequest(username, "Cư dân đủ điều kiện", email, Password, phone, identityType, identityNumber);
        using var accepted = await Post(client, "register", valid);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var challenge = (await accepted.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);
        var pending = await auth.ResidentVerifications.AsNoTracking().SingleAsync(row => row.Id == challenge.ChallengeId);
        Assert.Equal(seed.ResidentId, pending.ResidentId);
        Assert.Equal("PENDING", pending.Status.ToString());
        Assert.Null(pending.UserId);
        Assert.Null(await residents.Residents.Where(row => row.Id == seed.ResidentId).Select(row => row.UserId).SingleAsync());
        Assert.False(await auth.UserAccounts.AnyAsync(row => row.Username == username));
        Assert.Equal(deliveries + 1, database.Factory.Mail.RegistrationDeliveries);
        using var duplicate = await Post(client, "register", valid);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(1, await auth.ResidentVerifications.CountAsync(row => row.ResidentId == seed.ResidentId));
        Assert.Equal(deliveries + 1, database.Factory.Mail.RegistrationDeliveries);
    }

    [Theory, Trait("UseCase", "FE-01.1")]
    [InlineData("wrong-email")]
    [InlineData("wrong-phone")]
    [InlineData("wrong-identity-type")]
    [InlineData("wrong-identity-number")]
    public async Task Registration_rejects_every_partial_match_without_creating_account_or_otp(string mismatch)
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var email = $"partial-{token}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        var request = new RegisterRequest(
            "partial_" + token,
            "Đối chiếu một phần",
            mismatch == "wrong-email" ? $"other-{token}@example.invalid" : seed.Email,
            Password,
            mismatch == "wrong-phone" ? "0399999999" : seed.PhoneNumber,
            mismatch == "wrong-identity-type" ? "CMND" : seed.IdentityType,
            mismatch == "wrong-identity-number" ? "064204019999" : seed.IdentityNumber);

        using var response = await Post(client, "register", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.Equal(Guid.Empty, body.ChallengeId);
        Assert.Equal("Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.", body.Message);
        Assert.Empty(database.Factory.Mail.Codes.Where(x => x.Key.Contains(token, StringComparison.OrdinalIgnoreCase)));
        using var scope = database.Factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts.AnyAsync(x => x.Username == request.Username));
    }

    [Fact, Trait("UseCase", "FE-01.1")]
    public async Task Email_only_registration_is_rejected_by_the_public_contract()
    {
        using var client = Client();
        var username = "email_only_" + Guid.NewGuid().ToString("N")[..10];
        using var response = await Post(client, "register", new
        {
            username,
            displayName = "Chỉ có email",
            email = "email-only@example.test",
            password = Password
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = database.Factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts.AnyAsync(x => x.Username == username));
    }

    [Theory, Trait("UseCase", "FE-01.1")]
    [InlineData("CCCD", "064204010557", "064 204-010.557")]
    [InlineData("CMND", "123456789", "123 456 789")]
    [InlineData("CMND", "123456789012", "123-456-789-012")]
    public async Task Registration_accepts_supported_identity_formats_and_normalized_email(
        string identityType,
        string storedIdentity,
        string submittedIdentity)
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var email = $"format-{token}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, identityType: identityType,
            identityNumber: storedIdentity, currentOwnership: true);
        var request = new RegisterRequest("format_" + token, "Định dạng hợp lệ", $"  {email.ToUpperInvariant()}  ",
            Password, seed.PhoneNumber, identityType, submittedIdentity);

        using var response = await Post(client, "register", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(Guid.Empty, (await response.Content.ReadFromJsonAsync<ChallengeResponse>())!.ChallengeId);
        Assert.True(database.Factory.Mail.Codes.ContainsKey(email));
    }

    [Fact, Trait("UseCase", "FE-01.1")]
    public async Task Eligible_registration_does_not_persist_user_account_before_otp_verification()
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var email = $"deferred-account-{token}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        var username = "deferred_" + token;

        using var response = await Post(client, "register", new RegisterRequest(
            username, "Chờ xác minh OTP", email, Password,
            seed.PhoneNumber, seed.IdentityType, seed.IdentityNumber));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(Guid.Empty, (await response.Content.ReadFromJsonAsync<ChallengeResponse>())!.ChallengeId);
        using var scope = database.Factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
            .AnyAsync(x => x.Username == username || x.Email == email));
    }

    [Theory, Trait("UseCase", "FE-01.1")]
    [InlineData("CCCD", "12345678901", "Số CCCD phải gồm đúng 12 chữ số.")]
    [InlineData("CMND", "1234567890", "Số CMND phải gồm 9 hoặc 12 chữ số.")]
    public async Task Registration_contract_rejects_invalid_identity_length(string identityType, string identityNumber, string expected)
    {
        using var response = await Post(Client(), "register", new RegisterRequest(
            "invalid_" + Guid.NewGuid().ToString("N")[..10], "Sai định dạng", "invalid@example.test", Password,
            "0363602027", identityType, identityNumber));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var messages = problem.RootElement.GetProperty("errors").EnumerateObject()
            .SelectMany(property => property.Value.EnumerateArray().Select(value => value.GetString()));
        Assert.Contains(expected, messages);
    }

    [Theory, Trait("UseCase", "FE-01.3")]
    [InlineData("identity")]
    [InlineData("phone")]
    [InlineData("email")]
    public async Task Otp_activation_rejects_when_bound_match_data_changes_before_verification(string changedField)
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var email = $"changed-{token}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        using var registration = await Post(client, "register", await RegistrationRequestAsync("changed_" + token, "Đổi giấy tờ", email));
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        var otp = database.Factory.Mail.Codes[email];

        await database.ChangeRegistrationMatchFieldAsync(seed, changedField);
        using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp));

        await AssertConflictAsync(activation, "eligibility_changed", "Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.");
        using var scope = database.Factory.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents
            .Where(x => x.Id == seed.ResidentId).Select(x => x.UserId).SingleAsync());
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
            .AnyAsync(x => x.Username == "changed_" + token || x.Email == email.ToUpperInvariant()));
    }
    private async Task<(string Username, string Email)> ActivatedAccount(HttpClient client)
    {
        var username = "resident_" + Guid.NewGuid().ToString("N")[..12];
        var email = username + "@example.invalid";
        await database.SeedResidentAsync(email);
        var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Cư dân kiểm thử", email));
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        var challenge = await registration.Content.ReadFromJsonAsync<ChallengeResponse>();
        Assert.NotEqual(Guid.Empty, challenge!.ChallengeId);
        var activate = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, database.Factory.Mail.Codes[email]));
        Assert.Equal(HttpStatusCode.NoContent, activate.StatusCode);
        using (var scope = database.Factory.Services.CreateScope())
        {
            var userId = await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts.Where(x => x.Username == username).Select(x => x.Id).SingleAsync();
            var history = await scope.ServiceProvider.GetRequiredService<AdministrationDbContext>().UserAccessHistories.SingleAsync(x => x.TargetUserId == userId);
            Assert.Equal(PropFlow.Modules.Administration.Domain.UserAccessHistories.AccessActionType.ROLE_CHANGED, history.Action);
            Assert.NotNull(history.NewRoleId);
        }
        return (username, email);
    }

    private async Task<(string Username, SessionResponse Session)> RegisterActivateAndLoginAsync(HttpClient client, string email)
    {
        var username = "eligible_" + Guid.NewGuid().ToString("N")[..12];
        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Cư dân đủ điều kiện", email));
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);
        Assert.True(database.Factory.Mail.Codes.TryGetValue(email, out var otp));
        using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp!));
        Assert.Equal(HttpStatusCode.NoContent, activation.StatusCode);
        using var login = await Post(client, "login", new LoginRequest(username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.Equal("RESIDENT", session.User.Role);
        using (var scope = database.Factory.Services.CreateScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
                .CountAsync(x => x.Username == username && x.Email == email.ToUpperInvariant()));
            Assert.Equal(session.User.Id, await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents
                .Where(x => x.Email == email).Select(x => x.UserId).SingleAsync());
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AdministrationDbContext>().UserRoleAssignments
                .CountAsync(x => x.UserId == session.User.Id));
        }
        return (username, session);
    }

    private async Task<ChallengeResponse> RegisterForEligibilityAsync(HttpClient client, string email)
    {
        var username = "candidate_" + Guid.NewGuid().ToString("N")[..12];
        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Ứng viên đăng ký", email));
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        return (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
    }

    [Fact, Trait("Feature", "FE-02")]
    public async Task Manager_can_list_residents_after_residency_migration()
    {
        await database.SeedResidentAsync($"manager-list-{Guid.NewGuid():N}@example.invalid");
        using var client = Client();
        var now = DateTimeOffset.UtcNow;
        var user = new UserAccount($"manager_{Guid.NewGuid():N}", "test-password-hash", "Manager", now,
            email: $"manager-{Guid.NewGuid():N}@example.invalid", status: AccountStatus.ACTIVE, emailVerified: true);
        using (var scope = database.Factory.Services.CreateScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
            var administration = scope.ServiceProvider.GetRequiredService<AdministrationDbContext>();
            auth.UserAccounts.Add(user);
            await auth.SaveChangesAsync();
            var managerRoleId = await administration.Roles.Where(role => role.Code == "MANAGER").Select(role => role.Id).SingleAsync();
            administration.UserRoleAssignments.Add(new PropFlow.Modules.Administration.Domain.UserRoleAssignments.UserRoleAssignment(user.Id, managerRoleId, now));
            await administration.SaveChangesAsync();
        }
        var manager = new AccountResponse(user.Id, user.Username, user.DisplayName, user.Email, null, "ACTIVE", true,
            "MANAGER", [SystemPermissionCodes.ManageOperations, SystemPermissionCodes.ReadResidentAccounts, SystemPermissionCodes.RequestResidentEmailChange]);
        var token = (await AuthenticationTestSessions.IssueAsync(database.Factory.Services, manager, DateTimeOffset.UtcNow)).AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync("api/v1/residents?pageIndex=1&pageSize=20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.1")]
    public async Task Registration_keeps_account_conflicts_but_does_not_treat_phone_as_globally_unique()
    {
        using var client = Client();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var username = "resident_" + suffix;
        var email = username + "@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);

        var created = await Post(client, "register", await RegistrationRequestAsync(username, "Cư dân", email));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        await AssertConflictAsync(
            await Post(client, "register", await RegistrationRequestAsync(username, "Tên khác", email)),
            "username_conflict", "Tên đăng nhập đã được sử dụng.");
        await AssertConflictAsync(
            await Post(client, "register", await RegistrationRequestAsync("other_" + suffix, "Tên khác", email)),
            "email_conflict", "Email đã được sử dụng.");

        var secondEmail = $"shared-phone-{suffix}@example.invalid";
        var second = await database.SeedRegistrationResidentAsync(secondEmail, seed.PhoneNumber,
            identityNumber: "064204010556", currentOwnership: true);
        using var sharedPhone = await Post(client, "register", await RegistrationRequestAsync("phone_" + suffix, "Cùng số điện thoại", secondEmail));
        Assert.Equal(HttpStatusCode.OK, sharedPhone.StatusCode);
        Assert.NotEqual(Guid.Empty, (await sharedPhone.Content.ReadFromJsonAsync<ChallengeResponse>())!.ChallengeId);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code, string title)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
            Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
        }
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.2/FE-01.3/FE-01.6/FE-01.7")]
    public async Task Resident_can_activate_login_rotate_restore_update_profile_and_logout()
    {
        using var client = Client();
        var account = await ActivatedAccount(client);
        var login = await Post(client, "login", new LoginRequest(account.Username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookies = string.Join(";", login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookies, StringComparison.OrdinalIgnoreCase); Assert.Contains("secure", cookies, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookies, StringComparison.OrdinalIgnoreCase);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.Equal("RESIDENT", session.User.Role);
        Assert.DoesNotContain("refreshToken", await login.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        Assert.Equal(session.User.Id, (await client.GetFromJsonAsync<AccountResponse>("api/v1/auth/me"))!.Id);
        var update = await client.PutAsJsonAsync("api/v1/auth/me", new UpdateProfileRequest("Tên mới", null));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        // Browser reload: access token is gone; cookie alone must bootstrap a new session.
        client.DefaultRequestHeaders.Authorization = null;
        var refresh = await Post(client, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var rotated = (await refresh.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.NotEqual(session.AccessToken, rotated.AccessToken);
        using var otherDevice = Client();
        using var otherLogin = await Post(otherDevice, "login", new LoginRequest(account.Username, Password), true);
        otherLogin.EnsureSuccessStatusCode();
        var otherSession = (await otherLogin.Content.ReadFromJsonAsync<SessionResponse>())!;

        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, "logout", new { }, true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "refresh", new { }, true)).StatusCode);
        foreach (var stale in new[] { session.AccessToken, rotated.AccessToken })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", stale);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/v1/auth/me")).StatusCode);
        }
        otherDevice.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.GetAsync("api/v1/auth/me")).StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.2/FE-01.3")]
    public async Task Owner_only_can_register_activate_login_and_read_own_profile_without_creating_residency()
    {
        using var client = Client();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var username = "owner_" + suffix;
        var email = username + "@example.invalid";
        var seed = await database.SeedOwnerOnlyResidentAsync(email);

        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Chủ sở hữu", email));
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);
        Assert.True(database.Factory.Mail.Codes.TryGetValue(email, out var otp));

        using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp!));
        Assert.Equal(HttpStatusCode.NoContent, activation.StatusCode);

        using var login = await Post(client, "login", new LoginRequest(username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.Equal("RESIDENT", session.User.Role);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        using var self = await client.GetAsync("api/v1/residents/me");
        Assert.Equal(HttpStatusCode.OK, self.StatusCode);
        using var profile = JsonDocument.Parse(await self.Content.ReadAsStringAsync());
        Assert.Equal(seed.ResidentId, profile.RootElement.GetProperty("id").GetGuid());
        Assert.Empty(profile.RootElement.GetProperty("residencies").EnumerateArray());
        var ownership = Assert.Single(profile.RootElement.GetProperty("ownerships").EnumerateArray());
        Assert.Equal(seed.ApartmentId, ownership.GetProperty("apartmentUnitId").GetGuid());
        Assert.Equal(JsonValueKind.Null, ownership.GetProperty("endDate").ValueKind);
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.2/FE-01.3")]
    public async Task Resident_only_and_owner_resident_can_still_register_activate_and_login()
    {
        using var client = Client();
        var residentOnlyEmail = $"resident-only-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(residentOnlyEmail, activeResidency: true);
        var residentOnly = await RegisterActivateAndLoginAsync(client, residentOnlyEmail);
        Assert.NotEqual(Guid.Empty, residentOnly.Session.User.Id);

        var bothEmail = $"owner-resident-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(bothEmail, currentOwnership: true, activeResidency: true);
        var both = await RegisterActivateAndLoginAsync(client, bothEmail);
        Assert.NotEqual(residentOnly.Session.User.Id, both.Session.User.Id);
    }

    [Fact, Trait("UseCase", "FE-01.1")]
    public async Task Registration_uses_any_current_relationship_but_ignores_ended_history()
    {
        using var client = Client();

        var endedOwnershipEmail = $"ended-owner-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(endedOwnershipEmail, endedOwnership: true);
        var historicalOnly = await RegisterForEligibilityAsync(client, endedOwnershipEmail);
        Assert.Equal(Guid.Empty, historicalOnly.ChallengeId);
        Assert.Equal("Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.", historicalOnly.Message);
        Assert.False(database.Factory.Mail.Codes.ContainsKey(endedOwnershipEmail));

        var residencyWinsEmail = $"residency-wins-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(residencyWinsEmail, endedOwnership: true, activeResidency: true);
        Assert.NotEqual(Guid.Empty, (await RegisterForEligibilityAsync(client, residencyWinsEmail)).ChallengeId);

        var ownershipWinsEmail = $"ownership-wins-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(ownershipWinsEmail, currentOwnership: true, endedResidency: true);
        Assert.NotEqual(Guid.Empty, (await RegisterForEligibilityAsync(client, ownershipWinsEmail)).ChallengeId);

        var noRelationshipEmail = $"no-relationship-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(noRelationshipEmail);
        Assert.Equal(Guid.Empty, (await RegisterForEligibilityAsync(client, noRelationshipEmail)).ChallengeId);
        Assert.False(database.Factory.Mail.Codes.ContainsKey(noRelationshipEmail));
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Inactive_linked_residents_cannot_be_claimed_and_duplicate_email_is_rejected()
    {
        using var client = Client();

        foreach (var hasResidency in new[] { false, true })
        {
            var inactiveEmail = $"inactive-{hasResidency}-{Guid.NewGuid():N}@example.invalid";
            await database.SeedRegistrationResidentAsync(inactiveEmail,
                currentOwnership: !hasResidency,
                activeResidency: hasResidency,
                inactive: true);
            var inactive = await RegisterForEligibilityAsync(client, inactiveEmail);
            Assert.Equal(Guid.Empty, inactive.ChallengeId);
            Assert.Equal("Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.", inactive.Message);
        }

        var linkedEmail = $"linked-resident-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(linkedEmail, currentOwnership: true, activeResidency: true, alreadyLinked: true);
        var linked = await RegisterForEligibilityAsync(client, linkedEmail);
        Assert.Equal(Guid.Empty, linked.ChallengeId);
        Assert.Equal("Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.", linked.Message);

        var ambiguousEmail = $"ambiguous-{Guid.NewGuid():N}@example.invalid";
        await database.SeedRegistrationResidentAsync(ambiguousEmail.ToLowerInvariant(), currentOwnership: true);
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() =>
            database.SeedRegistrationResidentAsync(ambiguousEmail.ToUpperInvariant(), activeResidency: true));
        var postgres = Assert.IsType<PostgresException>(duplicate.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgres.SqlState);
        Assert.Equal("ux_residents_email_canonical", postgres.ConstraintName);
    }

    [Fact, Trait("UseCase", "FE-01.3")]
    public async Task Otp_activation_revalidates_current_ownership()
    {
        using var client = Client();
        var username = "revalidate_" + Guid.NewGuid().ToString("N")[..12];
        var email = username + "@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Revalidate owner", email));
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);
        var otp = database.Factory.Mail.Codes[email];

        await database.EndOwnershipAsync(seed);

        using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp));
        await AssertConflictAsync(activation, "eligibility_changed", "Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", new LoginRequest(username, Password), true)).StatusCode);
        using var scope = database.Factory.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents
            .Where(x => x.Id == seed.ResidentId).Select(x => x.UserId).SingleAsync());
        Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
            .AnyAsync(x => x.Username == username || x.Email == email.ToUpperInvariant()));
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.2/FE-01.3")]
    public async Task Multiple_owners_of_one_apartment_can_register_independent_accounts()
    {
        using var firstClient = Client();
        using var secondClient = Client();
        var firstEmail = $"multi-owner-a-{Guid.NewGuid():N}@example.invalid";
        var firstSeed = await database.SeedRegistrationResidentAsync(firstEmail, currentOwnership: true);
        var secondEmail = $"multi-owner-b-{Guid.NewGuid():N}@example.invalid";
        var secondSeed = await database.SeedRegistrationResidentAsync(secondEmail, currentOwnership: true, apartmentId: firstSeed.ApartmentId);

        var first = await RegisterActivateAndLoginAsync(firstClient, firstEmail);
        var second = await RegisterActivateAndLoginAsync(secondClient, secondEmail);

        Assert.NotEqual(first.Session.User.Id, second.Session.User.Id);
        using var scope = database.Factory.Services.CreateScope();
        var linkedResidents = await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents.AsNoTracking()
            .Where(x => x.Id == firstSeed.ResidentId || x.Id == secondSeed.ResidentId)
            .Select(x => new { x.Id, x.UserId })
            .ToArrayAsync();
        Assert.Equal(2, linkedResidents.Length);
        Assert.All(linkedResidents, row => Assert.NotNull(row.UserId));
        Assert.Equal(2, linkedResidents.Select(row => row.UserId).Distinct().Count());
    }

    [Fact, Trait("UseCase", "FE-01.4/FE-01.5")]
    public async Task Recovery_proof_is_single_use_and_password_changes_revoke_sessions()
    {
        using var client = Client();
        using var secondDevice = Client();
        using var other = Client();
        var account = await ActivatedAccount(client);
        var otherAccount = await ActivatedAccount(other);
        var current = await SignIn(client, account.Username);
        var independent = await SignIn(secondDevice, account.Username);
        var unrelated = await SignIn(other, otherAccount.Username);
        using var scope = database.Factory.Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var before = await ReadAccountSecurity(auth, current.User.Id);
        var otherBefore = await ReadAccountSecurity(auth, unrelated.User.Id);
        var challenge = await RecoveryChallenge(client, account.Email);
        var otherChallenge = await RecoveryChallenge(other, otherAccount.Email);
        var otp = database.Factory.Mail.Codes[account.Email];
        var wrong = otp == "111111" ? "222222" : "111111";
        using var wrongOtp = await Post(client, "password/verify", new VerifyChallengeRequest(challenge.ChallengeId, wrong));
        Assert.Equal(HttpStatusCode.BadRequest, wrongOtp.StatusCode);
        var failed = await auth.PasswordResetTokens.AsNoTracking().SingleAsync(row => row.Id == challenge.ChallengeId);
        Assert.Equal(1, failed.AttemptCount);
        Assert.Null(failed.VerifiedAt);
        Assert.True(failed.ProofHash is null);
        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromMinutes(6);
            using var expired = await Post(other, "password/verify",
                new VerifyChallengeRequest(otherChallenge.ChallengeId, database.Factory.Mail.Codes[otherAccount.Email]));
            Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
            var expiredRow = await auth.PasswordResetTokens.AsNoTracking().SingleAsync(row => row.Id == otherChallenge.ChallengeId);
            Assert.Equal(0, expiredRow.AttemptCount);
            Assert.True(expiredRow.ProofHash is null);
        }
        finally { database.Factory.Clock.Offset = TimeSpan.Zero; }
        var proof = await VerifyRecovery(client, challenge.ChallengeId, otp);
        await VerifyRecovery(other, otherChallenge.ChallengeId, database.Factory.Mail.Codes[otherAccount.Email]);
        using var replayOtp = await Post(client, "password/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp));
        Assert.Equal(HttpStatusCode.BadRequest, replayOtp.StatusCode);
        var verified = await auth.PasswordResetTokens.AsNoTracking().SingleAsync(row => row.Id == challenge.ChallengeId);
        Assert.Equal(current.User.Id, verified.UserId);
        Assert.Equal(1, verified.AttemptCount);
        Assert.NotNull(verified.VerifiedAt);
        Assert.True(verified.ProofHash is not null);
        const string newPassword = "New secure passphrase 456!";
        var resetRequest = new ResetPasswordRequest(proof.ChallengeId, proof.Proof, newPassword);
        foreach (var invalid in new[] { resetRequest with { Proof = "tampered-" + proof.Proof }, resetRequest with { ChallengeId = otherChallenge.ChallengeId } })
        {
            using var denied = await Post(client, "password/reset", invalid, true);
            Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        }
        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromMinutes(6);
            using var expiredProof = await Post(client, "password/reset", resetRequest, true);
            Assert.Equal(HttpStatusCode.BadRequest, expiredProof.StatusCode);
        }
        finally { database.Factory.Clock.Offset = TimeSpan.Zero; }
        AssertSameSecurity(before, await ReadAccountSecurity(auth, current.User.Id));
        AssertSameSecurity(otherBefore, await ReadAccountSecurity(auth, unrelated.User.Id));
        Assert.False(await auth.PasswordResetTokens.AnyAsync(row =>
            (row.Id == challenge.ChallengeId || row.Id == otherChallenge.ChallengeId) && row.UsedAt != null));
        using var concurrent = Client();
        var outcomes = await Task.WhenAll(Post(client, "password/reset", resetRequest, true), Post(concurrent, "password/reset", resetRequest, true));
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.BadRequest);
        foreach (var response in outcomes) response.Dispose();
        var after = await ReadAccountSecurity(auth, current.User.Id);
        Assert.True(before.PasswordHash != after.PasswordHash);
        Assert.Equal(AccountStatus.ACTIVE, after.Status);
        Assert.Equal(before.Refresh.Length, after.Refresh.Length);
        Assert.All(after.Refresh, row => Assert.Equal("password_reset", row.RevokedReason));
        var consumed = await auth.PasswordResetTokens.AsNoTracking().SingleAsync(row => row.Id == challenge.ChallengeId);
        Assert.NotNull(consumed.UsedAt);
        using var replayProof = await Post(client, "password/reset", resetRequest, true);
        Assert.Equal(HttpStatusCode.BadRequest, replayProof.StatusCode);
        AssertSameSecurity(after, await ReadAccountSecurity(auth, current.User.Id));
        AssertSameSecurity(otherBefore, await ReadAccountSecurity(auth, unrelated.User.Id));
        Assert.Equal(consumed.UsedAt, await auth.PasswordResetTokens.Where(row => row.Id == consumed.Id).Select(row => row.UsedAt).SingleAsync());
        foreach (var priorSession in new[] { current, independent })
            Assert.Equal(HttpStatusCode.Unauthorized, await BearerStatus(priorSession.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await BearerStatus(unrelated.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "refresh", new { }, true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(secondDevice, "refresh", new { }, true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", new LoginRequest(account.Username, Password), true)).StatusCode);
        var loggedIn = await Post(client, "login", new LoginRequest(account.Username, newPassword), true);
        var session = (await loggedIn.Content.ReadFromJsonAsync<SessionResponse>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, "password/change", new ChangePasswordRequest(newPassword, Password), true)).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "refresh", new { }, true)).StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Tenant_head_cannot_activate_if_apartment_gains_an_owner_after_registration()
    {
        using var client = Client();
        var username = "tenant_" + Guid.NewGuid().ToString("N")[..12];
        var email = username + "@example.invalid";
        var head = await database.SeedRegistrationResidentAsync(email, activeResidency: true);
        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Chủ hộ thuê", email));
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);

        await database.SeedRegistrationResidentAsync($"new-owner-{Guid.NewGuid():N}@example.invalid", currentOwnership: true, apartmentId: head.ApartmentId);
        using var verification = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, database.Factory.Mail.Codes[email]));
        await AssertConflictAsync(verification, "eligibility_changed", "Thông tin cư dân không khớp hoặc chưa đủ điều kiện đăng ký tài khoản.");
        using var scope = database.Factory.Services.CreateScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents.AsNoTracking().SingleAsync(x => x.Id == head.ResidentId)).UserId);
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Missing_eligibility_cannot_activate_and_wrong_OTP_attempts_are_persisted()
    {
        using var client = Client();
        var username = "pending_" + Guid.NewGuid().ToString("N")[..12]; var email = username + "@example.invalid";
        var pending = await Post(client, "register", new RegisterRequest(username, "Chờ xác minh", email, Password, "0363602027", "CCCD", "064204010555"));
        Assert.Equal(Guid.Empty, (await pending.Content.ReadFromJsonAsync<ChallengeResponse>())!.ChallengeId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", new LoginRequest(username, Password), true)).StatusCode);
        using (var scope = database.Factory.Services.CreateScope())
            Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts.AnyAsync(x => x.Username == username));
        await database.SeedResidentAsync(email);
        var registered = await Post(client, "register", await RegistrationRequestAsync(username, "Đã đủ điều kiện", email));
        var challenge = (await registered.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        var correct = database.Factory.Mail.Codes[email]; var wrong = correct == "000000" ? "111111" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, wrong))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, correct))).StatusCode);
        using var failedScope = database.Factory.Services.CreateScope();
        Assert.False(await failedScope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
            .AnyAsync(x => x.Username == username || x.Email == email.ToUpperInvariant()));
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Failed_email_delivery_releases_registration_email_for_retry()
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var username = "mail_retry_" + token;
        var email = $"mail-retry-{token}@example.invalid";
        await database.SeedResidentAsync(email);
        var request = await RegistrationRequestAsync(username, "Thử lại gửi mail", email);
        database.Factory.Mail.FailNext = true;
        using var failed = await Post(client, "register", request);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromSeconds(61);
            using var retry = await Post(client, "register", request);
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            var next = (await retry.Content.ReadFromJsonAsync<ChallengeResponse>())!;
            Assert.NotEqual(Guid.Empty, next.ChallengeId);
            using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(next.ChallengeId, database.Factory.Mail.Codes[email]));
            Assert.Equal(HttpStatusCode.NoContent, activation.StatusCode);
        }
        finally { database.Factory.Mail.FailNext = false; database.Factory.Clock.Offset = TimeSpan.Zero; }
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Failed_eligibility_verification_releases_registration_email_for_corrected_retry()
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var username = "elig_retry_" + token;
        var email = $"elig-retry-{token}@example.invalid";
        var seed = await database.SeedResidentAsync(email);
        using var registration = await Post(client, "register", await RegistrationRequestAsync(username, "Thử lại hồ sơ", email));
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        await database.ChangeRegistrationMatchFieldAsync(seed, "phone");
        using var failed = await Post(client, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, database.Factory.Mail.Codes[email]));
        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromSeconds(61);
            using var retry = await Post(client, "register", await RegistrationRequestAsync(username, "Thử lại hồ sơ", email));
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            var next = (await retry.Content.ReadFromJsonAsync<ChallengeResponse>())!;
            using var activation = await Post(client, "registration/verify", new VerifyChallengeRequest(next.ChallengeId, database.Factory.Mail.Codes[email]));
            Assert.Equal(HttpStatusCode.NoContent, activation.StatusCode);
        }
        finally { database.Factory.Clock.Offset = TimeSpan.Zero; }
    }

    [Fact, Trait("UseCase", "FE-01.1/FE-01.3")]
    public async Task Cancelled_registration_can_retry_without_orphan_email_conflict()
    {
        using var client = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var username = "retry_" + token;
        var email = $"retry-{token}@example.invalid";
        await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        using var firstResponse = await Post(client, "register", await RegistrationRequestAsync(username, "Thử lại", email));
        var first = (await firstResponse.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        var correct = database.Factory.Mail.Codes[email];
        var wrong = correct == "000000" ? "111111" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.BadRequest,
                (await Post(client, "registration/verify", new VerifyChallengeRequest(first.ChallengeId, wrong))).StatusCode);

        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromSeconds(61);
            using var retry = await Post(client, "register", await RegistrationRequestAsync(username, "Thử lại", email));
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            Assert.NotEqual(Guid.Empty, (await retry.Content.ReadFromJsonAsync<ChallengeResponse>())!.ChallengeId);
            using var scope = database.Factory.Services.CreateScope();
            Assert.False(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
                .AnyAsync(x => x.Username == username || x.Email == email.ToUpperInvariant()));
        }
        finally { database.Factory.Clock.Offset = TimeSpan.Zero; }
    }

    [Fact, Trait("UseCase", "FE-01.3")]
    public async Task Concurrent_registration_finalization_creates_at_most_one_account()
    {
        using var registerClient = Client();
        using var firstClient = Client();
        using var secondClient = Client();
        var token = Guid.NewGuid().ToString("N")[..10];
        var username = "finalize_" + token;
        var email = $"finalize-{token}@example.invalid";
        var seed = await database.SeedRegistrationResidentAsync(email, currentOwnership: true);
        using var registration = await Post(registerClient, "register", await RegistrationRequestAsync(username, "Finalize once", email));
        var challenge = (await registration.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        var otp = database.Factory.Mail.Codes[email];

        var responses = await Task.WhenAll(
            Post(firstClient, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp)),
            Post(secondClient, "registration/verify", new VerifyChallengeRequest(challenge.ChallengeId, otp)));

        Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.NoContent));
        Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.BadRequest));
        foreach (var response in responses) response.Dispose();
        using var scope = database.Factory.Services.CreateScope();
        var user = Assert.Single(await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().UserAccounts
            .Where(x => x.Username == username || x.Email == email.ToUpperInvariant()).ToArrayAsync());
        Assert.Equal(user.Id, await scope.ServiceProvider.GetRequiredService<ResidentsDbContext>().Residents
            .Where(x => x.Id == seed.ResidentId).Select(x => x.UserId).SingleAsync());
    }

    [Fact, Trait("UseCase", "FE-01.2/FE-01.4/FE-01.7")]
    public async Task Cookie_operations_require_csrf_and_unknown_recovery_is_neutral()
    {
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "refresh", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "logout", new { })).StatusCode);
        var response = await Post(client, "password/forgot", new ForgotPasswordRequest("absent@example.invalid"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var challenge = (await response.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        Assert.NotEqual(Guid.Empty, challenge.ChallengeId);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "password/verify", new VerifyChallengeRequest(challenge.ChallengeId, "123456"))).StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.2/FE-01.7")]
    public async Task Rotation_rejects_replay_and_logout_preserves_other_devices()
    {
        using var client = Client(); var account = await ActivatedAccount(client);
        using var login = await Post(client, "login", new LoginRequest(account.Username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        var oldCookie = login.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Secure-PropFlow.Refresh=")).Split(';')[0];
        using var device = Client();
        Assert.Equal(HttpStatusCode.OK, (await Post(device, "login", new LoginRequest(account.Username, Password), true)).StatusCode);
        await using var scope = database.Factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        async Task<(Guid Id, Guid? SessionId, Guid? Successor, DateTimeOffset? RevokedAt)[]> TokenState()
        {
            var rows = await store.RefreshTokens.AsNoTracking().Where(row => row.UserId == session.User.Id)
                .OrderBy(row => row.Id).Select(row => new { row.Id, row.SessionId, row.ReplacedByTokenId, row.RevokedAt }).ToArrayAsync();
            return rows.Select(row => (row.Id, row.SessionId, row.ReplacedByTokenId, row.RevokedAt)).ToArray();
        }
        var initial = await TokenState();
        using var deniedRefresh = await Post(client, "refresh", new { });
        Assert.Equal(HttpStatusCode.BadRequest, deniedRefresh.StatusCode);
        Assert.Equal(initial, await TokenState());
        using var allowedRefresh = await Post(client, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.OK, allowedRefresh.StatusCode);
        var rotated = await TokenState();
        var successorId = Assert.Single(rotated, row => row.Successor.HasValue).Successor;
        var successor = Assert.Single(rotated, row => row.Id == successorId);
        Assert.Null(successor.RevokedAt);
        Assert.Equal(initial.Length + 1, rotated.Length);
        using var replay = database.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), HandleCookies = false });
        var csrf = await replay.GetAsync("api/v1/auth/csrf");
        var token = (await csrf.Content.ReadFromJsonAsync<CsrfResponse>())!.Token;
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/refresh");
        request.Headers.Add("Cookie", oldCookie + "; " + csrf.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Secure-PropFlow.Csrf=")).Split(';')[0]);
        request.Headers.Add("X-CSRF-TOKEN", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.SendAsync(request)).StatusCode);
        Assert.Equal(rotated, await TokenState());
        using var deniedLogout = await Post(client, "logout", new { });
        Assert.Equal(HttpStatusCode.BadRequest, deniedLogout.StatusCode);
        Assert.Equal(rotated, await TokenState());
        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, "logout", new { }, true)).StatusCode);
        var loggedOut = await TokenState();
        Assert.All(loggedOut.Where(row => row.SessionId == successor.SessionId), row => Assert.NotNull(row.RevokedAt));
        Assert.Equal(rotated.Where(row => row.SessionId != successor.SessionId),
            loggedOut.Where(row => row.SessionId != successor.SessionId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "refresh", new { }, true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(device, "refresh", new { }, true)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_refresh_and_logout_cannot_leave_an_active_successor_for_the_logged_out_session()
    {
        using var browser = Client();
        var account = await ActivatedAccount(browser);
        using var login = await Post(browser, "login", new LoginRequest(account.Username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var initial = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        var refreshCookie = login.Headers.GetValues("Set-Cookie").Single(value =>
            value.StartsWith("__Secure-PropFlow.Refresh=", StringComparison.Ordinal)).Split(';')[0];

        using var second = Client();
        using var unrelatedLogin = await Post(second, "login", new LoginRequest(account.Username, Password), true);
        Assert.Equal(HttpStatusCode.OK, unrelatedLogin.StatusCode);
        using var parallel = database.Factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new("https://localhost"), HandleCookies = false });
        using var csrf = await parallel.GetAsync("api/v1/auth/csrf");
        var protection = (await csrf.Content.ReadFromJsonAsync<CsrfResponse>())!;
        var csrfCookie = csrf.Headers.GetValues("Set-Cookie").Single(value =>
            value.StartsWith("__Secure-PropFlow.Csrf=", StringComparison.Ordinal)).Split(';')[0];
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 0;

        async Task<HttpResponseMessage> UseSameCookie(string action)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/" + action);
            request.Headers.Add("Cookie", refreshCookie + "; " + csrfCookie);
            request.Headers.Add("X-CSRF-TOKEN", protection.Token);
            if (Interlocked.Increment(ref waiting) == 3) ready.SetResult();
            await start.Task;
            return await parallel.SendAsync(request);
        }

        var firstRefresh = UseSameCookie("refresh");
        var secondRefresh = UseSameCookie("refresh");
        var logout = UseSameCookie("logout");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        start.SetResult();
        using var loggedOut = await logout;
        using var refreshA = await firstRefresh;
        using var refreshB = await secondRefresh;
        Assert.Equal(HttpStatusCode.NoContent, loggedOut.StatusCode);
        var results = new[] { refreshA, refreshB };
        Assert.All(results, result => Assert.Contains(result.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized }));
        Assert.InRange(results.Count(result => result.StatusCode == HttpStatusCode.OK), 0, 1);

        async Task RejectBearer(string bearer)
        {
            using var profile = new HttpRequestMessage(HttpMethod.Get, "api/v1/auth/me");
            profile.Headers.Authorization = new("Bearer", bearer);
            using var response = await parallel.SendAsync(profile);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        await RejectBearer(initial.AccessToken);
        foreach (var rotated in results.Where(result => result.StatusCode == HttpStatusCode.OK))
            await RejectBearer((await rotated.Content.ReadFromJsonAsync<SessionResponse>())!.AccessToken);
        using var otherRefresh = await Post(second, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.OK, otherRefresh.StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.3")]
    public async Task Resend_is_throttled_cancels_old_challenge_and_expiry_is_enforced()
    {
        using var client = Client();
        var username = "expiry_" + Guid.NewGuid().ToString("N")[..12]; var email = username + "@example.invalid";
        await database.SeedResidentAsync(email);
        var registered = await Post(client, "register", await RegistrationRequestAsync(username, "Kiểm thử hết hạn", email));
        var first = (await registered.Content.ReadFromJsonAsync<ChallengeResponse>())!;
        var firstCode = database.Factory.Mail.Codes[email];
        using var scope = database.Factory.Services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        var deliveries = database.Factory.Mail.RegistrationDeliveries;
        using var wrong = await Post(client, "registration/resend", new ResumeRegistrationRequest(username, "incorrect password"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "registration/resend", new ResumeRegistrationRequest(username, Password))).StatusCode);
        Assert.Equal(deliveries, database.Factory.Mail.RegistrationDeliveries);
        Assert.Equal(1, await auth.ResidentVerifications.CountAsync(row => row.RegistrationUsername == username));
        Assert.Equal("PENDING", (await auth.ResidentVerifications.AsNoTracking().SingleAsync(row => row.Id == first.ChallengeId)).Status.ToString());
        try
        {
            database.Factory.Clock.Offset = TimeSpan.FromSeconds(61);
            var resent = await Post(client, "registration/resend", new ResumeRegistrationRequest(username, Password));
            Assert.Equal(HttpStatusCode.OK, resent.StatusCode);
            var second = (await resent.Content.ReadFromJsonAsync<ChallengeResponse>())!;
            Assert.NotEqual(first.ChallengeId, second.ChallengeId);
            var generations = await auth.ResidentVerifications.AsNoTracking().Where(row => row.RegistrationUsername == username).ToArrayAsync();
            Assert.Equal(2, generations.Length);
            Assert.Equal("CANCELLED", generations.Single(row => row.Id == first.ChallengeId).Status.ToString());
            Assert.Equal("PENDING", generations.Single(row => row.Id == second.ChallengeId).Status.ToString());
            Assert.Equal(deliveries + 1, database.Factory.Mail.RegistrationDeliveries);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "registration/verify", new VerifyChallengeRequest(first.ChallengeId, firstCode))).StatusCode);
            database.Factory.Clock.Offset = TimeSpan.FromMinutes(7);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "registration/verify", new VerifyChallengeRequest(second.ChallengeId, database.Factory.Mail.Codes[email]))).StatusCode);
            Assert.False(await auth.UserAccounts.AnyAsync(x => x.Username == username || x.Email == email.ToUpperInvariant()));
            Assert.Equal("EXPIRED", (await auth.ResidentVerifications.AsNoTracking().SingleAsync(row => row.Id == second.ChallengeId)).Status.ToString());
        }
        finally { database.Factory.Clock.Offset = TimeSpan.Zero; }
    }

    [Fact, Trait("UseCase", "FE-01.2/FE-01.6")]
    public async Task Lockout_is_enforced_and_profile_payload_cannot_escalate_role()
    {
        using var client = Client(); var account = await ActivatedAccount(client);
        var login = await Post(client, "login", new LoginRequest(account.Username, Password), true);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.AccessToken);
        var update = await client.PutAsJsonAsync("api/v1/auth/me", new { displayName = "Tên hợp lệ", role = "ADMIN", status = "ACTIVE", email = "other@example.invalid", residentId = Guid.NewGuid(), apartmentUnitId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var profile = (await update.Content.ReadFromJsonAsync<AccountResponse>())!;
        Assert.Equal("RESIDENT", profile.Role); Assert.Equal(account.Email.ToUpperInvariant(), profile.Email);
        client.DefaultRequestHeaders.Authorization = null;
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", new LoginRequest(account.Username, "incorrect password"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", new LoginRequest(account.Username, Password), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "refresh", new { }, true)).StatusCode);
    }

    [Theory, Trait("UseCase", "FE-01.5/FE-01.6/FE-01.7")]
    [InlineData("ADMIN")]
    [InlineData("MANAGER")]
    [InlineData("ACCOUNTANT")]
    [InlineData("STAFF")]
    public async Task Internal_account_can_update_own_profile_and_manage_password_and_session(string role)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var now = database.Factory.Clock.GetUtcNow();
        var user = new UserAccount($"profile_{suffix}", "pending", "Tên ban đầu", now,
            $"{suffix}@example.invalid", status: AccountStatus.ACTIVE, emailVerified: true);
        using (var scope = database.Factory.Services.CreateScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
            var access = scope.ServiceProvider.GetRequiredService<AdministrationDbContext>();
            var secrets = scope.ServiceProvider.GetRequiredService<IAuthSecrets>();
            user.ChangePasswordHash(secrets.HashPassword(user, Password), null, now);
            auth.UserAccounts.Add(user);
            await auth.SaveChangesAsync();
            var roleId = await access.Roles.Where(item => item.Code == role).Select(item => item.Id).SingleAsync();
            access.UserRoleAssignments.Add(new PropFlow.Modules.Administration.Domain.UserRoleAssignments.UserRoleAssignment(user.Id, roleId, now));
            await access.SaveChangesAsync();
            if (role == "STAFF")
                await scope.ServiceProvider.GetRequiredService<ServiceRequestsDbContext>().Database.MigrateAsync();
        }

        using var client = Client();
        using var login = await Post(client, "login", new LoginRequest(user.Username, Password), true);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.AccessToken);

        const string accountPath = "api/v1/auth/me";
        var before = (await client.GetFromJsonAsync<AccountResponse>(accountPath))!;
        Assert.Equal(user.Id, before.Id);
        Assert.Equal(user.Username, before.Username);
        Assert.Equal(user.Email, before.Email);
        Assert.Equal(role, before.Role);
        Assert.Equal("ACTIVE", before.Status);
        Assert.True(before.EmailVerified);

        if (role == "STAFF")
        {
            var landing = await client.GetFromJsonAsync<StaffServiceRequestListResponse>(
                "api/v1/staff/service-requests?page=1&pageSize=10");
            Assert.NotNull(landing);
            Assert.Empty(landing.Items);
        }

        using var invalid = await client.PutAsJsonAsync(accountPath, new UpdateProfileRequest(" ", new string('1', 21)));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var phoneNumber = $"+84{Random.Shared.NextInt64(1_000_000_000, 10_000_000_000)}";
        using var update = await client.PutAsJsonAsync(accountPath, new
        {
            displayName = "Tên đã cập nhật",
            phoneNumber,
            username = "other",
            email = "other@example.invalid",
            role = "RESIDENT",
            status = "DISABLED"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var after = (await client.GetFromJsonAsync<AccountResponse>(accountPath))!;
        Assert.Equal("Tên đã cập nhật", after.DisplayName);
        Assert.Equal(phoneNumber, after.PhoneNumber);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Username, after.Username);
        Assert.Equal(before.Email, after.Email);
        Assert.Equal(before.Role, after.Role);
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(before.EmailVerified, after.EmailVerified);
        Assert.Equal(before.Permissions.Order(), after.Permissions.Order());

        const string newPassword = "A new passphrase for profile tests 42!";
        using var wrongPassword = await Post(client, "password/change", new ChangePasswordRequest("incorrect password", newPassword), true);
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        using var passwordChange = await Post(client, "password/change", new ChangePasswordRequest(Password, newPassword), true);
        Assert.Equal(HttpStatusCode.NoContent, passwordChange.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        using var revoked = await Post(client, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var relogin = await Post(client, "login", new LoginRequest(user.Username, newPassword), true);
        Assert.Equal(HttpStatusCode.OK, relogin.StatusCode);
        using var logout = await Post(client, "logout", new { }, true);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var afterLogout = await Post(client, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.2/FE-01.6")]
    public async Task Expired_bearer_and_stale_account_access_are_401()
    {
        using var client = Client(); var account = await ActivatedAccount(client);
        var login = await Post(client, "login", new LoginRequest(account.Username, Password), true);
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>())!;
        using (var scope = database.Factory.Services.CreateScope())
        {
            var expired = scope.ServiceProvider.GetRequiredService<IAuthSecrets>().Issue(session.User, DateTimeOffset.UtcNow.AddHours(-1));
            client.DefaultRequestHeaders.Authorization = new("Bearer", expired.AccessToken);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/v1/auth/me")).StatusCode);
        var refreshed = await Post(client, "refresh", new { }, true);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", (await refreshed.Content.ReadFromJsonAsync<SessionResponse>())!.AccessToken);
        using (var scope = database.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AdministrationDbContext>().UserRoleAssignments.Where(x => x.UserId == session.User.Id).ExecuteDeleteAsync();
        // Access tokens are validated against the current account, role and effective
        // permissions. Removing the role assignment makes this bearer token stale,
        // so it is no longer accepted as an authenticated identity.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/v1/auth/me")).StatusCode);
    }

    [Fact, Trait("UseCase", "FE-01.2")]
    public async Task Credentialed_CORS_allows_only_configured_frontend_origin()
    {
        using var client = Client();
        using var accepted = new HttpRequestMessage(HttpMethod.Options, "api/v1/auth/refresh");
        accepted.Headers.Add("Origin", "https://localhost:7201");
        accepted.Headers.Add("Access-Control-Request-Method", "POST");
        accepted.Headers.Add("Access-Control-Request-Headers", "content-type,x-csrf-token");
        using var acceptedResponse = await client.SendAsync(accepted);
        Assert.Equal(HttpStatusCode.NoContent, acceptedResponse.StatusCode);
        Assert.Equal("https://localhost:7201", acceptedResponse.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", acceptedResponse.Headers.GetValues("Access-Control-Allow-Credentials").Single());

        using var rejected = new HttpRequestMessage(HttpMethod.Options, "api/v1/auth/refresh");
        rejected.Headers.Add("Origin", "https://untrusted.example.invalid");
        rejected.Headers.Add("Access-Control-Request-Method", "POST");
        using var rejectedResponse = await client.SendAsync(rejected);
        Assert.False(rejectedResponse.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(rejectedResponse.Headers.Contains("Access-Control-Allow-Credentials"));
    }
}
