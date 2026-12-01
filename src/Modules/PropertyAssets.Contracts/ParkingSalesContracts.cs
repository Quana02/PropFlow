namespace PropFlow.Modules.PropertyAssets.Contracts;

public static class ParkingPurchaseStatus
{
    public const string Requested = "REQUESTED";
    public const string Approved = "APPROVED";
    public const string Signing = "SIGNING";
    public const string AwaitingPayment = "AWAITING_PAYMENT";
    public const string Sold = "SOLD";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string Expired = "EXPIRED";
}

public sealed record BuyParkingSpace(Guid SpaceId, decimal ExpectedPriceVnd);
public sealed record ConfigureParkingSale(Guid ExpectedVersion, bool Open);
public sealed record ParkingPurchaseDecision(string? Reason);
public sealed record ParkingVehicleInput(string Plate);
public sealed record AssignParkingStaff(Guid StaffUserId);
public sealed record ParkingOperationInput(string Kind, string? Note);
public sealed record ParkingStaffOption(Guid UserId, string Name);
public sealed record ParkingPurchaseView(Guid Id, Guid AreaId, Guid SpaceId, string SpaceLabel, Guid ApartmentId,
    string ResidentName, decimal PriceVnd, string Status, DateTimeOffset ExpiresAt, Guid? ContractId, Guid? InvoiceId,
    string? Reason, string? VehiclePlate, Guid? StaffUserId, bool VehicleVerified, bool HandedOver, bool VehicleInside,
    bool CanCancel, bool HasContractDraft);
