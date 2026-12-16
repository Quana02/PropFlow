using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Communication.Application;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Communication.Infrastructure;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.Residents.Contracts;
using PropFlow.Modules.Residents.Domain.ResidentApartments;
using PropFlow.Modules.Residents.Domain.Residents;
using PropFlow.Modules.Residents.Infrastructure;
using PropFlow.Modules.Residents.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

// Actual use cases/store, authorization and EF persistence; external module reads and SMTP are isolated.
public sealed class ApartmentNoticeTests
{
    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    internal sealed class Sources : IApartmentNoticeSource, IResidentApartmentNoticeSource, IAccountNotificationDirectory, ICurrentBuildingTimeZone
    {
        public Guid UnitId = Guid.NewGuid(), OwnerId = Guid.NewGuid(), OwnerAccount = Guid.NewGuid(), Actor = Guid.NewGuid();
        public NotificationAccount Contact;
        public Sources() => Contact = new(OwnerAccount, "Owner", "ACTIVE", "RESIDENT", "notice-test@gmail.com", true, DateTimeOffset.UnixEpoch);
        public Task<ApartmentNoticeReference?> ReadAsync(Guid id, DateOnly date, CancellationToken ct) => Task.FromResult<ApartmentNoticeReference?>(
            id == UnitId ? new(UnitId, "HGT-P01", 28, "ACTIVE", DateTimeOffset.UnixEpoch, [new(Guid.Empty, OwnerId, date.AddYears(-1))]) : null);
        public Task<IReadOnlyList<ApartmentNoticeResident>> ReadAsync(Guid id, IReadOnlyCollection<Guid> owners, DateOnly date, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ApartmentNoticeResident>>([
                new(OwnerId, "RES-01", "Owner", OwnerAccount, "ACTIVE", DateTimeOffset.UnixEpoch, true, true, []),
                new(Guid.Empty, "RES-02", "Household member", null, "ACTIVE", DateTimeOffset.UnixEpoch, false, false, [])]);
        public Task<IReadOnlyDictionary<Guid, NotificationAccount>> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
            => Task.FromResult<IReadOnlyDictionary<Guid, NotificationAccount>>(new Dictionary<Guid, NotificationAccount>
            { [OwnerAccount] = Contact, [Actor] = new(Actor, "Manager", "ACTIVE", "MANAGER", null, false, DateTimeOffset.UnixEpoch) });
        public Task<string> GetAsync(CancellationToken ct) => Task.FromResult("Asia/Ho_Chi_Minh");
    }
    internal sealed class Realtime : IFinanceNotificationRealtime
    {
        public bool Fail;
        public List<Guid> Users = [];
        public Task CreatedAsync(Guid user, FinanceNotificationUpdate notice, CancellationToken ct)
        { Users.Add(user); return Fail ? Task.FromException(new IOException("test disconnect")) : Task.CompletedTask; }
        public Task ReadStateChangedAsync(Guid user, CancellationToken ct) => Task.CompletedTask;
    }
    internal sealed class Transport : IApartmentNoticeEmailTransport
    {
        public List<ApartmentNoticeEmail> Emails = [];
        public ApartmentNoticeEmailOutcome Result = new("ACCEPTED");
        public bool Throw;
        public Task<ApartmentNoticeEmailOutcome> SendAsync(ApartmentNoticeEmail mail, CancellationToken ct)
        { lock (Emails) Emails.Add(mail); return Throw ? Task.FromException<ApartmentNoticeEmailOutcome>(new IOException("uncertain")) : Task.FromResult(Result); }
    }
    internal sealed class Scope : IResidentAccountScope
    {
        public bool Active = true;
        public Guid UserId;
        public Task<bool> IsActiveAccountAsync(Guid id, CancellationToken ct) => Task.FromResult(Active);
        public Task<ResidentAccountScopePage> SearchAsync(string? s, int p, int size, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, ResidentAccountScopeItem>> GetByAccountIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> FindActiveAccountAsync(Guid id, CancellationToken ct) => Task.FromResult<Guid?>(Active ? UserId : null);
        public Task<Guid?> GetAccountLinkAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> LockActiveLinkAsync(Guid r, Guid u, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> ValidateEmailChangeAsync(Guid r, Guid u, string e, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateVerifiedEmailAsync(Guid r, Guid u, string? e, string n, bool check, Guid actor, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Harness : IDisposable
    {
        public readonly Sources Sources = new();
        public readonly Clock Clock = new();
        public readonly Realtime Realtime = new();
        public readonly Transport Transport = new();
        public readonly Scope Scope = new();
        public readonly FinanceMailOptions Options = new() { Enabled = true, Host = "never-used.test", From = "test@example.invalid" };
        public readonly CommunicationDbContext Db = new(new DbContextOptionsBuilder<CommunicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly IDataProtectionProvider Protection = new EphemeralDataProtectionProvider();
        public Harness() => Scope.UserId = Sources.OwnerAccount;
        public ApartmentNoticeStore Store => new(Db, Protection, Realtime, NullLogger<ApartmentNoticeStore>.Instance, Clock);
        public ApartmentNoticeUseCases UseCases => new(Sources, Sources, Sources, Store, Sources, Clock);
        public ApartmentNoticeEmailDispatcher Dispatcher => new(Db, Protection, Sources, Scope, Transport, Microsoft.Extensions.Options.Options.Create(Options), Clock);
        public async Task<(SendApartmentNotice Input, ApartmentNoticeDetail Detail)> Send()
        {
            var context = await UseCases.AudienceAsync(Sources.UnitId, default);
            var input = new SendApartmentNotice(Guid.NewGuid(), "Water inspection", "Please check the meter.", context.Context.Revision);
            return (input, await UseCases.SendAsync(Sources.UnitId, Sources.Actor, input, default));
        }
        public void Dispose() => Db.Dispose();
    }

    [Fact]
    public async Task Send_is_private_idempotent_and_snapshot_does_not_store_plain_email()
    {
        using var h = new Harness();
        h.Realtime.Fail = true; // A disconnected client cannot undo persisted notifications.
        var (input, detail) = await h.Send();
        var repeated = await h.UseCases.SendAsync(h.Sources.UnitId, h.Sources.Actor, input, default);
        Assert.Equal(detail.Id, repeated.Id);
        Assert.Single(await h.Db.ApartmentNotices.ToArrayAsync());
        var delivery = Assert.Single(await h.Db.ApartmentNoticeRecipients.ToArrayAsync());
        var notice = Assert.Single(await h.Db.Notifications.ToArrayAsync());
        Assert.Equal(h.Sources.OwnerAccount, notice.RecipientUserId);
        Assert.Contains("HGT-P01", notice.Title);
        Assert.Equal("APARTMENT_NOTICE", notice.SourceType);
        Assert.Equal([h.Sources.OwnerAccount], h.Realtime.Users);
        Assert.Equal("PENDING", delivery.EmailStatus);
        Assert.DoesNotContain(h.Sources.Contact.Email!, delivery.ProtectedEmail);
        Assert.DoesNotContain(h.Sources.Contact.Email!, (await h.Db.ApartmentNotices.SingleAsync()).SnapshotJson);
        Assert.Equal(2, detail.Context!.People.Count); // Ineligible parties remain in the audit snapshot.
        var bad = await Assert.ThrowsAsync<ApartmentNoticeFailure>(() => h.UseCases.SendAsync(h.Sources.UnitId, h.Sources.Actor, input with { Content = "Changed" }, default));
        Assert.Equal(409, bad.Status);
        h.Sources.Contact = h.Sources.Contact with { DisplayName = "Changed later" };
        var ownView = await h.Store.DetailAsync(detail.Id, h.Sources.OwnerAccount, false, default);
        Assert.NotNull(ownView);
        Assert.Null(ownView.Context);
        Assert.Empty(ownView.Recipients);
        Assert.Null(await h.Store.DetailAsync(detail.Id, Guid.NewGuid(), false, default));
        Assert.Equal("Owner", (await h.Store.DetailAsync(detail.Id, h.Sources.Actor, true, default))!.Context!.People.First(x => x.ReceivesInApp).FullName);
    }

    [Fact]
    public async Task Changed_contact_requires_review_before_any_write()
    {
        using var h = new Harness();
        var context = await h.UseCases.AudienceAsync(h.Sources.UnitId, default);
        h.Sources.Contact = h.Sources.Contact with { Email = "different@gmail.com" };
        var failure = await Assert.ThrowsAsync<ApartmentNoticeFailure>(() => h.UseCases.SendAsync(h.Sources.UnitId, h.Sources.Actor,
            new(Guid.NewGuid(), "Title", "Body", context.Context.Revision), default));
        Assert.Equal("notice_context_changed", failure.Code);
        Assert.Empty(await h.Db.Notifications.ToArrayAsync());
        Assert.Empty(await h.Db.ApartmentNotices.ToArrayAsync());
    }

    [Theory]
    [InlineData("test@example.com", true, "DEMO_ADDRESS")]
    [InlineData("test@sub.example.org", true, "DEMO_ADDRESS")]
    [InlineData("bad-address", true, "INVALID_EMAIL")]
    [InlineData(null, true, "INVALID_EMAIL")]
    [InlineData("notice-test@gmail.com", false, "UNVERIFIED_EMAIL")]
    public async Task Unsafe_email_never_sends_but_inapp_is_saved(string? email, bool verified, string reason)
    {
        using var h = new Harness();
        h.Sources.Contact = h.Sources.Contact with { Email = email, EmailVerified = verified };
        await h.Send();
        Assert.Single(await h.Db.Notifications.ToArrayAsync());
        var row = await h.Db.ApartmentNoticeRecipients.SingleAsync();
        Assert.Equal("BLOCKED", row.EmailStatus);
        Assert.Equal(reason, row.EmailReason);
        Assert.Equal(0, await h.Dispatcher.DispatchAsync(default));
        Assert.Empty(h.Transport.Emails);
    }

    [Fact]
    public async Task Accepted_delivery_runs_once_and_preserves_original_apartment_content()
    {
        using var h = new Harness();
        await h.Send();
        Assert.Equal(1, await h.Dispatcher.DispatchAsync(default));
        Assert.Equal(0, await h.Dispatcher.DispatchAsync(default));
        var email = Assert.Single(h.Transport.Emails);
        Assert.Equal("HGT-P01", email.UnitNumber);
        Assert.Equal(28, email.FloorNumber);
        Assert.Equal("Water inspection", email.Title);
        var row = await h.Db.ApartmentNoticeRecipients.SingleAsync();
        Assert.Equal("ACCEPTED", row.EmailStatus);
        Assert.Equal(h.Clock.Now, row.AcceptedAt);
        await Assert.ThrowsAsync<ApartmentNoticeFailure>(() => h.Store.RetryAsync(row.NoticeId, row.Id, default));
    }

    [Theory]
    [InlineData("email", "EMAIL_CHANGED")]
    [InlineData("account", "ACCOUNT_UNAVAILABLE")]
    [InlineData("link", "ACCOUNT_UNAVAILABLE")]
    public async Task Live_contact_revalidation_blocks_stale_or_disabled_recipient(string change, string reason)
    {
        using var h = new Harness();
        await h.Send();
        if (change == "email") h.Sources.Contact = h.Sources.Contact with { Email = "new-address@gmail.com" };
        if (change == "account") h.Sources.Contact = h.Sources.Contact with { Status = "LOCKED" };
        if (change == "link") h.Scope.Active = false;
        await h.Dispatcher.DispatchAsync(default);
        Assert.Empty(h.Transport.Emails);
        Assert.Equal(reason, (await h.Db.ApartmentNoticeRecipients.SingleAsync()).EmailReason);
    }

    [Fact]
    public async Task Temporary_failure_retries_with_backoff_without_recreating_inapp()
    {
        using var h = new Harness();
        await h.Send();
        h.Transport.Result = new("RETRY", "SMTP_TEMPORARY_FAILURE");
        await h.Dispatcher.DispatchAsync(default);
        var row = await h.Db.ApartmentNoticeRecipients.SingleAsync();
        Assert.Equal("RETRY", row.EmailStatus);
        Assert.True(row.NextAttemptAt > h.Clock.Now);
        Assert.Equal(0, await h.Dispatcher.DispatchAsync(default));
        h.Clock.Now = row.NextAttemptAt!.Value;
        h.Transport.Result = new("ACCEPTED");
        Assert.Equal(1, await h.Dispatcher.DispatchAsync(default));
        Assert.Equal(2, row.Attempts);
        Assert.Single(await h.Db.Notifications.ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uncertain_send_or_expired_lease_is_never_automatically_sent_again(bool expired)
    {
        using var h = new Harness();
        await h.Send();
        var row = await h.Db.ApartmentNoticeRecipients.SingleAsync();
        if (expired) { row.EmailStatus = "SENDING"; row.LeaseUntil = h.Clock.Now.AddMinutes(-1); await h.Db.SaveChangesAsync(); }
        else h.Transport.Throw = true;
        await h.Dispatcher.DispatchAsync(default);
        Assert.Equal("UNKNOWN", row.EmailStatus);
        Assert.Equal(0, await h.Dispatcher.DispatchAsync(default));
        Assert.Equal(expired ? 0 : 1, h.Transport.Emails.Count);
        await Assert.ThrowsAsync<ApartmentNoticeFailure>(() => h.Store.RetryAsync(row.NoticeId, row.Id, default));
    }

    [Fact]
    public async Task Disabled_smtp_leaves_durable_job_pending()
    {
        using var h = new Harness();
        await h.Send(); h.Options.Enabled = false;
        Assert.Equal(0, await h.Dispatcher.DispatchAsync(default));
        Assert.Equal("PENDING", (await h.Db.ApartmentNoticeRecipients.SingleAsync()).EmailStatus);
        Assert.Empty(h.Transport.Emails);
    }

    [Fact]
    public async Task Actual_residents_source_obeys_account_owner_or_unowned_tenant_head_rule_and_dates()
    {
        await using var db = new ResidentsDbContext(new DbContextOptionsBuilder<ResidentsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTimeOffset.UtcNow; var today = DateOnly.FromDateTime(now.UtcDateTime); var unit = Guid.NewGuid();
        var owner = new Resident("R1", "Owner", now); var tenant = new Resident("R2", "Tenant head", now);
        var member = new Resident("R3", "Member", now); var future = new Resident("R4", "Future", now);
        var ended = new Resident("R5", "Ended", now);
        var head = new ResidentApartment(tenant.Id, unit, HouseholdRole.HOUSEHOLD_HEAD, ResidencyType.TENANT, today.AddMonths(-1), now);
        db.Residents.AddRange(owner, tenant, member, future, ended);
        db.ResidentApartments.AddRange(head,
            new(member.Id, unit, HouseholdRole.HOUSEHOLD_MEMBER, ResidencyType.TENANT, today, now, head.Id, HouseholdRelationship.CHILD),
            new(future.Id, unit, HouseholdRole.HOUSEHOLD_HEAD, ResidencyType.TENANT, today.AddDays(1), now),
            new(ended.Id, unit, HouseholdRole.HOUSEHOLD_HEAD, ResidencyType.TENANT, today.AddMonths(-2), now, endDate: today.AddDays(-1)));
        await db.SaveChangesAsync(); var source = new ResidentApartmentNoticeSource(db);
        var owned = await source.ReadAsync(unit, [owner.Id], today, default);
        Assert.Equal(owner.Id, Assert.Single(owned.Where(x => x.IsEligible)).Id);
        Assert.Equal(3, owned.Count);
        Assert.Contains(owned, x => x.Id == member.Id && !x.IsEligible);
        var unowned = await source.ReadAsync(unit, [], today, default);
        Assert.Equal(tenant.Id, Assert.Single(unowned.Where(x => x.IsEligible)).Id);
        head.EndResidency(today, null, now); await db.SaveChangesAsync();
        Assert.Empty((await source.ReadAsync(unit, [], today, default)).Where(x => x.IsEligible));
    }

    private sealed class Factory : WebApplicationFactory<Program>
    {
        public readonly Sources Source = new();
        private readonly string database = Guid.NewGuid().ToString();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing"); builder.ConfigureLogging(x => x.ClearProviders());
            builder.ConfigureAppConfiguration((_, config) =>
            {
                using var rsa = RSA.Create(2048);
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:PropFlowDatabase"] = "Host=localhost;Database=unused;Username=unused;Password=unused",
                    ["Authentication:Issuer"] = "notice-tests", ["Authentication:Audience"] = "notice-tests",
                    ["Authentication:PrivateKeyPem"] = rsa.ExportRSAPrivateKeyPem(),
                    ["Authentication:OtpHashKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                    ["Authentication:Mail:Host"] = "invalid.test", ["Authentication:Mail:From"] = "test@example.invalid"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>(); // Never start real email or other workers.
                services.RemoveAll<ISystemAuditWriter>(); services.AddSingleton<ISystemAuditWriter, Audit>();
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddAuthentication(o => o.DefaultScheme = "NoticeTest").AddScheme<AuthenticationSchemeOptions, Authentication>("NoticeTest", _ => { });
                services.RemoveAll<CommunicationDbContext>();
                services.AddScoped(_ => new CommunicationDbContext(new DbContextOptionsBuilder<CommunicationDbContext>().UseInMemoryDatabase(database).Options));
                services.RemoveAll<IApartmentNoticeSource>(); services.AddSingleton<IApartmentNoticeSource>(Source);
                services.RemoveAll<IResidentApartmentNoticeSource>(); services.AddSingleton<IResidentApartmentNoticeSource>(Source);
                services.RemoveAll<IAccountNotificationDirectory>(); services.AddSingleton<IAccountNotificationDirectory>(Source);
                services.RemoveAll<ICurrentBuildingTimeZone>(); services.AddSingleton<ICurrentBuildingTimeZone>(Source);
                services.RemoveAll<IFinanceNotificationRealtime>(); services.AddSingleton<IFinanceNotificationRealtime, Realtime>();
            });
        }
        public HttpClient Client(string? role, bool permission = true)
        {
            var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost") });
            if (role is not null) { client.DefaultRequestHeaders.Add("X-Role", role); client.DefaultRequestHeaders.Add("X-Actor", Source.Actor.ToString()); }
            if (permission) client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
            return client;
        }
    }
    private sealed class Audit : ISystemAuditWriter
    {
        public Task AppendAsync(SystemAuditEvent entry, CancellationToken ct) => Task.CompletedTask;
        public Task AppendInTransactionAsync(SystemAuditEvent entry, System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction? transaction, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("X-Role")) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new(ClaimTypes.Role, Request.Headers["X-Role"].ToString()), new("sub", Request.Headers["X-Actor"].ToString()) };
            if (Request.Headers.TryGetValue("X-Permission", out var p)) claims.Add(new("permission", p.ToString()));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name)));
        }
    }
    [Theory]
    [InlineData(null, true, 401)]
    [InlineData("RESIDENT", true, 403)]
    [InlineData("STAFF", true, 403)]
    [InlineData("ACCOUNTANT", true, 403)]
    [InlineData("ADMIN", true, 403)]
    [InlineData("MANAGER", false, 403)]
    [InlineData("MANAGER", true, 200)]
    public async Task All_manager_operations_enforce_role_and_permission(string? role, bool permission, int status)
    {
        using var factory = new Factory(); using var client = factory.Client(role, permission);
        var root = $"/api/v1/apartment-notices/apartments/{factory.Source.UnitId}";
        Assert.Equal(status, (int)(await client.GetAsync(root + "/context")).StatusCode);
        Assert.Equal(status, (int)(await client.GetAsync(root + "/history")).StatusCode);
        if (status != 200)
        {
            Assert.Equal(status, (int)(await client.PostAsJsonAsync(root, new SendApartmentNotice(Guid.NewGuid(), "Title", "Body", new('A', 64)))).StatusCode);
            Assert.Equal(status, (int)(await client.PostAsync($"/api/v1/apartment-notices/{Guid.NewGuid()}/recipients/{Guid.NewGuid()}/retry", null)).StatusCode);
        }
        else
        {
            var preview = await client.GetFromJsonAsync<ApartmentNoticeContext>(root + "/context");
            var response = await client.PostAsJsonAsync(root, new SendApartmentNotice(Guid.NewGuid(), "Title", "Body", preview!.Revision));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var detail = await response.Content.ReadFromJsonAsync<ApartmentNoticeDetail>();
            using var stranger = factory.Client("RESIDENT");
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/apartment-notices/{detail!.Id}")).StatusCode);
        }
    }
}
