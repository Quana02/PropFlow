using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using PdfSharpCore.Pdf;
using PropFlow.Api.Composition;
using PropFlow.Modules.Communication.Application;
using PropFlow.Modules.Communication.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Application;
using PropFlow.Modules.RemoteOnlineSign.Domain;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Storage;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Administration.Contracts;
using PropFlow.Modules.Residents.Contracts;

namespace PropFlow.IntegrationTests;

public sealed class RemoteOnlineSignPostgresConcurrencyTests : IAsyncLifetime
{
    private readonly string databaseName = "propflow_remote_online_sign_" + Guid.NewGuid().ToString("N");
    private string? connectionString;

    public async Task InitializeAsync()
    {
        var configured = TestDatabaseSafety.Dedicated();
        var admin = new NpgsqlConnectionStringBuilder(configured.ConnectionString) { Database = "postgres" };
        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync();
            await TestDatabaseSafety.CreateAsync(connection, databaseName);
        }

        var target = new NpgsqlConnectionStringBuilder(configured.ConnectionString) { Database = databaseName };
        connectionString = target.ConnectionString;
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return;
        var configured = TestDatabaseSafety.Dedicated();
        var admin = new NpgsqlConnectionStringBuilder(configured.ConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await TestDatabaseSafety.DropAsync(connection, databaseName);
    }

    [RemotePostgresFact]
    public async Task Upload_after_concurrent_draft_deletion_leaves_no_document_or_asset()
    {
        var owner = Guid.NewGuid();
        var contract = new RemoteContract { CreatorId = owner };
        await using (var seed = CreateDb())
        {
            seed.Contracts.Add(contract);
            await seed.SaveChangesAsync();
        }
        var storage = new RacingStorage();
        storage.BeforePutReturns = async () =>
        {
            await using var deletingDb = CreateDb();
            await CreateService(deletingDb, storage).DeleteDraftAsync(owner, contract.Id, default);
        };
        await using var uploadingDb = CreateDb();
        var pdf = CreatePdf();
        var error = await Assert.ThrowsAsync<RemoteContractException>(() => CreateService(uploadingDb, storage)
            .UploadOriginalAsync(owner, contract.Id, new MemoryStream(pdf), pdf.Length, default));
        Assert.Equal(404, error.Status);
        await using var verify = CreateDb();
        Assert.False(await verify.Contracts.AnyAsync(x => x.Id == contract.Id));
        Assert.False(await verify.Documents.AnyAsync(x => x.ContractId == contract.Id));
        Assert.False(await verify.Events.AnyAsync(x => x.ContractId == contract.Id && x.Type == "ORIGINAL_PDF_UPLOADED"));
        Assert.Empty(storage.Stored);
    }

    [RemotePostgresFact]
    public async Task Concurrent_original_uploads_commit_one_row_and_cleanup_loser_asset()
    {
        var owner = Guid.NewGuid();
        var contract = new RemoteContract { CreatorId = owner };
        await using (var seed = CreateDb())
        {
            seed.Contracts.Add(contract);
            await seed.SaveChangesAsync();
        }

        var storage = new RacingStorage();
        var pdf = CreatePdf();
        await using var firstDb = CreateDb();
        await using var secondDb = CreateDb();
        var first = CreateService(firstDb, storage);
        var second = CreateService(secondDb, storage);

        var attempts = await Task.WhenAll(
            Capture(() => first.UploadOriginalAsync(owner, contract.Id, new MemoryStream(pdf), pdf.Length, CancellationToken.None)),
            Capture(() => second.UploadOriginalAsync(owner, contract.Id, new MemoryStream(pdf), pdf.Length, CancellationToken.None)));

        Assert.Single(attempts, x => x.Error is null);
        var loser = Assert.Single(attempts, x => x.Error is not null).Error;
        var conflict = Assert.IsType<RemoteContractException>(loser);
        Assert.Equal("original_already_uploaded", conflict.Code);

        await using var verify = CreateDb();
        Assert.Single(await verify.Documents.Where(x => x.ContractId == contract.Id && !x.IsFinal).ToListAsync());
        Assert.Single(storage.Stored);
    }

