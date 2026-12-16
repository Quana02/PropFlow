using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.RemoteOnlineSign.Domain;
using System.Text.Json;

namespace PropFlow.Modules.RemoteOnlineSign.Application;

public sealed record RemoteParkingSigningState(string Status, bool ReadyForResident, bool FullySigned, DateTimeOffset? Deadline = null);
public sealed record ParkingSigningPayment(bool CanSign, Guid? InvoiceId = null);

public interface IParkingSigningPaymentSource
{
    Task<ParkingSigningPayment> GetAsync(Guid contractId, Guid resident, CancellationToken ct);
}

public interface IParkingReservationRenewal
{
    Task RenewAsync(Guid purchaseId, Guid admin, Guid buyer, DateTimeOffset deadline, bool readyForResident, CancellationToken ct);
}

public interface IParkingReservationCancellation
{
    Task CancelAsync(Guid purchaseId, Guid admin, Guid buyer, string reason, CancellationToken ct);
    Task CancelDraftAsync(Guid purchaseId, Guid admin, Guid buyer, CancellationToken ct);
}

public sealed partial class RemoteContractService
{
    private async Task<ParkingSigningPayment?> GetParkingSigningPaymentAsync(RemoteContract contract, CancellationToken ct)
    {
        if (contract.ParkingBuyerUserId is not { } resident || contract.Status != RemoteContractStatus.PENDING_RESIDENT_SIGNATURE)
            return null;
        return parkingSigningPayment is null ? new(false) : await parkingSigningPayment.GetAsync(contract.Id, resident, ct);
    }

    private async Task RequireParkingPaymentAsync(RemoteContract contract, SignatureRole role, CancellationToken ct)
    {
        if (role == SignatureRole.RESIDENT && await GetParkingSigningPaymentAsync(contract, ct) is { CanSign: false })
            throw new RemoteContractException(409, "parking_balance_required", "Thanh toán đủ số tiền còn lại sau cọc để ký hợp đồng.");
    }
    private const string ParkingDraftDeleted = "PARKING_CONTRACT_DRAFT_DELETED";

    public static void ValidateParkingPdf(byte[] pdf) => ValidateOriginalPdf(pdf, pdf.LongLength);

    public async Task OpenParkingDraftAsync(Guid id, Guid admin, Guid buyer, string spaceLabel, DateTimeOffset deadline,
        byte[] pdf, CancellationToken ct, bool forUsage = false)
    {
        await EnsureEligibleResidentAsync(buyer, true, ct);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await LockParkingContractCreationAsync(id, ct);
            var current = await db.Contracts.SingleOrDefaultAsync(contract => contract.Id == id, ct);
            var now = DateTimeOffset.UtcNow;
            if (current is null)
            {
                if (await WasParkingDraftDeletedAsync(id, ct))
                    throw new RemoteContractException(409, "parking_contract_deleted", "Bản nháp đã được xóa. Ô đỗ sẽ được giải phóng.");
                if (deadline <= now)
                    throw new RemoteContractException(409, "parking_reservation_expired", "Thời gian giữ chỗ đã hết.");
                db.Contracts.Add(new RemoteContract
                {
                    Id = id, CreatorId = admin, ResidentId = buyer, ParkingBuyerUserId = buyer,
                    SigningMode = RemoteSigningMode.UNSELECTED, Deadline = deadline.ToUniversalTime(),
                    ContractCode = await codes.NextAsync(now, ct),
                    ContractName = NormalizeContractName(forUsage ? $"Sử dụng ô đỗ {spaceLabel}" : $"Mua ô đỗ {spaceLabel}"),
                    CreatedAt = now, MetadataUpdatedAt = now
                });
                await AuditAsync(id, admin, "CONTRACT_CREATED");
                await db.SaveChangesAsync(ct);
            }
            else if (current.CreatorId != admin || current.ParkingBuyerUserId != buyer || current.ResidentId != buyer)
                throw ParkingContractLocked();
            await transaction.CommitAsync(ct);
        }
        if (await db.Documents.AnyAsync(document => document.ContractId == id && !document.IsFinal, ct)) return;
        await using var stream = new MemoryStream(pdf, writable: false);
        try { await UploadOriginalAsync(admin, id, stream, pdf.Length, ct); }
        catch (RemoteContractException ex) when (ex.Code == "original_already_uploaded") { }
    }

    public async Task<RemoteParkingSigningState?> ParkingStateAsync(Guid id, Guid buyer, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockParkingContractCreationAsync(id, ct);
        // Expire drafts as well so an expired hold cannot be sent to a resident.
        await db.Contracts.Where(c => c.Id == id && c.ParkingBuyerUserId == buyer && c.Deadline <= now
            && (c.Status == RemoteContractStatus.DRAFT || c.Status == RemoteContractStatus.INVESTOR_SIGNED_DRAFT))
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.Status, RemoteContractStatus.EXPIRED)
                .SetProperty(c => c.MetadataUpdatedAt, now), ct);
        var state = await db.Contracts.AsNoTracking().Where(c => c.Id == id && c.ParkingBuyerUserId == buyer && c.ResidentId == buyer)
            .Select(c => new
            {
                c.Status,
                c.Deadline,
                c.SigningMode,
                Final = db.Documents.Any(d => d.ContractId == id && d.IsFinal),
                AdminSigned = db.SigningSessions.Any(s => s.ContractId == id && s.Role == SignatureRole.INVESTOR && s.SignerId == c.CreatorId && s.FinalizedAt != null),
                BuyerSigned = db.SigningSessions.Any(s => s.ContractId == id && s.Role == SignatureRole.RESIDENT && s.SignerId == buyer && s.FinalizedAt != null)
            }).SingleOrDefaultAsync(ct);
        var deletionMetadata = ParkingDraftDeletionMetadata(buyer);
        var deleted = state is null && await db.Events.AnyAsync(e => e.ContractId == id && e.Type == ParkingDraftDeleted && e.Metadata == deletionMetadata, ct);
        await transaction.CommitAsync(ct);
        if (deleted) return new(RemoteContractStatus.CANCELLED.ToString(), false, false);
        return state is null ? null : new(state.Status.ToString(),
            state.Status is RemoteContractStatus.PENDING_RESIDENT_SIGNATURE or RemoteContractStatus.COMPLETED,
            state.Status == RemoteContractStatus.COMPLETED && state.Final && state.BuyerSigned
                && (state.AdminSigned || state.SigningMode == RemoteSigningMode.PRE_SIGNED_INVESTOR), state.Deadline);
    }

    private Task<bool> WasParkingDraftDeletedAsync(Guid id, CancellationToken ct) =>
        db.Events.AnyAsync(e => e.ContractId == id && e.Type == ParkingDraftDeleted, ct);

    private static string ParkingDraftDeletionMetadata(Guid buyer) => JsonSerializer.Serialize(new { buyer });

    private async Task LockParkingContractCreationAsync(Guid id, CancellationToken ct)
    {
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-contract:" + id}, 8))", ct);
    }

    private static RemoteContractException ParkingContractLocked() =>
        new(409, "parking_contract_locked", "Hợp đồng mua ô đỗ được gắn với yêu cầu mua và cư dân đã giữ chỗ.");
}
