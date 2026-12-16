using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PropFlow.Modules.Communication.Application;
using PropFlow.Modules.Communication.Domain.Notifications;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Application;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;

namespace PropFlow.Api.Composition;

public sealed class RemoteContractInvitationCommitter(RemoteOnlineSignDbContext contracts, CommunicationDbContext communication,
    IFinanceNotificationRealtime realtime, ILogger<RemoteContractInvitationCommitter> logger) : IRemoteContractInvitationCommitter
{
    public async Task SaveAsync(RemoteContractInvitation invitation, CancellationToken ct)
    {
        var title = invitation.PreviewBeforePayment ? "Bạn có hợp đồng để xem trước" : "Bạn có hợp đồng cần ký";
        var message = invitation.PreviewBeforePayment
            ? $"Chủ đầu tư đã gửi hợp đồng “{invitation.ContractName}”. Bạn có thể xem trước và ký sau khi thanh toán đủ phần còn lại."
            : $"Chủ đầu tư đã gửi hợp đồng “{invitation.ContractName}”. Mở hợp đồng để xem và ký.";
        var notification = new Notification(invitation.ResidentUserId, NotificationType.SYSTEM, title, message,
            invitation.SentAt, invitation.EventId, "REMOTE_CONTRACT", invitation.ContractId,
            $"/remote-contracts/{invitation.ContractId}", invitation.SenderUserId);

        await using (var transaction = await contracts.Database.BeginTransactionAsync(ct))
        {
            await communication.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);
            try
            {
                await contracts.SaveChangesAsync(ct);
                communication.Notifications.Add(notification);
                await communication.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            finally { await communication.Database.UseTransactionAsync(null, CancellationToken.None); }
        }

        try
        {
            await realtime.CreatedAsync(invitation.ResidentUserId, new(notification.Id, notification.Title, notification.Message,
                notification.ActionPath, notification.IsRead, notification.CreatedAt, notification.SourceType), CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning("Realtime invitation notification deferred for {NoticeId} ({ErrorType}).",
                notification.Id, exception.GetType().Name);
        }
    }
}
