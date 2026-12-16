namespace PropFlow.Modules.PropertyAssets.Contracts;

// User-approved FE-04 scope extension: parking diagrams and manual space management, without vehicles.
// Optional clockwise convex outline in local 0..1 coordinates. Old rectangular drafts remain readable.
public sealed record ParkingPoint(double X, double Y);
public sealed record ParkingShape(Guid Id, string Kind, string Label, double X, double Y, double Width, double Height, double Rotation = 0, ParkingPoint[]? Outline = null, ParkingPoint[][]? Contours = null, bool NeedsReview = false, ParkingPoint[]? ControlPoints = null);
public sealed record ParkingScale(ParkingPoint Start, ParkingPoint End, double Length, string Unit, bool Confirmed = true);
public sealed record ParkingDigitizationInfo(int SourceWidth, int SourceHeight, int Threshold, int Candidates, double RetainedInkRatio);
public sealed record ParkingGeometryIssue(string Code, string Message, Guid[] ShapeIds);
// Measurements describe the recognition snapshot, never an accuracy percentage or approval.
public sealed record ParkingRecognitionReview(int CheckedObjects, int SourceCheckedObjects, int RefinedObjects, int UnreadRegions, ParkingGeometryIssue[] Issues, bool Stale = false);
public sealed record ParkingDrawing(int Width, int Height, ParkingShape[] Shapes, ParkingScale? Scale = null, ParkingDigitizationInfo? Digitization = null, bool InfiniteCanvas = false, ParkingRecognitionReview? RecognitionReview = null)
{
    // Manual diagrams start in centimetres: 100 coordinate steps represent one metre.
    public static ParkingDrawing Empty => new(1600, 1000, [], new(new(0,0),new(100,0),1,"m"), InfiniteCanvas:true);
}
public sealed record ParkingSourceView(Guid Id, string FileName, string ContentType, int Page);
public static class ParkingListingStatus
{
    public const string Available = "AVAILABLE";
    public const string Processing = "PROCESSING";
    public const string Reserved = "RESERVED";
    public const string Sold = "SOLD";
    public const string AssignedUsage = "ASSIGNED_USAGE";
}

public enum ParkingReservationStep { Hold, Deposit, Payment, Balance, Signature, Settlement }
public sealed record ParkingReservationMilestone(ParkingReservationStep Step, DateTimeOffset? Deadline = null, DateOnly? DueDate = null);
public sealed record ParkingRenewalPeriod(DateTimeOffset StartsAt, DateTimeOffset EndsAt, DateTimeOffset? ConfirmedAt);
public sealed record ResidentParkingRight(Guid Id, Guid AreaId, string AreaName, Guid SpaceId, string SpaceLabel,
    string? ApartmentNumber, string Status, int? UsageMonths, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    ParkingRenewalPeriod[] Renewals);
public sealed record ParkingResidentView(Guid ResidentId, string ResidentName, ResidentParkingRight[] Rights);
public sealed record ParkingResidentsPage(ParkingResidentView[] Items, int Page, int TotalPages, int TotalResidents, string? TimeZoneId = null);
public sealed record ParkingSpaceUsageView(Guid SpaceId, Guid AreaId, string AreaName, string SpaceLabel, ParkingResidentView[] Residents);
public sealed record ParkingSpaceUsagePage(ParkingSpaceUsageView[] Items, int Page, int TotalPages, int TotalSpaces, string? TimeZoneId = null);

public static class ParkingUsageType
{
    public const string Rent = "RENT";
    public const string Purchase = "PURCHASE";
}
public sealed record ParkingSpacePurchaseInfo(string BuyerName, string? ApartmentNumber, decimal AgreedPriceVnd,
    DateTimeOffset? SoldAt, DateTimeOffset? UsageEndsAt = null,
    ParkingReservationMilestone? NextMilestone = null, DateTimeOffset? UsageStartsAt = null,
    ParkingRenewalPeriod[]? RenewalHistory = null);
public sealed record ParkingSpaceView(Guid Id, string Status, int Number = 0, decimal? PriceVnd = null,
    string ListingStatus = ParkingListingStatus.Available, bool IsForSale = false, ParkingSpacePurchaseInfo? Purchase = null, int? UsageMonths = null,
    string Terms = ParkingOfferTerms.Default, decimal? DepositVnd = null);
public sealed record PublishedParkingAreaSummary(Guid Id, string Name);
public sealed record PublishedParkingSpace(Guid Id, int Number, decimal? PriceVnd, string ListingStatus,
    bool IsForSale = false, ParkingSpacePurchaseInfo? Purchase = null, int? UsageMonths = null,
    string Terms = ParkingOfferTerms.Default, decimal? DepositVnd = null);
public sealed record PublishedParkingArea(Guid Id, string Name, ParkingDrawing Drawing, PublishedParkingSpace[] Spaces);
public sealed record ParkingActionView(Guid Id, string Action, Guid ActorId, DateTimeOffset At, Guid? SpaceId, string Note);
public sealed record ParkingAreaSummary(Guid Id, string Name, bool Published, int Total, int Available, int InUse, int Maintenance);
public sealed record ParkingAreaView(Guid Id, string Name, Guid Version, ParkingDrawing Draft, ParkingDrawing? Published,
    ParkingSourceView? DraftSource, ParkingSourceView? PublishedSource, ParkingSpaceView[] Spaces, DateTimeOffset? PublishedAt);
public sealed record CreateParkingArea(string Name);
public sealed record SaveParkingDrawing(Guid ExpectedVersion, string Name, ParkingDrawing Drawing);
public sealed record PublishParkingDrawing(Guid ExpectedVersion);
public sealed record RecognizeParkingDrawing(Guid ExpectedVersion);
public sealed record ChangeParkingSpace(Guid ExpectedVersion, string Status, string Note);
public sealed record UpdateParkingSpaceListing(Guid ExpectedVersion, decimal? PriceVnd, string ListingStatus);
public sealed record UpdateParkingAreaPrices(Guid ExpectedVersion, decimal? PriceVnd);
public sealed record ParkingImportResult(ParkingAreaView Area, bool Recognized, string Message, ParkingDrawing? ReviewDrawing = null, bool LocalPreview = false);
