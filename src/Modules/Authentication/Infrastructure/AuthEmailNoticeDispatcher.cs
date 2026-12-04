using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PropFlow.Modules.Authentication.Application;
using PropFlow.Modules.Authentication.Infrastructure.Persistence;

namespace PropFlow.Modules.Authentication.Infrastructure;

// A notice is persisted with the email change and delivered only after commit.
public sealed class AuthEmailNoticeDispatcher(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<AuthEmailNoticeDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    for (var batch = 0; batch < 20 && await DispatchOneAsync(stoppingToken); batch++) { }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    // Startup/migration or connection failure: retry without exposing addresses or payloads.
                    logger.LogWarning("Email-change notice dispatcher unavailable ({ErrorType}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthenticationDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var rows = await db.EmailChangeNotices.FromSqlInterpolated($"""
            SELECT * FROM auth.email_change_notice_outbox
            WHERE status = 'Pending' AND next_attempt_at <= {now}
            ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        var item = rows.SingleOrDefault();
        if (item is null) return false;
        try
        {
            var notice = JsonSerializer.Deserialize<AccountEmailDetached>(item.Payload)
                ?? throw new InvalidOperationException("Invalid email-change notice.");
            await scope.ServiceProvider.GetRequiredService<IAccountEmailDetachedSender>().SendAsync(notice, ct);
            item.Delivered(clock.GetUtcNow());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            item.Failed(ex.GetType().Name, clock.GetUtcNow());
            logger.LogWarning("Email-change notice {NoticeId} delivery failed; state {State}.", item.Id, item.Status);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
