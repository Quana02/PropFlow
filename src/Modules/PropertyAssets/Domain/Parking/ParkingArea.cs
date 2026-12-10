using System.Text.Json;
using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Modules.PropertyAssets.Domain.Parking;

public sealed class ParkingArea
{
    private ParkingArea() { }
    public ParkingArea(string name, Guid actor, DateTimeOffset now) { Rename(name); Id=Guid.NewGuid(); Version=Guid.NewGuid(); UpdatedAt=now; UpdatedBy=actor; }
    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public Guid Version { get; private set; }
    public string DraftJson { get; private set; } = JsonSerializer.Serialize(ParkingDrawing.Empty);
    public string? PublishedJson { get; private set; }
    public Guid? DraftSourceId { get; private set; }
    public Guid? PublishedSourceId { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid UpdatedBy { get; private set; }
    public List<ParkingSpace> Spaces { get; private set; } = [];
    public ParkingDrawing Draft => JsonSerializer.Deserialize<ParkingDrawing>(DraftJson)!;
    public ParkingDrawing? Published => PublishedJson is null ? null : JsonSerializer.Deserialize<ParkingDrawing>(PublishedJson);
    public void Save(string name, ParkingDrawing drawing, Guid actor, DateTimeOffset now)
    { Rename(name); DraftJson=JsonSerializer.Serialize(ParkingDrawingRules.Validate(drawing)); Touch(actor,now); }
    public void Import(Guid source, ParkingDrawing? drawing, Guid actor, DateTimeOffset now)
    {
        DraftSourceId=source;
        if(drawing is not null) DraftJson=JsonSerializer.Serialize(ParkingDrawingRules.Validate(drawing));
        Touch(actor,now);
    }
    public void Publish(Guid actor, DateTimeOffset now)
    {
        var drawing=ParkingDrawingRules.Validate(Draft,true); var liveIds=drawing.Shapes.Where(x=>x.Kind=="SPACE").Select(x=>x.Id).ToHashSet();
        if (Spaces.Any(space => !space.Archived && !liveIds.Contains(space.Id) && space.ProtectedByPurchase))
            throw new ParkingFailure(409, "parking_purchase_protected", "Không thể bỏ ô đã giữ chỗ hoặc đã bán khỏi sơ đồ.");
        if(Spaces.Any(x=>!x.Archived&&!liveIds.Contains(x.Id)&&x.Status!="AVAILABLE"))
            throw new ParkingFailure(409,"parking_space_in_use","Không được bỏ ô đang sử dụng hoặc bảo trì. Chuyển ô về trống trước khi bỏ khỏi sơ đồ.");
        foreach(var space in Spaces) space.Archive(!liveIds.Contains(space.Id));
        foreach(var id in liveIds) if(Spaces.All(x=>x.Id!=id)) Spaces.Add(new(id,Id));
        PublishedJson=JsonSerializer.Serialize(drawing); PublishedSourceId=DraftSourceId; PublishedAt=now; Touch(actor,now);
    }
    public void RemovePublishedDrawing(Guid actor, DateTimeOffset now)
    {
        if (PublishedJson is null)
            throw new ParkingFailure(404, "parking_published_drawing_not_found", "Bãi đỗ chưa có sơ đồ đã xuất bản.");
        if (Spaces.Any(space => !space.Archived && space.ProtectedByPurchase))
            throw new ParkingFailure(409, "parking_purchase_protected", "Còn ô đã giữ chỗ hoặc đã bán trên sơ đồ.");
        if (Spaces.Any(space => !space.Archived && space.Status != "AVAILABLE"))
            throw new ParkingFailure(409, "parking_space_in_use", "Chuyển các ô đang sử dụng hoặc bảo trì về Trống trước khi xóa sơ đồ.");

        foreach (var space in Spaces)
            space.Archive(true);

        PublishedJson = null;
        PublishedSourceId = null;
        PublishedAt = null;
        Touch(actor, now);
    }
    public void ArchiveDraft(Guid actor, DateTimeOffset now)
    {
        if (PublishedJson is not null)
            throw new ParkingFailure(409, "parking_draft_published", "Bãi đỗ còn sơ đồ đã xuất bản. Hãy gỡ sơ đồ đã xuất bản trước khi xóa bản nháp.");

        ArchivedAt = now;
        Touch(actor, now);
    }
    public void ChangeSpace(Guid id, string status, Guid actor, DateTimeOffset now, bool assignedUsage = false)
    {
        var space = PublishedSpace(id);
        var completingMaintenance = space.Status == "MAINTENANCE" && status == "AVAILABLE";
        if (status != "MAINTENANCE" && !completingMaintenance && (space.ListingStatus == ParkingListingStatus.Sold || assignedUsage))
            throw new ParkingFailure(409, "parking_allocated_maintenance_only", "Ô đã mua hoặc đang được thuê chỉ có thể đánh dấu hoặc kết thúc bảo trì.");
        space.Change(status);
        Touch(actor,now);
    }
    public void UpdateSpaceListing(Guid id, decimal? priceVnd, string listingStatus, Guid actor, DateTimeOffset now)
    {
        PublishedSpace(id).UpdateListing(priceVnd, listingStatus);
        Touch(actor, now);
    }

    public void UpdatePublishedPrices(decimal priceVnd, Guid actor, DateTimeOffset now)
    {
        ParkingSpace.ValidatePrice(priceVnd);
        var active = Spaces.Where(space => !space.Archived && !space.ProtectedByPurchase).ToArray();
        if (PublishedJson is null || active.Length == 0)
            throw new ParkingFailure(409, "parking_prices_no_spaces", "Không có ô đủ điều kiện cập nhật giá.");

        foreach (var space in active)
            space.SetPrice(priceVnd);
        Touch(actor, now);
    }

    internal ParkingSpace PublishedSpace(Guid id) =>
        Spaces.SingleOrDefault(space => space.Id == id && !space.Archived)
        ?? throw new ParkingFailure(404, "parking_space_not_found", "Không tìm thấy ô đỗ trên sơ đồ đang sử dụng.");
    private void Rename(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Trim().Length>120) throw new ParkingFailure(400,"parking_name_invalid","Tên bãi đỗ cần từ 1 đến 120 ký tự.");
        Name=name.Trim().Normalize();
    }
    internal void Touch(Guid actor,DateTimeOffset now) { Version=Guid.NewGuid();UpdatedAt=now;UpdatedBy=actor; }
}
public sealed class ParkingSpace
{
    private ParkingSpace() { }
    public ParkingSpace(Guid id,Guid area) {Id=id;AreaId=area;}
    public Guid Id {get;private set;}
    public Guid AreaId {get;private set;}
    public string Status {get;private set;}="AVAILABLE";
    public decimal? PriceVnd { get; private set; }
    public string ListingStatus { get; private set; } = ParkingListingStatus.Available;
    public bool Archived {get;private set;}
    public bool IsForSale { get; private set; }
    public int? UsageMonths { get; private set; }
    public string Terms { get; private set; } = ParkingOfferTerms.Default;
    public decimal? DepositVnd { get; private set; }
    internal bool ProtectedByPurchase => ListingStatus is ParkingListingStatus.Reserved or ParkingListingStatus.Sold;
    internal void Archive(bool archived) {Archived=archived;}
    internal void Change(string status)
    {
        if(!ParkingDrawingRules.States.Contains(status)) throw new ParkingFailure(400,"parking_state_invalid","Trạng thái ô đỗ không hợp lệ.");
        Status=status;
    }
    internal void UpdateListing(decimal? priceVnd, string listingStatus)
    {
        if (listingStatus is not (ParkingListingStatus.Available or ParkingListingStatus.Processing or ParkingListingStatus.Reserved or ParkingListingStatus.Sold))
            throw new ParkingFailure(400, "parking_listing_status_invalid", "Trạng thái hiển thị của ô đỗ không hợp lệ.");
        if (ProtectedByPurchase || listingStatus != ListingStatus)
            throw new ParkingFailure(409, "parking_purchase_protected", "Trạng thái giữ chỗ và đã bán chỉ đổi theo nghiệp vụ mua.");
        ValidatePrice(priceVnd);
        SetPrice(priceVnd);
        ListingStatus = listingStatus;
    }

