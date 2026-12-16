using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropFlow.Modules.Communication.Application;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Communication.Domain.ApartmentNotices;
using PropFlow.Modules.Communication.Domain.Notifications;
using PropFlow.Modules.Communication.Infrastructure.Persistence;

namespace PropFlow.Modules.Communication.Infrastructure;

public sealed class ApartmentNoticeStore(CommunicationDbContext db, IDataProtectionProvider protection,
    IFinanceNotificationRealtime realtime, ILogger<ApartmentNoticeStore> logger, TimeProvider clock) : IApartmentNoticeStore
{
    public const string SourceType = "APARTMENT_NOTICE";
    public const string EmailProtectionPurpose = "PropFlow.Communication.ApartmentNotice.Email.v1";

    public async Task<ApartmentNoticeDetail?> FindRequestAsync(Guid actor, Guid requestId, string payloadHash, CancellationToken ct)
    {
        var row = await db.ApartmentNotices.AsNoTracking().SingleOrDefaultAsync(x => x.SenderUserId == actor && x.RequestId == requestId, ct);
        if (row is null) return null;
        if (row.PayloadHash != payloadHash)
            throw new ApartmentNoticeFailure(409, "notice_request_reused", "Lần gửi này đã được sử dụng cho nội dung khác. Vui lòng mở lượt soạn mới.");
        return await DetailAsync(row.Id, actor, true, ct);
    }

    public async Task<ApartmentNoticeDetail> SendAsync(Guid actor, string senderName, SendApartmentNotice input,
        string payloadHash, ApartmentNoticeAudience audience, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"apartment-notice:" + actor + ":" + input.RequestId}, 9))", ct);
        var previous = await FindRequestAsync(actor, input.RequestId, payloadHash, ct);
        if (previous is not null) return previous;
        var context = audience.Context;
        var id = Guid.NewGuid();
        var row = new ApartmentNotice
        {
            Id = id, Code = $"TB-{TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, context.TimeZoneId):yyyyMMdd}-{id:N}"[..36], ApartmentId = context.ApartmentId,
            UnitNumber = context.UnitNumber, FloorNumber = context.FloorNumber, Title = input.Title, Content = input.Content,
            SenderUserId = actor, SenderName = senderName, RequestId = input.RequestId, PayloadHash = payloadHash,
            SnapshotJson = JsonSerializer.Serialize(context), TimeZoneId = context.TimeZoneId, PublishedAt = now
        };
        db.ApartmentNotices.Add(row);
        var notifications = new List<Notification>();
        var protector = protection.CreateProtector(EmailProtectionPurpose);
        foreach (var person in context.People.Where(x => x.ReceivesInApp).DistinctBy(x => x.UserId))
        {
            var account = audience.Accounts[person.UserId!.Value];
            var actionPath = $"/resident?tab=notifications&category=personal&notice={id}";
            var notice = new Notification(account.Id, NotificationType.ANNOUNCEMENT, $"Thông báo căn hộ {context.UnitNumber}",
                input.Title + "\n" + input.Content, now, id, SourceType, id, actionPath, actor);
            notifications.Add(notice); db.Notifications.Add(notice);
            var ready = person.EmailStatus == "READY";
            db.ApartmentNoticeRecipients.Add(new ApartmentNoticeRecipient
            {
                Id = Guid.NewGuid(), NoticeId = id, ResidentId = person.ResidentId, UserId = account.Id, NotificationId = notice.Id,
                ProtectedEmail = string.IsNullOrWhiteSpace(account.Email) ? "" : protector.Protect(account.Email.Trim()),
                EmailHash = string.IsNullOrWhiteSpace(account.Email) ? "" : ApartmentNoticeEmailSafety.Hash(ApartmentNoticeEmailSafety.Canonical(account.Email)),
                EmailStatus = ready ? "PENDING" : "BLOCKED", EmailReason = ready ? null : person.EmailStatus,
                NextAttemptAt = ready ? now : null
            });
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        foreach (var notice in notifications)
        {
            try { await realtime.CreatedAsync(notice.RecipientUserId, new(notice.Id, notice.Title, notice.Message,
                notice.ActionPath, false, notice.CreatedAt, SourceType), CancellationToken.None); }
            catch (Exception ex) { logger.LogWarning("Apartment notice realtime deferred for {NoticeId} ({ErrorType}).", notice.Id, ex.GetType().Name); }
        }
        return (await DetailAsync(id, actor, true, ct))!;
    }

    public async Task<ApartmentNoticeHistory> HistoryAsync(Guid apartmentId, int page, CancellationToken ct)
    {
        var query = db.ApartmentNotices.AsNoTracking().Where(x => x.ApartmentId == apartmentId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.PublishedAt).ThenByDescending(x => x.Id).Skip((page - 1) * 10).Take(10).ToArrayAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var deliveries = await db.ApartmentNoticeRecipients.AsNoTracking().Where(x => ids.Contains(x.NoticeId)).ToArrayAsync(ct);
        return new(rows.Select(x =>
        {
            var recipients = deliveries.Where(r => r.NoticeId == x.Id).ToArray();
            return new ApartmentNoticeSummary(x.Id, x.Code, x.Title, x.SenderName, x.PublishedAt, x.TimeZoneId, recipients.Length,
                recipients.Count(r => r.EmailStatus == "ACCEPTED"),
                recipients.Count(r => r.EmailStatus is "PENDING" or "SENDING" or "RETRY"),
                recipients.Count(r => r.EmailStatus is "BLOCKED" or "FAILED" or "UNKNOWN"));
        }).ToArray(), total, page, 10);
    }

    public async Task<ApartmentNoticeDetail?> DetailAsync(Guid id, Guid actor, bool manager, CancellationToken ct)
    {
        if (!manager && !await db.ApartmentNoticeRecipients.AsNoTracking().AnyAsync(x => x.NoticeId == id && x.UserId == actor, ct)) return null;
        var row = await db.ApartmentNotices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return null;
        ApartmentNoticeContext? context = null;
        ApartmentNoticeRecipientView[] views = [];
        if (manager)
        {
            context = JsonSerializer.Deserialize<ApartmentNoticeContext>(row.SnapshotJson)!;
            var recipients = await db.ApartmentNoticeRecipients.AsNoTracking().Where(x => x.NoticeId == id).ToDictionaryAsync(x => x.ResidentId, ct);
            var noticeIds = recipients.Values.Select(x => x.NotificationId).ToArray();
            var notifications = await db.Notifications.AsNoTracking().Where(x => noticeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            views = context.People.Select(person =>
            {
                var recipient = recipients.GetValueOrDefault(person.ResidentId);
                var notification = recipient is null ? null : notifications.GetValueOrDefault(recipient.NotificationId);
                return new ApartmentNoticeRecipientView(person.ResidentId, recipient?.Id, person.FullName, person.Relationships, person.AccountStatus,
                    recipient?.NotificationId, notification?.IsRead ?? false, notification?.ReadAt,
                    recipient?.EmailStatus ?? "INELIGIBLE", person.MaskedEmail, recipient?.EmailReason ?? person.ExclusionReason,
                    recipient?.Attempts ?? 0, recipient?.AcceptedAt);
            }).ToArray();
        }
        return new(row.Id, row.Code, row.ApartmentId, row.UnitNumber, row.FloorNumber, row.Title, row.Content,
            row.SenderName, row.PublishedAt, row.TimeZoneId, context, views);
    }

    public async Task RetryAsync(Guid noticeId, Guid recipientId, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            var changed = await db.ApartmentNoticeRecipients.Where(x => x.Id == recipientId && x.NoticeId == noticeId
                && (x.EmailStatus == "FAILED" || x.EmailStatus == "RETRY"))
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.EmailStatus, "PENDING").SetProperty(x => x.EmailReason, (string?)null)
                    .SetProperty(x => x.NextAttemptAt, (DateTimeOffset?)clock.GetUtcNow()), ct);
            if (changed == 0) throw new ApartmentNoticeFailure(409, "notice_retry_unavailable", "Email đã thay đổi trạng thái hoặc không thể thử lại.");
            return;
        }
        var row = await db.ApartmentNoticeRecipients.SingleOrDefaultAsync(x => x.Id == recipientId && x.NoticeId == noticeId, ct)
            ?? throw new ApartmentNoticeFailure(404, "notice_delivery_not_found", "Không tìm thấy lần gửi email.");
        if (row.EmailStatus is not ("FAILED" or "RETRY"))
            throw new ApartmentNoticeFailure(409, "notice_retry_unavailable", "Chỉ thử lại email đã lỗi và có kết quả gửi xác định. Không gửi lại email đã được SMTP chấp nhận.");
        row.EmailStatus = "PENDING"; row.EmailReason = null; row.NextAttemptAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }
}
