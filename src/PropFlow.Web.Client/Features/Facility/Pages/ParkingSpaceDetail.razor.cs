using Microsoft.AspNetCore.Components;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Features.Facility.Models;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Shared.Forms;

namespace PropFlow.Web.Client.Features.Facility.Pages;

public partial class ParkingSpaceDetail
{
    [Parameter] public Guid AreaId { get; set; }
    [Parameter] public Guid SpaceId { get; set; }
    [Inject] private ParkingApi Api { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private readonly CancellationTokenSource lifetime = new();
    private (Guid Area, Guid Space)? loadedRoute;
    private ParkingAreaView? area;
    private ParkingShape? shape;
    private ParkingSpaceView? space;
    private string? error, notice, mapError, offerError, stateError;
    private const string MonthlyPeriod = "month";
    private const string AnnualPeriod = "year";
    private string offerPrice = "", offerDeposit = "", offerTerms = "", rentalPeriod = MonthlyPeriod, monthlyMonths = "1";
    private string operationalState = "AVAILABLE", stateNote = "";
    private bool loading, saving, editingOffer;
    private ElementReference priceInput, depositInput;
    private OfferMode offerMode;

    private enum OfferMode { Rental, Sale, Internal }

    private static readonly (OfferMode Mode, string Icon, string Description)[] ModeChoices =
    [
        (OfferMode.Rental, "calendar_month", "Giá thuê và kỳ thuê"),
        (OfferMode.Sale, "payments", "Giá bán và hợp đồng"),
        (OfferMode.Internal, "lock", "Không giao dịch")
    ];
    private static readonly PropFlowSelectOption[] RentalPeriods =
        [new(MonthlyPeriod, "Theo tháng"), new(AnnualPeriod, $"Theo năm · {ParkingOfferTerms.AnnualMonths} tháng")];
    private static readonly PropFlowSelectOption[] MonthlyTerms = Enumerable.Range(1, ParkingOfferTerms.AnnualMonths - 1)
        .Select(months => new PropFlowSelectOption(months.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{months} tháng")).ToArray();
    private static readonly PropFlowSelectOption[] StateOptions =
        [new("AVAILABLE", "Trống"), new("IN_USE", "Đang sử dụng"), new("MAINTENANCE", "Bảo trì")];
    private string BackPath => $"/operations/parking?area={AreaId}";

    protected override Task OnParametersSetAsync()
    {
        var route = (AreaId, SpaceId);
        if (loadedRoute == route) return Task.CompletedTask;
        loadedRoute = route;
        area = null;
        space = null;
        shape = null;
        return LoadAsync();
    }

    private async Task LoadAsync()
    {
        var route = (AreaId, SpaceId);
        loading = true;
        CancelOffer();
        error = notice = mapError = stateError = null;
        try
        {
            if (!await FetchAsync(route)) return;
            operationalState = space!.Status;
            stateNote = "";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { if (loadedRoute == route) loading = false; }
    }

    private async Task<bool> FetchAsync((Guid Area, Guid Space) route)
    {
        var result = await Api.GetAsync(route.Area, lifetime.Token);
        if (loadedRoute != route) return false;
        if (!result.IsSuccess || result.Data is null)
        {
            error = result.Message ?? "Chưa tải được thông tin ô đỗ.";
            return false;
        }
        if (ApplyArea(result.Data, route.Space)) return true;
        error = "Ô đỗ không còn trong sơ đồ đã xuất bản.";
        return false;
    }

    private bool ApplyArea(ParkingAreaView current, Guid id)
    {
        area = current;
        space = current.Spaces.SingleOrDefault(slot => slot.Id == id);
        shape = current.Published?.Shapes.SingleOrDefault(item => item.Id == id && item.Kind == "SPACE");
        return space is not null && shape is not null;
    }

    private void OpenSpace(Guid? id)
    {
        if (!saving && !loading && id is { } next && next != SpaceId && area?.Spaces.Any(slot => slot.Id == next) == true)
            Navigation.NavigateTo(ParkingListingPresentation.SpacePath(AreaId, next));
    }

    private void ShowMapError(string message) => mapError = message;

    private void EditOffer()
    {
        if (space is not { } slot) return;
        offerMode = GetMode(slot);
        offerPrice = slot.PriceVnd is { } price ? PropFlowMoneyText.Format(price) : "";
        offerDeposit = slot.DepositVnd is { } deposit ? PropFlowMoneyText.Format(deposit) : "";
        offerTerms = slot.Terms;
        rentalPeriod = slot.UsageMonths == ParkingOfferTerms.AnnualMonths ? AnnualPeriod : MonthlyPeriod;
        monthlyMonths = rentalPeriod == MonthlyPeriod && slot.UsageMonths is { } savedMonths
            ? savedMonths.ToString(System.Globalization.CultureInfo.InvariantCulture) : "1";
        offerError = null;
        editingOffer = true;
    }

    private void CancelOffer()
    {
        offerError = null;
        editingOffer = false;
    }

    private Task SaveOfferAsync() => RunSaveAsync(async () =>
    {
        if (area is not { } current || space is not { } slot || !CanEditOffer(slot)) return;
        offerError = null;
        var canChangeMode = CanChangeMode(slot);
        var open = offerMode != OfferMode.Internal;

        ParkingOfferDetails? details = null;
        if (open)
        {
            var price = slot.PriceVnd ?? 0;
            if (canChangeMode && (!ParkingListingPresentation.TryReadPrice(offerPrice, out price) || price <= 0))
            {
                offerError = "Nhập giá lớn hơn 0 bằng số nguyên VND, tối đa 18 chữ số.";
                return;
            }
            decimal? deposit = null;
            if (!string.IsNullOrWhiteSpace(offerDeposit))
            {
                if (!ParkingListingPresentation.TryReadPrice(offerDeposit, out var amount) || amount <= 0 || amount >= price)
                {
                    offerError = "Mức cọc phải lớn hơn 0 và nhỏ hơn giá niêm yết.";
                    return;
                }
                deposit = amount;
            }
            if (string.IsNullOrWhiteSpace(offerTerms) || offerTerms.Trim().Length > ParkingOfferTerms.MaxLength)
            {
                offerError = "Nhập điều khoản niêm yết, tối đa 600 ký tự.";
                return;
            }
            details = new(price, offerTerms.Trim(), deposit);
        }

        int? months = offerMode == OfferMode.Rental
            ? rentalPeriod == AnnualPeriod ? ParkingOfferTerms.AnnualMonths : int.Parse(monthlyMonths, System.Globalization.CultureInfo.InvariantCulture)
            : null;
        var result = canChangeMode
            ? await Api.ConfigureSaleAsync(current.Id, slot.Id, new(current.Version, open, months, details), lifetime.Token)
            : await Api.UpdateOfferAsync(current.Id, slot.Id, new(current.Version, details!.Terms, details.DepositVnd), lifetime.Token);
        if (!result.IsSuccess)
        {
            offerError = result.Message ?? "Chưa lưu được niêm yết.";
            return;
        }
        CancelOffer();
        notice = "Đã lưu niêm yết.";
        await FetchAsync((current.Id, slot.Id));
    });

    private Task SaveStateAsync() => RunSaveAsync(async () =>
    {
        if (area is not { } current || space is not { } slot) return;
        stateError = null;
        var target = OperationTarget(slot);
        var result = await Api.StateAsync(current.Id, slot.Id, new(current.Version, target, stateNote.Trim()), lifetime.Token);
        if (!result.IsSuccess || result.Data is null)
        {
            stateError = result.Message ?? "Chưa cập nhật được trạng thái vận hành.";
            return;
        }
        ApplyArea(result.Data, slot.Id);
        operationalState = space!.Status;
        stateNote = "";
        notice = "Đã cập nhật trạng thái vận hành.";
    });

    private async Task RunSaveAsync(Func<Task> action)
    {
        if (saving || loading) return;
        notice = error = null;
        saving = true;
        try { await action(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { saving = false; }
    }

    private static OfferMode GetMode(ParkingSpaceView slot) =>
        !slot.IsForSale ? OfferMode.Internal : slot.UsageMonths.HasValue ? OfferMode.Rental : OfferMode.Sale;
    private static bool CanChangeMode(ParkingSpaceView slot) =>
        slot.ListingStatus is ParkingListingStatus.Available or ParkingListingStatus.Processing;
    private static bool CanEditOffer(ParkingSpaceView slot) =>
        CanChangeMode(slot) || slot.ListingStatus == ParkingListingStatus.Reserved && slot.IsForSale;
    private static bool MaintenanceOnly(ParkingSpaceView slot) =>
        slot.ListingStatus is ParkingListingStatus.Sold or ParkingListingStatus.AssignedUsage;
    private string OperationTarget(ParkingSpaceView slot) =>
        MaintenanceOnly(slot) && slot.Status != "MAINTENANCE" ? "MAINTENANCE" : operationalState;
    private static readonly PropFlowSelectOption[] AllocatedMaintenanceOptions =
        [new("MAINTENANCE", "Bảo trì"), new("AVAILABLE", "Kết thúc bảo trì")];
    private static string MilestoneLabel(ParkingReservationStep step) => step switch
    {
        ParkingReservationStep.Deposit => "Hạn thanh toán tiền cọc",
        ParkingReservationStep.Payment => "Hạn thanh toán hóa đơn",
        ParkingReservationStep.Balance => "Hạn thanh toán phần còn lại",
        ParkingReservationStep.Signature => "Hạn ký hợp đồng",
        ParkingReservationStep.Settlement => "Bước tiếp theo",
        _ => "Hạn giữ chỗ"
    };
    private static string MilestoneValue(ParkingReservationMilestone milestone) => milestone.Deadline is { } deadline
        ? FormatParkingTime(deadline)
        : milestone.DueDate is { } date ? date.ToString("dd/MM/yyyy")
        : milestone.Step == ParkingReservationStep.Settlement ? "Đã thanh toán · Chờ cập nhật giao dịch" : "Chưa có hạn trên hóa đơn";
    private static string FormatParkingTime(DateTimeOffset date) => date.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm 'UTC+7'");
    private static string FormatParkingDate(DateTimeOffset date) => date.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy");
    private static string ModeLabel(OfferMode mode) => mode switch
    {
        OfferMode.Rental => "Cho thuê",
        OfferMode.Sale => "Cho bán",
        _ => "Nội bộ"
    };
    private static string StateLabel(string status) => StateOptions.FirstOrDefault(option => option.Value == status)?.Label ?? status;
    private static string ListingLabel(ParkingSpaceView slot) => ParkingListingPresentation.CanBuy(slot)
        ? "Đang niêm yết"
        : slot.ListingStatus == ParkingListingStatus.Available && slot.IsForSale
            ? "Tạm ngưng nhận yêu cầu"
            : ParkingListingPresentation.Label(slot.ListingStatus);

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
