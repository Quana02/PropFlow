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

            var soldSpace = (await Read()).Spaces[0];
            Assert.Equal("AVAILABLE", soldSpace.Status);
            Assert.Equal("SOLD", soldSpace.ListingStatus);
            var purchaseInfo = Assert.IsType<ParkingSpacePurchaseInfo>(soldSpace.Purchase);
            Assert.Equal(gateway.Buyer.Name, purchaseInfo.BuyerName);
            Assert.Equal(Price, purchaseInfo.AgreedPriceVnd);
            await using (var readDb = new PropertyAssetsDbContext(options))
            {
                var store = new EfParkingStore(readDb);
                var owned = Assert.IsType<PublishedParkingArea>(await store.ReadPublishedAsync(areaId, default, winner.user));
                Assert.Equal(purchaseInfo, owned.Spaces[0].Purchase);
                var other = Assert.IsType<PublishedParkingArea>(await store.ReadPublishedAsync(areaId, default, Guid.NewGuid()));
                Assert.Equal(ParkingListingStatus.Sold, other.Spaces[0].ListingStatus);
                Assert.Null(other.Spaces[0].Purchase);
                Assert.Null(other.Spaces[0].PriceVnd);
                var directory = await store.ReadResidentsAsync(gateway.Buyer.ResidentId, null, 1, default);
                var buyerDirectory = Assert.Single(directory.Items);
                Assert.Equal(gateway.Buyer.Name, buyerDirectory.ResidentName);
                var saleRight = Assert.Single(buyerDirectory.Rights);
                Assert.Equal(soldSpace.Id, saleRight.SpaceId);
                Assert.Equal(ParkingPurchaseStatus.Sold, saleRight.Status);
                Assert.Null(saleRight.UsageMonths);
                Assert.Equal(purchaseInfo.SoldAt, saleRight.StartsAt);
                Assert.Empty(saleRight.Renewals);

                var workspace = new ParkingWorkspace(store, new UnusedRecognition(), clock);
                Assert.Contains(await workspace.ListAsync(default, includeUsageHistory: true), area => area.Id == areaId);
                var unfiltered = await workspace.ListSpaceUsageAsync(null, 1, default, areaId);
                Assert.Equal(slots.Length, unfiltered.TotalSpaces);
                Assert.Empty(unfiltered.Items.Single(item => item.SpaceId == slots[1].Id).Residents);
                var soldDay = DateOnly.FromDateTime(purchaseInfo.SoldAt!.Value.ToOffset(TimeSpan.FromHours(7)).DateTime);
                var onSoldDay = await workspace.ListSpaceUsageAsync(null, 1, default, areaId, soldDay, soldDay);
                var soldItem = Assert.Single(onSoldDay.Items);
                Assert.Equal(soldSpace.Id, soldItem.SpaceId);
                Assert.Equal(ParkingPurchaseStatus.Sold, Assert.Single(Assert.Single(soldItem.Residents).Rights).Status);
                Assert.Empty((await workspace.ListSpaceUsageAsync(null, 1, default, areaId, soldDay.AddDays(1), soldDay.AddDays(1))).Items);
                var purchasesOnly = await workspace.ListSpaceUsageAsync(null, 1, default, areaId,
                    soldDay, soldDay, ParkingUsageType.Purchase);
                Assert.Equal(soldSpace.Id, Assert.Single(purchasesOnly.Items).SpaceId);
                Assert.Empty((await workspace.ListSpaceUsageAsync(null, 1, default, areaId,
                    soldDay, soldDay, ParkingUsageType.Rent)).Items);
            }
            await using (var statusDb = new PropertyAssetsDbContext(options))
            {
                var workspace = new ParkingWorkspace(new EfParkingStore(statusDb), new UnusedRecognition(), clock);
                var area = await workspace.GetAsync(areaId, default);
                var blocked = await Assert.ThrowsAsync<ParkingFailure>(() =>
                    workspace.ChangeSpaceAsync(areaId, soldSpace.Id, new(area.Version, "IN_USE", ""), manager, default));
                Assert.Equal("parking_allocated_maintenance_only", blocked.Code);
                var updated = await workspace.ChangeSpaceAsync(areaId, soldSpace.Id,
                    new(area.Version, "MAINTENANCE", "Sơn lại vạch ô đỗ"), manager, default);
                var maintained = Assert.Single(updated.Spaces, space => space.Id == soldSpace.Id);
                Assert.Equal("MAINTENANCE", maintained.Status);
                Assert.Equal(ParkingListingStatus.Sold, maintained.ListingStatus);
                Assert.Equal(purchaseInfo, maintained.Purchase);
                var recovered = await workspace.ChangeSpaceAsync(areaId, maintained.Id,
                    new(updated.Version, "AVAILABLE", "Đã hoàn tất bảo trì"), manager, default);
                var ready = Assert.Single(recovered.Spaces, space => space.Id == maintained.Id);
                Assert.Equal("AVAILABLE", ready.Status);
                Assert.Equal(ParkingListingStatus.Sold, ready.ListingStatus);
                Assert.Equal(purchaseInfo, ready.Purchase);
            }
            await using var audit = new PropertyAssetsDbContext(options);
            Assert.Equal(1, await audit.Set<ParkingAction>().CountAsync(x => x.Action == "PURCHASE_SOLD"));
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

    [ParkingPostgresFact]
    public async Task Usage_reserves_for_one_resident_requires_approval_and_renews_without_staff_assignment()
    {
        var target = new NpgsqlConnectionStringBuilder(TestDatabaseConfiguration.GetConnectionString()) { Pooling = false, Database = "postgres" };
        await using var admin = new NpgsqlConnection(target.ConnectionString);
        await admin.OpenAsync();
        var name = "propflow_parking_test_" + Guid.NewGuid().ToString("N");
        await TestDatabaseSafety.CreateAsync(admin, name);
        try
        {
            target.Database = name;
            var assetsOptions = new DbContextOptionsBuilder<PropertyAssetsDbContext>()
                .UseNpgsql(target.ConnectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "property_assets")).Options;
            var billingOptions = new DbContextOptionsBuilder<BillingDbContext>()
                .UseNpgsql(target.ConnectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "billing")).Options;
            var paymentOptions = new DbContextOptionsBuilder<PaymentsDbContext>()
                .UseNpgsql(target.ConnectionString, o => o.MigrationsHistoryTable("__EFMigrationsHistory", "payments")).Options;
            await using (var billing = new BillingDbContext(billingOptions)) await billing.Database.MigrateAsync();
            await using (var payments = new PaymentsDbContext(paymentOptions)) await payments.Database.MigrateAsync();
            var clock = new TestClock();
            var gateway = new SaleDependencies(billingOptions, paymentOptions) { Clock = clock };
            var user = Guid.NewGuid();
            var other = Guid.NewGuid();
            var manager = Guid.NewGuid();
            var investor = Guid.NewGuid();
            var slot = new ParkingShape(Guid.NewGuid(), "SPACE", "A01", 20, 20, 100, 150);
            const decimal price = 100_000m;
            Guid areaId;
            await using (var setup = new PropertyAssetsDbContext(assetsOptions))
            {
                await setup.Database.MigrateAsync();
                var workspace = new ParkingWorkspace(new EfParkingStore(setup), new UnusedRecognition(), clock);
                var area = await workspace.CreateAsync(new("Bãi xe theo kỳ"), manager, default);
                area = await workspace.SaveAsync(area.Id, new(area.Version, area.Name, ParkingDrawing.Empty with { Shapes = [slot] }), manager, default);
                area = await workspace.PublishAsync(area.Id, new(area.Version), manager, default);
                area = await workspace.UpdatePricesAsync(area.Id, new(area.Version, price), manager, default);
                areaId = area.Id;
            }
            async Task<T> Call<T>(Func<ParkingSales, Task<T>> action)
            {
                await using var db = new PropertyAssetsDbContext(assetsOptions);
                return await action(new ParkingSales(db, gateway, clock, usage: gateway));
            }
            async Task<ParkingAreaView> Read()
            {
                await using var db = new PropertyAssetsDbContext(assetsOptions);
                await using var billing = new BillingDbContext(billingOptions);
                await using var payments = new PaymentsDbContext(paymentOptions);
                var progress = new ParkingInvoiceProgressSource(new InvoiceFinancialSource(billing), new ConfirmedPaymentSource(payments));
                return (await new EfParkingStore(db, invoiceProgress: progress).ReadAsync(areaId, default))!;
            }
            async Task Tick() => await Call(async flow => { await flow.ReconcileAsync(default); return true; });
            async Task<ParkingPurchaseView> Mine() => Assert.Single(await Call(flow => flow.ListAsync("RESIDENT", user, default)));
            async Task Pay(Guid invoice, decimal amount = price)
            {
                await using var db = new PaymentsDbContext(paymentOptions);
                var payment = new Payment(Guid.NewGuid().ToString("N"), invoice, amount, "BANK_TRANSFER", clock.UtcNow, clock.UtcNow, user);
                payment.Confirm(investor, amount, clock.UtcNow);
                db.Payments.Add(payment);
                await db.SaveChangesAsync();
            }

            const decimal deposit = 20_000m;
            const string terms = "Giữ ô theo thời hạn đã xác nhận.";
            async Task ConfigureOffer(bool open, int? months, ParkingOfferDetails? details)
            {
                var version = (await Read()).Version;
                await Call(async flow =>
                {
                    await flow.ConfigureAsync(areaId, slot.Id, new(version, open, months, details), manager, default);
                    return true;
                });
            }

            await ConfigureOffer(true, null, new(price * 2, terms, deposit));
            var sale = Assert.Single((await Read()).Spaces);
            Assert.True(sale.IsForSale);
            Assert.Null(sale.UsageMonths);
            Assert.Equal(price * 2, sale.PriceVnd);
            await ConfigureOffer(false, null, null);
            Assert.False(Assert.Single((await Read()).Spaces).IsForSale);
            var invalidOffer = await Assert.ThrowsAsync<ParkingFailure>(() => ConfigureOffer(true, 12, new(price, terms, price)));
            Assert.Equal("parking_deposit_invalid", invalidOffer.Code);
            Assert.False(Assert.Single((await Read()).Spaces).IsForSale);
            var invalidTerm = await Assert.ThrowsAsync<ParkingFailure>(() => ConfigureOffer(true, 13, new(price, terms, deposit)));
            Assert.Equal("parking_usage_period_invalid", invalidTerm.Code);

            await ConfigureOffer(true, 12, new(price * 12, terms, deposit));
            var annual = Assert.Single((await Read()).Spaces);
            Assert.Equal(12, annual.UsageMonths);
            Assert.Equal(price * 12, annual.PriceVnd);
            const int termMonths = 6;
            await ConfigureOffer(true, termMonths, new(price, terms, deposit));
            var monthly = Assert.Single((await Read()).Spaces);
            Assert.Equal(termMonths, monthly.UsageMonths);
            Assert.Equal(price, monthly.PriceVnd);
            Assert.Equal(deposit, monthly.DepositVnd);
            Assert.Equal(terms, monthly.Terms);
            Assert.Equal("parking_terms_changed", (await Assert.ThrowsAsync<ParkingFailure>(() =>
                Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths, deposit, ParkingOfferTerms.Default), user, default)))).Code);
            async Task<(Guid Resident, ParkingPurchaseView? Request)> TryRequest(Guid resident)
            {
                try { return (resident, await Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths, deposit, terms), resident, default))); }
                catch (ParkingFailure failure) when (failure.Code == "parking_sale_unavailable") { return (resident, null); }
            }
            var applicants = await Task.WhenAll(TryRequest(user), TryRequest(other));
            var winner = Assert.Single(applicants, applicant => applicant.Request is not null);
            user = winner.Resident;
            other = Assert.Single(applicants, applicant => applicant.Request is null).Resident;
            var requested = winner.Request!;
            Assert.Equal(requested.Id, Assert.Single(await Call(flow => flow.ListAsync("ADMIN", investor, default))).Id);
            Assert.Equal(terms, requested.Terms);
            Assert.Equal(ParkingListingStatus.Reserved, Assert.Single((await Read()).Spaces).ListingStatus);
            Assert.Equal(new(ParkingReservationStep.Deposit, (await Mine()).ExpiresAt),
                Assert.Single((await Read()).Spaces).Purchase?.NextMilestone);
            Assert.Equal(requested.Id, (await Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths), user, default))).Id);
            using var pdf = new MemoryStream("%PDF-1.4"u8.ToArray());
            await Assert.ThrowsAsync<ParkingFailure>(() => Call(flow => flow.SignAsync(requested.Id, investor, default, pdf)));
            Assert.Equal("parking_deposit_pending", (await Assert.ThrowsAsync<ParkingFailure>(() =>
                Call(flow => flow.ApproveUsageAsync(requested.Id, investor, default)))).Code);
            await Tick();
            var depositInvoice = (await Mine()).DepositInvoiceId!.Value;
            await Pay(depositInvoice, deposit);
            await Tick();
            Assert.Equal(deposit, (await Mine()).DepositPaidVnd);
            await Call(flow => flow.ApproveUsageAsync(requested.Id, investor, default));
            Assert.Equal(ParkingListingStatus.Reserved, Assert.Single((await Read()).Spaces).ListingStatus);
            Assert.Equal(ParkingReservationStep.Hold, Assert.Single((await Read()).Spaces).Purchase?.NextMilestone?.Step);
            pdf.Position = 0;
            await Call(flow => flow.SignAsync(requested.Id, investor, default, pdf));
            var deadline = (await Mine()).ExpiresAt;
            gateway.Signing = new("PENDING_RESIDENT_SIGNATURE", true, false, deadline);
            await Tick();
            var preview = await Mine();
            Assert.Equal(ParkingPurchaseStatus.Signing, preview.Status);
            Assert.NotNull(preview.ContractId);
            Assert.Equal(deadline, preview.PaymentDueAt);
            var balanceInvoice = Assert.IsType<Guid>(preview.InvoiceId);
            var balanceMilestone = Assert.Single((await Read()).Spaces).Purchase?.NextMilestone;
            Assert.Equal(ParkingReservationStep.Balance, balanceMilestone?.Step);
            Assert.Equal(deadline, balanceMilestone?.Deadline);
            await using (var billing = new BillingDbContext(billingOptions))
                Assert.Equal(price - deposit, (await new InvoiceFinancialSource(billing).FindAsync(balanceInvoice, default))!.TotalAmount);

            async Task<ParkingSigningPayment> ReadSigningPayment()
            {
                await using var assets = new PropertyAssetsDbContext(assetsOptions);
                await using var payments = new PaymentsDbContext(paymentOptions);
                return await new ParkingSigningPaymentSource(assets, new ConfirmedPaymentSource(payments))
                    .GetAsync(requested.Id, user, default);
            }

            Assert.Equal(new(false, balanceInvoice), await ReadSigningPayment());
            var partialBalance = (price - deposit) / 2;
            await Pay(balanceInvoice, partialBalance);
            Assert.Equal(new(false, balanceInvoice), await ReadSigningPayment());
            Assert.Equal(balanceMilestone, Assert.Single((await Read()).Spaces).Purchase?.NextMilestone);
            await Pay(balanceInvoice, price - deposit - partialBalance);
            Assert.Equal(new(true, balanceInvoice), await ReadSigningPayment());
            await Tick();
            Assert.Equal(ParkingPurchaseStatus.Signing, (await Mine()).Status);
            Assert.Equal(ParkingListingStatus.Reserved, Assert.Single((await Read()).Spaces).ListingStatus);
            Assert.Equal(new(ParkingReservationStep.Signature, deadline),
                Assert.Single((await Read()).Spaces).Purchase?.NextMilestone);

            gateway.Signing = new("COMPLETED", true, true);
            await Tick();
            await Tick();
            var active = await Mine();
            Assert.Equal(ParkingPurchaseStatus.ActiveUsage, active.Status);
            Assert.Equal(balanceInvoice, active.InvoiceId);
            Assert.Equal(active.UsageStartsAt!.Value.AddMonths(termMonths), active.UsageEndsAt);
            Assert.Equal(ParkingListingStatus.AssignedUsage, Assert.Single((await Read()).Spaces).ListingStatus);
            Assert.Null(active.Renewals?.SingleOrDefault());
            var initialUsage = Assert.IsType<ParkingSpacePurchaseInfo>(Assert.Single((await Read()).Spaces).Purchase);
            Assert.Equal(active.UsageStartsAt, initialUsage.UsageStartsAt);
            Assert.Null(initialUsage.RenewalHistory);
            await using (var statusDb = new PropertyAssetsDbContext(assetsOptions))
            {
                var workspace = new ParkingWorkspace(new EfParkingStore(statusDb), new UnusedRecognition(), clock);
                var area = await workspace.GetAsync(areaId, default);
                foreach (var operationalState in new[] { "AVAILABLE", "IN_USE" })
                {
                    var blocked = await Assert.ThrowsAsync<ParkingFailure>(() =>
                        workspace.ChangeSpaceAsync(areaId, slot.Id, new(area.Version, operationalState, ""), manager, default));
                    Assert.Equal("parking_allocated_maintenance_only", blocked.Code);
                }
                var maintained = await workspace.ChangeSpaceAsync(areaId, slot.Id,
                    new(area.Version, "MAINTENANCE", "Bảo trì ô đang thuê"), manager, default);
                var recovered = await workspace.ChangeSpaceAsync(areaId, slot.Id,
                    new(maintained.Version, "AVAILABLE", "Đã hoàn tất bảo trì"), manager, default);
                var ready = Assert.Single(recovered.Spaces);
                Assert.Equal("AVAILABLE", ready.Status);
                Assert.Equal(ParkingListingStatus.AssignedUsage, ready.ListingStatus);
                Assert.Equal(active.UsageEndsAt, ready.Purchase!.UsageEndsAt);
            }

            var oldEnd = active.UsageEndsAt!.Value;
            clock.UtcNow = oldEnd.AddDays(-2);
            await Tick();
            await Tick();
            await using (var db = new PropertyAssetsDbContext(assetsOptions))
                Assert.Single(await db.ResidentEvents.Where(x => x.Name == ParkingSales.UsageRenewalReminderEvent).ToListAsync());
            await Call(flow => flow.RequestRenewalAsync(requested.Id, user, default));
            await Call(flow => flow.RequestRenewalAsync(requested.Id, user, default));
            await Tick();
            var pending = Assert.Single((await Mine()).Renewals!);
            Assert.Equal(oldEnd, pending.StartsAt);
            Assert.Null(Assert.Single((await Read()).Spaces).Purchase!.RenewalHistory);
            var firstConfirmedAt = clock.UtcNow;
            await Pay(pending.InvoiceId!.Value);
            await Tick();
            var renewed = await Mine();
            Assert.Equal(oldEnd.AddMonths(termMonths), renewed.UsageEndsAt);
            Assert.Equal(ParkingUsageRenewal.Paid, Assert.Single(renewed.Renewals!).Status);
            var secondStart = renewed.UsageEndsAt!.Value;
            var secondEnd = secondStart.AddMonths(termMonths);
            clock.UtcNow = secondStart.AddDays(-1);
            await Call(flow => flow.RequestRenewalAsync(requested.Id, user, default));
            await Tick();
            var secondPending = Assert.Single((await Mine()).Renewals!, item => item.Status == ParkingUsageRenewal.Pending);
            Assert.Single(Assert.Single((await Read()).Spaces).Purchase!.RenewalHistory!);
            var secondConfirmedAt = clock.UtcNow;
            await Pay(secondPending.InvoiceId!.Value);
            await Tick();
            var currentUsage = Assert.IsType<ParkingSpacePurchaseInfo>(Assert.Single((await Read()).Spaces).Purchase);
            Assert.Equal(active.UsageStartsAt, currentUsage.UsageStartsAt);
            Assert.Equal(secondEnd, currentUsage.UsageEndsAt);
            Assert.Collection(currentUsage.RenewalHistory!,
                first => Assert.Equal(new(oldEnd, secondStart, firstConfirmedAt), first),
                second => Assert.Equal(new(secondStart, secondEnd, secondConfirmedAt), second));
            await using (var assets = new PropertyAssetsDbContext(assetsOptions))
            await using (var billing = new BillingDbContext(billingOptions))
            await using (var payments = new PaymentsDbContext(paymentOptions))
            {
                var progress = new ParkingInvoiceProgressSource(new InvoiceFinancialSource(billing), new ConfirmedPaymentSource(payments));
                var directory = new EfParkingStore(assets, invoiceProgress: progress);
                var page = await directory.ReadResidentsAsync(null, gateway.Buyer.Name.ToUpperInvariant(), 1, default);
                Assert.Equal(1, page.TotalResidents);
                var resident = Assert.Single(page.Items);
                Assert.Equal(gateway.Buyer.ResidentId, resident.ResidentId);
                var right = Assert.Single(resident.Rights);
                Assert.Equal(requested.Id, right.Id);
                Assert.Equal(termMonths, right.UsageMonths);
                Assert.Equal(ParkingPurchaseStatus.ActiveUsage, right.Status);
                Assert.Equal(active.UsageStartsAt, right.StartsAt);
                Assert.Equal(currentUsage.RenewalHistory, right.Renewals);
                Assert.Empty((await directory.ReadResidentsAsync(Guid.NewGuid(), null, 1, default)).Items);

                foreach (var term in new[] { right.SpaceLabel, right.AreaName })
                {
                    var usage = await directory.ReadSpaceUsageAsync(term.ToUpperInvariant(), 1, default);
                    Assert.Equal(1, usage.TotalSpaces);
                    var found = Assert.Single(usage.Items);
                    Assert.Equal(slot.Id, found.SpaceId);
                    var occupant = Assert.Single(found.Residents);
                    Assert.Equal(gateway.Buyer.ResidentId, occupant.ResidentId);
                    Assert.Equal(right.Renewals, Assert.Single(occupant.Rights).Renewals);
                }
                Assert.Empty((await directory.ReadSpaceUsageAsync(gateway.Buyer.Name, 1, default)).Items);
            }

            clock.UtcNow = secondEnd.AddDays(-1);
            await Call(flow => flow.RequestRenewalAsync(requested.Id, user, default));
            await Tick();
            var unpaid = Assert.Single((await Mine()).Renewals!, item => item.Status == ParkingUsageRenewal.Pending);
            clock.UtcNow = secondEnd.AddMinutes(1);
            await Tick();
            Assert.Equal(ParkingPurchaseStatus.UsageEnded, (await Mine()).Status);
            Assert.Contains((await Mine()).Renewals!, item => item.InvoiceId == unpaid.InvoiceId && item.Status == ParkingUsageRenewal.Expired);
            await using (var billing = new BillingDbContext(billingOptions))
                Assert.Equal("CANCELLED", (await new InvoiceFinancialSource(billing).FindAsync(unpaid.InvoiceId!.Value, default))?.Status);
            Assert.Equal(ParkingListingStatus.Available, Assert.Single((await Read()).Spaces).ListingStatus);
            var next = await Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths, ExpectedTerms: terms), other, default));
            Assert.Equal(ParkingPurchaseStatus.Requested, next.Status);
            Assert.NotEqual(requested.Id, next.Id);
            await using (var assets = new PropertyAssetsDbContext(assetsOptions))
            {
                var store = new EfParkingStore(assets);
                var page = await store.ReadResidentsAsync(null, null, 1, default);
                var right = Assert.Single(Assert.Single(page.Items).Rights);
                Assert.Equal(requested.Id, right.Id);
                Assert.Equal(ParkingPurchaseStatus.UsageEnded, right.Status);
                var workspace = new ParkingWorkspace(store, new UnusedRecognition(), clock);
                var periodDay = DateOnly.FromDateTime(secondStart.AddDays(1).ToOffset(TimeSpan.FromHours(7)).DateTime);
                var history = await workspace.ListSpaceUsageAsync(slot.Label, 1, default, areaId, periodDay, periodDay);
                var formerRental = Assert.Single(Assert.Single(Assert.Single(history.Items).Residents).Rights);
                Assert.Equal(requested.Id, formerRental.Id);
                Assert.Equal(ParkingPurchaseStatus.UsageEnded, formerRental.Status);
                Assert.Equal(secondEnd, formerRental.EndsAt);
                Assert.Equal(2, formerRental.Renewals.Length);
                var afterEnd = DateOnly.FromDateTime(secondEnd.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(1);
                Assert.Empty((await workspace.ListSpaceUsageAsync(null, 1, default, areaId, afterEnd)).Items);
                Assert.Equal(2, right.Renewals.Length);
            }
            await Call(flow => flow.RejectAsync(next.Id, investor, "Đăng ký chưa đủ điều kiện", default));
            Assert.Equal(ParkingListingStatus.Available, Assert.Single((await Read()).Spaces).ListingStatus);
            var abandoned = await Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths, deposit, terms), other, default));
            await Tick();
            async Task<ParkingPurchaseView> OtherRequest(Guid id) =>
                Assert.Single(await Call(flow => flow.ListAsync("RESIDENT", other, default)), request => request.Id == id);
            await Pay((await OtherRequest(abandoned.Id)).DepositInvoiceId!.Value, deposit);
            clock.UtcNow = abandoned.ExpiresAt.AddHours(-12);
            await Tick();
            await Tick();
            await using (var assets = new PropertyAssetsDbContext(assetsOptions))
                Assert.Single(await assets.ResidentEvents.Where(item =>
                    item.Name == ParkingSales.DepositDeadlineReminderEvent && item.SourceId == abandoned.Id).ToListAsync());
            clock.UtcNow = abandoned.ExpiresAt.AddSeconds(1);
            await Tick();
            await Tick();
            Assert.Equal(ParkingListingStatus.Available, Assert.Single((await Read()).Spaces).ListingStatus);
            var expired = await OtherRequest(abandoned.Id);
            Assert.Equal(ParkingPurchaseStatus.Expired, expired.Status);
            Assert.True(expired.DepositClosed);
            Assert.Equal(0m, expired.DepositRefundVnd);
            Assert.Contains(await Call(flow => flow.ListAsync("ADMIN", investor, default)), request => request.Id == expired.Id);

            var withdrawn = await Call(flow => flow.RequestAsync(areaId, new(slot.Id, price, termMonths, deposit, terms), other, default));
            await Tick();
            await Pay((await OtherRequest(withdrawn.Id)).DepositInvoiceId!.Value, deposit / 2);
            await Call(flow => flow.CancelAsync(withdrawn.Id, other, default));
            await Tick();
            var closed = await OtherRequest(withdrawn.Id);
            Assert.True(closed.DepositClosed);
            Assert.Equal(deposit / 2, closed.DepositPaidVnd);
            Assert.Null(closed.DepositRefundVnd);
            var refunded = await Call(flow => flow.ResolveDepositAsync(withdrawn.Id, investor, new(deposit / 2, "Đã đối soát hoàn cọc"), default));
            Assert.Equal(deposit / 2, refunded.DepositRefundVnd);
        }
        finally { await TestDatabaseSafety.DropAsync(admin, name); }
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class SaleDependencies(DbContextOptions<BillingDbContext> billingOptions, DbContextOptions<PaymentsDbContext> paymentOptions)
        : IParkingSaleDependencies, IParkingUsageDependencies
    {
        public ParkingBuyer Buyer { get; } = new(Guid.NewGuid(), Guid.NewGuid(), "Cư dân thử");
        public TimeProvider Clock { get; init; } = TimeProvider.System;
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
        public async Task<(Guid Id, DateTimeOffset? Deadline)> IssueInvoiceAsync(Guid id, ParkingBuyer buyer, Guid user, string label,
            Guid admin, decimal price, CancellationToken ct, bool enforceDeadline = false, DateTimeOffset? paymentDeadline = null)
        {
            await using var db = new BillingDbContext(billingOptions);
            var invoicing = new ParkingPurchaseBilling(db, new Household());
            var now = Clock.GetUtcNow();
            return await invoicing.IssueAsync(id, user, buyer.ResidentId, buyer.ApartmentId, buyer.Name, label, price,
                admin, DateOnly.FromDateTime(now.UtcDateTime), now, ct, enforceDeadline, paymentDeadline);
        }
        public async Task<decimal> ConfirmedPaymentAsync(Guid invoice, CancellationToken ct)
        {
            await using var payments = new PaymentsDbContext(paymentOptions);
            return await new ConfirmedPaymentSource(payments).TotalAsync(invoice, ct);
        }

        public Task<DateTimeOffset> EndOfTermAsync(DateTimeOffset start, int months, CancellationToken ct) =>
            Task.FromResult(start.AddMonths(months));

        public Task OpenUsageSigningAsync(Guid id, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct) =>
            OpenSigningAsync(id, admin, buyer, label, deadline, pdf, ct);

        public async Task<ParkingUsageInvoice> IssueUsageInvoiceAsync(Guid id, ParkingBuyer buyer, Guid user, string label,
            Guid actor, decimal price, DateTimeOffset? deadline, CancellationToken ct, bool initialBalance = false)
        {
            await using var billing = new BillingDbContext(billingOptions);
            var now = Clock.GetUtcNow();
            var due = deadline ?? now.AddDays(7);
            var (invoice, issued) = await new ParkingPurchaseBilling(billing, new Household()).IssueUsageAsync(id, user, buyer.ResidentId,
                buyer.ApartmentId, buyer.Name, label, price, actor, DateOnly.FromDateTime(now.UtcDateTime), DateOnly.FromDateTime(due.UtcDateTime),
                now, due, deadline is not null && !initialBalance, ct);
            return new(invoice, deadline ?? issued.AddDays(7));
        }

        public async Task<Guid?> FindUsageInvoiceAsync(Guid id, CancellationToken ct)
        {
            await using var billing = new BillingDbContext(billingOptions);
            return await new ParkingPurchaseBilling(billing, new Household()).FindUsageAsync(id, ct);
        }

        public async Task<bool> CloseUsageInvoiceIfUnpaidAsync(Guid id, Guid actor, CancellationToken ct, bool purchaseBalance = false)
        {
            await using var billing = new BillingDbContext(billingOptions);
            await using var payments = new PaymentsDbContext(paymentOptions);
            return await new ParkingPurchaseBilling(billing, new Household())
                .CloseUsageIfUnpaidAsync(id, actor, Clock.GetUtcNow(), new ConfirmedPaymentSource(payments), ct, purchaseBalance);
        }

        public async Task<Guid> IssueDepositInvoiceAsync(Guid id, ParkingBuyer buyer, Guid user, string label, decimal deposit,
            DateTimeOffset deadline, CancellationToken ct)
        {
            await using var billing = new BillingDbContext(billingOptions);
            var now = Clock.GetUtcNow();
            var (invoice, _) = await new ParkingPurchaseBilling(billing, new Household()).IssueUsageAsync(id, user, buyer.ResidentId,
                buyer.ApartmentId, buyer.Name, label, deposit, user, DateOnly.FromDateTime(now.UtcDateTime),
                DateOnly.FromDateTime(deadline.UtcDateTime), now, deadline, false, ct, deposit: true);
            return invoice;
        }

        public async Task<Guid?> FindDepositInvoiceAsync(Guid id, CancellationToken ct)
        {
            await using var billing = new BillingDbContext(billingOptions);
            return await new ParkingPurchaseBilling(billing, new Household()).FindUsageAsync(id, ct, deposit: true);
        }

        public async Task<decimal> CloseDepositInvoiceAsync(Guid id, Guid actor, CancellationToken ct)
        {
            await using var billing = new BillingDbContext(billingOptions);
            await using var payments = new PaymentsDbContext(paymentOptions);
            return await new ParkingPurchaseBilling(billing, new Household())
                .CloseDepositAsync(id, actor, Clock.GetUtcNow(), new ConfirmedPaymentSource(payments), ct);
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
