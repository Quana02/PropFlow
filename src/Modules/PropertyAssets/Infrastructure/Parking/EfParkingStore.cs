using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed class EfParkingStore(PropertyAssetsDbContext db, IApartmentResidentRelationshipSource? apartments = null,
    IParkingInvoiceProgressSource? invoiceProgress = null) : IParkingStore
{
    private const int UsagePageSize = 20;
    private const int AreaUsagePageSize = 8;
    private IQueryable<ParkingArea> ActiveAreas => db.Set<ParkingArea>().Where(area => area.ArchivedAt == null);
    private IQueryable<ParkingPurchase> UsageRights => db.Set<ParkingPurchase>().AsNoTracking().Where(item =>
        item.Status == ParkingPurchaseStatus.Sold || item.Status == ParkingPurchaseStatus.ActiveUsage ||
        item.Status == ParkingPurchaseStatus.UsageEnded);

    public async Task<ParkingResidentsPage> ReadResidentsAsync(Guid? residentId, string? search, int page, CancellationToken ct)
    {
        var rights = UsageRights;
        if (residentId is { } id) rights = rights.Where(item => item.ResidentId == id);
        if (!string.IsNullOrEmpty(search))
        {
            var term = search.ToLowerInvariant();
            var matches = rights.Where(item => item.ResidentName.ToLower().Contains(term)).Select(item => item.ResidentId);
            rights = rights.Where(item => matches.Contains(item.ResidentId));
        }

        var residents = rights.GroupBy(item => item.ResidentId).Select(group => new
        {
            Id = group.Key,
            Name = group.Min(item => item.ResidentName)
        });
        var total = await residents.CountAsync(ct);
        var totalPages = Math.Max(1, (total + UsagePageSize - 1) / UsagePageSize);
        var currentPage = Math.Clamp(page, 1, totalPages);
        if (total == 0) return new([], currentPage, totalPages, total);

        var ids = await residents.OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Skip((currentPage - 1) * UsagePageSize).Take(UsagePageSize).Select(item => item.Id).ToArrayAsync(ct);
        var entries = await ReadUsageEntriesAsync(rights.Where(item => ids.Contains(item.ResidentId)), ct);
        var byResident = entries.ToLookup(item => item.ResidentId);
        return new(ids.Where(byResident.Contains).Select(id => ResidentView(byResident[id])).ToArray(), currentPage, totalPages, total);
    }

    public async Task<ParkingSpaceUsagePage> ReadSpaceUsageAsync(string? search, int page, CancellationToken ct,
        Guid? areaId = null, DateTimeOffset? from = null, DateTimeOffset? until = null, bool? isRental = null)
    {
        var rights = UsageRights;
        if (isRental is { } rental)
            rights = rights.Where(right => (right.UsageMonths != null) == rental);
        if (from is { } first)
            rights = rights.Where(right => right.UsageMonths == null ? right.SoldAt >= first : right.UsageEndsAt > first);
        if (until is { } after)
            rights = rights.Where(right => (right.UsageMonths == null ? right.SoldAt : right.UsageStartsAt) < after);
        if (areaId is { } selectedArea)
            return await ReadAreaSpaceUsageAsync(selectedArea, rights.Where(right => right.AreaId == selectedArea), search, page,
                from.HasValue || until.HasValue || isRental.HasValue, ct);

        var catalog = from right in rights
            join area in db.Set<ParkingArea>().AsNoTracking() on right.AreaId equals area.Id
            select new { right.SpaceId, right.SpaceLabel, AreaName = area.Name };
        if (!string.IsNullOrEmpty(search))
        {
            var term = search.ToLowerInvariant();
            catalog = catalog.Where(item => item.AreaName.ToLower().Contains(term) || item.SpaceLabel.ToLower().Contains(term));
        }

        var spaces = catalog.GroupBy(item => new { item.SpaceId, item.AreaName }).Select(group => new
        {
            group.Key.SpaceId,
            group.Key.AreaName,
            SortLabel = group.Min(item => item.SpaceLabel)
        });
        var total = await spaces.CountAsync(ct);
        var totalPages = Math.Max(1, (total + UsagePageSize - 1) / UsagePageSize);
        var currentPage = Math.Clamp(page, 1, totalPages);
        if (total == 0) return new([], currentPage, totalPages, total);

        var ids = await spaces.OrderBy(item => item.AreaName).ThenBy(item => item.SortLabel).ThenBy(item => item.SpaceId)
            .Skip((currentPage - 1) * UsagePageSize).Take(UsagePageSize).Select(item => item.SpaceId).ToArrayAsync(ct);
        var entries = await ReadUsageEntriesAsync(rights.Where(item => ids.Contains(item.SpaceId)), ct);
        var bySpace = entries.ToLookup(item => item.Right.SpaceId);
        var results = ids.Where(bySpace.Contains).Select(id =>
        {
            var records = bySpace[id];
            var latest = records.First().Right;
            return new ParkingSpaceUsageView(id, latest.AreaId, latest.AreaName, latest.SpaceLabel,
                records.GroupBy(item => item.ResidentId).Select(ResidentView).ToArray());
        }).ToArray();
        return new(results, currentPage, totalPages, total);
    }

    private async Task<ParkingSpaceUsagePage> ReadAreaSpaceUsageAsync(Guid areaId, IQueryable<ParkingPurchase> rights,
        string? search, int page, bool requireMatchingUsage, CancellationToken ct)
    {
        var area = await db.Set<ParkingArea>().AsNoTracking().Where(item => item.Id == areaId)
            .Select(item => new { item.Name, PublishedJson = item.ArchivedAt == null ? item.PublishedJson : null })
            .SingleOrDefaultAsync(ct);
        if (area is null) return new([], 1, 1, 0);

        var drawing = area.PublishedJson is { } json ? JsonSerializer.Deserialize<ParkingDrawing>(json) : null;
        var published = (drawing?.Shapes ?? []).Where(shape => shape.Kind == "SPACE").ToDictionary(shape => shape.Id, shape => shape.Label);
        var matchingPublished = published.Where(item => string.IsNullOrEmpty(search) ||
            item.Value.Contains(search, StringComparison.OrdinalIgnoreCase)).Select(item => item.Key).ToArray();
        var matchingRights = rights;
        if (!string.IsNullOrEmpty(search))
        {
            var term = search.ToLowerInvariant();
            matchingRights = rights.Where(item => matchingPublished.Contains(item.SpaceId) || item.SpaceLabel.ToLower().Contains(term));
        }

        var recorded = await matchingRights.GroupBy(item => item.SpaceId)
            .Select(group => new { Id = group.Key, Label = group.Min(item => item.SpaceLabel) }).ToArrayAsync(ct);
        var slots = recorded.ToDictionary(item => item.Id, item => published.GetValueOrDefault(item.Id, item.Label));
        if (!requireMatchingUsage)
            foreach (var id in matchingPublished) slots.TryAdd(id, published[id]);

        var total = slots.Count;
        var totalPages = Math.Max(1, (total + AreaUsagePageSize - 1) / AreaUsagePageSize);
        var currentPage = Math.Clamp(page, 1, totalPages);
        var visible = slots.OrderBy(slot => slot.Value, StringComparer.OrdinalIgnoreCase).ThenBy(slot => slot.Key)
            .Skip((currentPage - 1) * AreaUsagePageSize).Take(AreaUsagePageSize).ToArray();
        if (visible.Length == 0) return new([], currentPage, totalPages, total);

        var ids = visible.Select(slot => slot.Key).ToArray();
        var entries = await ReadUsageEntriesAsync(rights.Where(item => ids.Contains(item.SpaceId)), ct);
        var bySpace = entries.ToLookup(item => item.Right.SpaceId);
        var results = visible.Select(slot => new ParkingSpaceUsageView(slot.Key, areaId, area.Name, slot.Value,
            bySpace[slot.Key].GroupBy(item => item.ResidentId).Select(ResidentView).ToArray())).ToArray();
        return new(results, currentPage, totalPages, total);
    }

    private async Task<ParkingUsageEntry[]> ReadUsageEntriesAsync(IQueryable<ParkingPurchase> rights, CancellationToken ct)
    {
        var entries = await (from right in rights
            join area in db.Set<ParkingArea>().AsNoTracking() on right.AreaId equals area.Id
            orderby right.CreatedAt descending, right.Id
            select new
            {
                right.Id, right.ResidentId, right.ResidentName, right.ApartmentId, right.AreaId, AreaName = area.Name,
                right.SpaceId, right.SpaceLabel, right.Status, right.UsageMonths,
                StartsAt = right.UsageStartsAt ?? right.SoldAt, EndsAt = right.UsageEndsAt
            }).ToArrayAsync(ct);
        var rentalIds = entries.Where(item => item.UsageMonths.HasValue).Select(item => item.Id).ToArray();
        var renewals = await ReadRenewalHistoryAsync(rentalIds, ct);
        var units = apartments is null || entries.Length == 0
            ? new Dictionary<Guid, string>()
            : (await apartments.GetApartmentsAsync(entries.Select(item => item.ApartmentId).Distinct().ToArray(), ct))
                .ToDictionary(unit => unit.Id, unit => unit.UnitNumber);
        return entries.Select(item => new ParkingUsageEntry(item.ResidentId, item.ResidentName,
            new ResidentParkingRight(item.Id, item.AreaId, item.AreaName, item.SpaceId,
                item.SpaceLabel, units.GetValueOrDefault(item.ApartmentId), item.Status, item.UsageMonths, item.StartsAt, item.EndsAt,
                item.EndsAt is { } end && renewals.TryGetValue(item.Id, out var periods)
                    ? periods.Where(period => period.EndsAt <= end).ToArray() : []))).ToArray();
    }

    private static ParkingResidentView ResidentView(IEnumerable<ParkingUsageEntry> entries)
    {
        var records = entries.ToArray();
        return new(records[0].ResidentId, records[0].ResidentName, records.Select(item => item.Right).ToArray());
    }

    private sealed record ParkingUsageEntry(Guid ResidentId, string ResidentName, ResidentParkingRight Right);

    public Task<ParkingAreaSummary[]> ListAsync(CancellationToken ct, bool includeUsageHistory = false)
    {
        var recordedAreas = UsageRights.Select(right => right.AreaId);
        var areas = includeUsageHistory
            ? db.Set<ParkingArea>().Where(area => area.ArchivedAt == null || recordedAreas.Contains(area.Id))
            : ActiveAreas;
        return areas.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).Take(200)
            .Select(x => new ParkingAreaSummary(x.Id, x.Name, x.PublishedJson != null, x.Spaces.Count(s => !s.Archived),
                x.Spaces.Count(s => !s.Archived && s.Status == "AVAILABLE"), x.Spaces.Count(s => !s.Archived && s.Status == "IN_USE"),
                x.Spaces.Count(s => !s.Archived && s.Status == "MAINTENANCE"))).ToArrayAsync(ct);
    }
    public async Task<ParkingAreaView?> ReadAsync(Guid id,CancellationToken ct)
    {
        var area=await ActiveAreas.AsNoTracking().Include(x=>x.Spaces).SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(area is null)return null;
        var sources=await db.Set<ParkingSource>().AsNoTracking().Where(x=>x.AreaId==id&&(x.Id==area.DraftSourceId||x.Id==area.PublishedSourceId))
            .Select(x=>new ParkingSourceView(x.Id,x.FileName,x.ContentType,x.Page)).ToArrayAsync(ct);
        var published = area.Published;
        var purchases = published is null ? null : await ReadPurchasesAsync(id, ct);
        var spaces = area.Spaces.Where(x => !x.Archived).Select(x =>
        {
            var assignment = purchases?.GetValueOrDefault(x.Id);
            var status = assignment?.UsageEndsAt is not null ? ParkingListingStatus.AssignedUsage : x.ListingStatus;
            return new ParkingSpaceView(x.Id, x.Status, 0, x.PriceVnd, status, x.IsForSale, assignment, x.UsageMonths, x.Terms, x.DepositVnd);
        });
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
                    .Select(space => new ParkingSpaceView(space.Id, space.Status, 0, space.PriceVnd, space.ListingStatus,
                        space.IsForSale, null, space.UsageMonths, space.Terms, space.DepositVnd)).ToArray()
            }).SingleOrDefaultAsync(ct);
        if (area is null) return null;

        var drawing = JsonSerializer.Deserialize<ParkingDrawing>(area.PublishedJson!)!;
        var owned = viewerUserId.HasValue ? await ReadPurchasesAsync(id, ct, viewerUserId) : null;
        var occupied = await db.Set<ParkingPurchase>().AsNoTracking().Where(p => p.AreaId == id && p.ReleasedAt == null && p.UsageEndsAt != null)
            .Select(p => p.SpaceId).ToListAsync(ct);
        var occupiedIds = occupied.ToHashSet();
        var spaces = NumberSpaces(drawing, area.Spaces)
            .Select(space =>
            {
                var status = occupiedIds.Contains(space.Id) ? ParkingListingStatus.AssignedUsage : space.ListingStatus;
                var assigned = status is ParkingListingStatus.Sold or ParkingListingStatus.AssignedUsage;
                var canApply = space.IsForSale && space.Status == "AVAILABLE" && status == ParkingListingStatus.Available;
                return new PublishedParkingSpace(space.Id, space.Number, assigned ? null : space.PriceVnd, status, canApply,
                    assigned ? owned?.GetValueOrDefault(space.Id) : null, space.UsageMonths, space.Terms, canApply ? space.DepositVnd : null);
            }).ToArray();
        var residentDrawing = new ParkingDrawing(drawing.Width, drawing.Height,
            drawing.Shapes.Where(shape => shape.Kind != "TRACE").ToArray(), InfiniteCanvas: drawing.InfiniteCanvas);
        return new(area.Id, area.Name, residentDrawing, spaces);
    }

    private async Task<Dictionary<Guid, ParkingSpacePurchaseInfo>> ReadPurchasesAsync(Guid areaId, CancellationToken ct,
        Guid? buyerUserId = null)
    {
        var purchases = db.Set<ParkingPurchase>().AsNoTracking().Where(purchase => purchase.AreaId == areaId && purchase.ReleasedAt == null);
        if (buyerUserId is { } buyer)
            purchases = purchases.Where(purchase => purchase.BuyerUserId == buyer &&
                (purchase.Status == ParkingPurchaseStatus.Sold || purchase.Status == ParkingPurchaseStatus.ActiveUsage
                    || purchase.Status == ParkingPurchaseStatus.UsageEnded));
        var records = await purchases.Select(purchase => new
        {
            purchase.Id, purchase.SpaceId, purchase.ResidentName, purchase.ApartmentId, purchase.PriceVnd,
            purchase.SoldAt, purchase.UsageStartsAt, purchase.UsageEndsAt,
            purchase.Status, purchase.DepositVnd, purchase.DepositPaidVnd, purchase.ExpiresAt,
            purchase.PaymentDueAt, purchase.InvoiceId, purchase.ContractReady
        }).ToArrayAsync(ct);
        Guid[] invoiceIds = buyerUserId.HasValue ? [] : records
            .Where(item => (item.Status is ParkingPurchaseStatus.Signing or ParkingPurchaseStatus.AwaitingPayment) && item.InvoiceId.HasValue)
            .Select(item => item.InvoiceId!.Value).Distinct().ToArray();
        var progress = invoiceIds.Length == 0 || invoiceProgress is null ? null : await invoiceProgress.ReadAsync(invoiceIds, ct);
        Guid[] rentalIds = buyerUserId.HasValue ? [] : records
            .Where(item => item.Status == ParkingPurchaseStatus.ActiveUsage).Select(item => item.Id).ToArray();
        var renewalHistory = await ReadRenewalHistoryAsync(rentalIds, ct);
        var units = apartments is null || records.Length == 0
            ? new Dictionary<Guid, string>()
            : (await apartments.GetApartmentsAsync(records.Select(item => item.ApartmentId).Distinct().ToArray(), ct))
                .ToDictionary(unit => unit.Id, unit => unit.UnitNumber);
        return records.ToDictionary(item => item.SpaceId, item => new ParkingSpacePurchaseInfo(
            item.ResidentName, units.GetValueOrDefault(item.ApartmentId), item.PriceVnd, item.SoldAt, item.UsageEndsAt,
            buyerUserId.HasValue ? null : ReservationMilestone(
                item.Status, item.ExpiresAt, item.PaymentDueAt, item.DepositVnd, item.DepositPaidVnd,
                item.PriceVnd, item.ContractReady, item.InvoiceId.HasValue,
                item.InvoiceId is { } invoiceId ? progress?.GetValueOrDefault(invoiceId) : null),
            UsageStartsAt: buyerUserId.HasValue ? null : item.UsageStartsAt,
            RenewalHistory: item.UsageEndsAt is { } end && renewalHistory.TryGetValue(item.Id, out var periods)
                ? periods.Where(period => period.EndsAt <= end).ToArray() : null));
    }

    private async Task<Dictionary<Guid, ParkingRenewalPeriod[]>> ReadRenewalHistoryAsync(Guid[] purchaseIds, CancellationToken ct)
    {
        if (purchaseIds.Length == 0) return [];
        var renewals = await db.Set<ParkingUsageRenewal>().AsNoTracking()
            .Where(item => purchaseIds.Contains(item.PurchaseId) && item.Status == ParkingUsageRenewal.Paid)
            .OrderBy(item => item.StartsAt)
            .Select(item => new { item.PurchaseId, item.StartsAt, item.EndsAt, item.InvoiceId }).ToArrayAsync(ct);
        var invoiceIds = renewals.Where(item => item.InvoiceId.HasValue).Select(item => item.InvoiceId!.Value).ToArray();
        var confirmed = invoiceIds.Length == 0 || invoiceProgress is null
            ? null : await invoiceProgress.ReadConfirmationTimesAsync(invoiceIds, ct);
        return renewals.GroupBy(item => item.PurchaseId).ToDictionary(group => group.Key,
            group => group.Select(item => new ParkingRenewalPeriod(item.StartsAt, item.EndsAt,
                item.InvoiceId is { } invoice && confirmed is not null && confirmed.TryGetValue(invoice, out var time)
                    ? time : null)).ToArray());
    }

    private static ParkingReservationMilestone? ReservationMilestone(string status, DateTimeOffset expiresAt,
        DateTimeOffset? paymentDueAt, decimal? deposit, decimal depositPaid, decimal price, bool contractReady,
        bool hasInvoice, ParkingInvoiceProgress? progress)
    {
        if (status == ParkingPurchaseStatus.Requested && deposit > depositPaid)
            return new(ParkingReservationStep.Deposit, expiresAt);
        if ((status is ParkingPurchaseStatus.Signing or ParkingPurchaseStatus.AwaitingPayment) && hasInvoice)
        {
            if ((progress?.ConfirmedAmount ?? 0) < price - depositPaid)
                return new(deposit.HasValue ? ParkingReservationStep.Balance : ParkingReservationStep.Payment,
                    paymentDueAt ?? progress?.CollectionClosesAt, progress?.DueDate);
            if (status == ParkingPurchaseStatus.AwaitingPayment) return new(ParkingReservationStep.Settlement);
        }
        if (status == ParkingPurchaseStatus.Signing && contractReady)
            return new(ParkingReservationStep.Signature, expiresAt);
        return status is ParkingPurchaseStatus.Requested or ParkingPurchaseStatus.Approved or ParkingPurchaseStatus.Signing
            ? new(ParkingReservationStep.Hold, expiresAt) : null;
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
        await CommitChangeAsync(id, expectedVersion, area => { change(area); return Task.CompletedTask; }, action, source, revision, ct);
        return await ReadAsync(id, ct) ?? throw new ParkingFailure(404, "parking_area_not_found", "Không tìm thấy bãi đỗ.");
    }

    public async Task<ParkingAreaView> ChangeSpaceAsync(Guid id, Guid space, ChangeParkingSpace input, ParkingAction action, CancellationToken ct)
    {
        await CommitChangeAsync(id, input.ExpectedVersion, async area =>
        {
            var assignedUsage = input.Status != "MAINTENANCE" && area.PublishedSpace(space).ListingStatus == ParkingListingStatus.Reserved
                && await db.Set<ParkingPurchase>().AnyAsync(purchase => purchase.SpaceId == space && purchase.AreaId == id
                    && purchase.ReleasedAt == null && purchase.Status == ParkingPurchaseStatus.ActiveUsage, ct);
            area.ChangeSpace(space, input.Status, action.ActorId, action.At, assignedUsage);
        }, action, null, false, ct);
        return await ReadAsync(id, ct) ?? throw new ParkingFailure(404, "parking_area_not_found", "Không tìm thấy bãi đỗ.");
    }

    public Task ArchiveDraftAsync(Guid id, Guid expectedVersion, ParkingAction action, CancellationToken ct) =>
        CommitChangeAsync(id, expectedVersion, area => { area.ArchiveDraft(action.ActorId, action.At); return Task.CompletedTask; }, action, null, false, ct);

    private async Task CommitChangeAsync(Guid id, Guid expectedVersion, Func<ParkingArea, Task> change, ParkingAction action,
        ParkingSource? source, bool revision, CancellationToken ct)
    {
        await using var transaction=db.Database.IsRelational()?await db.Database.BeginTransactionAsync(ct):null;
        if(db.Database.IsRelational()) await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-area:"+id}, 8))",ct);
        var area=await ActiveAreas.Include(x=>x.Spaces).SingleOrDefaultAsync(x=>x.Id==id,ct)
            ??throw new ParkingFailure(404,"parking_area_not_found","Không tìm thấy bãi đỗ.");
        if(area.Version!=expectedVersion) throw ParkingWorkspace.Changed();
        await change(area);if(source is not null)db.Add(source);db.Add(action);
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
