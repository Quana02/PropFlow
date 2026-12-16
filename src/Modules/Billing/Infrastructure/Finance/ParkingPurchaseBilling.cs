using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Domain.Invoices;
using PropFlow.Modules.Billing.Domain.InvoiceStatusHistories;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Payments.Contracts;

namespace PropFlow.Modules.Billing.Infrastructure.Finance;

public sealed class ParkingPurchaseBilling(BillingDbContext db, IBillingHouseholdDirectory households)
{
    public Task<Guid?> FindUsageAsync(Guid charge, CancellationToken ct, bool deposit = false)
    {
        var number = ChargeNumber(charge, deposit);
        return db.Invoices.AsNoTracking().Where(i => i.InvoiceNumber == number)
            .Select(i => (Guid?)i.Id).SingleOrDefaultAsync(ct);
    }

    public async Task<(Guid Id, DateTimeOffset IssuedAt)> IssueUsageAsync(Guid charge, Guid user, Guid resident, Guid apartment,
        string residentName, string label, decimal price, Guid actor, DateOnly date, DateOnly due, DateTimeOffset now, DateTimeOffset closesAt, bool renewal,
        CancellationToken ct, bool deposit = false)
    {
        var number = ChargeNumber(charge, deposit);
        var existing = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.InvoiceNumber == number, ct);
        if (existing is not null) return (existing.Id, existing.IssuedAt!.Value);

        var household = (await households.ListAsync(date, ct)).FirstOrDefault(x => x.ApartmentId == apartment);
        var description = deposit ? $"Đặt cọc giữ ô đỗ {label}" : renewal ? $"Gia hạn sử dụng ô đỗ {label}" : $"Phí sử dụng ô đỗ {label}";
        var type = deposit ? InvoiceType.PARKING_DEPOSIT : InvoiceType.PARKING_USAGE;
        var invoice = new Invoice(number, apartment, date, date, actor, now, date, due, description, type);
        invoice.SetParkingCollectionDeadline(closesAt);
        invoice.AddItem(type.ToString(), description, "FIXED", 1, price, actor, now, unitName: deposit ? "khoản" : "kỳ");
        invoice.Issue(actor, date, now, due);
        db.Invoices.Add(invoice);
        db.InvoiceRecipients.Add(new InvoiceRecipient(invoice.Id, user, residentName, null,
            household?.UnitNumber ?? "N/A", household?.AreaM2 ?? 0, resident, "PARKING_USER"));
        db.InvoiceStatusHistory.Add(new InvoiceStatusHistory(invoice.Id, InvoiceStatus.ISSUED, actor, now, InvoiceStatus.DRAFT, description));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.InvoiceNumber == number, ct);
            if (winner is not null) return (winner.Id, winner.IssuedAt!.Value);
            throw;
        }
        return (invoice.Id, now);
    }

    private static string ChargeNumber(Guid id, bool deposit) => deposit ? $"BD-{id:N}" : $"BU-{id:N}";

    public async Task<bool> CloseUsageIfUnpaidAsync(Guid id, Guid actor, DateTimeOffset now, IConfirmedPaymentSource payments,
        CancellationToken ct, bool purchaseBalance = false) => (await CloseChargeAsync(id,
            purchaseBalance ? InvoiceType.PARKING_PURCHASE : InvoiceType.PARKING_USAGE, actor, now, payments, ct)).PaidFully;

    public async Task<decimal> CloseDepositAsync(Guid id, Guid actor, DateTimeOffset now, IConfirmedPaymentSource payments,
        CancellationToken ct) => (await CloseChargeAsync(id, InvoiceType.PARKING_DEPOSIT, actor, now, payments, ct)).Paid;

    private async Task<(decimal Paid, bool PaidFully)> CloseChargeAsync(Guid id, InvoiceType type, Guid actor, DateTimeOffset now,
        IConfirmedPaymentSource payments, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({id.ToString()}, 0))", ct);
        var invoice = await db.Invoices.SingleAsync(i => i.Id == id && i.Type == type, ct);
        var paid = await payments.TotalAsync(id, ct);
        if (invoice.Status == InvoiceStatus.CANCELLED) return (paid, false);
        if (paid >= invoice.TotalAmount) return (paid, true);
        var reason = type == InvoiceType.PARKING_DEPOSIT ? "Đã kết thúc lượt giữ ô đỗ." : "Hết hạn thanh toán ô đỗ.";
        invoice.Cancel(actor, reason, now);
        db.InvoiceStatusHistory.Add(new InvoiceStatusHistory(id, InvoiceStatus.CANCELLED, actor, now, InvoiceStatus.ISSUED, reason));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (paid, false);
    }

    public async Task<(Guid Id, DateTimeOffset? Deadline)> IssueAsync(Guid purchaseId, Guid buyer, Guid resident, Guid apartment, string residentName,
        string label, decimal price, Guid manager, DateOnly date, DateTimeOffset now, CancellationToken ct,
        bool enforceDeadline = false, DateTimeOffset? paymentDeadline = null, DateOnly? dueDate = null)
    {
        var existing = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(x => x.SourceParkingPurchaseId == purchaseId, ct);
        if (existing is not null) return (existing.Id, existing.CollectionClosesAt);
        var household = (await households.ListAsync(date, ct)).FirstOrDefault(x => x.ApartmentId == apartment);
        var due = dueDate ?? date.AddDays(7);
        var invoice = new Invoice($"BX-{purchaseId:N}", apartment, date, date, manager, now, date, due,
            $"Mua ô đỗ {label}", InvoiceType.PARKING_PURCHASE, sourceParkingPurchaseId: purchaseId);
        if (enforceDeadline || paymentDeadline.HasValue) invoice.SetParkingCollectionDeadline(paymentDeadline ?? now.AddDays(7));
        invoice.AddItem("PARKING_PURCHASE", $"Mua ô đỗ {label}", "FIXED", 1, price, manager, now, unitName: "ô");
        invoice.Issue(manager, date, now, due);
        db.Invoices.Add(invoice);
        db.InvoiceRecipients.Add(new InvoiceRecipient(invoice.Id, buyer, residentName, null,
            household?.UnitNumber ?? "N/A", household?.AreaM2 ?? 0, resident, "PARKING_BUYER"));
        db.InvoiceStatusHistory.Add(new InvoiceStatusHistory(invoice.Id, InvoiceStatus.ISSUED, manager, now, InvoiceStatus.DRAFT, "Mua ô đỗ"));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(x => x.SourceParkingPurchaseId == purchaseId, ct);
            if (winner is not null) return (winner.Id, winner.CollectionClosesAt);
            throw;
        }
        return (invoice.Id, invoice.CollectionClosesAt);
    }
}
