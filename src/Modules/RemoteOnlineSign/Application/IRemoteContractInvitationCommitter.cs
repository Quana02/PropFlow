namespace PropFlow.Modules.RemoteOnlineSign.Application;

public sealed record RemoteContractInvitation(Guid EventId, Guid ContractId, Guid ResidentUserId, Guid SenderUserId,
    string ContractName, DateTimeOffset SentAt, bool PreviewBeforePayment = false);

public interface IRemoteContractInvitationCommitter
{
    Task SaveAsync(RemoteContractInvitation invitation, CancellationToken ct);
}
