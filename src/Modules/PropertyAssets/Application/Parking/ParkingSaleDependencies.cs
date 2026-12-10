using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Modules.PropertyAssets.Application.Parking;

public sealed record ParkingBuyer(Guid ResidentId, Guid ApartmentId, string Name);
public sealed record ParkingSigningState(string Status, bool ReadyForResident, bool FullySigned, DateTimeOffset? Deadline = null);

public sealed record ParkingInvoiceProgress(decimal ConfirmedAmount, DateTimeOffset? CollectionClosesAt, DateOnly? DueDate);

public interface IParkingInvoiceProgressSource
{
    Task<IReadOnlyDictionary<Guid, ParkingInvoiceProgress>> ReadAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ReadConfirmationTimesAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct);
}

public interface IParkingSaleDependencies
{
    Task<ParkingBuyer?> GetBuyerAsync(Guid userId, CancellationToken ct);
    Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct);
    void ValidateContract(byte[] pdf);
    Task OpenSigningAsync(Guid purchaseId, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct);
    Task<ParkingSigningState?> ReadSigningAsync(Guid purchaseId, Guid buyer, DateTimeOffset now, CancellationToken ct);
    Task<(Guid Id, DateTimeOffset? Deadline)> IssueInvoiceAsync(Guid purchaseId, ParkingBuyer buyer, Guid userId, string label,
        Guid admin, decimal price, CancellationToken ct, bool enforceDeadline = false, DateTimeOffset? paymentDeadline = null);
    Task NotifyInvoiceAsync(Guid invoiceId, CancellationToken ct);
    Task<decimal> ConfirmedPaymentAsync(Guid invoiceId, CancellationToken ct);
}

public sealed record ParkingUsageInvoice(Guid Id, DateTimeOffset PaymentDueAt);

public interface IParkingUsageDependencies
{
    Task<DateTimeOffset> EndOfTermAsync(DateTimeOffset start, int months, CancellationToken ct);
    Task OpenUsageSigningAsync(Guid id, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct);
    Task<ParkingUsageInvoice> IssueUsageInvoiceAsync(Guid chargeId, ParkingBuyer buyer, Guid userId, string label,
        Guid actor, decimal price, DateTimeOffset? paymentDeadline, CancellationToken ct, bool initialBalance = false);
    Task<Guid?> FindUsageInvoiceAsync(Guid chargeId, CancellationToken ct);
    Task<bool> CloseUsageInvoiceIfUnpaidAsync(Guid invoiceId, Guid actor, CancellationToken ct, bool purchaseBalance = false);
    Task<Guid> IssueDepositInvoiceAsync(Guid chargeId, ParkingBuyer buyer, Guid userId, string label, decimal deposit,
        DateTimeOffset deadline, CancellationToken ct);
    Task<Guid?> FindDepositInvoiceAsync(Guid chargeId, CancellationToken ct);
    Task<decimal> CloseDepositInvoiceAsync(Guid invoiceId, Guid actor, CancellationToken ct);
}
