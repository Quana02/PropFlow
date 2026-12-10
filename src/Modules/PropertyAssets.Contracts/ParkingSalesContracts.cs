namespace PropFlow.Modules.PropertyAssets.Contracts;

public static class ParkingPurchaseStatus
{
    public const string Requested = "REQUESTED";
    public const string Approved = "APPROVED";
    public const string Signing = "SIGNING";
    public const string AwaitingPayment = "AWAITING_PAYMENT";
    public const string Sold = "SOLD";
    public const string ActiveUsage = "ACTIVE_USAGE";
    public const string UsageEnded = "USAGE_ENDED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string Expired = "EXPIRED";
}

public static class ParkingOfferTerms
{
    public const int AnnualMonths = 12;
    public const int MaxLength = 600;
    public const string Default = "Ô được giữ trong 48 giờ kể từ khi đăng ký. Chủ đầu tư xử lý yêu cầu và gửi hợp đồng.";
    public const string DepositPolicy = "Tiền cọc được trừ vào phí hoặc giá phải trả. Nếu giao dịch hết hạn, khoản cọc đã đóng đủ sẽ được giữ lại.";
}
public sealed record BuyParkingSpace(Guid SpaceId, decimal ExpectedPriceVnd, int? ExpectedUsageMonths = null,
    decimal? ExpectedDepositVnd = null, string? ExpectedTerms = null);
public sealed record ConfigureParkingSale(Guid ExpectedVersion, bool Open, int? UsageMonths = null, ParkingOfferDetails? Details = null);
public sealed record ParkingOfferDetails(decimal PriceVnd, string Terms, decimal? DepositVnd = null);
public sealed record UpdateParkingOffer(Guid ExpectedVersion, string Terms, decimal? DepositVnd = null);
public sealed record ParkingPurchaseDecision(string? Reason);
public sealed record ResolveParkingDeposit(decimal RefundVnd, string Reference);
public sealed record ParkingVehicleInput(string Plate);
public sealed record AssignParkingStaff(Guid StaffUserId);
public sealed record ParkingOperationInput(string Kind, string? Note);
public sealed record ParkingStaffOption(Guid UserId, string Name);
public sealed record ParkingPurchaseView(Guid Id, Guid AreaId, Guid SpaceId, string SpaceLabel, Guid ApartmentId,
    string ResidentName, decimal PriceVnd, string Status, DateTimeOffset ExpiresAt, Guid? ContractId, Guid? InvoiceId,
    string? Reason, string? VehiclePlate, Guid? StaffUserId, bool VehicleVerified, bool HandedOver, bool VehicleInside,
    bool CanCancel, bool HasContractDraft, int? UsageMonths = null, DateTimeOffset? UsageStartsAt = null,
    DateTimeOffset? UsageEndsAt = null, DateTimeOffset? PaymentDueAt = null, ParkingUsageRenewalView[]? Renewals = null,
    string Terms = ParkingOfferTerms.Default, decimal? DepositVnd = null, Guid? DepositInvoiceId = null, decimal DepositPaidVnd = 0,
    bool DepositClosed = false, decimal? DepositRefundVnd = null, string? DepositRefundReference = null);
public sealed record ParkingUsageRenewalView(DateTimeOffset StartsAt, DateTimeOffset EndsAt, Guid? InvoiceId, string Status);