    internal void SetPrice(decimal? priceVnd)
    {
        if (IsForSale && (priceVnd is null or <= 0))
            throw new ParkingFailure(400, "parking_sale_price_required", "Ô đang mở bán phải có giá lớn hơn 0.");
        ValidateDeposit(DepositVnd, priceVnd);
        PriceVnd = priceVnd;
    }

    internal void SetOffer(string terms, decimal? deposit) => SetOffer(terms, deposit, PriceVnd);

    private void SetOffer(string terms, decimal? deposit, decimal? price)
    {
        var text = terms?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > ParkingOfferTerms.MaxLength)
            throw new ParkingFailure(400, "parking_terms_invalid", "Nhập điều khoản ô đỗ, tối đa 600 ký tự.");
        ValidatePrice(price);
        ValidateDeposit(deposit, price);
        PriceVnd = price;
        Terms = text;
        DepositVnd = deposit;
    }

    private static void ValidateDeposit(decimal? deposit, decimal? price)
    {
        if (deposit is { } value && (price is null || value <= 0 || value >= price || decimal.Truncate(value) != value))
            throw new ParkingFailure(400, "parking_deposit_invalid", "Tiền cọc phải là số nguyên VND lớn hơn 0 và nhỏ hơn phí hoặc giá niêm yết.");
    }

    internal void SetSale(bool open, int? usageMonths = null, ParkingOfferDetails? details = null)
    {
        if (ProtectedByPurchase || !open && ListingStatus != ParkingListingStatus.Available)
            throw new ParkingFailure(409, "parking_sale_unavailable", "Chỉ cấu hình mở bán cho ô có trạng thái Trống.");
        if (open && ((details?.PriceVnd ?? PriceVnd) is null or <= 0))
            throw new ParkingFailure(400, "parking_sale_price_required", "Đặt giá lớn hơn 0 trước khi mở bán.");
        if (usageMonths is < 1 or > ParkingOfferTerms.AnnualMonths)
            throw new ParkingFailure(400, "parking_usage_period_invalid", "Chọn kỳ thuê từ 1 đến 12 tháng.");
        if (open && details is not null)
            SetOffer(details.Terms, details.DepositVnd, details.PriceVnd);
        IsForSale = open;
        UsageMonths = open ? usageMonths : null;
        if (open) ListingStatus = ParkingListingStatus.Available;
    }

    internal void Reserve(decimal expectedPrice)
    {
        if (!IsForSale || ListingStatus != ParkingListingStatus.Available || Status != "AVAILABLE")
            throw new ParkingFailure(409, "parking_sale_unavailable", "Ô đỗ hiện không thể giữ chỗ.");
        if (PriceVnd != expectedPrice || expectedPrice <= 0)
            throw new ParkingFailure(409, "parking_price_changed", "Giá đã thay đổi. Vui lòng tải lại sơ đồ.");
        ListingStatus = ParkingListingStatus.Reserved;
    }

    internal void FinishReservation(bool sold)
    {
        if (ListingStatus != ParkingListingStatus.Reserved)
            throw new ParkingFailure(409, "parking_sale_unavailable", "Ô đỗ không còn ở trạng thái giữ chỗ.");
        ListingStatus = sold ? ParkingListingStatus.Sold : ParkingListingStatus.Available;
    }

    internal static void ValidatePrice(decimal? priceVnd)
    {
        if (priceVnd is { } price && (price < 0 || price > 999_999_999_999_999_999m || price != decimal.Truncate(price)))
            throw new ParkingFailure(400, "parking_price_invalid", "Nhập giá ô đỗ bằng số nguyên VND không âm và tối đa 18 chữ số.");
    }
}
public sealed class ParkingSource
{
    private ParkingSource() { }
    public ParkingSource(Guid area,string name,string mime,int page,byte[] bytes)
    { Id=Guid.NewGuid();AreaId=area;FileName=name;ContentType=mime;Page=page;Content=bytes; }
    public Guid Id {get;private set;}
    public Guid AreaId {get;private set;}
    public string FileName {get;private set;}="";
    public string ContentType {get;private set;}="";
    public int Page {get;private set;}
    public byte[] Content {get;private set;}=[];
}
public sealed class ParkingAction
{
    private ParkingAction() { }
    public ParkingAction(Guid area,string action,Guid actor,DateTimeOffset at,Guid? space=null,string note="")
    {Id=Guid.NewGuid();AreaId=area;Action=action;ActorId=actor;At=at;SpaceId=space;Note=note;}
    public Guid Id {get;private set;}
    public Guid AreaId {get;private set;}
    public string Action {get;private set;}="";
    public Guid ActorId {get;private set;}
    public DateTimeOffset At {get;private set;}
    public Guid? SpaceId {get;private set;}
    public string Note {get;private set;}="";
}
public sealed class ParkingRevision
{
    private ParkingRevision() { }
    public ParkingRevision(ParkingArea area,Guid actor,DateTimeOffset now)
    {Id=Guid.NewGuid();AreaId=area.Id;DrawingJson=area.PublishedJson!;SourceId=area.PublishedSourceId;PublishedBy=actor;PublishedAt=now;}
    public Guid Id {get;private set;}
    public Guid AreaId {get;private set;}
    public string DrawingJson {get;private set;}="";
    public Guid? SourceId {get;private set;}
    public Guid PublishedBy {get;private set;}
    public DateTimeOffset PublishedAt {get;private set;}
}
