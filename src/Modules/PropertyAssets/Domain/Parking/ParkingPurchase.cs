using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Modules.PropertyAssets.Domain.Parking;

public sealed class ParkingPurchase
{
    private ParkingPurchase() { }

    internal ParkingPurchase(Guid area, ParkingSpace space, string label, Guid user, Guid resident, Guid apartment,
        string residentName, DateTimeOffset now, DateTimeOffset expires)
    {
        Id = Guid.NewGuid();
        AreaId = area;
        SpaceId = space.Id;
        SpaceLabel = label;
        BuyerUserId = user;
        ResidentId = resident;
        ApartmentId = apartment;
        ResidentName = residentName;
        PriceVnd = space.PriceVnd!.Value;
        CreatedAt = UpdatedAt = now;
        ExpiresAt = expires;
    }

    public Guid Id { get; private set; }
    public Guid AreaId { get; private set; }
    public Guid SpaceId { get; private set; }
    public string SpaceLabel { get; private set; } = "";
    public Guid BuyerUserId { get; private set; }
    public Guid ResidentId { get; private set; }
    public Guid ApartmentId { get; private set; }
    public string ResidentName { get; private set; } = "";
    public decimal PriceVnd { get; private set; }
    public string Status { get; private set; } = ParkingPurchaseStatus.Requested;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public DateTimeOffset? SoldAt { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public Guid? SigningAdminId { get; private set; }
    public Guid? InvoiceId { get; private set; }
    public bool ContractReady { get; private set; }
    public string? Reason { get; private set; }
    public string? VehiclePlate { get; private set; }
    public Guid? StaffUserId { get; private set; }
    public bool VehicleVerified { get; private set; }
    public bool HandedOver { get; private set; }
    public bool VehicleInside { get; private set; }

    internal bool CanCancel => Status is ParkingPurchaseStatus.Requested or ParkingPurchaseStatus.Approved;

    internal void BeginSigning(Guid admin, DateTimeOffset now)
    {
        if (!CanCancel) throw StateChanged();
        SigningAdminId = admin;
        SetStatus(ParkingPurchaseStatus.Signing, now);
    }

    internal void AwaitPayment(Guid invoice, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Signing);
        InvoiceId = invoice;
        ContractReady = true;
        SetStatus(ParkingPurchaseStatus.AwaitingPayment, now);
    }

    internal void MarkContractReady(DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Signing);
        if (ContractReady) throw StateChanged();
        ContractReady = true;
        UpdatedAt = now;
    }

    internal void SyncSigningDeadline(DateTimeOffset deadline, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Signing);
        ExpiresAt = deadline;
        UpdatedAt = now;
    }

    internal void RenewReservation(DateTimeOffset deadline, bool contractReady, DateTimeOffset now)
    {
        if (Status is not (ParkingPurchaseStatus.Signing or ParkingPurchaseStatus.Expired) || InvoiceId is not null)
            throw StateChanged();
        ReleasedAt = null;
        Reason = null;
        ContractReady = contractReady;
        ExpiresAt = deadline;
        SetStatus(ParkingPurchaseStatus.Signing, now);
    }

    internal void Complete(DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.AwaitingPayment);
        SoldAt = now;
        SetStatus(ParkingPurchaseStatus.Sold, now);
    }

    internal void Release(string status, string? reason, DateTimeOffset now)
    {
        if (!CanCancel && Status != ParkingPurchaseStatus.Signing)
            throw StateChanged();
        Reason = reason;
        ReleasedAt = now;
        SetStatus(status, now);
    }

    internal void RegisterVehicle(string plate, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Sold);
        if (VehicleInside)
            throw new ParkingFailure(409, "parking_vehicle_inside", "Chỉ đổi xe khi xe hiện tại đã ra khỏi bãi.");
        VehiclePlate = plate;
        VehicleVerified = false;
        UpdatedAt = now;
    }

    internal void AssignStaff(Guid staff, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Sold);
        StaffUserId = staff;
        UpdatedAt = now;
    }

    internal void RecordOperation(string kind, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Sold);
        switch (kind)
        {
            case "HANDOVER" when !HandedOver: HandedOver = true; break;
            case "VERIFY_VEHICLE" when VehiclePlate is not null: VehicleVerified = true; break;
            case "ENTRY" when HandedOver && VehicleVerified && !VehicleInside: VehicleInside = true; break;
            case "EXIT" when VehicleInside: VehicleInside = false; break;
            case "VIOLATION": break;
            default: throw new ParkingFailure(409, "parking_operation_invalid", "Thao tác không phù hợp với tình trạng bàn giao hoặc phương tiện.");
        }
        UpdatedAt = now;
    }

    internal void RequireState(string expected)
    {
        if (Status != expected) throw StateChanged();
    }

    private void SetStatus(string status, DateTimeOffset now) { Status = status; UpdatedAt = now; }
    internal static ParkingFailure StateChanged() => new(409, "parking_purchase_changed", "Yêu cầu đã chuyển trạng thái. Vui lòng tải lại.");
}

public sealed class ParkingPurchaseDocument
{
    private ParkingPurchaseDocument() { }
    internal ParkingPurchaseDocument(Guid purchaseId, byte[] pdf) { PurchaseId = purchaseId; Pdf = pdf; }
    public Guid PurchaseId { get; private set; }
    public byte[] Pdf { get; private set; } = [];
    internal void Replace(byte[] pdf) => Pdf = pdf;
}
