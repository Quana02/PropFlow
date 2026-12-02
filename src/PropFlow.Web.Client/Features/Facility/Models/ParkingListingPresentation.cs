using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Shared.Forms;

namespace PropFlow.Web.Client.Features.Facility.Models;

internal static class ParkingListingPresentation
{
    public static string Label(string status) => status switch
    {
        ParkingListingStatus.Available => "Trống",
        ParkingListingStatus.Processing => "Đang xử lý",
        ParkingListingStatus.Reserved => "Đang giữ chỗ",
        ParkingListingStatus.Sold => "Đã mua",
        _ => "Chưa xác định"
    };

    public static string Price(decimal? priceVnd) =>
        priceVnd is { } price ? $"{PropFlowMoneyText.Format(price)} ₫" : "Chưa niêm yết";
}