    private RemoteOnlineSignDbContext CreateDb() => new(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>()
        .UseNpgsql(connectionString!, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "remote_online_sign")).Options);

    [RemotePostgresFact]
    public async Task Parking_contract_binds_buyer_and_requires_both_finalized_signatures()
    {
        await using var db = CreateDb();
        var service = CreateService(db, new RacingStorage(1));
        var id = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        var deadline = DateTimeOffset.UtcNow.AddDays(2);
        var pdf = CreatePdf();
        await service.OpenParkingDraftAsync(id, admin, buyer, "B-01", deadline, pdf, default);
        await service.OpenParkingDraftAsync(id, admin, buyer, "B-01", deadline, pdf, default);
        var contract = await service.GetAsync(admin, true, id, default);
        Assert.True(contract.IsParkingPurchase);
        Assert.Equal("UNSELECTED", contract.SigningMode);
        await service.SelectSigningModeAsync(admin, id, new(RemoteSigningMode.INVESTOR_AND_RESIDENT, false, contract.Version), default);
        Assert.Equal("parking_contract_locked", (await Assert.ThrowsAsync<RemoteContractException>(() =>
            service.AssignAsync(admin, id, new(Guid.NewGuid()), default))).Code);

        Assert.Equal("both_fields_required", (await Assert.ThrowsAsync<RemoteContractException>(() =>
            service.SetFieldsAsync(admin, id, [new(SignatureRole.RESIDENT, 1, 10, 60, 150, 35)], default))).Code);
        await service.SetFieldsAsync(admin, id,
            [new(SignatureRole.INVESTOR, 1, 10, 10, 150, 35), new(SignatureRole.RESIDENT, 1, 10, 60, 150, 35)], default);
        var challenge = await service.BeginSigningAsync(admin, true, id, new(SignatureMethod.TYPE, null, "Admin", "Arial"), default);
        await service.VerifyAndFinalizeAsync(admin, true, id, new(challenge.SessionId, "123456"), default);
        Assert.False((await service.ParkingStateAsync(id, buyer, DateTimeOffset.UtcNow, default))!.ReadyForResident);
        await service.SendAsync(admin, id, new(), default);
        var sent = (await service.ParkingStateAsync(id, buyer, DateTimeOffset.UtcNow, default))!;
        Assert.True(sent.ReadyForResident);
        Assert.False(sent.FullySigned);
        Assert.Null(await service.ParkingStateAsync(id, Guid.NewGuid(), DateTimeOffset.UtcNow, default));
        challenge = await service.BeginSigningAsync(buyer, false, id, new(SignatureMethod.TYPE, null, "Resident", "Arial"), default);
        await service.VerifyAndFinalizeAsync(buyer, false, id, new(challenge.SessionId, "123456"), default);
        Assert.True((await service.ParkingStateAsync(id, buyer, DateTimeOffset.UtcNow, default))!.FullySigned);
        Assert.Single(await db.Documents.AsNoTracking().Where(d => d.ContractId == id && d.IsFinal).ToArrayAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [RemotePostgresFact]
    public async Task Parking_draft_allows_existing_signing_modes_deadline_changes_and_deletion()
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await using var db = new RemoteOnlineSignDbContext(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>()
            .UseNpgsql(connection, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "remote_online_sign")).Options);
        await using var communication = new CommunicationDbContext(new DbContextOptionsBuilder<CommunicationDbContext>()
            .UseNpgsql(connection, x => x.MigrationsHistoryTable("__EFMigrationsHistory", "communication")).Options);
        await communication.Database.MigrateAsync();
        var realtime = new InvitationRealtime();
        var invitations = new RemoteContractInvitationCommitter(db, communication, realtime, NullLogger<RemoteContractInvitationCommitter>.Instance);
        var storage = new RacingStorage(1);
        var service = CreateService(db, storage, invitations: invitations);
        var admin = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        var deadline = DateTimeOffset.UtcNow.AddHours(2);
        var pdf = CreatePdf();
        var id = Guid.NewGuid();
        await service.OpenParkingDraftAsync(id, admin, buyer, "B-02", deadline, pdf, default);
        var draft = await service.GetAsync(admin, true, id, default);
        var twoParty = await service.SelectSigningModeAsync(admin, id, new(RemoteSigningMode.INVESTOR_AND_RESIDENT, false, draft.Version), default);
        var selected = await service.SelectSigningModeAsync(admin, id, new(RemoteSigningMode.PRE_SIGNED_INVESTOR, false, twoParty.Version), default);
        var extendedDeadline = new DateTimeOffset(deadline.UtcDateTime.Date.AddDays(4), TimeSpan.Zero);
        var updated = await service.UpdateMetadataAsync(admin, id, new("Chỗ đỗ B-02", extendedDeadline, selected.Version), default);
        Assert.Equal("Chỗ đỗ B-02", updated.ContractName);
        var active = (await service.ParkingStateAsync(id, buyer, deadline.AddMinutes(1), default))!;
        Assert.Equal("DRAFT", active.Status);
        Assert.Equal(extendedDeadline, active.Deadline);

        await service.SetFieldsAsync(admin, id, [new(SignatureRole.RESIDENT, 1, 10, 60, 150, 35)], default);
        await service.SendAsync(admin, id, new(), default);
        var notice = await communication.Notifications.AsNoTracking().SingleAsync();
        var sent = await db.Events.AsNoTracking().SingleAsync(e => e.ContractId == id && e.Type == "CONTRACT_SENT_FOR_RESIDENT_SIGNATURE");
        Assert.Equal(sent.Id, notice.SourceEventId);
        Assert.Equal(buyer, notice.RecipientUserId);
        Assert.Equal(admin, notice.SenderUserId);
        Assert.Equal("REMOTE_CONTRACT", notice.SourceType);
        Assert.Equal($"/remote-contracts/{id}", notice.ActionPath);
        Assert.Contains(updated.ContractName, notice.Message);
        Assert.Equal((buyer, notice.Id), Assert.Single(realtime.Deliveries));
        await Assert.ThrowsAsync<RemoteContractException>(() => service.SendAsync(admin, id, new(), default));
        Assert.Equal(1, await communication.Notifications.CountAsync());
        Assert.False((await service.ParkingStateAsync(id, buyer, DateTimeOffset.UtcNow, default))!.FullySigned);
        var sign = await service.BeginSigningAsync(buyer, false, id, new(SignatureMethod.TYPE, null, "Resident", "Arial"), default);
        var completed = await service.VerifyAndFinalizeAsync(buyer, false, id, new(sign.SessionId, "123456"), default);
        Assert.True((await service.ParkingStateAsync(id, buyer, DateTimeOffset.UtcNow, default))!.FullySigned);
        Assert.Equal("metadata_edit_not_allowed", (await Assert.ThrowsAsync<RemoteContractException>(() => service.UpdateMetadataAsync(
            admin, id, new("Tên khác", extendedDeadline, completed.Version), default))).Code);

        var deletedId = Guid.NewGuid();
        await service.OpenParkingDraftAsync(deletedId, admin, buyer, "B-03", deadline, pdf, default);
        await service.DeleteDraftAsync(admin, deletedId, default);
        Assert.False(await db.Contracts.AnyAsync(c => c.Id == deletedId));
        Assert.Equal("CANCELLED", (await service.ParkingStateAsync(deletedId, buyer, DateTimeOffset.UtcNow, default))!.Status);
        Assert.Null(await service.ParkingStateAsync(deletedId, Guid.NewGuid(), DateTimeOffset.UtcNow, default));
        Assert.Equal("parking_contract_deleted", (await Assert.ThrowsAsync<RemoteContractException>(() =>
            service.OpenParkingDraftAsync(deletedId, admin, buyer, "B-03", deadline, pdf, default))).Code);
    }

    [RemotePostgresFact]
    public async Task Overdue_parking_metadata_cannot_extend_hold_before_expiration_worker_runs()
    {
        await using var db = CreateDb();
        var service = CreateService(db, new RacingStorage(1));
        var admin = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        foreach (var status in new[] { RemoteContractStatus.DRAFT, RemoteContractStatus.INVESTOR_SIGNED_DRAFT,
            RemoteContractStatus.PENDING_RESIDENT_SIGNATURE })
        {
            var id = Guid.NewGuid();
            await service.OpenParkingDraftAsync(id, admin, buyer, "B-09", DateTimeOffset.UtcNow.AddHours(1), CreatePdf(), default);
            var past = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.Contracts.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Deadline, past)
                .SetProperty(x => x.Status, status));
            db.ChangeTracker.Clear();
            var snapshot = await db.Contracts.AsNoTracking().SingleAsync(x => x.Id == id);
            var eventCount = await db.Events.CountAsync(x => x.ContractId == id);
            var error = await Assert.ThrowsAsync<RemoteContractException>(() => service.UpdateMetadataAsync(admin, id,
                new("Extended without renewal", DateTimeOffset.UtcNow.AddDays(2), snapshot.Version), default));
            Assert.Equal(409, error.Status);
            db.ChangeTracker.Clear();
            var unchanged = await db.Contracts.AsNoTracking().SingleAsync(x => x.Id == id);
            Assert.Equal(snapshot.Deadline, unchanged.Deadline);
            Assert.Equal(snapshot.ContractName, unchanged.ContractName);
            Assert.Equal(snapshot.Status, unchanged.Status);
            Assert.Equal(eventCount, await db.Events.CountAsync(x => x.ContractId == id));
        }
    }

    [RemotePostgresFact]
    public async Task Renewing_expired_parking_contract_restores_its_signing_step_only_after_hold_is_renewed()
    {
        await using var db = CreateDb();
        var renewal = new ReservationRenewal();
        var service = CreateService(db, new RacingStorage(1), renewal);
        var id = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        var deadline = DateTimeOffset.UtcNow.AddHours(1);
        var newDeadline = new DateTimeOffset(deadline.UtcDateTime.Date.AddDays(3), TimeSpan.Zero);
        await service.OpenParkingDraftAsync(id, admin, buyer, "B-05", deadline, CreatePdf(), default);
        Assert.Equal("EXPIRED", (await service.ParkingStateAsync(id, buyer, deadline.AddMinutes(1), default))!.Status);
        db.ChangeTracker.Clear();
        var expired = await service.GetAsync(admin, true, id, default);
        renewal.Blocked = true;
        var blocked = await Assert.ThrowsAsync<RemoteContractException>(() => service.RenewDeadlineAsync(admin, id, new(newDeadline, expired.Version), default));
        Assert.Equal("parking_sale_unavailable", blocked.Code);
        Assert.Equal("EXPIRED", (await service.GetAsync(admin, true, id, default)).Status);
        renewal.Blocked = false;
        var renewed = await service.RenewDeadlineAsync(admin, id, new(newDeadline, expired.Version), default);
        Assert.Equal("DRAFT", renewed.Status);
        Assert.Equal((id, admin, buyer, newDeadline, false), renewal.Last);

        await service.SelectSigningModeAsync(admin, id, new(RemoteSigningMode.PRE_SIGNED_INVESTOR, true, renewed.Version), default);
        await service.SetFieldsAsync(admin, id, [new(SignatureRole.RESIDENT, 1, 10, 60, 150, 35)], default);
        await service.SendAsync(admin, id, new(), default);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.Contracts.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Deadline, past));
        db.ChangeTracker.Clear();
        expired = await service.GetAsync(admin, true, id, default);
        renewed = await service.RenewDeadlineAsync(admin, id, new(newDeadline, expired.Version), default);
        Assert.Equal("PENDING_RESIDENT_SIGNATURE", renewed.Status);
        Assert.Equal((id, admin, buyer, newDeadline, true), renewal.Last);
        var challenge = await service.BeginSigningAsync(buyer, false, id, new(SignatureMethod.TYPE, null, "Resident", "Arial"), default);
        Assert.NotEqual(Guid.Empty, challenge.SessionId);
    }

    private sealed class ReservationRenewal : IParkingReservationRenewal
    {
        public bool Blocked { get; set; }
        public (Guid, Guid, Guid, DateTimeOffset, bool) Last { get; private set; }
        public Task RenewAsync(Guid id, Guid admin, Guid buyer, DateTimeOffset deadline, bool ready, CancellationToken ct)
        {
            if (Blocked) throw new RemoteContractException(409, "parking_sale_unavailable", "Ô đã có người giữ.");
            Last = (id, admin, buyer, deadline, ready);
            return Task.CompletedTask;
        }
    }

    [RemotePostgresFact]
    public async Task Field_update_waits_for_contract_lock_and_rejects_active_signing_session()
    {
        var owner=Guid.NewGuid();var contract=new RemoteContract {CreatorId=owner,SigningMode=RemoteSigningMode.INVESTOR_AND_RESIDENT};
        await using(var seed=CreateDb())
        {
            seed.Contracts.Add(contract);
            seed.SigningSessions.Add(new(){ContractId=contract.Id,SignerId=owner,Role=SignatureRole.INVESTOR,ExpiresAt=DateTimeOffset.UtcNow.AddMinutes(5)});
            await seed.SaveChangesAsync();
        }
        await using var locker=CreateDb();await using var transaction=await locker.Database.BeginTransactionAsync();
        await locker.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM remote_online_sign.contracts WHERE \"Id\"={contract.Id} FOR UPDATE");
        await using var writer=CreateDb();
        var update=CreateService(writer,new RacingStorage()).SetFieldsAsync(owner,contract.Id,
            [new(SignatureRole.INVESTOR,1,10,10,100,30),new(SignatureRole.RESIDENT,1,10,50,100,30)],default);
        await Task.Delay(300);Assert.False(update.IsCompleted);
        await transaction.CommitAsync();
        var error=await Assert.ThrowsAsync<RemoteContractException>(()=>update);
        Assert.Equal("signing_in_progress",error.Code);
        Assert.Empty(await writer.SignatureFields.AsNoTracking().ToArrayAsync());
    }

    private static RemoteContractService CreateService(RemoteOnlineSignDbContext db, RacingStorage storage,
        IParkingReservationRenewal? renewal = null, IRemoteContractInvitationCommitter? invitations = null) =>
        new(db, storage, new FakeOtp(), new PdfSignatureStamper(), NullLogger<RemoteContractService>.Instance,
            new ResidentAccess(), new Accounts(), new Residents(), new RemoteContractCodeGenerator(db), parkingRenewal: renewal, parkingCancellation: new TestCancellation(), invitations: invitations,
            parkingSigningPayment: new NoDepositPaymentSource(db));

    // These contract-only fixtures represent the existing direct-purchase path without a deposit.
    // Deposit/balance settlement is exercised with real Billing/Payments in ParkingPurchasePostgresTests.
    private sealed class NoDepositPaymentSource(RemoteOnlineSignDbContext db) : IParkingSigningPaymentSource
    {
        public async Task<ParkingSigningPayment> GetAsync(Guid contractId, Guid resident, CancellationToken ct) =>
            new(await db.Contracts.AnyAsync(contract => contract.Id == contractId && contract.ParkingBuyerUserId == resident, ct));
    }

    // This fixture owns only RemoteOnlineSign; reservation persistence is tested
    // with both contexts and a shared transaction in ParkingPurchasePostgresTests.
    private sealed class TestCancellation : IParkingReservationCancellation
    {
        public Task CancelAsync(Guid id, Guid admin, Guid buyer, string reason, CancellationToken ct) => throw new NotSupportedException();
        public Task CancelDraftAsync(Guid id, Guid admin, Guid buyer, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class InvitationRealtime : IFinanceNotificationRealtime
    {
        public List<(Guid UserId, Guid NoticeId)> Deliveries { get; } = [];
        public Task CreatedAsync(Guid recipientUserId, FinanceNotificationUpdate notice, CancellationToken ct)
        {
            Deliveries.Add((recipientUserId, notice.Id));
            return Task.CompletedTask;
        }

        public Task ReadStateChangedAsync(Guid recipientUserId, CancellationToken ct) => Task.CompletedTask;
    }

    private static async Task<(RemoteDocumentMetadata? Result, Exception? Error)> Capture(Func<Task<RemoteDocumentMetadata>> action)
    {
        try { return (await action(), null); }
        catch (Exception ex) { return (null, ex); }
    }

    private static byte[] CreatePdf()
    {
        using var document = new PdfDocument();
        document.AddPage();
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RemotePostgresFactAttribute : FactAttribute
    {
        public RemotePostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROPFLOW_TEST_DATABASE")))
                Skip = "Requires an explicitly owned PROPFLOW_TEST_DATABASE PostgreSQL fixture; no development or team database is used.";
        }
    }

    private sealed class RacingStorage(int releaseAt = 2) : IRemotePdfStorage
    {
        public Func<Task>? BeforePutReturns { get; set; }
        private readonly TaskCompletionSource secondUploadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int uploads;
        public ConcurrentDictionary<string, byte[]> Stored { get; } = new(StringComparer.Ordinal);

        public async Task<StoredPdf> PutOriginalAsync(Guid contractId, Stream content, long length, CancellationToken ct)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, ct);
            var bytes = copy.ToArray();
            if (BeforePutReturns is null)
            {
                if (Interlocked.Increment(ref uploads) == releaseAt) secondUploadStarted.TrySetResult();
                await secondUploadStarted.Task.WaitAsync(ct);
            }
            var key = "test/" + Guid.NewGuid().ToString("N");
            Stored[key] = bytes;
            if (BeforePutReturns is not null) await BeforePutReturns();
            return new StoredPdf(key, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length);
        }

        public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => Task.FromResult<Stream>(new MemoryStream(Stored[key], writable: false));
        public Task<StoredPdf> PutDerivedAsync(Guid contractId, string purpose, Stream content, long length, CancellationToken ct) => PutOriginalAsync(contractId, content, length, ct);
        public Task<bool> ExistsWithHashAsync(string key, string hash, CancellationToken ct) => Task.FromResult(Stored.ContainsKey(key));
        public Task DeleteIfUnreferencedAsync(string key, CancellationToken ct) { Stored.TryRemove(key, out _); return Task.CompletedTask; }
    }
    private sealed class FakeOtp : IPrivilegedActionOtp
    {
        public Task<PrivilegedActionChallengeResult> RequestAsync(Guid userId, string purpose, string payloadHash, CancellationToken ct) => Task.FromResult(new PrivilegedActionChallengeResult(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow, "***"));
        public Task VerifyAsync(Guid userId, Guid challengeId, string purpose, string payloadHash, string code, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class ResidentAccess : IAccountAccess
    {
        public Task<AccountAccess?> GetAsync(Guid userId, CancellationToken ct) => Task.FromResult<AccountAccess?>(new("RESIDENT", []));
        public Task<Guid[]> GetResidentUserIdsAsync(Guid[] userIds, CancellationToken ct) => Task.FromResult(userIds);
        public Task GrantResidentAsync(Guid userId, DateTimeOffset now, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class Accounts : IInternalAccountDirectory
    {
        public Task<IReadOnlyList<InternalAccountRecord>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<InternalAccountRecord>>(userIds.Select(id => new InternalAccountRecord(id, "test", "Test", null, "ACTIVE")).ToArray());
        public Task<PagedInternalAccountRecords> SearchAsync(IReadOnlyCollection<Guid> userIds, string? search, string? status, int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<InternalAccountRecord> CreateAsync(CreateInternalAccount request, Guid actorUserId, CancellationToken ct) => throw new NotSupportedException();
        public Task<InternalAccountRecord?> SetStatusAsync(Guid userId, string status, Guid actorUserId, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Residents : IResidentAccountScope
    {
    public Task<Guid?> GetAccountLinkAsync(Guid residentId, CancellationToken ct) => throw new NotSupportedException();
    public Task<string?> ValidateEmailChangeAsync(Guid residentId, Guid userId, string newEmail, CancellationToken ct) => throw new NotSupportedException();
    public Task UpdateVerifiedEmailAsync(Guid residentId, Guid userId, string? expectedEmail, string newEmail, bool checkExpectedEmail, Guid actorId, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> IsActiveAccountAsync(Guid userId, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<Guid, ResidentAccountScopeItem>> GetByAccountIdsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ResidentAccountScopeItem>>(userIds.ToDictionary(userId => userId, userId => new ResidentAccountScopeItem(Guid.NewGuid(), userId, "TEST", "Test resident", null, true, [])));
        public Task<ResidentAccountScopePage> SearchAsync(string? search, int pageIndex, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> FindActiveAccountAsync(Guid residentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> LockActiveLinkAsync(Guid residentId, Guid userId, CancellationToken ct) => throw new NotSupportedException();
    }
}
