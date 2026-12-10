using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Shared.Messaging;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed partial class ParkingSales
{
    public const string DepositDeadlineReminderEvent = "ParkingDepositDeadlineReminder";

    public async Task ConfigureOfferAsync(Guid areaId, Guid spaceId, UpdateParkingOffer input, Guid actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var area = await BasicAreaLockedAsync(areaId, ct);
        if (area.Version != input.ExpectedVersion) throw ParkingWorkspace.Changed();
        area.PublishedSpace(spaceId).SetOffer(input.Terms, input.DepositVnd);
        var now = Now;
        area.Touch(actor, now);
        db.Add(new ParkingAction(areaId, "SPACE_OFFER_UPDATED", actor, now, spaceId));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public Task<ParkingPurchaseView> ResolveDepositAsync(Guid id, Guid actor, ResolveParkingDeposit input, CancellationToken ct) =>
        ChangeReleasedDepositAsync(id, actor, "PARKING_DEPOSIT_RESOLVED", (purchase, _) =>
        {
            if (purchase.SigningAdminId is { } admin && admin != actor) throw NotFound();
            purchase.RecordDepositResolution(input.RefundVnd, RequiredNote(input.Reference));
            return Task.CompletedTask;
        }, ct);

    private async Task ReconcilePendingDepositAsync(ParkingPurchase snapshot, Guid actor, CancellationToken ct)
    {
        if (snapshot.Status != ParkingPurchaseStatus.Requested || snapshot.DepositVnd is not { } deposit
            || snapshot.DepositPaidVnd == deposit) return;

        if (snapshot.DepositInvoiceId is null)
        {
            await ChangeAsync(snapshot.Id, actor, "PARKING_DEPOSIT_INVOICE_ISSUED", async (purchase, _, now) =>
            {
                purchase.RequireState(ParkingPurchaseStatus.Requested);
                if (purchase.DepositInvoiceId is not null || purchase.ExpiresAt <= now) throw ParkingPurchase.StateChanged();
                var buyer = new ParkingBuyer(purchase.ResidentId, purchase.ApartmentId, purchase.ResidentName);
                var invoice = await Usage.IssueDepositInvoiceAsync(purchase.Id, buyer, purchase.BuyerUserId,
                    purchase.SpaceLabel, deposit, purchase.ExpiresAt, ct);
                purchase.AttachDepositInvoice(invoice);
            }, ct);
            return;
        }

        var amount = await services.ConfirmedPaymentAsync(snapshot.DepositInvoiceId.Value, ct);
        if (amount != deposit) return;
        await ChangeAsync(snapshot.Id, actor, "PARKING_DEPOSIT_PAID", (purchase, _, now) =>
        {
            if (purchase.DepositPaidVnd == deposit) throw ParkingPurchase.StateChanged();
            purchase.ConfirmDeposit(amount, now);
            return Task.CompletedTask;
        }, ct);
    }

    private async Task QueueDepositReminderAsync(ParkingPurchase snapshot, Guid actor, CancellationToken ct)
    {
        var deadline = snapshot.PaymentDueAt ?? snapshot.ExpiresAt;
        var now = Now;
        if (snapshot.DepositVnd is null || snapshot.DepositRemindedFor == deadline || deadline <= now || deadline > now.AddDays(1)) return;
        await ChangeAsync(snapshot.Id, actor, "PARKING_DEPOSIT_REMINDER_QUEUED", (purchase, _, currentTime) =>
        {
            purchase.MarkDepositReminder(deadline);
            db.ResidentEvents.Add(new OutboxEvent(DepositDeadlineReminderEvent, purchase.Id,
                JsonSerializer.Serialize(new { Deadline = deadline }), currentTime));
            return Task.CompletedTask;
        }, ct);
    }

    private Task<ParkingPurchaseView> IssueBalanceBeforeSigningAsync(ParkingPurchase snapshot, Guid actor, DateTimeOffset deadline, CancellationToken ct) =>
        ChangeAsync(snapshot.Id, actor, "PARKING_BALANCE_ISSUED_BEFORE_SIGNING", async (purchase, _, now) =>
        {
            purchase.RequireState(ParkingPurchaseStatus.Signing);
            if (purchase.InvoiceId is not null || deadline <= now || purchase.ExpiresAt != snapshot.ExpiresAt)
                throw ParkingPurchase.StateChanged();
            var (invoice, paymentDueAt) = await IssueBalanceInvoiceAsync(purchase, actor, ct, deadline);
            if (!purchase.ContractReady) purchase.MarkContractReady(now);
            purchase.SyncSigningDeadline(deadline, now);
            purchase.AttachBalanceBeforeSigning(invoice, paymentDueAt ?? deadline, now);
        }, ct);

    private Task<ParkingPurchaseView> CloseReleasedDepositAsync(Guid id, Guid actor, CancellationToken ct) =>
        ChangeReleasedDepositAsync(id, actor, "PARKING_DEPOSIT_CLOSED", async (purchase, now) =>
        {
            if (purchase.DepositClosedAt is not null) throw ParkingPurchase.StateChanged();
            var balanceCollected = 0m;
            if (purchase.InvoiceId is { } balanceInvoice)
            {
                await Usage.CloseUsageInvoiceIfUnpaidAsync(balanceInvoice, actor, ct, purchaseBalance: purchase.UsageMonths is null);
                balanceCollected = await services.ConfirmedPaymentAsync(balanceInvoice, ct);
            }
            var invoice = purchase.DepositInvoiceId ?? await Usage.FindDepositInvoiceAsync(purchase.Id, ct);
            var paid = invoice is { } invoiceId ? await Usage.CloseDepositInvoiceAsync(invoiceId, actor, ct) : 0;
            purchase.CloseDeposit(invoice, paid, now, retainExpiredDeposit: balanceCollected == 0);
        }, ct);

    private async Task<ParkingPurchaseView> ChangeReleasedDepositAsync(Guid id, Guid actor, string action,
        Func<ParkingPurchase, DateTimeOffset, Task> change, CancellationToken ct)
    {
        var areaId = await Purchases.Where(p => p.Id == id).Select(p => (Guid?)p.AreaId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var area = await AreaLockedAsync(db, areaId, ct);
        var purchase = await Purchases.SingleAsync(p => p.Id == id, ct);
        if (purchase.ReleasedAt is null || purchase.DepositVnd is null || purchase.UsageStartsAt is not null)
            throw ParkingPurchase.StateChanged();
        await change(purchase, Now);
        await SaveAsync(area, purchase, actor, action, ct, purchase.DepositRefundReference);
        await transaction.CommitAsync(ct);
        return View(purchase);
    }
}
