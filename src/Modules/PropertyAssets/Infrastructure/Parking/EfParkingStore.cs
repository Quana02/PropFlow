using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed class EfParkingStore(PropertyAssetsDbContext db, IApartmentResidentRelationshipSource? apartments = null) : IParkingStore
{
    private IQueryable<ParkingArea> ActiveAreas => db.Set<ParkingArea>().Where(area => area.ArchivedAt == null);

    public Task<ParkingAreaSummary[]> ListAsync(CancellationToken ct)=>ActiveAreas.AsNoTracking().OrderBy(x=>x.Name).Take(200)
        .Select(x=>new ParkingAreaSummary(x.Id,x.Name,x.PublishedJson!=null,x.Spaces.Count(s=>!s.Archived),
            x.Spaces.Count(s=>!s.Archived&&s.Status=="AVAILABLE"),x.Spaces.Count(s=>!s.Archived&&s.Status=="IN_USE"),
            x.Spaces.Count(s=>!s.Archived&&s.Status=="MAINTENANCE"))).ToArrayAsync(ct);
    public async Task<ParkingAreaView?> ReadAsync(Guid id,CancellationToken ct)
    {
        var area=await ActiveAreas.AsNoTracking().Include(x=>x.Spaces).SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(area is null)return null;
        var sources=await db.Set<ParkingSource>().AsNoTracking().Where(x=>x.AreaId==id&&(x.Id==area.DraftSourceId||x.Id==area.PublishedSourceId))
            .Select(x=>new ParkingSourceView(x.Id,x.FileName,x.ContentType,x.Page)).ToArrayAsync(ct);
        var published = area.Published;
        var purchases = published is null ? null : await ReadPurchasesAsync(id, ct);
        var spaces = area.Spaces.Where(x => !x.Archived)
            .Select(x => new ParkingSpaceView(x.Id, x.Status, 0, x.PriceVnd, x.ListingStatus, x.IsForSale,
                purchases?.GetValueOrDefault(x.Id)));
        return new(area.Id,area.Name,area.Version,area.Draft,published,sources.SingleOrDefault(x=>x.Id==area.DraftSourceId),
            sources.SingleOrDefault(x=>x.Id==area.PublishedSourceId),NumberSpaces(published, spaces),area.PublishedAt);
    }

    public Task<PublishedParkingAreaSummary[]> ListPublishedAsync(CancellationToken ct) =>
        ActiveAreas.AsNoTracking().Where(area => area.PublishedJson != null)
            .OrderBy(area => area.Name).ThenBy(area => area.Id).Take(200)
            .Select(area => new PublishedParkingAreaSummary(area.Id, area.Name)).ToArrayAsync(ct);

    public async Task<PublishedParkingArea?> ReadPublishedAsync(Guid id, CancellationToken ct, Guid? viewerUserId = null)
    {
        var area = await ActiveAreas.AsNoTracking()
            .Where(area => area.Id == id && area.PublishedJson != null)
            .Select(area => new
            {
                area.Id,
                area.Name,
                area.PublishedJson,
                Spaces = area.Spaces.Where(space => !space.Archived)
                    .Select(space => new ParkingSpaceView(space.Id, space.Status, 0, space.PriceVnd, space.ListingStatus, space.IsForSale, null)).ToArray()
            }).SingleOrDefaultAsync(ct);
        if (area is null) return null;

        var drawing = JsonSerializer.Deserialize<ParkingDrawing>(area.PublishedJson!)!;
        var owned = viewerUserId.HasValue && area.Spaces.Any(space => space.ListingStatus == ParkingListingStatus.Sold)
            ? await ReadPurchasesAsync(id, ct, viewerUserId) : null;
        var spaces = NumberSpaces(drawing, area.Spaces)
            .Select(space => new PublishedParkingSpace(space.Id, space.Number,
                space.ListingStatus == ParkingListingStatus.Sold ? null : space.PriceVnd, space.ListingStatus,
                space.IsForSale && space.Status == "AVAILABLE" && space.ListingStatus == ParkingListingStatus.Available,
                space.ListingStatus == ParkingListingStatus.Sold ? owned?.GetValueOrDefault(space.Id) : null)).ToArray();
        var residentDrawing = new ParkingDrawing(drawing.Width, drawing.Height,
            drawing.Shapes.Where(shape => shape.Kind != "TRACE").ToArray(), InfiniteCanvas: drawing.InfiniteCanvas);
        return new(area.Id, area.Name, residentDrawing, spaces);
    }

    private async Task<Dictionary<Guid, ParkingSpacePurchaseInfo>> ReadPurchasesAsync(Guid areaId, CancellationToken ct,
        Guid? buyerUserId = null)
    {
        var purchases = db.Set<ParkingPurchase>().AsNoTracking().Where(purchase => purchase.AreaId == areaId && purchase.ReleasedAt == null);
        if (buyerUserId is { } buyer)
            purchases = purchases.Where(purchase => purchase.BuyerUserId == buyer && purchase.Status == ParkingPurchaseStatus.Sold);
        var records = await purchases.Select(purchase => new
        {
            purchase.SpaceId, purchase.ResidentName, purchase.ApartmentId, purchase.PriceVnd,
            purchase.VehiclePlate, purchase.SoldAt, purchase.HandedOver
        }).ToArrayAsync(ct);
        var units = apartments is null || records.Length == 0
            ? new Dictionary<Guid, string>()
            : (await apartments.GetApartmentsAsync(records.Select(item => item.ApartmentId).Distinct().ToArray(), ct))
                .ToDictionary(unit => unit.Id, unit => unit.UnitNumber);
        return records.ToDictionary(item => item.SpaceId, item => new ParkingSpacePurchaseInfo(
            item.ResidentName, units.GetValueOrDefault(item.ApartmentId), item.PriceVnd, item.VehiclePlate, item.SoldAt, item.HandedOver));
    }

    private static ParkingSpaceView[] NumberSpaces(ParkingDrawing? drawing, IEnumerable<ParkingSpaceView> spaces)
    {
        if (drawing is null) return [];
        var active = spaces.ToDictionary(space => space.Id);
        var numbered = new List<ParkingSpaceView>();
        foreach (var shape in drawing.Shapes.Where(shape => shape.Kind == "SPACE"))
        {
            if (active.TryGetValue(shape.Id, out var space))
                numbered.Add(space with { Number = numbered.Count + 1 });
        }
        return numbered.ToArray();
    }
    public async Task CreateAsync(ParkingArea area,ParkingAction action,CancellationToken ct)
    {db.Add(area);db.Add(action);await db.SaveChangesAsync(ct);}
    public async Task<ParkingAreaView> ChangeAsync(Guid id,Guid expectedVersion,Action<ParkingArea> change,ParkingAction action,ParkingSource? source,bool revision,CancellationToken ct)
    {
        await CommitChangeAsync(id, expectedVersion, change, action, source, revision, ct);
        return await ReadAsync(id, ct) ?? throw new ParkingFailure(404, "parking_area_not_found", "Không tìm thấy bãi đỗ.");
    }

    public Task ArchiveDraftAsync(Guid id, Guid expectedVersion, ParkingAction action, CancellationToken ct) =>
        CommitChangeAsync(id, expectedVersion, area => area.ArchiveDraft(action.ActorId, action.At), action, null, false, ct);

    private async Task CommitChangeAsync(Guid id, Guid expectedVersion, Action<ParkingArea> change, ParkingAction action,
        ParkingSource? source, bool revision, CancellationToken ct)
    {
        await using var transaction=db.Database.IsRelational()?await db.Database.BeginTransactionAsync(ct):null;
        if(db.Database.IsRelational()) await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-area:"+id}, 8))",ct);
        var area=await ActiveAreas.Include(x=>x.Spaces).SingleOrDefaultAsync(x=>x.Id==id,ct)
            ??throw new ParkingFailure(404,"parking_area_not_found","Không tìm thấy bãi đỗ.");
        if(area.Version!=expectedVersion) throw ParkingWorkspace.Changed();
        change(area);if(source is not null)db.Add(source);db.Add(action);
        if(revision)db.Add(new ParkingRevision(area,action.ActorId,action.At));
        try {await db.SaveChangesAsync(ct);if(transaction is not null)await transaction.CommitAsync(ct);}
        catch(DbUpdateConcurrencyException){throw ParkingWorkspace.Changed();}
        catch(DbUpdateException ex) when(ex.InnerException is Npgsql.PostgresException pg&&pg.SqlState=="23505")
        {throw new ParkingFailure(409,"parking_shape_id_conflict","Mã đối tượng đã tồn tại trong bãi khác. Sao chép đối tượng để tạo mã mới.");}
    }
    public Task<ParkingSource?> SourceAsync(Guid area,Guid id,CancellationToken ct)=>db.Set<ParkingSource>().AsNoTracking()
        .SingleOrDefaultAsync(x=>x.AreaId==area&&x.Id==id&&ActiveAreas.Any(active=>active.Id==x.AreaId),ct);
    public Task<ParkingActionView[]> HistoryAsync(Guid area,int page,CancellationToken ct)=>db.Set<ParkingAction>().AsNoTracking().Where(x=>x.AreaId==area)
        .OrderByDescending(x=>x.At).ThenByDescending(x=>x.Id).Skip((page-1)*20).Take(20)
        .Select(x=>new ParkingActionView(x.Id,x.Action,x.ActorId,x.At,x.SpaceId,x.Note)).ToArrayAsync(ct);
}
