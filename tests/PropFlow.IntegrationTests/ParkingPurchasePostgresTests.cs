using Microsoft.EntityFrameworkCore;
using Npgsql;
using PropFlow.Api.Composition;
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
using PropFlow.Modules.RemoteOnlineSign.Application;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Contracts;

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
            var signingAdmin = Guid.NewGuid();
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
            Assert.Equal(purchase.Id, Assert.Single(await Call(x => x.ListAsync("ADMIN", signingAdmin, default))).Id);
            Assert.Equal("parking_contract_required", (await Assert.ThrowsAsync<ParkingFailure>(() =>
                Call(x => x.SignAsync(purchase.Id, signingAdmin, default)))).Code);
            Assert.Equal(404, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.CancelAsync(purchase.Id, Guid.NewGuid(), default)))).Status);
            foreach (var index in new[] { 1, 2, 3 })
            {
                var held = await Call(x => x.RequestAsync(areaId, new(slots[index].Id, Price), winner.user, default));
                if (index == 1) await Call(x => x.CancelAsync(held.Id, winner.user, default));
                if (index == 2) await Call(x => x.RejectAsync(held.Id, signingAdmin, "Từ chối kiểm thử", default));
            }
            var pdf = "%PDF-1.4"u8.ToArray();
            using var upload = new MemoryStream(pdf);
            gateway.FailOpeningDraft = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Call(x => x.SignAsync(purchase.Id, signingAdmin, default, upload)));
            var saved = Assert.Single(await Call(x => x.ListAsync("ADMIN", signingAdmin, default)), x => x.Id == purchase.Id);
            Assert.Equal(ParkingPurchaseStatus.Signing, saved.Status);
            Assert.True(saved.HasContractDraft);
            var otherAdmin = Guid.NewGuid();
            Assert.DoesNotContain(await Call(x => x.ListAsync("ADMIN", otherAdmin, default)), x => x.Id == purchase.Id);
            Assert.Equal(409, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.SignAsync(purchase.Id, otherAdmin, default)))).Status);
            Assert.Null(Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id).ContractId);
            var signing = await Call(x => x.SignAsync(purchase.Id, signingAdmin, default));
            Assert.Equal(purchase.Id, signing.ContractId);
            var opened = gateway.OpenedDraft!.Value;
            Assert.Equal(signingAdmin, opened.Admin);
            Assert.Equal(winner.user, opened.Buyer);
            Assert.Equal(pdf, opened.Pdf);
            async Task Reconcile() => await Call(async x => { await x.ReconcileAsync(default); return true; });
            var extendedDeadline = purchase.ExpiresAt.AddDays(2).ToUnixTimeSeconds();
            gateway.Signing = new("DRAFT", false, false, DateTimeOffset.FromUnixTimeSeconds(extendedDeadline));
            await Reconcile();
            var extended = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id);
            Assert.Equal(extendedDeadline, extended.ExpiresAt.ToUnixTimeSeconds());
            gateway.Signing = new("COMPLETED", true, false);
            await Reconcile();
            Assert.Null(Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id).InvoiceId);
            Assert.Equal(409, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.IssueAndSendInvoiceAsync(purchase.Id, signingAdmin, default)))).Status);
            Assert.Equal(404, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.IssueAndSendInvoiceAsync(purchase.Id, otherAdmin, default)))).Status);
            gateway.Signing = new("COMPLETED", true, true);
            await Reconcile();
            var awaiting = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == purchase.Id);
            Assert.Equal(ParkingPurchaseStatus.AwaitingPayment, awaiting.Status);
            var invoiceId = Assert.IsType<Guid>(awaiting.InvoiceId);
            Assert.Equal(invoiceId, await Call(x => x.IssueAndSendInvoiceAsync(purchase.Id, signingAdmin, default)));
            Assert.Equal(invoiceId, Assert.Single(gateway.NotifiedInvoices));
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
            Assert.NotNull(bought.ContractId);
            var managerPurchase = Assert.Single(await Call(x => x.ListAsync("MANAGER", manager, default)), x => x.Id == purchase.Id);
            Assert.Null(managerPurchase.ContractId);
            Assert.Contains(await Call(x => x.ListAsync("ADMIN", signingAdmin, default)), x => x.Id == purchase.Id && x.Status == ParkingPurchaseStatus.Sold);
            Assert.Equal(new[] { "SOLD", "AVAILABLE", "AVAILABLE", "AVAILABLE" }, (await Read()).Spaces.Select(x => x.ListingStatus));

            await Call(x => x.RegisterVehicleAsync(purchase.Id, winner.user, "43A-123.45", default));
            Assert.Null((await Call(x => x.AssignAsync(purchase.Id, manager, staff, default))).ContractId);
            Assert.Equal(404, (await Assert.ThrowsAsync<ParkingFailure>(() => Call(x => x.OperateAsync(purchase.Id, Guid.NewGuid(), new("HANDOVER", null), default)))).Status);
            foreach (var kind in new[] { "HANDOVER", "VERIFY_VEHICLE", "ENTRY", "EXIT" })
                await Call(x => x.OperateAsync(purchase.Id, staff, new(kind, null), default));
            var slotAfterExit = (await Read()).Spaces[0];
            Assert.Equal("AVAILABLE", slotAfterExit.Status);
            Assert.Equal("SOLD", slotAfterExit.ListingStatus);
            var purchaseInfo = Assert.IsType<ParkingSpacePurchaseInfo>(slotAfterExit.Purchase);
            Assert.Equal(gateway.Buyer.Name, purchaseInfo.BuyerName);
            Assert.Equal(Price, purchaseInfo.AgreedPriceVnd);
            Assert.True(purchaseInfo.HandedOver);
            Assert.Equal("43A12345", purchaseInfo.VehiclePlate);
            await using (var readDb = new PropertyAssetsDbContext(options))
            {
                var store = new EfParkingStore(readDb);
                var owned = Assert.IsType<PublishedParkingArea>(await store.ReadPublishedAsync(areaId, default, winner.user));
                Assert.Equal(purchaseInfo, owned.Spaces[0].Purchase);
                var other = Assert.IsType<PublishedParkingArea>(await store.ReadPublishedAsync(areaId, default, Guid.NewGuid()));
                Assert.Equal(ParkingListingStatus.Sold, other.Spaces[0].ListingStatus);
                Assert.Null(other.Spaces[0].Purchase);
                Assert.Null(other.Spaces[0].PriceVnd);
            }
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

            var toDelete = await Call(x => x.RequestAsync(areaId, new(slots[1].Id, Price), winner.user, default));
            using var draftPdf = new MemoryStream(pdf);
            await Call(x => x.SignAsync(toDelete.Id, signingAdmin, default, draftPdf));
            async Task DeleteDraftReservation(bool commit, Guid? actor = null, Guid? buyer = null)
            {
                await using var connection = new NpgsqlConnection(target.ConnectionString);
                await using var contracts = new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>().UseNpgsql(connection).Options);
                await using var assets = new PropertyAssetsDbContext(new DbContextOptionsBuilder<PropertyAssetsDbContext>().UseNpgsql(connection).Options);
                await using var transaction = await contracts.Database.BeginTransactionAsync();
                await new ParkingReservationCancellation(contracts, assets, clock).CancelDraftAsync(toDelete.Id, actor ?? signingAdmin, buyer ?? winner.user, default);
                if (commit) await transaction.CommitAsync();
            }
            Assert.Equal(404, (await Assert.ThrowsAsync<RemoteContractException>(() => DeleteDraftReservation(true, actor: Guid.NewGuid()))).Status);
            Assert.Equal(404, (await Assert.ThrowsAsync<RemoteContractException>(() => DeleteDraftReservation(true, buyer: Guid.NewGuid()))).Status);
            await DeleteDraftReservation(false);
            Assert.Equal(ParkingPurchaseStatus.Signing, Assert.Single(await Call(x => x.ListAsync("ADMIN", signingAdmin, default)), x => x.Id == toDelete.Id).Status);
            Assert.Equal("RESERVED", (await Read()).Spaces[1].ListingStatus);
            await DeleteDraftReservation(true);
            Assert.Equal(ParkingPurchaseStatus.Cancelled, Assert.Single(await Call(x => x.ListAsync("ADMIN", signingAdmin, default)), x => x.Id == toDelete.Id).Status);
            gateway.Signing = new("CANCELLED", false, false);
            await Reconcile();
            var deleted = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == toDelete.Id);
            Assert.Equal(ParkingPurchaseStatus.Cancelled, deleted.Status);
            Assert.False(deleted.HasContractDraft);
            Assert.Equal("AVAILABLE", (await Read()).Spaces[1].ListingStatus);

            var toRenew = await Call(x => x.RequestAsync(areaId, new(slots[2].Id, Price), winner.user, default));
            using var renewalPdf = new MemoryStream(pdf);
            await Call(x => x.SignAsync(toRenew.Id, signingAdmin, default, renewalPdf));
            gateway.Signing = new("EXPIRED", false, false);
            await Reconcile();
            Assert.Equal("AVAILABLE", (await Read()).Spaces[2].ListingStatus);
            var anotherBuyer = Guid.NewGuid();
            var otherHold = await Call(x => x.RequestAsync(areaId, new(slots[2].Id, Price), anotherBuyer, default));
            var newDeadline = clock.UtcNow.AddDays(2);
            async Task Renew(bool commit = true)
            {
                await using var connection = new NpgsqlConnection(target.ConnectionString);
                await using var contracts = new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>().UseNpgsql(connection).Options);
                await using var assets = new PropertyAssetsDbContext(new DbContextOptionsBuilder<PropertyAssetsDbContext>().UseNpgsql(connection).Options);
                var renewal = new ParkingReservationRenewal(contracts, assets, new ActiveResidence(gateway.Buyer), new BuildingTimeZone(), clock);
                await using var transaction = await contracts.Database.BeginTransactionAsync();
                await renewal.RenewAsync(toRenew.Id, signingAdmin, winner.user, newDeadline, true, default);
                if (commit) await transaction.CommitAsync();
            }
            Assert.Equal(409, (await Assert.ThrowsAsync<RemoteContractException>(() => Renew())).Status);
            await Call(x => x.CancelAsync(otherHold.Id, anotherBuyer, default));
            await Renew(commit: false);
            Assert.Equal("AVAILABLE", (await Read()).Spaces[2].ListingStatus);
            await Renew();
            Assert.Equal("RESERVED", (await Read()).Spaces[2].ListingStatus);
            var renewed = Assert.Single(await Call(x => x.ListAsync("RESIDENT", winner.user, default)), x => x.Id == toRenew.Id);
            Assert.Equal(ParkingPurchaseStatus.Signing, renewed.Status);
            Assert.Equal(newDeadline.ToUnixTimeSeconds(), renewed.ExpiresAt.ToUnixTimeSeconds());
            Assert.Equal(toRenew.Id, renewed.ContractId);

            async Task CancelReservation(Guid id, string reason, bool commit=true, Guid? actor=null, Guid? buyer=null)
            {
                await using var connection=new NpgsqlConnection(target.ConnectionString);
                await using var contracts=new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>().UseNpgsql(connection).Options);
                await using var assets=new PropertyAssetsDbContext(new DbContextOptionsBuilder<PropertyAssetsDbContext>().UseNpgsql(connection).Options);
                await using var transaction=await contracts.Database.BeginTransactionAsync();
                var cancellation=new ParkingReservationCancellation(contracts,assets,clock);
                await cancellation.CancelAsync(id,actor??signingAdmin,buyer??winner.user,reason,default);
                if(commit)await transaction.CommitAsync();
            }
            foreach(var length in new[]{401,500})
                Assert.Equal(400,(await Assert.ThrowsAsync<RemoteContractException>(()=>CancelReservation(toRenew.Id,new string('x',length)))).Status);
            Assert.Equal(404,(await Assert.ThrowsAsync<RemoteContractException>(()=>CancelReservation(toRenew.Id,"Fixture",actor:Guid.NewGuid()))).Status);
            Assert.Equal(404,(await Assert.ThrowsAsync<RemoteContractException>(()=>CancelReservation(toRenew.Id,"Fixture",buyer:Guid.NewGuid()))).Status);
            Assert.Equal(409,(await Assert.ThrowsAsync<RemoteContractException>(()=>CancelReservation(purchase.Id,"Already invoiced"))).Status);
            await CancelReservation(toRenew.Id,new string('x',400),commit:false);
            Assert.Equal("RESERVED",(await Read()).Spaces[2].ListingStatus);
            await CancelReservation(toRenew.Id,new string('x',400));
            var cancelled=Assert.Single(await Call(x=>x.ListAsync("RESIDENT",winner.user,default)),x=>x.Id==toRenew.Id);
            Assert.Equal(ParkingPurchaseStatus.Rejected,cancelled.Status);
            Assert.Equal(new string('x',400),cancelled.Reason);
            var replacement=await Call(x=>x.RequestAsync(areaId,new(slots[2].Id,Price),anotherBuyer,default));
            await CancelReservation(toRenew.Id,"Historical cancellation");
            Assert.Equal("RESERVED",(await Read()).Spaces[2].ListingStatus);
            Assert.Equal(ParkingPurchaseStatus.Requested,Assert.Single(await Call(x=>x.ListAsync("RESIDENT",anotherBuyer,default)),x=>x.Id==replacement.Id).Status);

            Guid archivedAreaId;
            var archivedSlot=new ParkingShape(Guid.NewGuid(),"SPACE","H-01",20,20,100,150);
            await using(var assets=new PropertyAssetsDbContext(options))
            {
                var workspace=new ParkingWorkspace(new EfParkingStore(assets),new UnusedRecognition(),clock);
                var historical=await workspace.CreateAsync(new("Historical cancelled fixture"),manager,default);
                archivedAreaId=historical.Id;
                historical=await workspace.SaveAsync(historical.Id,new(historical.Version,historical.Name,ParkingDrawing.Empty with {Shapes=[archivedSlot]}),manager,default);
                historical=await workspace.PublishAsync(historical.Id,new(historical.Version),manager,default);
                await workspace.UpdatePricesAsync(historical.Id,new(historical.Version,Price),manager,default);
            }
            await Call(async x=>{
                await using var read=new PropertyAssetsDbContext(options);
                var historical=await read.Set<ParkingArea>().AsNoTracking().SingleAsync(x=>x.Id==archivedAreaId);
                await x.ConfigureAsync(archivedAreaId,archivedSlot.Id,new(historical.Version,true),manager,default);return true;});
            var historicalPurchase=await Call(x=>x.RequestAsync(archivedAreaId,new(archivedSlot.Id,Price),winner.user,default));
            using(var historicalPdf=new MemoryStream(pdf))await Call(x=>x.SignAsync(historicalPurchase.Id,signingAdmin,default,historicalPdf));
            gateway.Signing=new("EXPIRED",false,false);
            await Reconcile();
            await using(var assets=new PropertyAssetsDbContext(options))
            {
                var workspace=new ParkingWorkspace(new EfParkingStore(assets),new UnusedRecognition(),clock);
                var historical=await assets.Set<ParkingArea>().SingleAsync(x=>x.Id==archivedAreaId);
                var removed=await workspace.RemovePublishedDrawingAsync(historical.Id,historical.Version,manager,default);
                await workspace.ArchiveDraftAsync(historical.Id,removed.Version,manager,default);
            }
            await CancelReservation(historicalPurchase.Id,"Close expired historical contract");
            Assert.Equal("RESERVED",(await Read()).Spaces[2].ListingStatus);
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
        public bool FailOpeningDraft { get; set; }
        public (Guid Admin, Guid Buyer, byte[] Pdf)? OpenedDraft { get; private set; }
        public HashSet<Guid> NotifiedInvoices { get; } = [];
        public Task NotifyInvoiceAsync(Guid invoice, CancellationToken ct)
        {
            NotifiedInvoices.Add(invoice);
            return Task.CompletedTask;
        }
        public Task<ParkingBuyer?> GetBuyerAsync(Guid userId, CancellationToken ct) => Task.FromResult<ParkingBuyer?>(Buyer);
        public Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct) => Task.FromResult(new[] { new ParkingStaffOption(StaffId, "Staff thử") });
        public void ValidateContract(byte[] pdf) => Assert.NotEmpty(pdf);
        public Task OpenSigningAsync(Guid id, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct)
        {
            if (FailOpeningDraft)
            {
                FailOpeningDraft = false;
                throw new InvalidOperationException("Gián đoạn khi mở bản nháp ký.");
            }
            OpenedDraft = (admin, buyer, pdf);
            return Task.CompletedTask;
        }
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

    private sealed class ActiveResidence(ParkingBuyer buyer) : IResidentResidenceSource
    {
        public Task<ActiveResidentResidence?> FindActiveAsync(Guid userId, DateOnly date, CancellationToken ct) =>
            Task.FromResult<ActiveResidentResidence?>(new(buyer.ResidentId, Guid.NewGuid(), buyer.ApartmentId));
    }

    private sealed class BuildingTimeZone : ICurrentBuildingTimeZone
    {
        public Task<string> GetAsync(CancellationToken ct) => Task.FromResult(TimeZoneInfo.Utc.Id);
    }

    private sealed class UnusedRecognition : IParkingPlanRecognition
    {
        public Task<ParkingRecognition> ReadAsync(byte[] content, string contentType, int page, CancellationToken ct) => throw new NotSupportedException();
    }
}
