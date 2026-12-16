namespace PropFlow.Modules.PropertyAssets.Domain.Parking;

public sealed class ParkingUsageRenewal
{
    public const string Pending = "PENDING";
    public const string Paid = "PAID";
    public const string Expired = "EXPIRED";

    private ParkingUsageRenewal() { }

    internal ParkingUsageRenewal(Guid purchaseId, DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        Id = Guid.NewGuid();
        PurchaseId = purchaseId;
        StartsAt = startsAt;
        EndsAt = endsAt;
    }

    public Guid Id { get; private set; }
    public Guid PurchaseId { get; private set; }
    public DateTimeOffset StartsAt { get; private set; }
    public DateTimeOffset EndsAt { get; private set; }
    public Guid? InvoiceId { get; private set; }
    public string Status { get; private set; } = Pending;

    internal void AttachInvoice(Guid id) => InvoiceId = id;
    internal void Settle(bool paid) => Status = paid ? Paid : Expired;
}
