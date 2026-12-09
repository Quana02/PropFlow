using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Communication.Infrastructure;
using PropFlow.Modules.Communication.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

// Requires the repository's explicitly configured loopback-only test database.
// Never falls back to a hosted/application connection and never contacts SMTP.
public sealed class ApartmentNoticePostgresTests
{
    [Fact, Trait("Category", "PostgreSQL"), Trait("Feature", "FE-13-ApartmentNotices")]
    public async Task Migrations_concurrent_publish_and_two_dispatchers_preserve_one_delivery_per_recipient()
    {
        var template = TestDatabaseConfiguration.GetConnectionString();
        var config = new NpgsqlConnectionStringBuilder(template) { Database = "postgres" };
        var database = "propflow_apartment_notice_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(config.ConnectionString);
        await admin.OpenAsync();
        await TestDatabaseSafety.CreateAsync(admin, database);
        try
        {
            config.Database = database;
            await TestDatabaseSafety.VerifyFixtureAsync(config.ConnectionString, database, TestDatabaseSafety.ProcessOwner, template);
            CommunicationDbContext NewDb() => new(new DbContextOptionsBuilder<CommunicationDbContext>()
                .UseNpgsql(config.ConnectionString, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "communication")).Options);
            await using var db = NewDb();
            await db.Database.MigrateAsync();
            Assert.Contains("20261209044516_AddApartmentNotices", await db.Database.GetAppliedMigrationsAsync());
            var source = new ApartmentNoticeTests.Sources();
            var clock = new ApartmentNoticeTests.Clock();
            var protection = new EphemeralDataProtectionProvider();
            var realtime = new ApartmentNoticeTests.Realtime();
            ApartmentNoticeUseCases UseCases(CommunicationDbContext context) => new(source, source, source,
                new ApartmentNoticeStore(context, protection, realtime, NullLogger<ApartmentNoticeStore>.Instance, clock), source, clock);
            var preview = await UseCases(db).AudienceAsync(source.UnitId, default);
            var input = new SendApartmentNotice(Guid.NewGuid(), "Fixture notice", "Synthetic test only", preview.Context.Revision);
            async Task<ApartmentNoticeDetail> Send(SendApartmentNotice request)
            {
                await using var context = NewDb();
                return await UseCases(context).SendAsync(source.UnitId, source.Actor, request, default);
            }
            var published = await Task.WhenAll(Send(input), Send(input));
            Assert.Equal(published[0].Id, published[1].Id);
            Assert.Equal(1, await db.ApartmentNotices.CountAsync());
            Assert.Equal(1, await db.Notifications.CountAsync());
            await Send(input with { RequestId = Guid.NewGuid(), Title = "Second fixture" });
            var transport = new ApartmentNoticeTests.Transport();
            var residents = new ApartmentNoticeTests.Scope { UserId = source.OwnerAccount };
            var options = Options.Create(new FinanceMailOptions { Enabled = true, Host = "unused.test", From = "fixture@example.invalid" });
            async Task<int> Dispatch()
            {
                await using var context = NewDb();
                return await new ApartmentNoticeEmailDispatcher(context, protection, source, residents, transport, options, clock).DispatchAsync(default);
            }
            var counts = await Task.WhenAll(Dispatch(), Dispatch());
            Assert.Equal(2, counts.Sum());
            Assert.Equal(2, transport.Emails.Count);
            Assert.Equal(2, transport.Emails.Select(x => x.DeliveryId).Distinct().Count());
            Assert.Equal(2, await db.ApartmentNoticeRecipients.CountAsync(x => x.EmailStatus == "ACCEPTED"));
            Assert.Equal(0, await Dispatch());
            Assert.Equal(2, await db.Notifications.CountAsync());
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabaseSafety.DropAsync(admin, database);
        }
    }
}
