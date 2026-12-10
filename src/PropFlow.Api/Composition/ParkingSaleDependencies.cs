using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Billing.Application.Finance;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Billing.Infrastructure.Finance;
using PropFlow.Modules.Payments.Contracts;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Application;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using PropFlow.Modules.Residents.Contracts;

namespace PropFlow.Api.Composition;

public sealed class ParkingSaleDependencies(IResidentResidenceSource residences, IResidentAccountScope residents,
    ICurrentBuildingTimeZone timezone, IMaintenanceStaffDirectory staff, RemoteContractService signing,
    ParkingPurchaseBilling billing, IBillingCycle billingCycle, IConfirmedPaymentSource payments, TimeProvider clock)
    : IParkingSaleDependencies, IParkingUsageDependencies
{
    private async Task<DateOnly> DateAsync(DateTimeOffset now, CancellationToken ct) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(await timezone.GetAsync(ct))).DateTime);

    public async Task<ParkingBuyer?> GetBuyerAsync(Guid userId, CancellationToken ct)
    {
        var residence = await residences.FindActiveAsync(userId, await DateAsync(clock.GetUtcNow(), ct), ct);
        if (residence is null || !(await residents.GetByAccountIdsAsync([userId], ct)).TryGetValue(userId, out var person)
            || !person.IsActive || person.ResidentId != residence.ResidentId) return null;
        return new(residence.ResidentId, residence.ApartmentUnitId, person.FullName);
    }

    public async Task<ParkingStaffOption[]> StaffAsync(CancellationToken ct) =>
        (await staff.GetActiveStaffAsync(ct)).Select(person => new ParkingStaffOption(person.UserId, person.DisplayName)).ToArray();

    public void ValidateContract(byte[] pdf)
    {
        try { RemoteContractService.ValidateParkingPdf(pdf); }
        catch (RemoteContractException failure) { throw new ParkingFailure(failure.Status, failure.Code, failure.Message); }
    }

    public async Task OpenSigningAsync(Guid purchaseId, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct)
    {
        try { await signing.OpenParkingDraftAsync(purchaseId, admin, buyer, label, deadline, pdf, ct); }
        catch (RemoteContractException failure) { throw new ParkingFailure(failure.Status, failure.Code, failure.Message); }
    }

    public async Task OpenUsageSigningAsync(Guid id, Guid admin, Guid buyer, string label, DateTimeOffset deadline, byte[] pdf, CancellationToken ct)
    {
        try { await signing.OpenParkingDraftAsync(id, admin, buyer, label, deadline, pdf, ct, forUsage: true); }
        catch (RemoteContractException failure) { throw new ParkingFailure(failure.Status, failure.Code, failure.Message); }
    }

    public async Task<DateTimeOffset> EndOfTermAsync(DateTimeOffset start, int months, CancellationToken ct)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(await timezone.GetAsync(ct));
        var localEnd = TimeZoneInfo.ConvertTime(start, zone).DateTime.AddMonths(months);
        return new DateTimeOffset(localEnd, zone.GetUtcOffset(localEnd)).ToUniversalTime();
    }

    public async Task<ParkingUsageInvoice> IssueUsageInvoiceAsync(Guid chargeId, ParkingBuyer buyer, Guid userId, string label,
        Guid actor, decimal price, DateTimeOffset? paymentDeadline, CancellationToken ct, bool initialBalance = false)
    {
        var now = clock.GetUtcNow();
        var due = paymentDeadline ?? now.AddDays(7);
        var issueDate = await DateAsync(now, ct);
        var (id, issuedAt) = await billing.IssueUsageAsync(chargeId, userId, buyer.ResidentId, buyer.ApartmentId, buyer.Name, label,
            price, actor, issueDate, await DateAsync(due, ct), now, due, paymentDeadline is not null && !initialBalance, ct);
        return new(id, paymentDeadline ?? issuedAt.AddDays(7));
    }

    public Task<bool> CloseUsageInvoiceIfUnpaidAsync(Guid invoiceId, Guid actor, CancellationToken ct, bool purchaseBalance = false) =>
        billing.CloseUsageIfUnpaidAsync(invoiceId, actor, clock.GetUtcNow(), payments, ct, purchaseBalance);

    public Task<Guid?> FindUsageInvoiceAsync(Guid chargeId, CancellationToken ct) => billing.FindUsageAsync(chargeId, ct);

    public async Task<Guid> IssueDepositInvoiceAsync(Guid chargeId, ParkingBuyer buyer, Guid userId, string label, decimal deposit,
        DateTimeOffset deadline, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (id, _) = await billing.IssueUsageAsync(chargeId, userId, buyer.ResidentId, buyer.ApartmentId, buyer.Name, label,
            deposit, userId, await DateAsync(now, ct), await DateAsync(deadline, ct), now, deadline, false, ct, deposit: true);
        return id;
    }

    public Task<Guid?> FindDepositInvoiceAsync(Guid chargeId, CancellationToken ct) => billing.FindUsageAsync(chargeId, ct, deposit: true);

    public Task<decimal> CloseDepositInvoiceAsync(Guid invoiceId, Guid actor, CancellationToken ct) =>
        billing.CloseDepositAsync(invoiceId, actor, clock.GetUtcNow(), payments, ct);

    public async Task<ParkingSigningState?> ReadSigningAsync(Guid purchaseId, Guid buyer, DateTimeOffset now, CancellationToken ct)
    {
        var state = await signing.ParkingStateAsync(purchaseId, buyer, now, ct);
        return state is null ? null : new(state.Status, state.ReadyForResident, state.FullySigned, state.Deadline);
    }

    public async Task<(Guid Id, DateTimeOffset? Deadline)> IssueInvoiceAsync(Guid purchaseId, ParkingBuyer buyer, Guid userId, string label,
        Guid admin, decimal price, CancellationToken ct, bool enforceDeadline = false, DateTimeOffset? paymentDeadline = null)
    {
        var now = clock.GetUtcNow();
        return await billing.IssueAsync(purchaseId, userId, buyer.ResidentId, buyer.ApartmentId, buyer.Name, label, price, admin,
            await DateAsync(now, ct), now, ct, enforceDeadline, paymentDeadline,
            paymentDeadline is { } due ? await DateAsync(due, ct) : null);
    }

    public Task<decimal> ConfirmedPaymentAsync(Guid invoiceId, CancellationToken ct) => payments.TotalAsync(invoiceId, ct);

    public Task NotifyInvoiceAsync(Guid invoiceId, CancellationToken ct) => billingCycle.NotifyInvoiceAsync(invoiceId, ct);
}

