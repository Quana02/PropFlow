using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Shared.Messaging;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed class ParkingSales(PropertyAssetsDbContext db, IParkingSaleDependencies services, TimeProvider clock, ILogger<ParkingSales>? logger = null)
{
    public const string SaleOpenedEvent = "ParkingSaleOpened";
    private DbSet<ParkingPurchase> Purchases => db.Set<ParkingPurchase>();
    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task ConfigureAsync(Guid areaId, Guid spaceId, ConfigureParkingSale input, Guid actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var area = await BasicAreaLockedAsync(areaId, ct);
        if (area.Version != input.ExpectedVersion) throw ParkingWorkspace.Changed();
        var space = area.PublishedSpace(spaceId);
        var wasForSale = space.IsForSale;
        space.SetSale(input.Open);
        var now = Now;
        area.Touch(actor, now);
        db.Add(new ParkingAction(areaId, input.Open ? "SPACE_SALE_OPENED" : "SPACE_SALE_CLOSED", actor, now, spaceId));
        if (input.Open && !wasForSale && space.Status == "AVAILABLE")
        {
            var label = area.Published!.Shapes.Single(shape => shape.Id == spaceId).Label;
            var payload = JsonSerializer.Serialize(new
            {
                AreaId = areaId,
                Title = "Mở bán ô đỗ xe",
                Message = $"Ban quản lý vừa mở bán ô {label} tại bãi {area.Name}. Mở sơ đồ để xem giá và gửi yêu cầu mua."
            });
            db.ResidentEvents.Add(new OutboxEvent(SaleOpenedEvent, spaceId, payload, now));
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ParkingPurchaseView> RequestAsync(Guid areaId, BuyParkingSpace input, Guid actor, CancellationToken ct)
    {
        var buyer = await services.GetBuyerAsync(actor, ct)
            ?? throw new ParkingFailure(403, "parking_buyer_ineligible", "Cần có cư trú đang hoạt động để mua ô đỗ.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var area = await BasicAreaLockedAsync(areaId, ct);
        var space = area.PublishedSpace(input.SpaceId);
        var prior = await Purchases.SingleOrDefaultAsync(x => x.SpaceId == space.Id && x.ReleasedAt == null, ct);
        if (prior?.BuyerUserId == actor) return View(prior);
        var now = Now;
        space.Reserve(input.ExpectedPriceVnd);
        var label = area.Published!.Shapes.Single(shape => shape.Id == space.Id).Label;
        var purchase = new ParkingPurchase(area.Id, space, label, actor, buyer.ResidentId, buyer.ApartmentId,
            buyer.Name, now, now.AddDays(2));
        Purchases.Add(purchase);
        await SaveAsync(area, purchase, actor, "PURCHASE_REQUESTED", ct);
        await transaction.CommitAsync(ct);
        return View(purchase);
    }

    public async Task<ParkingPurchaseView[]> ListAsync(string scope, Guid actor, CancellationToken ct)
    {
        var query = Purchases.AsNoTracking();
        query = scope switch
        {
            "RESIDENT" => query.Where(p => p.BuyerUserId == actor),
            "ADMIN" => query.Where(p => p.Status == ParkingPurchaseStatus.Requested || p.Status == ParkingPurchaseStatus.Approved || p.SigningAdminId == actor),
            "STAFF" => query.Where(p => p.Status == ParkingPurchaseStatus.Sold && p.StaffUserId == actor),
            "MANAGER" => query,
            _ => throw NotFound()
        };
        var recent = await query.OrderByDescending(p => p.CreatedAt)
            .Select(p => new { Purchase = p, HasDraft = db.Set<ParkingPurchaseDocument>().Any(d => d.PurchaseId == p.Id) }).ToArrayAsync(ct);
        return recent.Select(row => scope switch
        {
            "STAFF" => View(row.Purchase) with { ContractId = null, InvoiceId = null, PriceVnd = 0 },
            "MANAGER" => View(row.Purchase) with { ContractId = null },
            _ => View(row.Purchase, row.HasDraft)
        }).ToArray();
    }

    public Task<ParkingPurchaseView> RejectAsync(Guid id, Guid actor, string? reason, CancellationToken ct) =>
        ChangeAsync(id, actor, "PURCHASE_REJECTED", (purchase, space, now) =>
        {
            if (!purchase.CanCancel) throw ParkingPurchase.StateChanged();
            CheckExpiry(purchase, now);
            Release(purchase, space, ParkingPurchaseStatus.Rejected, RequiredNote(reason), now);
            return Task.CompletedTask;
        }, ct);

    public Task<ParkingPurchaseView> CancelAsync(Guid id, Guid actor, CancellationToken ct) =>
        ChangeAsync(id, actor, "PURCHASE_CANCELLED", (purchase, space, now) =>
        {
            if (purchase.BuyerUserId != actor) throw NotFound();
            if (!purchase.CanCancel) throw ParkingPurchase.StateChanged();
            Release(purchase, space, ParkingPurchaseStatus.Cancelled, null, now);
            return Task.CompletedTask;
        }, ct);

    public async Task<ParkingPurchaseView> SignAsync(Guid id, Guid admin, CancellationToken ct, Stream? input = null)
    {
        byte[]? pdf = null;
        if (input is not null)
        {
            pdf = await ParkingWorkspace.ReadFileAsync(input, "application/pdf", ct);
            services.ValidateContract(pdf);
        }
        var claim = await ChangeAsync(id, admin, "PURCHASE_SIGNING_OPENED", async (purchase, _, now) =>
        {
            if (purchase.SigningAdminId == admin && purchase.Status == ParkingPurchaseStatus.Signing) return;
            CheckExpiry(purchase, now);
            var prior = await db.Set<ParkingPurchaseDocument>().FindAsync([id], ct);
            if (pdf is null && prior is null)
                throw new ParkingFailure(409, "parking_contract_required", "Chọn tệp PDF để tạo hợp đồng mua ô đỗ.");
            purchase.BeginSigning(admin, now);
            if (pdf is not null)
            {
                if (prior is null) db.Add(new ParkingPurchaseDocument(id, pdf));
                else prior.Replace(pdf);
            }
        }, ct, hasDraft: true);
        var source = await db.Set<ParkingPurchaseDocument>().AsNoTracking().SingleAsync(document => document.PurchaseId == id, ct);
        var buyer = await Purchases.Where(p => p.Id == id).Select(p => p.BuyerUserId).SingleAsync(ct);
        await services.OpenSigningAsync(id, admin, buyer, claim.SpaceLabel, claim.ExpiresAt, source.Pdf, ct);
        return claim with { ContractId = id };
    }

    public Task<ParkingPurchaseView> RegisterVehicleAsync(Guid id, Guid actor, string? plate, CancellationToken ct)
    {
        var normalized = (plate ?? "").Replace(" ", "").Replace("-", "").Replace(".", "").ToUpperInvariant();
        if (normalized.Length is < 5 or > 12 || !normalized.All(char.IsAsciiLetterOrDigit) || !normalized.Any(char.IsAsciiDigit))
            throw new ParkingFailure(400, "parking_plate_invalid", "Nhập biển số xe hợp lệ.");
        return ChangeAsync(id, actor, "PURCHASE_VEHICLE_REGISTERED", (purchase, _, now) =>
        {
            if (purchase.BuyerUserId != actor) throw NotFound();
            purchase.RegisterVehicle(normalized, now);
            return Task.CompletedTask;
        }, ct, note: normalized);
    }

    public Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct) => services.StaffAsync(ct);

    // The caller enlists this module in the same local transaction as the contract renewal.
    public static async Task RenewReservationAsync(PropertyAssetsDbContext assets, Guid id, Guid admin, Guid buyer,
        Guid apartment, DateTimeOffset deadline, bool contractReady, DateTimeOffset now, CancellationToken ct)
    {
        var purchases = assets.Set<ParkingPurchase>();
        var areaId = await purchases.Where(p => p.Id == id && p.SigningAdminId == admin && p.BuyerUserId == buyer)
            .Select(p => (Guid?)p.AreaId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var area = await BasicAreaLockedAsync(assets, areaId, ct);
        var purchase = await purchases.SingleAsync(p => p.Id == id, ct);
        var space = area.PublishedSpace(purchase.SpaceId);
        if (purchase.ApartmentId != apartment)
            throw new ParkingFailure(409, "parking_buyer_residence_changed", "Cư dân không còn ở căn hộ đã đăng ký mua ô đỗ.");
        if (purchase.Status == ParkingPurchaseStatus.Expired)
            space.Reserve(purchase.PriceVnd);
        else if (space.ListingStatus != ParkingListingStatus.Reserved)
            throw ParkingPurchase.StateChanged();
        purchase.RenewReservation(deadline, contractReady, now);
        area.Touch(admin, now);
        assets.Add(new ParkingAction(area.Id, "PURCHASE_RESERVATION_RENEWED", admin, now, purchase.SpaceId));
        await assets.SaveChangesAsync(ct);
    }

    public static async Task CancelDraftReservationAsync(PropertyAssetsDbContext assets, Guid id, Guid admin, Guid buyer,
        DateTimeOffset now, CancellationToken ct)
    {
        var purchases = assets.Set<ParkingPurchase>();
        var areaId = await purchases.Where(p => p.Id == id && p.SigningAdminId == admin && p.BuyerUserId == buyer)
            .Select(p => (Guid?)p.AreaId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var area = await AreaLockedAsync(assets, areaId, ct);
        var purchase = await purchases.SingleAsync(p => p.Id == id, ct);
        if (purchase.Status != ParkingPurchaseStatus.Signing || purchase.InvoiceId is not null || purchase.ReleasedAt is not null)
            throw ParkingPurchase.StateChanged();
        var space = area.PublishedSpace(purchase.SpaceId);
        Release(purchase, space, ParkingPurchaseStatus.Cancelled, null, now);
        if (await assets.Set<ParkingPurchaseDocument>().FindAsync([id], ct) is { } draft)
            assets.Remove(draft);
        area.Touch(admin, now);
        assets.Add(new ParkingAction(area.Id, "PURCHASE_CONTRACT_DRAFT_DELETED", admin, now, purchase.SpaceId));
        await assets.SaveChangesAsync(ct);
    }

    public static async Task CancelExpiredReservationAsync(PropertyAssetsDbContext assets, Guid id, Guid admin, Guid buyer,
        string reason, DateTimeOffset now, CancellationToken ct)
    {
        reason = RequiredNote(reason);
        var purchases = assets.Set<ParkingPurchase>();
        var areaId = await purchases.Where(p => p.Id == id && p.SigningAdminId == admin && p.BuyerUserId == buyer)
            .Select(p => (Guid?)p.AreaId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var area = await AreaLockedAsync(assets, areaId, ct);
        var purchase = await purchases.SingleAsync(p => p.Id == id, ct);
        if (purchase.InvoiceId is not null
            || purchase.Status is not (ParkingPurchaseStatus.Signing or ParkingPurchaseStatus.Expired
                or ParkingPurchaseStatus.Rejected or ParkingPurchaseStatus.Cancelled))
            throw ParkingPurchase.StateChanged();
        if (purchase.Status == ParkingPurchaseStatus.Signing)
        {
            if (area.ArchivedAt is not null || area.PublishedJson is null) throw ParkingPurchase.StateChanged();
            var space = area.PublishedSpace(purchase.SpaceId);
            Release(purchase, space, ParkingPurchaseStatus.Rejected, reason, now);
        }
        else if (purchase.ReleasedAt is null)
            throw ParkingPurchase.StateChanged();
        area.Touch(admin, now);
        assets.Add(new ParkingAction(area.Id, "PURCHASE_CONTRACT_CANCELLED_BY_ADMIN", admin, now, purchase.SpaceId, reason));
        await assets.SaveChangesAsync(ct);
    }

    public async Task<Guid> IssueAndSendInvoiceAsync(Guid id, Guid admin, CancellationToken ct)
    {
        var purchase = await Purchases.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id && p.SigningAdminId == admin, ct)
            ?? throw NotFound();
        var invoice = purchase.InvoiceId;
        if (invoice is null)
        {
            if (purchase.Status != ParkingPurchaseStatus.Signing
                || (await services.ReadSigningAsync(id, purchase.BuyerUserId, Now, ct))?.FullySigned != true)
                throw new ParkingFailure(409, "parking_contract_not_signed", "Cần hoàn tất ký hợp đồng trước khi phát hành hóa đơn.");
            invoice = await IssueSignedPurchaseAsync(purchase, admin, ct);
        }
        await services.NotifyInvoiceAsync(invoice.Value, ct);
        return invoice.Value;
    }

    public async Task<ParkingPurchaseView> AssignAsync(Guid id, Guid actor, Guid staff, CancellationToken ct)
    {
        if (!(await StaffAsync(ct)).Any(candidate => candidate.UserId == staff))
            throw new ParkingFailure(400, "parking_staff_invalid", "Chọn nhân viên vận hành đang hoạt động.");
        var result = await ChangeAsync(id, actor, "PURCHASE_STAFF_ASSIGNED", (purchase, _, now) =>
        {
            purchase.AssignStaff(staff, now);
            return Task.CompletedTask;
        }, ct);
        return result with { ContractId = null };
    }

    public Task<ParkingPurchaseView> OperateAsync(Guid id, Guid staff, ParkingOperationInput input, CancellationToken ct)
    {
        if (input.Kind is not ("HANDOVER" or "VERIFY_VEHICLE" or "ENTRY" or "EXIT" or "VIOLATION"))
            throw new ParkingFailure(400, "parking_operation_invalid", "Thao tác vận hành không hợp lệ.");
        var note = input.Kind == "VIOLATION" ? RequiredNote(input.Note) : input.Note?.Trim();
        if (note?.Length > 400) throw new ParkingFailure(400, "parking_note_invalid", "Ghi chú tối đa 400 ký tự.");
        return ChangeAsync(id, staff, "PARKING_" + input.Kind, (purchase, space, now) =>
        {
            if (purchase.StaffUserId != staff) throw NotFound();
            if (input.Kind == "ENTRY" && space.Status != "AVAILABLE")
                throw new ParkingFailure(409, "parking_entry_unavailable", "Ô đỗ hiện không đủ điều kiện cho xe vào.");
            purchase.RecordOperation(input.Kind, now);
            if (input.Kind == "ENTRY") space.Change("IN_USE");
            if (input.Kind == "EXIT" && space.Status == "IN_USE") space.Change("AVAILABLE");
            return Task.CompletedTask;
        }, ct, note: note);
    }

    public async Task ReconcileAsync(CancellationToken ct)
    {
        var now = Now;
        var candidates = await Purchases.AsNoTracking().Where(p => p.Status == ParkingPurchaseStatus.Signing
                || p.Status == ParkingPurchaseStatus.AwaitingPayment
                || (p.Status == ParkingPurchaseStatus.Requested || p.Status == ParkingPurchaseStatus.Approved) && p.ExpiresAt <= now)
            .OrderBy(p => p.UpdatedAt).ToArrayAsync(ct);
        foreach (var purchase in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try { await ReconcilePurchaseAsync(purchase, ct); }
            catch (ParkingFailure failure) when (failure.Code == "parking_purchase_changed") { }
            catch (Exception error) when (!ct.IsCancellationRequested && logger is not null)
            {
                logger.LogError(error, "Parking purchase {PurchaseId} will retry reconciliation.", purchase.Id);
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    private async Task ReconcilePurchaseAsync(ParkingPurchase purchase, CancellationToken ct)
    {
        var actor = purchase.SigningAdminId ?? purchase.ApprovedBy ?? purchase.BuyerUserId;
        if (purchase.CanCancel)
        {
            await ReleaseFromWorkerAsync(purchase, actor, ParkingPurchaseStatus.Expired, ct);
            return;
        }
        var signing = await services.ReadSigningAsync(purchase.Id, purchase.BuyerUserId, Now, ct);
        if (purchase.Status == ParkingPurchaseStatus.Signing && signing is { Status: "REJECTED" or "EXPIRED" or "CANCELLED" })
        {
            await ReleaseFromWorkerAsync(purchase, actor, signing.Status, ct);
            return;
        }
        if (purchase.Status == ParkingPurchaseStatus.Signing && signing is null && purchase.ExpiresAt <= Now.AddMinutes(-2))
        {
            await ReleaseFromWorkerAsync(purchase, actor, ParkingPurchaseStatus.Expired, ct);
            return;
        }
        if (purchase.Status == ParkingPurchaseStatus.Signing && signing is not null)
        {
            var contractSent = signing.ReadyForResident && !purchase.ContractReady;
            var deadlineChanged = signing.Deadline is { } deadline && deadline != purchase.ExpiresAt;
            if (contractSent || deadlineChanged)
                await ChangeAsync(purchase.Id, actor, contractSent ? "PURCHASE_CONTRACT_SENT" : "PURCHASE_SIGNING_DEADLINE_SYNCED", (current, _, now) =>
                {
                    current.RequireState(ParkingPurchaseStatus.Signing);
                    if (current.ExpiresAt != purchase.ExpiresAt || current.ContractReady != purchase.ContractReady)
                        throw ParkingPurchase.StateChanged();
                    if (deadlineChanged) current.SyncSigningDeadline(signing.Deadline!.Value, now);
                    if (contractSent) current.MarkContractReady(now);
                    return Task.CompletedTask;
                }, ct);
        }
        if (signing?.FullySigned != true) return;

        if (purchase.Status == ParkingPurchaseStatus.Signing)
        {
            await IssueSignedPurchaseAsync(purchase, actor, ct);
            return;
        }
        if (purchase.InvoiceId is not { } invoiceId || await services.ConfirmedPaymentAsync(invoiceId, ct) != purchase.PriceVnd) return;
        await ChangeAsync(purchase.Id, actor, "PURCHASE_SOLD", (current, space, now) =>
        {
            current.Complete(now);
            space.FinishReservation(sold: true);
            return Task.CompletedTask;
        }, ct);
    }

    private async Task<Guid> IssueSignedPurchaseAsync(ParkingPurchase purchase, Guid actor, CancellationToken ct)
    {
        var buyer = new ParkingBuyer(purchase.ResidentId, purchase.ApartmentId, purchase.ResidentName);
        var invoice = await services.IssueInvoiceAsync(purchase.Id, buyer, purchase.BuyerUserId, purchase.SpaceLabel, actor, purchase.PriceVnd, ct);
        try
        {
            await ChangeAsync(purchase.Id, actor, "PURCHASE_INVOICE_ISSUED", (current, _, now) =>
            {
                current.AwaitPayment(invoice, now);
                return Task.CompletedTask;
            }, ct);
        }
        catch (ParkingFailure failure) when (failure.Code == "parking_purchase_changed")
        {
            if (!await Purchases.AsNoTracking().AnyAsync(p => p.Id == purchase.Id && p.InvoiceId == invoice, ct)) throw;
        }
        return invoice;
    }

    private Task<ParkingPurchaseView> ReleaseFromWorkerAsync(ParkingPurchase snapshot, Guid actor, string status, CancellationToken ct) =>
        ChangeAsync(snapshot.Id, actor, "PURCHASE_" + status, async (current, space, now) =>
        {
            current.RequireState(snapshot.Status);
            if (current.ExpiresAt != snapshot.ExpiresAt) throw ParkingPurchase.StateChanged();
            var reason = status switch
            {
                ParkingPurchaseStatus.Expired => "Đã hết thời hạn giữ chỗ và ký.",
                ParkingPurchaseStatus.Cancelled => "Chủ đầu tư đã xóa bản nháp hợp đồng.",
                _ => "Cư dân từ chối hợp đồng."
            };
            Release(current, space, status, reason, now);
            if (status == ParkingPurchaseStatus.Cancelled && await db.Set<ParkingPurchaseDocument>().FindAsync([current.Id], ct) is { } draft)
                db.Remove(draft);
        }, ct);

    private async Task<ParkingPurchaseView> ChangeAsync(Guid id, Guid actor, string action,
        Func<ParkingPurchase, ParkingSpace, DateTimeOffset, Task> change, CancellationToken ct, bool hasDraft = false, string? note = null)
    {
        var areaId = await Purchases.Where(p => p.Id == id).Select(p => (Guid?)p.AreaId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var area = await BasicAreaLockedAsync(areaId, ct);
        var purchase = await Purchases.SingleAsync(p => p.Id == id, ct);
        var space = area.PublishedSpace(purchase.SpaceId);
        await change(purchase, space, Now);
        await SaveAsync(area, purchase, actor, action, ct, note);
        await transaction.CommitAsync(ct);
        return View(purchase, hasDraft);
    }

    private Task<ParkingArea> BasicAreaLockedAsync(Guid areaId, CancellationToken ct) => BasicAreaLockedAsync(db, areaId, ct);

    private static async Task<ParkingArea> BasicAreaLockedAsync(PropertyAssetsDbContext assets, Guid areaId, CancellationToken ct)
    {
        var area = await AreaLockedAsync(assets, areaId, ct);
        return area.ArchivedAt is null && area.PublishedJson is not null ? area : throw NotFound();
    }

    private static async Task<ParkingArea> AreaLockedAsync(PropertyAssetsDbContext assets, Guid areaId, CancellationToken ct)
    {
        await assets.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"parking-area:" + areaId}, 8))", ct);
        return await assets.Set<ParkingArea>().Include(area => area.Spaces)
            .SingleOrDefaultAsync(area => area.Id == areaId, ct) ?? throw NotFound();
    }

    private Task SaveAsync(ParkingArea area, ParkingPurchase purchase, Guid actor, string action, CancellationToken ct, string? note = null)
    {
        area.Touch(actor, Now);
        db.Add(new ParkingAction(area.Id, action, actor, Now, purchase.SpaceId, note ?? purchase.Reason ?? ""));
        return db.SaveChangesAsync(ct);
    }

    private static void Release(ParkingPurchase purchase, ParkingSpace space, string status, string? reason, DateTimeOffset now)
    {
        purchase.Release(status, reason, now);
        space.FinishReservation(sold: false);
    }

    private static void CheckExpiry(ParkingPurchase purchase, DateTimeOffset now)
    {
        if (purchase.ExpiresAt <= now) throw new ParkingFailure(409, "parking_reservation_expired", "Thời gian giữ chỗ đã hết.");
    }

    private static string RequiredNote(string? value) => value?.Trim() is { Length: > 0 and <= 400 } note
        ? note : throw new ParkingFailure(400, "parking_note_invalid", "Nhập lý do hoặc nội dung tối đa 400 ký tự.");

    private static ParkingPurchaseView View(ParkingPurchase purchase, bool hasDraft = false) => new(purchase.Id, purchase.AreaId,
        purchase.SpaceId, purchase.SpaceLabel, purchase.ApartmentId, purchase.ResidentName, purchase.PriceVnd, purchase.Status,
        purchase.ExpiresAt, purchase.ContractReady ? purchase.Id : null, purchase.InvoiceId, purchase.Reason,
        purchase.VehiclePlate, purchase.StaffUserId, purchase.VehicleVerified, purchase.HandedOver, purchase.VehicleInside, purchase.CanCancel, hasDraft);

    private static ParkingFailure NotFound() => new(404, "parking_purchase_not_found", "Không tìm thấy yêu cầu trong phạm vi của bạn.");
}
