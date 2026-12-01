using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Domain.Invoices;
using PropFlow.Modules.Billing.Domain.InvoiceStatusHistories;
using PropFlow.Modules.Billing.Infrastructure.Persistence;

namespace PropFlow.Modules.Billing.Infrastructure.Finance;

public sealed class ParkingPurchaseBilling(BillingDbContext db, IBillingHouseholdDirectory households)
{
    public async Task<Guid> IssueAsync(Guid purchaseId, Guid buyer, Guid resident, Guid apartment, string residentName,
        string label, decimal price, Guid manager, DateOnly date, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(x => x.SourceParkingPurchaseId == purchaseId, ct);
        if (existing is not null) return existing.Id;
        var household = (await households.ListAsync(date, ct)).FirstOrDefault(x => x.ApartmentId == apartment);
        var invoice = new Invoice($"BX-{purchaseId:N}", apartment, date, date, manager, now, date, date.AddDays(7),
            $"Mua ô đỗ {label}", InvoiceType.PARKING_PURCHASE, sourceParkingPurchaseId: purchaseId);
        invoice.AddItem("PARKING_PURCHASE", $"Mua ô đỗ {label}", "FIXED", 1, price, manager, now, unitName: "ô");
        invoice.Issue(manager, date, now, date.AddDays(7));
        db.Invoices.Add(invoice);
        db.InvoiceRecipients.Add(new InvoiceRecipient(invoice.Id, buyer, residentName, null,
            household?.UnitNumber ?? "N/A", household?.AreaM2 ?? 0, resident, "PARKING_BUYER"));
        db.InvoiceStatusHistory.Add(new InvoiceStatusHistory(invoice.Id, InvoiceStatus.ISSUED, manager, now, InvoiceStatus.DRAFT, "Mua ô đỗ"));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var winner = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(x => x.SourceParkingPurchaseId == purchaseId, ct);
            if (winner is not null) return winner.Id;
            throw;
        }
        return invoice.Id;
    }
}