public sealed class ParkingInvoiceProgressSource(IInvoiceFinancialSource invoices, IConfirmedPaymentSource payments)
    : IParkingInvoiceProgressSource
{
    public async Task<IReadOnlyDictionary<Guid, ParkingInvoiceProgress>> ReadAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct)
    {
        var documents = await invoices.FindManyAsync(invoiceIds, ct);
        var totals = await payments.TotalsAsync(invoiceIds, ct);
        return documents.ToDictionary(invoice => invoice.Id, invoice => new ParkingInvoiceProgress(
            totals.GetValueOrDefault(invoice.Id), invoice.CollectionClosesAt, invoice.DueDate));
    }

    public Task<IReadOnlyDictionary<Guid, DateTimeOffset>> ReadConfirmationTimesAsync(
        IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct) => payments.LastConfirmationTimesAsync(invoiceIds, ct);
}

public sealed class ParkingSigningPaymentSource(PropertyAssetsDbContext assets, IConfirmedPaymentSource payments) : IParkingSigningPaymentSource
{
    public async Task<ParkingSigningPayment> GetAsync(Guid contractId, Guid resident, CancellationToken ct)
    {
        var purchase = await assets.Set<ParkingPurchase>().AsNoTracking().SingleOrDefaultAsync(p =>
            p.Id == contractId && p.BuyerUserId == resident && p.ReleasedAt == null, ct);
        if (purchase is null) return new(false);
        if (purchase.DepositVnd is null) return new(true);
        if (purchase.InvoiceId is not { } invoice) return new(false);
        var paid = await payments.TotalAsync(invoice, ct);
        return new(paid >= purchase.PriceVnd - purchase.DepositPaidVnd, invoice);
    }
}

public sealed class ParkingReservationRenewal(RemoteOnlineSignDbContext contracts, PropertyAssetsDbContext assets,
    IResidentResidenceSource residences, ICurrentBuildingTimeZone timezone, TimeProvider clock) : IParkingReservationRenewal
{
    public async Task RenewAsync(Guid purchaseId, Guid admin, Guid buyer, DateTimeOffset deadline, bool readyForResident, CancellationToken ct)
    {
        var transaction = contracts.Database.CurrentTransaction ?? throw new InvalidOperationException("Thiếu giao dịch gia hạn hợp đồng.");
        var now = clock.GetUtcNow();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(await timezone.GetAsync(ct))).DateTime);
        var residence = await residences.FindActiveAsync(buyer, day, ct)
            ?? throw new RemoteContractException(409, "parking_buyer_ineligible", "Cư dân không còn cư trú hợp lệ để giữ ô đỗ.");

        await assets.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);
        try
        {
            await ParkingSales.RenewReservationAsync(assets, purchaseId, admin, buyer, residence.ApartmentUnitId, deadline, readyForResident, now, ct);
        }
        catch (ParkingFailure failure)
        {
            throw new RemoteContractException(failure.Status, failure.Code, failure.Message);
        }
        finally
        {
            await assets.Database.UseTransactionAsync(null, CancellationToken.None);
        }
    }
}

public sealed class ParkingReservationCancellation(RemoteOnlineSignDbContext contracts, PropertyAssetsDbContext assets,
    TimeProvider clock) : IParkingReservationCancellation
{
    public async Task CancelDraftAsync(Guid purchaseId, Guid admin, Guid buyer, CancellationToken ct)
    {
        var transaction = contracts.Database.CurrentTransaction ?? throw new InvalidOperationException("Thiếu giao dịch xóa bản nháp hợp đồng.");
        await assets.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);
        try { await ParkingSales.CancelDraftReservationAsync(assets, purchaseId, admin, buyer, clock.GetUtcNow(), ct); }
        catch (ParkingFailure failure) { throw new RemoteContractException(failure.Status, failure.Code, failure.Message); }
        finally { await assets.Database.UseTransactionAsync(null, CancellationToken.None); }
    }

    public async Task CancelAsync(Guid purchaseId, Guid admin, Guid buyer, string reason, CancellationToken ct)
    {
        var transaction = contracts.Database.CurrentTransaction ?? throw new InvalidOperationException("Thiếu giao dịch hủy hợp đồng.");
        await assets.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);
        try { await ParkingSales.CancelExpiredReservationAsync(assets, purchaseId, admin, buyer, reason, clock.GetUtcNow(), ct); }
        catch (ParkingFailure failure) { throw new RemoteContractException(failure.Status, failure.Code, failure.Message); }
        finally { await assets.Database.UseTransactionAsync(null, CancellationToken.None); }
    }
}

public sealed class ParkingSaleWorker(IServiceScopeFactory scopes, ILogger<ParkingSaleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ParkingSales>().ReconcileAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Parking purchase reconciliation will retry.");
            }
        }
    }
}
