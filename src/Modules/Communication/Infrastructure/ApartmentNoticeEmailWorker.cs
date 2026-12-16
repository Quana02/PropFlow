using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Domain.ApartmentNotices;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Contracts;

namespace PropFlow.Modules.Communication.Infrastructure;

public sealed class ApartmentNoticeSmtpTransport(IOptions<FinanceMailOptions> config) : IApartmentNoticeEmailTransport
{
    public async Task<ApartmentNoticeEmailOutcome> SendAsync(ApartmentNoticeEmail email, CancellationToken ct)
    {
        var options = config.Value;
        if (!options.Enabled || string.IsNullOrWhiteSpace(options.Host) || string.IsNullOrWhiteSpace(options.From)) return new("RETRY", "SMTP_UNAVAILABLE");
        if (ApartmentNoticeEmailSafety.IsReserved(email.Address)) return new("BLOCKED", "DEMO_ADDRESS");
        try
        {
            var time = TimeZoneInfo.ConvertTime(email.PublishedAt, TimeZoneInfo.FindSystemTimeZoneById(email.TimeZoneId));
            Func<string?, string?> encode = WebUtility.HtmlEncode;
            var html = $"<h2>Thông báo căn hộ {encode(email.UnitNumber)}</h2><p>Căn hộ: <strong>{encode(email.UnitNumber)}</strong> · Tầng {email.FloorNumber}</p>"
                + $"<h3>{encode(email.Title)}</h3><div style=\"white-space:pre-wrap\">{encode(email.Content)}</div>"
                + $"<p>Người gửi: {encode(email.SenderName)} — Ban quản lý</p><p>Thời điểm gửi: {time:dd/MM/yyyy HH:mm}</p>"
                + "<p>Bạn có thể xem lại thông báo trong Trung tâm thông báo trên tài khoản PropFlow.</p>";
            using var client = new SmtpClient(options.Host, options.Port)
            { EnableSsl = options.EnableSsl, Credentials = new NetworkCredential(options.Username, options.Password) };
            using var mail = new MailMessage(options.From, email.Address)
            { Subject = $"PropFlow — Thông báo căn hộ {email.UnitNumber}", Body = html, IsBodyHtml = true };
            mail.Headers.Add("X-PropFlow-Delivery", email.DeliveryId.ToString());
            mail.Headers.Add("Message-ID", $"<apartment-notice-{email.DeliveryId:N}@propflow.local>");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await client.SendMailAsync(mail, timeout.Token);
            return new("ACCEPTED");
        }
        catch (OperationCanceledException) { return new("UNKNOWN", "SMTP_RESULT_UNKNOWN"); }
        catch (SmtpException ex)
        {
            var status = (int)ex.StatusCode;
            return status is >= 400 and < 500 ? new("RETRY", "SMTP_TEMPORARY_FAILURE")
                : status >= 500 ? new("FAILED", "SMTP_REJECTED") : new("UNKNOWN", "SMTP_RESULT_UNKNOWN");
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        { return new("FAILED", "SMTP_CONFIGURATION_ERROR"); }
    }
}

public sealed class ApartmentNoticeEmailDispatcher(CommunicationDbContext db, IDataProtectionProvider protection,
    IAccountNotificationDirectory accounts, IResidentAccountScope residents, IApartmentNoticeEmailTransport transport,
    IOptions<FinanceMailOptions> options, TimeProvider clock)
{
    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled || string.IsNullOrWhiteSpace(options.Value.Host) || string.IsNullOrWhiteSpace(options.Value.From)) return 0;
        var now = clock.GetUtcNow();
        // An expired sending lease may already have reached SMTP. Do not automatically send it a second time.
        if (db.Database.IsRelational())
            await db.ApartmentNoticeRecipients.Where(x => x.EmailStatus == "SENDING" && x.LeaseUntil <= now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.EmailStatus, "UNKNOWN").SetProperty(x => x.EmailReason, "SMTP_RESULT_UNKNOWN")
                    .SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null), ct);
        else
        {
            foreach (var stale in await db.ApartmentNoticeRecipients.Where(x => x.EmailStatus == "SENDING" && x.LeaseUntil <= now).ToArrayAsync(ct))
            { stale.EmailStatus = "UNKNOWN"; stale.EmailReason = "SMTP_RESULT_UNKNOWN"; stale.LeaseUntil = null; }
            await db.SaveChangesAsync(ct);
        }
        var sent = 0;
        for (var i = 0; i < 10 && !ct.IsCancellationRequested; i++)
        {
            var recipient = await ClaimAsync(ct);
            if (recipient is null) break;
            ApartmentNoticeEmailOutcome result;
            try { result = await DeliverAsync(recipient, ct); }
            catch (OperationCanceledException) { result = new("UNKNOWN", "SMTP_RESULT_UNKNOWN"); }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            { result = new("BLOCKED", "EMAIL_SNAPSHOT_UNAVAILABLE"); }
            // Resolve failures before SMTP are known not to have delivered. Preserve a retryable durable row.
            catch { result = new("RETRY", "DELIVERY_UNAVAILABLE"); }
            recipient.EmailStatus = result.Status == "RETRY" && recipient.Attempts >= 5 ? "FAILED" : result.Status;
            recipient.EmailReason = result.Reason;
            recipient.AcceptedAt = result.Status == "ACCEPTED" ? clock.GetUtcNow() : null;
            recipient.NextAttemptAt = recipient.EmailStatus == "RETRY"
                ? clock.GetUtcNow().AddMinutes(Math.Min(60, Math.Pow(2, Math.Min(recipient.Attempts, 6)))) : null;
            recipient.LeaseUntil = null;
            // A cancelled browser/host must not turn an accepted SMTP delivery back into a pending job.
            using var completion = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await db.SaveChangesAsync(completion.Token);
            sent++;
        }
        return sent;
    }

    private async Task<ApartmentNoticeRecipient?> ClaimAsync(CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var now = clock.GetUtcNow();
        var row = db.Database.IsNpgsql()
            ? await db.ApartmentNoticeRecipients.FromSqlInterpolated($"SELECT * FROM communication.apartment_notice_recipients WHERE email_status IN ('PENDING','RETRY') AND next_attempt_at <= {now} ORDER BY next_attempt_at LIMIT 1 FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(ct)
            : await db.ApartmentNoticeRecipients.Where(x => (x.EmailStatus == "PENDING" || x.EmailStatus == "RETRY") && x.NextAttemptAt <= now)
                .OrderBy(x => x.NextAttemptAt).FirstOrDefaultAsync(ct);
        if (row is null) return null;
        row.EmailStatus = "SENDING"; row.Attempts++; row.LeaseUntil = now.AddMinutes(2);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return row;
    }

    private async Task<ApartmentNoticeEmailOutcome> DeliverAsync(ApartmentNoticeRecipient row, CancellationToken ct)
    {
        var account = (await accounts.ReadAsync([row.UserId], ct)).GetValueOrDefault(row.UserId);
        if (account is not { Status: "ACTIVE", Role: "RESIDENT" }
            || await residents.FindActiveAccountAsync(row.ResidentId, ct) != row.UserId)
            return new("BLOCKED", "ACCOUNT_UNAVAILABLE");
        var eligibility = ApartmentNoticeEmailSafety.EmailStatus(account);
        if (eligibility != "READY") return new("BLOCKED", eligibility);
        if (ApartmentNoticeEmailSafety.Hash(ApartmentNoticeEmailSafety.Canonical(account.Email!)) != row.EmailHash)
            return new("BLOCKED", "EMAIL_CHANGED");
        var address = protection.CreateProtector(ApartmentNoticeStore.EmailProtectionPurpose).Unprotect(row.ProtectedEmail);
        if (ApartmentNoticeEmailSafety.Hash(ApartmentNoticeEmailSafety.Canonical(address)) != row.EmailHash)
            return new("BLOCKED", "EMAIL_CHANGED");
        var notice = await db.ApartmentNotices.AsNoTracking().SingleAsync(x => x.Id == row.NoticeId, ct);
        try
        {
            return await transport.SendAsync(new(row.Id, address, notice.UnitNumber, notice.FloorNumber,
                notice.Title, notice.Content, notice.SenderName, notice.PublishedAt, notice.TimeZoneId), ct);
        }
        catch { return new("UNKNOWN", "SMTP_RESULT_UNKNOWN"); }
    }
}

public sealed class ApartmentNoticeEmailWorker(IServiceScopeFactory scopes, IOptions<FinanceMailOptions> config,
    ILogger<ApartmentNoticeEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(config.Value.PollSeconds, 1, 600)));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ApartmentNoticeEmailDispatcher>().DispatchAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) { logger.LogWarning("Apartment notice email delivery deferred ({ErrorType}).", ex.GetType().Name); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
