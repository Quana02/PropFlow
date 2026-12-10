using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Shared.Messaging;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed partial class ParkingSales(PropertyAssetsDbContext db, IParkingSaleDependencies services, TimeProvider clock,
    ILogger<ParkingSales>? logger = null, IParkingUsageDependencies? usage = null)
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
        var previousTerm = space.UsageMonths;
        space.SetSale(input.Open, input.UsageMonths, input.Details);
        var now = Now;
        area.Touch(actor, now);
        var opened = input.Open && (!wasForSale || previousTerm != space.UsageMonths);
        var action = !input.Open ? "SPACE_SALE_CLOSED" : opened || input.Details is null ? "SPACE_SALE_OPENED" : "SPACE_OFFER_UPDATED";
        db.Add(new ParkingAction(areaId, action, actor, now, spaceId));
        if (opened && space.Status == "AVAILABLE")
        {
            var label = area.Published!.Shapes.Single(shape => shape.Id == spaceId).Label;
            var payload = JsonSerializer.Serialize(new
            {
                AreaId = areaId,
                Title = space.UsageMonths is null ? "Mở bán ô đỗ xe" : "Mở đăng ký sử dụng ô đỗ",
                Message = space.UsageMonths is null
                    ? $"Ban quản lý vừa mở bán ô {label} tại bãi {area.Name}. Mở sơ đồ để xem giá và gửi yêu cầu mua."
                    : $"Ban quản lý vừa mở đăng ký ô {label} tại bãi {area.Name}. Mở sơ đồ để xem phí và kỳ sử dụng."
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
        var prior = await Purchases.SingleOrDefaultAsync(x => x.SpaceId == space.Id && x.ReleasedAt == null && x.BuyerUserId == actor, ct);
        if (prior is not null) return View(prior);
        if (space.UsageMonths != input.ExpectedUsageMonths || space.Terms != (input.ExpectedTerms ?? ParkingOfferTerms.Default)
            || input.ExpectedDepositVnd is not null && input.ExpectedDepositVnd != space.DepositVnd)
            throw new ParkingFailure(409, "parking_terms_changed", "Điều khoản, kỳ sử dụng hoặc mức cọc đã thay đổi. Vui lòng tải lại sơ đồ.");
        var now = Now;
        space.Reserve(input.ExpectedPriceVnd);
        var label = area.Published!.Shapes.Single(shape => shape.Id == space.Id).Label;
        var purchase = new ParkingPurchase(area.Id, space, label, actor, buyer.ResidentId, buyer.ApartmentId,
            buyer.Name, now, now.AddDays(2), input.ExpectedDepositVnd);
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
            "ADMIN" => query.Where(p => p.Status == ParkingPurchaseStatus.Requested || p.Status == ParkingPurchaseStatus.Approved ||
                p.SigningAdminId == actor || p.DepositVnd != null && p.SigningAdminId == null && p.ReleasedAt != null),
            "STAFF" => query.Where(p => p.Status == ParkingPurchaseStatus.Sold && p.StaffUserId == actor),
            "MANAGER" => query,
            _ => throw NotFound()
        };
        var recent = await query.OrderByDescending(p => p.CreatedAt)
            .Select(p => new { Purchase = p, HasDraft = db.Set<ParkingPurchaseDocument>().Any(d => d.PurchaseId == p.Id) }).ToArrayAsync(ct);
        var usageIds = recent.Where(row => row.Purchase.UsageMonths != null).Select(row => row.Purchase.Id).ToArray();
        ParkingUsageRenewal[] renewals = scope == "STAFF" || usageIds.Length == 0 ? [] : await Renewals.AsNoTracking()
            .Where(renewal => usageIds.Contains(renewal.PurchaseId)).OrderByDescending(renewal => renewal.StartsAt).ToArrayAsync(ct);
        var history = renewals.ToLookup(renewal => renewal.PurchaseId);
        return recent.Select(row => scope switch
        {
            "STAFF" => View(row.Purchase) with
            {
                ContractId = null, InvoiceId = null, PriceVnd = 0, DepositVnd = null, DepositInvoiceId = null,
                DepositPaidVnd = 0, DepositRefundVnd = null, DepositRefundReference = null
            },
            "MANAGER" => View(row.Purchase, renewals: history[row.Purchase.Id]) with
            {
                ContractId = null, DepositInvoiceId = null, DepositRefundReference = null
            },
            "RESIDENT" => View(row.Purchase, renewals: history[row.Purchase.Id]) with { DepositRefundReference = null },
            _ => View(row.Purchase, row.HasDraft, history[row.Purchase.Id])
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
        if (claim.UsageMonths is not null)
            await Usage.OpenUsageSigningAsync(id, admin, buyer, claim.SpaceLabel, claim.ExpiresAt, source.Pdf, ct);
        else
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
        if (purchase.Status == ParkingPurchaseStatus.Expired && purchase.UsageMonths != space.UsageMonths)
            throw new ParkingFailure(409, "parking_terms_changed", "Kỳ sử dụng của ô đỗ đã thay đổi.");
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
        var reminderWindow = now + UsageRenewalWindow;
        var candidates = await Purchases.AsNoTracking().Where(p => p.Status == ParkingPurchaseStatus.Signing
                || p.Status == ParkingPurchaseStatus.AwaitingPayment
                || p.Status == ParkingPurchaseStatus.ActiveUsage && p.UsageEndsAt <= reminderWindow
                || (p.Status == ParkingPurchaseStatus.Requested || p.Status == ParkingPurchaseStatus.Approved)
                    && (p.ExpiresAt <= now || p.DepositVnd != null)
                || p.DepositVnd != null && p.ReleasedAt != null && p.UsageStartsAt == null && p.DepositClosedAt == null)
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
        if (purchase.ReleasedAt is not null)
        {
            await CloseReleasedDepositAsync(purchase.Id, actor, ct);
            return;
        }
        if (purchase.Status == ParkingPurchaseStatus.ActiveUsage)
        {
            await ReconcileUsageAsync(purchase, actor, ct);
            return;
        }
        if (purchase.PaymentDueAt is not null && purchase.Status == ParkingPurchaseStatus.AwaitingPayment)
        {
            await QueueDepositReminderAsync(purchase, actor, ct);
            await ReconcileTimedBalanceAsync(purchase, actor, ct);
            return;
        }
        if (purchase.CanCancel)
        {
            if (purchase.ExpiresAt <= Now)
                await ReleaseFromWorkerAsync(purchase, actor, ParkingPurchaseStatus.Expired, ct);
            else
            {
                await ReconcilePendingDepositAsync(purchase, actor, ct);
                await QueueDepositReminderAsync(purchase, actor, ct);
            }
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
            if (purchase.DepositVnd is not null && purchase.InvoiceId is null && signing.Status == "PENDING_RESIDENT_SIGNATURE"
                && signing.Deadline is { } deadline && deadline > Now)
            {
                await IssueBalanceBeforeSigningAsync(purchase, actor, deadline, ct);
                return;
            }
            var contractSent = signing.ReadyForResident && !purchase.ContractReady;
            var deadlineChanged = signing.Deadline is { } latestDeadline && latestDeadline != purchase.ExpiresAt;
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
        if (signing?.FullySigned != true)
        {
            if (purchase.InvoiceId is not { } balanceInvoice || await services.ConfirmedPaymentAsync(balanceInvoice, ct) < purchase.BalanceDue)
                await QueueDepositReminderAsync(purchase, actor, ct);
            return;
        }

        if (purchase.Status == ParkingPurchaseStatus.Signing)
        {
            await IssueSignedPurchaseAsync(purchase, actor, ct);
            return;
        }
        if (purchase.InvoiceId is not { } invoiceId || await services.ConfirmedPaymentAsync(invoiceId, ct) != purchase.BalanceDue) return;
        await ChangeAsync(purchase.Id, actor, "PURCHASE_SOLD", (current, space, now) =>
        {
            current.Complete(now);
            space.FinishReservation(sold: true);
            return Task.CompletedTask;
        }, ct);
    }

    private async Task<Guid> IssueSignedPurchaseAsync(ParkingPurchase purchase, Guid actor, CancellationToken ct)
    {
        var (invoice, deadline) = purchase.InvoiceId is { } existing
            ? (existing, purchase.PaymentDueAt) : await IssueBalanceInvoiceAsync(purchase, actor, ct);
        try
        {
            await ChangeAsync(purchase.Id, actor, "PURCHASE_INVOICE_ISSUED", (current, _, now) =>
            {
                current.AwaitPayment(invoice, now, deadline);
                return Task.CompletedTask;
            }, ct);
        }
        catch (ParkingFailure failure) when (failure.Code == "parking_purchase_changed")
        {
            if (!await Purchases.AsNoTracking().AnyAsync(p => p.Id == purchase.Id && p.InvoiceId == invoice, ct)) throw;
        }
        return invoice;
    }

    private async Task<(Guid Id, DateTimeOffset? Deadline)> IssueBalanceInvoiceAsync(ParkingPurchase purchase, Guid actor,
        CancellationToken ct, DateTimeOffset? deadline = null)
    {
        var buyer = new ParkingBuyer(purchase.ResidentId, purchase.ApartmentId, purchase.ResidentName);
        if (purchase.UsageMonths is null)
            return await services.IssueInvoiceAsync(purchase.Id, buyer, purchase.BuyerUserId, purchase.SpaceLabel, actor,
                purchase.BalanceDue, ct, enforceDeadline: purchase.DepositVnd is not null, paymentDeadline: deadline);
        var invoice = await Usage.IssueUsageInvoiceAsync(purchase.Id, buyer, purchase.BuyerUserId, purchase.SpaceLabel,
            actor, purchase.BalanceDue, deadline, ct, initialBalance: true);
        return (invoice.Id, invoice.PaymentDueAt);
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

    private static ParkingPurchaseView View(ParkingPurchase purchase, bool hasDraft = false, IEnumerable<ParkingUsageRenewal>? renewals = null) => new(purchase.Id, purchase.AreaId,
        purchase.SpaceId, purchase.SpaceLabel, purchase.ApartmentId, purchase.ResidentName, purchase.PriceVnd, purchase.Status,
        purchase.ExpiresAt, purchase.ContractReady ? purchase.Id : null, purchase.InvoiceId, purchase.Reason,
        purchase.VehiclePlate, purchase.StaffUserId, purchase.VehicleVerified, purchase.HandedOver, purchase.VehicleInside, purchase.CanCancel, hasDraft,
        purchase.UsageMonths, purchase.UsageStartsAt, purchase.UsageEndsAt, purchase.PaymentDueAt,
        renewals?.Select(r => new ParkingUsageRenewalView(r.StartsAt, r.EndsAt, r.InvoiceId, r.Status)).ToArray(),
        purchase.Terms, purchase.DepositVnd, purchase.DepositInvoiceId, purchase.DepositPaidVnd, purchase.DepositClosedAt is not null,
        purchase.DepositRefundVnd, purchase.DepositRefundReference);

    private static ParkingFailure NotFound() => new(404, "parking_purchase_not_found", "Không tìm thấy yêu cầu trong phạm vi của bạn.");
}
