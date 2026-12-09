using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Shared.Messaging;

namespace PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

public sealed partial class ParkingSales
{
    public const string UsageRenewalReminderEvent = "ParkingUsageRenewalReminder";
    private static readonly TimeSpan UsageRenewalWindow = TimeSpan.FromDays(7);
    private IParkingUsageDependencies Usage => usage ?? throw new InvalidOperationException("Dịch vụ quyền sử dụng ô đỗ chưa sẵn sàng.");
    private DbSet<ParkingUsageRenewal> Renewals => db.Set<ParkingUsageRenewal>();

    public Task<ParkingPurchaseView> ApproveUsageAsync(Guid id, Guid admin, CancellationToken ct) =>
        ChangeAsync(id, admin, "PARKING_USAGE_APPROVED", async (purchase, space, now) =>
        {
            CheckExpiry(purchase, now);
            var resident = await services.GetBuyerAsync(purchase.BuyerUserId, ct);
            if (resident?.ResidentId != purchase.ResidentId || resident.ApartmentId != purchase.ApartmentId)
                throw new ParkingFailure(409, "parking_residence_changed", "Cư dân không còn cư trú tại căn hộ đã đăng ký.");
            if (space.ListingStatus != ParkingListingStatus.Reserved || space.Status != "AVAILABLE")
                throw new ParkingFailure(409, "parking_sale_unavailable", "Ô đang giữ chỗ chưa sẵn sàng để duyệt.");
            purchase.ApproveUsage(admin, now);
        }, ct);

    public async Task<ParkingPurchaseView> RequestRenewalAsync(Guid id, Guid resident, CancellationToken ct)
    {
        var buyer = await services.GetBuyerAsync(resident, ct);
        return await ChangeAsync(id, resident, "PARKING_USAGE_RENEWAL_REQUESTED", async (purchase, _, now) =>
        {
            if (purchase.BuyerUserId != resident) throw NotFound();
            if (buyer?.ResidentId != purchase.ResidentId || buyer.ApartmentId != purchase.ApartmentId)
                throw new ParkingFailure(409, "parking_residence_changed", "Cần cư trú tại căn hộ đã đăng ký để gia hạn.");
            purchase.RequireState(ParkingPurchaseStatus.ActiveUsage);
            if (purchase.UsageEndsAt is not { } end || end <= now || end > now + UsageRenewalWindow)
                throw new ParkingFailure(409, "parking_usage_renewal_window", "Có thể gia hạn trong 7 ngày trước khi hết hạn sử dụng.");
            if (await Renewals.AnyAsync(renewal => renewal.PurchaseId == id && renewal.StartsAt == end, ct)) return;
            var nextEnd = await Usage.EndOfTermAsync(end, purchase.UsageMonths!.Value, ct);
            Renewals.Add(new ParkingUsageRenewal(id, end, nextEnd));
        }, ct);
    }

    private async Task<(Guid Id, DateTimeOffset? Deadline)> IssueInitialUsageInvoiceAsync(ParkingPurchase purchase, ParkingBuyer buyer,
        Guid actor, CancellationToken ct)
    {
        var invoice = await Usage.IssueUsageInvoiceAsync(purchase.Id, buyer, purchase.BuyerUserId, purchase.SpaceLabel,
            actor, purchase.BalanceDue, null, ct);
        return (invoice.Id, invoice.PaymentDueAt);
    }

    private async Task ReconcileTimedBalanceAsync(ParkingPurchase snapshot, Guid actor, CancellationToken ct)
    {
        if (snapshot.InvoiceId is not { } invoice || snapshot.PaymentDueAt is not { } deadline) return;
        var paid = await services.ConfirmedPaymentAsync(invoice, ct) >= snapshot.BalanceDue;
        if (!paid && Now < deadline) return;

        await ChangeAsync(snapshot.Id, actor, "PARKING_INITIAL_BALANCE_SETTLED", async (purchase, space, now) =>
        {
            purchase.RequireState(ParkingPurchaseStatus.AwaitingPayment);
            if (purchase.InvoiceId != invoice) throw ParkingPurchase.StateChanged();
            var outrightPurchase = purchase.UsageMonths is null;
            if (!paid && !await Usage.CloseUsageInvoiceIfUnpaidAsync(invoice, actor, ct, purchaseBalance: outrightPurchase))
            {
                purchase.ExpireUnpaidBalance(now);
                space.FinishReservation(sold: false);
                return;
            }
            if (outrightPurchase)
            {
                purchase.Complete(now);
                space.FinishReservation(sold: true);
                return;
            }
            var end = await Usage.EndOfTermAsync(now, purchase.UsageMonths!.Value, ct);
            purchase.ActivateUsage(now, end);
        }, ct);
    }

    private async Task ReconcileUsageAsync(ParkingPurchase snapshot, Guid actor, CancellationToken ct)
    {
        var end = snapshot.UsageEndsAt!.Value;
        var pending = Renewals.AsNoTracking().Where(r => r.PurchaseId == snapshot.Id && r.StartsAt == end && r.Status == ParkingUsageRenewal.Pending);
        var quote = await pending.SingleOrDefaultAsync(ct);
        var paid = quote?.InvoiceId is { } invoice && await services.ConfirmedPaymentAsync(invoice, ct) >= snapshot.PriceVnd;
        if (Now < end && snapshot.RenewalRemindedFor == end && !paid && (quote is null || quote.InvoiceId is not null)) return;

        await ChangeAsync(snapshot.Id, actor, "PARKING_USAGE_RECONCILED", async (purchase, space, now) =>
        {
            purchase.RequireState(ParkingPurchaseStatus.ActiveUsage);
            if (purchase.UsageEndsAt != end) throw ParkingPurchase.StateChanged();
            var renewal = await Renewals.SingleOrDefaultAsync(r => r.PurchaseId == purchase.Id && r.StartsAt == end &&
                r.Status == ParkingUsageRenewal.Pending, ct);
            if (renewal is not null)
            {
                if (renewal.InvoiceId is null)
                {
                    var buyer = new ParkingBuyer(purchase.ResidentId, purchase.ApartmentId, purchase.ResidentName);
                    var renewalInvoice = now < end
                        ? (await Usage.IssueUsageInvoiceAsync(renewal.Id, buyer, purchase.BuyerUserId,
                            purchase.SpaceLabel, actor, purchase.PriceVnd, end, ct)).Id
                        : await Usage.FindUsageInvoiceAsync(renewal.Id, ct);
                    if (renewalInvoice is { } id) renewal.AttachInvoice(id);
                }
                if (renewal.InvoiceId is { } renewalId && ((paid && quote?.InvoiceId == renewalId) ||
                    (now >= end && await Usage.CloseUsageInvoiceIfUnpaidAsync(renewalId, actor, ct))))
                {
                    renewal.Settle(paid: true);
                    purchase.ExtendUsage(end, renewal.EndsAt, now);
                    return;
                }
            }
            if (now >= end)
            {
                renewal?.Settle(paid: false);
                purchase.EndUsage(now);
                space.FinishReservation(sold: false);
                return;
            }
            if (purchase.RenewalRemindedFor != end)
            {
                purchase.MarkUsageReminder(end);
                db.ResidentEvents.Add(new OutboxEvent(UsageRenewalReminderEvent, purchase.Id,
                    JsonSerializer.Serialize(new { EndsAt = end }), now));
            }
        }, ct);
    }
}
