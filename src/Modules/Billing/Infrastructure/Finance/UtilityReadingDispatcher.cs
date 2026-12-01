using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Infrastructure.Persistence;

namespace PropFlow.Modules.Billing.Infrastructure.Finance;

public sealed class UtilityReadingDispatcher(BillingDbContext db, IServiceScopeFactory scopes,
    TimeProvider clock, ILogger<UtilityReadingDispatcher> logger)
{
    public async Task DispatchAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('billing-utility-reading-dispatch', 8))", ct);
        var now = clock.GetUtcNow();
        var pending = await db.UtilityReadingEvents
            .Where(x => x.Status == "Pending" && x.NextAttemptAt <= now)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(20).ToArrayAsync(ct);

        foreach (var entry in pending)
        {
            try
            {
                if (entry is not { Name: nameof(UtilityReadingSaved), Version: 1 } ||
                    JsonSerializer.Deserialize<UtilityReadingSaved>(entry.Payload) is not { } reading)
                    throw new InvalidOperationException("Sự kiện lưu chỉ số điện nước không hợp lệ.");

                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IUtilityReadingSavedConsumer>().ConsumeAsync(reading, ct);
                entry.Delivered(clock.GetUtcNow());
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                entry.Failed(ex.GetType().Name, clock.GetUtcNow());
                logger.LogWarning("Utility reading event {EventId} delivery state {State} ({ErrorType})",
                    entry.Id, entry.Status, ex.GetType().Name);
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

public sealed class UtilityReadingWorker(IServiceScopeFactory scopes, ILogger<UtilityReadingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<UtilityReadingDispatcher>().DispatchAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Utility reading processing deferred ({ErrorType})", ex.GetType().Name);
            }

            try { if (!await timer.WaitForNextTickAsync(ct)) break; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }
}
