using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Infrastructure;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

public sealed class AuthEmailNoticeOutboxTests : IAsyncLifetime
{
    private readonly CapturedSender sender = new();
    private AuthDatabaseFixture database = null!;
    public async Task InitializeAsync()
    {
        database = new AuthDatabaseFixture { ConfigureFixtureServices = services =>
        {
            services.RemoveAll<IAccountEmailDetachedSender>();
            services.AddSingleton<IAccountEmailDetachedSender>(sender);
        }};
        await database.InitializeAsync();
    }
    public Task DisposeAsync() => database.DisposeAsync();
    private AuthEmailNoticeDispatcher Dispatcher() => new(database.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
        database.Factory.Clock, NullLogger<AuthEmailNoticeDispatcher>.Instance);

    [Fact]
    public async Task Committed_notice_retries_delivery_without_losing_old_address_and_delivers_once()
    {
        var id = Guid.NewGuid();
        using (var scope = database.Factory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IAuthStore>();
            await store.SerializedAsync("notice-test:" + id, () =>
            {
                store.AddEmailChangeNotice(id, "old@example.invalid", "fixture-user", database.Factory.Clock.GetUtcNow());
                return Task.FromResult(true);
            }, default);
        }
        var dispatcher = Dispatcher();
        sender.FailNext = true;
        Assert.True(await dispatcher.DispatchOneAsync(default));
        Assert.Empty(sender.Delivered);
        using (var scope = database.Factory.Services.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>().EmailChangeNotices.AsNoTracking().SingleAsync();
            Assert.Equal("Pending", row.Status.ToString());
            Assert.Equal(1, row.Attempts);
            Assert.Null(row.DeliveredAt);
        }
        Assert.False(await dispatcher.DispatchOneAsync(default));
        database.Factory.Clock.Offset += TimeSpan.FromMinutes(10);
        Assert.True(await dispatcher.DispatchOneAsync(default));
        Assert.Equal(new AccountEmailDetached("old@example.invalid", "fixture-user"), Assert.Single(sender.Delivered));
        Assert.False(await dispatcher.DispatchOneAsync(default));
    }

    [Fact]
    public async Task Uncommitted_or_rolled_back_notice_is_never_sent()
    {
        using var scope = database.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            scope.ServiceProvider.GetRequiredService<IAuthStore>().AddEmailChangeNotice(Guid.NewGuid(),
                "old@example.invalid", "fixture-user", database.Factory.Clock.GetUtcNow());
            await db.SaveChangesAsync();
            Assert.False(await Dispatcher().DispatchOneAsync(default));
            await transaction.RollbackAsync();
        }
        Assert.False(await Dispatcher().DispatchOneAsync(default));
        Assert.Empty(sender.Delivered);
        Assert.False(await db.EmailChangeNotices.AsNoTracking().AnyAsync());
    }

    private sealed class CapturedSender : IAccountEmailDetachedSender
    {
        public bool FailNext { get; set; }
        public List<AccountEmailDetached> Delivered { get; } = [];
        public Task SendAsync(AccountEmailDetached notice, CancellationToken ct)
        {
            if (FailNext) { FailNext = false; throw new InvalidOperationException("Fixture mail failure"); }
            Delivered.Add(notice);
            return Task.CompletedTask;
        }
    }
}
