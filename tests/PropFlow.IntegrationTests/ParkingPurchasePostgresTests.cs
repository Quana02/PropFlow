using Microsoft.EntityFrameworkCore;
using Npgsql;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Domain.Invoices;
using PropFlow.Modules.Billing.Infrastructure.Finance;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Payments.Domain.Payments;
using PropFlow.Modules.Payments.Infrastructure.Finance;
using PropFlow.Modules.Payments.Infrastructure.Persistence;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

public sealed class ParkingPurchasePostgresTests
{
    [ParkingPostgresFact]
    public async Task One_buyer_can_hold_a_space_and_full_verified_settlement_records_ownership_separately_from_occupancy()
    {
        var target = new NpgsqlConnectionStringBuilder(TestDatabaseConfiguration.GetConnectionString()) { Pooling = false };
        target.Database = "postgres";
        await using var admin = new NpgsqlConnection(target.ConnectionString);
        await admin.OpenAsync();
        var name = "propflow_parking_test_" + Guid.NewGuid().ToString("N");
        await TestDatabaseSafety.CreateAsync(admin, name);
        try
        {
            target.Database = name;
            var options = new DbContextOptionsBuilder<PropertyAssetsDbContext>()
                .UseNpgsql(target.ConnectionString, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "property_assets")).Options;
            var clock = new TestClock();
            var billingOptions = new DbContextOptionsBuilder<BillingDbContext>()
                .UseNpgsql(target.ConnectionString, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "billing")).Options;
            await using (var billing = new BillingDbContext(billingOptions)) await billing.Database.MigrateAsync();
            var paymentOptions = new DbContextOptionsBuilder<PaymentsDbContext>()
                .UseNpgsql(target.ConnectionString, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "payments")).Options;
            await using (var payments = new PaymentsDbContext(paymentOptions)) await payments.Database.MigrateAsync();
            var gateway = new SaleDependencies(billingOptions, paymentOptions);
            var manager = Guid.NewGuid();
            var staff = gateway.StaffId;
            Guid areaId;
            var slots = Enumerable.Range(0, 4)
                .Select(i => new ParkingShape(Guid.NewGuid(), "SPACE", $"A-{i + 1}", i * 120 + 20, 20, 100, 150)).ToArray();
            const decimal Price = 10_000_000m;
            await using (var setup = new PropertyAssetsDbContext(options))
            {
                await setup.Database.MigrateAsync();
                var workspace = new ParkingWorkspace(new EfParkingStore(setup), new UnusedRecognition(), clock);
                var area = await workspace.CreateAsync(new("Bãi xe thử"), manager, default);
                areaId = area.Id;
                area = await workspace.SaveAsync(areaId, new(area.Version, area.Name, ParkingDrawing.Empty with { Shapes = slots }), manager, default);
                area = await workspace.PublishAsync(areaId, new(area.Version), manager, default);
                await workspace.UpdatePricesAsync(areaId, new(area.Version, Price), manager, default);
            }
            async Task<T> Call<T>(Func<ParkingSales, Task<T>> action)
            {
                await using var db = new PropertyAssetsDbContext(options);
                return await action(new ParkingSales(db, gateway, clock));
            }
            async Task<ParkingAreaView> Read()
            {
                await using var db = new PropertyAssetsDbContext(options);
                return (await new EfParkingStore(db).ReadAsync(areaId, default))!;
            }
            foreach (var slot in slots)
            {
                var version = (await Read()).Version;
                await Call(async sales => { await sales.ConfigureAsync(areaId, slot.Id, new(version, true), manager, default); return true; });
            }
            var attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
            {
                var user = Guid.NewGuid();
                try { return (user, Purchase: await Call(x => x.RequestAsync(areaId, new(slots[0].Id, Price), user, default))); }
                catch (ParkingFailure ex) when (ex.Status == 409) { return (user, Purchase: (ParkingPurchaseView?)null); }
            }));
            var winner = Assert.Single(attempts.Where(a => a.Purchase is not null));
            var purchase = winner.Purchase!;
            Assert.Equal(purchase.Id, (await Call(x => x.RequestAsync(areaId, new(slots[0].Id, Price), winner.user, default))).Id);
            Assert.Equal("RESERVED", (await Read()).Spaces[0].ListingStatus);
            Assert.Equal(404, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.CancelAsync(purchase.Id, Guid.NewGuid(), default)))).Status);
            foreach (var index in new[] { 1, 2, 3 })
            {
                var held = await Call(x => x.RequestAsync(areaId, new(slots[index].Id, Price), winner.user, default));
                if (index == 1) await Call(x => x.CancelAsync(held.Id, winner.user, default));
                if (index == 2) await Call(x => x.RejectAsync(held.Id, manager, "Từ chối kiểm thử", default));
            }
            await Call(x => x.ApproveAsync(purchase.Id, manager, default));
            await Call(x => x.SubmitContractAsync(purchase.Id, new MemoryStream("%PDF-1.4"u8.ToArray()), manager, default));
            await Call(x => x.SignAsync(purchase.Id, Guid.NewGuid(), default));
            async Task Reconcile() => await Call(async x => { await x.ReconcileAsync(default); return true; });
            gateway.Signing = new("COMPLETED", true, false);
            await Reconcile();
            Assert.Null(Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id).InvoiceId);
            gateway.Signing = new("COMPLETED", true, true);
            await Reconcile();
            var awaiting = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id);
            var invoiceId = awaiting.InvoiceId!.Value;
            var now = clock.UtcNow;
            var firstPayment = new Payment("PARKING-TEST-1", invoiceId, Price - 1, "BANK_TRANSFER", now, now, winner.user);
            var lastPayment = new Payment("PARKING-TEST-2", invoiceId, 1, "BANK_TRANSFER", now, now, winner.user);
            firstPayment.Confirm(manager, Price, now);
            await using var paymentDb = new PaymentsDbContext(paymentOptions);
            paymentDb.Payments.AddRange(firstPayment, lastPayment);
            await paymentDb.SaveChangesAsync();
            await Reconcile();
            Assert.Equal("RESERVED", (await Read()).Spaces[0].ListingStatus);
            lastPayment.Confirm(manager, 1, now);
            await paymentDb.SaveChangesAsync();
            clock.UtcNow = clock.UtcNow.AddDays(3);
            await Reconcile();
            await Reconcile();
            var bought = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Status == ParkingPurchaseStatus.Sold);
            Assert.Equal(gateway.Buyer.ApartmentId, bought.ApartmentId);
            Assert.Equal(new[] { "SOLD", "AVAILABLE", "AVAILABLE", "AVAILABLE" }, (await Read()).Spaces.Select(x => x.ListingStatus));

            await Call(x => x.RegisterVehicleAsync(purchase.Id, winner.user, "43A-123.45", default));
            await Call(x => x.AssignAsync(purchase.Id, manager, staff, default));
            Assert.Equal(404, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.OperateAsync(purchase.Id, Guid.NewGuid(), new("HANDOVER", null), default)))).Status);
            foreach (var kind in new[] { "HANDOVER", "VERIFY_VEHICLE", "ENTRY", "EXIT" })
                await Call(x => x.OperateAsync(purchase.Id, staff, new(kind, null), default));
            var slotAfterExit = (await Read()).Spaces[0];
            Assert.Equal("AVAILABLE", slotAfterExit.Status);
            Assert.Equal("SOLD", slotAfterExit.ListingStatus);
            await using var audit = new PropertyAssetsDbContext(options);
            Assert.Equal(1, await audit.Set<ParkingAction>().CountAsync(x => x.Action == "PURCHASE_SOLD"));
            Assert.Equal(1, await audit.Set<ParkingAction>().CountAsync(x => x.Action == "PARKING_EXIT"));
            Assert.False(audit.Database.HasPendingModelChanges());
            await using var invoicing = new BillingDbContext(billingOptions);
            var invoice = await invoicing.Invoices.AsNoTracking().SingleAsync();
            Assert.Equal(bought.InvoiceId, invoice.Id);
            Assert.Equal(InvoiceType.PARKING_PURCHASE, invoice.Type);
            Assert.Equal(purchase.Id, invoice.SourceParkingPurchaseId);
            Assert.Equal(Price, invoice.TotalAmount);
            Assert.Equal(winner.user, (await invoicing.InvoiceRecipients.AsNoTracking().SingleAsync()).UserId);
            Assert.False(invoicing.Database.HasPendingModelChanges());
        }
        finally { await TestDatabaseSafety.DropAsync(admin, name); }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class SaleDependencies(DbContextOptions<BillingDbContext> billingOptions, DbContextOptions<PaymentsDbContext> paymentOptions) : IParkingSaleDependencies
    {
        public ParkingBuyer Buyer { get; } = new(Guid.NewGuid(), Guid.NewGuid(), "Cư dân thử");
        public Guid StaffId { get; } = Guid.NewGuid();
        public ParkingSigningState? Signing { get; set; }
        public Task<ParkingBuyer?> GetBuyerAsync(Guid userId, CancellationToken ct) => Task.FromResult<ParkingBuyer?>(Buyer);
        public Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct) => Task.FromResult(new[] { new ParkingStaffOption(StaffId, "Staff thử") });
        public void ValidateContract(byte[] pdf) => Assert.NotEmpty(pdf);
        public Task OpenSigningAsync(Guid id, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct) => Task.CompletedTask;
        public Task<ParkingSigningState?> ReadSigningAsync(Guid id, Guid buyer, DateTimeOffset now, CancellationToken ct) => Task.FromResult(Signing);
        public async Task<Guid> IssueInvoiceAsync(Guid id, ParkingBuyer buyer, Guid user, string label, Guid manager, decimal price, CancellationToken ct)
        {
            await using var db = new BillingDbContext(billingOptions);
            var invoicing = new ParkingPurchaseBilling(db, new Household());
            var now = DateTimeOffset.UtcNow;
            return await invoicing.IssueAsync(id, user, buyer.ResidentId, buyer.ApartmentId, buyer.Name, label, price,
                manager, DateOnly.FromDateTime(now.UtcDateTime), now, ct);
        }
        public async Task<decimal> ConfirmedPaymentAsync(Guid invoice, CancellationToken ct)
        {
            await using var payments = new PaymentsDbContext(paymentOptions);
            return await new ConfirmedPaymentSource(payments).TotalAsync(invoice, ct);
        }
    }

    private sealed class Household : IBillingHouseholdDirectory
    {
        public Task<IReadOnlyList<BillingHousehold>> ListAsync(DateOnly date, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<BillingHousehold>>([]);
    }

    private sealed class UnusedRecognition : IParkingPlanRecognition
    {
        public Task<ParkingRecognition> ReadAsync(byte[] content, string contentType, int page, CancellationToken ct) => throw new NotSupportedException();
    }
}
