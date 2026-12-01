using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.RemoteOnlineSign.Domain;

namespace PropFlow.Modules.RemoteOnlineSign.Application;

public sealed record RemoteParkingSigningState(string Status, bool ReadyForResident, bool FullySigned);

public sealed partial class RemoteContractService
{
    public static void ValidateParkingPdf(byte[] pdf) => ValidateOriginalPdf(pdf, pdf.LongLength);

    public async Task OpenParkingDraftAsync(Guid id, Guid admin, Guid buyer, string spaceLabel, DateTimeOffset deadline,
        byte[] pdf, CancellationToken ct)
    {
        await EnsureEligibleResidentAsync(buyer, true, ct);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-contract:" + id}, 8))", ct);
            var current = await db.Contracts.SingleOrDefaultAsync(contract => contract.Id == id, ct);
            var now = DateTimeOffset.UtcNow;
            if (deadline <= now) throw ParkingContractLocked();
            if (current is null)
            {
                db.Contracts.Add(new RemoteContract
                {
                    Id = id, CreatorId = admin, ResidentId = buyer, ParkingBuyerUserId = buyer,
                    SigningMode = RemoteSigningMode.INVESTOR_AND_RESIDENT, Deadline = deadline.ToUniversalTime(),
                    ContractCode = await codes.NextAsync(now, ct), ContractName = NormalizeContractName($"Mua ô đỗ {spaceLabel}"),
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
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-contract:" + id}, 8))", ct);
        // The deadline is immutable for parking. Mark even drafts terminal so a
        // late API retry cannot send them to a resident after the hold is released.
        await db.Contracts.Where(c => c.Id == id && c.ParkingBuyerUserId == buyer && c.Deadline <= now
            && (c.Status == RemoteContractStatus.DRAFT || c.Status == RemoteContractStatus.INVESTOR_SIGNED_DRAFT))
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.Status, RemoteContractStatus.EXPIRED)
                .SetProperty(c => c.MetadataUpdatedAt, now), ct);
        var state = await db.Contracts.AsNoTracking().Where(c => c.Id == id && c.ParkingBuyerUserId == buyer && c.ResidentId == buyer)
            .Select(c => new
            {
                c.Status,
                Final = db.Documents.Any(d => d.ContractId == id && d.IsFinal),
                AdminSigned = db.SigningSessions.Any(s => s.ContractId == id && s.Role == SignatureRole.INVESTOR && s.SignerId == c.CreatorId && s.FinalizedAt != null),
                BuyerSigned = db.SigningSessions.Any(s => s.ContractId == id && s.Role == SignatureRole.RESIDENT && s.SignerId == buyer && s.FinalizedAt != null)
            }).SingleOrDefaultAsync(ct);
        await transaction.CommitAsync(ct);
        return state is null ? null : new(state.Status.ToString(),
            state.Status is RemoteContractStatus.PENDING_RESIDENT_SIGNATURE or RemoteContractStatus.COMPLETED,
            state.Status == RemoteContractStatus.COMPLETED && state.Final && state.AdminSigned && state.BuyerSigned);
    }

    private static RemoteContractException ParkingContractLocked() =>
        new(409, "parking_contract_locked", "Hợp đồng mua ô đỗ gắn với người mua, chế độ hai bên ký và hạn giữ chỗ.");
}
