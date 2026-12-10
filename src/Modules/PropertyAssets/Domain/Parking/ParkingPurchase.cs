using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Modules.PropertyAssets.Domain.Parking;

public sealed class ParkingPurchase
{
    private ParkingPurchase() { }

    internal ParkingPurchase(Guid area, ParkingSpace space, string label, Guid user, Guid resident, Guid apartment,
        string residentName, DateTimeOffset now, DateTimeOffset expires, decimal? depositVnd = null)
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
        UsageMonths = space.UsageMonths;
        Terms = space.Terms;
        DepositVnd = depositVnd;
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
    public int? UsageMonths { get; private set; }
    public DateTimeOffset? UsageStartsAt { get; private set; }
    public DateTimeOffset? UsageEndsAt { get; private set; }
    public DateTimeOffset? PaymentDueAt { get; private set; }
    public DateTimeOffset? RenewalRemindedFor { get; private set; }
    public string Terms { get; private set; } = ParkingOfferTerms.Default;
    public decimal? DepositVnd { get; private set; }
    public Guid? DepositInvoiceId { get; private set; }
    public decimal DepositPaidVnd { get; private set; }
    public DateTimeOffset? DepositClosedAt { get; private set; }
    public DateTimeOffset? DepositRemindedFor { get; private set; }
    public decimal? DepositRefundVnd { get; private set; }
    public string? DepositRefundReference { get; private set; }

    internal bool CanCancel => Status is ParkingPurchaseStatus.Requested or ParkingPurchaseStatus.Approved;
    internal decimal BalanceDue => PriceVnd - DepositPaidVnd;

    internal void ApproveUsage(Guid admin, DateTimeOffset now)
    {
        if (UsageMonths is null) throw StateChanged();
        RequireState(ParkingPurchaseStatus.Requested);
        RequireDepositPaid();
        ApprovedBy = admin;
        ExpiresAt = now.AddDays(2);
        SetStatus(ParkingPurchaseStatus.Approved, now);
    }

    internal void BeginSigning(Guid admin, DateTimeOffset now)
    {
        if (!CanCancel || UsageMonths is not null && Status != ParkingPurchaseStatus.Approved) throw StateChanged();
        RequireDepositPaid();
        SigningAdminId = admin;
        SetStatus(ParkingPurchaseStatus.Signing, now);
    }

    internal void AwaitPayment(Guid invoice, DateTimeOffset now, DateTimeOffset? paymentDueAt = null)
    {
        RequireState(ParkingPurchaseStatus.Signing);
        InvoiceId = invoice;
        PaymentDueAt = paymentDueAt;
        ContractReady = true;
        SetStatus(ParkingPurchaseStatus.AwaitingPayment, now);
    }

    internal void AttachBalanceBeforeSigning(Guid invoice, DateTimeOffset deadline, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Signing);
        RequireDepositPaid();
        if (DepositVnd is null || !ContractReady || InvoiceId is not null || deadline <= now) throw StateChanged();
        InvoiceId = invoice;
        PaymentDueAt = deadline;
        UpdatedAt = now;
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
        if (Status is not (ParkingPurchaseStatus.Signing or ParkingPurchaseStatus.Expired) || InvoiceId is not null ||
            Status == ParkingPurchaseStatus.Expired && DepositVnd is not null)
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
        RequireUseRight(now);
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

    internal void ActivateUsage(DateTimeOffset now, DateTimeOffset endsAt)
    {
        RequireState(ParkingPurchaseStatus.AwaitingPayment);
        if (UsageMonths is null || endsAt <= now) throw StateChanged();
        UsageStartsAt = now;
        UsageEndsAt = endsAt;
        SetStatus(ParkingPurchaseStatus.ActiveUsage, now);
    }

    internal void ExtendUsage(DateTimeOffset expectedEnd, DateTimeOffset nextEnd, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.ActiveUsage);
        if (UsageEndsAt != expectedEnd || nextEnd <= expectedEnd) throw StateChanged();
        UsageEndsAt = nextEnd;
        SetStatus(ParkingPurchaseStatus.ActiveUsage, now);
    }

    internal void MarkUsageReminder(DateTimeOffset end)
    {
        if (UsageEndsAt != end || RenewalRemindedFor == end) throw StateChanged();
        RenewalRemindedFor = end;
    }

    internal void AttachDepositInvoice(Guid id)
    {
        RequireState(ParkingPurchaseStatus.Requested);
        if (DepositVnd is null || DepositInvoiceId is not null) throw StateChanged();
        DepositInvoiceId = id;
    }

    internal void ConfirmDeposit(decimal amount, DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.Requested);
        if (DepositInvoiceId is null || DepositVnd is null || amount != DepositVnd || now >= ExpiresAt) throw StateChanged();
        DepositPaidVnd = amount;
    }

    internal void CloseDeposit(Guid? invoiceId, decimal paid, DateTimeOffset now, bool retainExpiredDeposit)
    {
        if (DepositVnd is null || DepositClosedAt is not null || ReleasedAt is null) throw StateChanged();
        DepositInvoiceId = invoiceId;
        DepositPaidVnd = paid;
        DepositClosedAt = now;
        if (retainExpiredDeposit && Status == ParkingPurchaseStatus.Expired && paid > 0 && paid == DepositVnd)
            RecordDepositResolution(0, "Giữ lại cọc theo điều khoản hết hạn.");
    }

    internal void MarkDepositReminder(DateTimeOffset deadline)
    {
        if (DepositVnd is null || ReleasedAt is not null || DepositRemindedFor == deadline ||
            deadline != (PaymentDueAt ?? ExpiresAt)) throw StateChanged();
        DepositRemindedFor = deadline;
    }

    internal void RecordDepositResolution(decimal refund, string reference)
    {
        if (ReleasedAt is null || DepositClosedAt is null || DepositPaidVnd <= 0 || DepositRefundVnd is not null) throw StateChanged();
        if (refund < 0 || refund > DepositPaidVnd || refund != decimal.Truncate(refund))
            throw new ParkingFailure(400, "parking_refund_invalid", "Số tiền hoàn phải từ 0 đến số tiền cọc đã nhận.");
        DepositRefundVnd = refund;
        DepositRefundReference = reference;
    }

    private void RequireDepositPaid()
    {
        if (DepositVnd is { } required && DepositPaidVnd < required)
            throw new ParkingFailure(409, "parking_deposit_pending", "Cần xác nhận đủ tiền cọc trước khi tiếp tục.");
    }

    internal void ExpireUnpaidBalance(DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.AwaitingPayment);
        if (PaymentDueAt is not { } due || due > now) throw StateChanged();
        Reason = UsageMonths is null ? "Đã hết hạn thanh toán tiền mua ô đỗ." : "Đã hết hạn thanh toán phí kỳ đầu.";
        ReleasedAt = now;
        SetStatus(ParkingPurchaseStatus.Expired, now);
    }

    internal void EndUsage(DateTimeOffset now)
    {
        RequireState(ParkingPurchaseStatus.ActiveUsage);
        if (UsageEndsAt is not { } end || end > now) throw StateChanged();
        ReleasedAt = now;
        SetStatus(ParkingPurchaseStatus.UsageEnded, now);
    }

    private void RequireUseRight(DateTimeOffset now)
    {
        if (Status == ParkingPurchaseStatus.Sold) return;
        if (Status != ParkingPurchaseStatus.ActiveUsage || UsageEndsAt is not { } end || end <= now)
            throw StateChanged();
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
