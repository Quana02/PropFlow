using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Modules.PropertyAssets.Application.Parking;

public sealed record ParkingBuyer(Guid ResidentId, Guid ApartmentId, string Name);
public sealed record ParkingSigningState(string Status, bool ReadyForResident, bool FullySigned, DateTimeOffset? Deadline = null);

public interface IParkingSaleDependencies
{
    Task<ParkingBuyer?> GetBuyerAsync(Guid userId, CancellationToken ct);
    Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct);
    void ValidateContract(byte[] pdf);
    Task OpenSigningAsync(Guid purchaseId, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct);
    Task<ParkingSigningState?> ReadSigningAsync(Guid purchaseId, Guid buyer, DateTimeOffset now, CancellationToken ct);
    Task<Guid> IssueInvoiceAsync(Guid purchaseId, ParkingBuyer buyer, Guid userId, string label, Guid manager, decimal price, CancellationToken ct);
    Task NotifyInvoiceAsync(Guid invoiceId, CancellationToken ct);
    Task<decimal> ConfirmedPaymentAsync(Guid invoiceId, CancellationToken ct);
}
