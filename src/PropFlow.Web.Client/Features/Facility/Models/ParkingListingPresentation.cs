using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Shared.Forms;

namespace PropFlow.Web.Client.Features.Facility.Models;

internal static class ParkingListingPresentation
{
    public const string OnSale = "ON_SALE";

    public static bool CanBuy(ParkingSpaceView space) => space.Status == "AVAILABLE" &&
        space.ListingStatus == ParkingListingStatus.Available && space.IsForSale && space.PriceVnd is > 0;

    public static bool CanBuy(PublishedParkingSpace space) =>
        space.ListingStatus == ParkingListingStatus.Available && space.IsForSale && space.PriceVnd is > 0;

    public static string Label(string status) => status switch
    {
        ParkingListingStatus.Available => "Chưa đăng bán",
        OnSale => "Đang đăng bán",
        ParkingListingStatus.Processing or ParkingListingStatus.Reserved => "Đang giữ chỗ",
        ParkingListingStatus.Sold => "Đã mua",
        _ => "Chưa xác định"
    };

    public static string Price(decimal? priceVnd) =>
        priceVnd is { } price ? $"{PropFlowMoneyText.Format(price)} ₫" : "Chưa niêm yết";
}
