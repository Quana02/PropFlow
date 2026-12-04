using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharpCore.Pdf;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.RemoteOnlineSign.Application;
using PropFlow.Modules.RemoteOnlineSign.Domain;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Persistence;
using PropFlow.Modules.RemoteOnlineSign.Infrastructure.Storage;

namespace PropFlow.UnitTests;

// Coverage for resident rejection with reason (UI-06.7C).
// Uses EF InMemory like the other RemoteOnlineSign tests.
public sealed class RemoteOnlineSignRejectionTests
{
    [Theory]
    [InlineData(RemoteContractStatus.PENDING_RESIDENT_SIGNATURE)]
    [InlineData(RemoteContractStatus.REJECTED)]
    [InlineData(RemoteContractStatus.EXPIRED)]
    [InlineData(RemoteContractStatus.CANCELLED)]
    public async Task Parking_metadata_is_locked_after_invitation_or_closure(RemoteContractStatus status)
    {
        await using var fixture=new Fixture();
        var contract=new RemoteContract {CreatorId=fixture.Owner,ResidentId=fixture.Resident,ParkingBuyerUserId=fixture.Resident,
            ContractName="Original",Status=status,Deadline=DateTimeOffset.UtcNow.AddDays(1)};
        fixture.Db.Contracts.Add(contract);await fixture.Db.SaveChangesAsync();
        Assert.Equal(409,(await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.UpdateMetadataAsync(
            fixture.Owner,contract.Id,new("Changed",contract.Deadline,contract.Version),default))).Status);
        Assert.Equal("Original",(await fixture.Db.Contracts.AsNoTracking().SingleAsync()).ContractName);
        Assert.Empty(await fixture.Db.Events.ToArrayAsync());
    }

    [Fact]
    public async Task Admin_cancellation_requires_owned_expired_parking_version_and_bounded_reason()
    {
        var cancellation=new CancellationProbe();
        await using var fixture=new Fixture(cancellation);
        var contract=new RemoteContract {CreatorId=fixture.Owner,ResidentId=fixture.Resident,ParkingBuyerUserId=fixture.Resident,
            Status=RemoteContractStatus.EXPIRED,Deadline=DateTimeOffset.UtcNow.AddDays(-1)};
        fixture.Db.Contracts.Add(contract);await fixture.Db.SaveChangesAsync();
        foreach(var reason in new string?[]{null," ",new('x',401),new('x',500)})
            Assert.Equal(400,(await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.CancelExpiredParkingContractAsync(
                fixture.Owner,contract.Id,new(reason,contract.Version),default))).Status);
        Assert.Equal(404,(await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.CancelExpiredParkingContractAsync(
            Guid.NewGuid(),contract.Id,new("Reason",contract.Version),default))).Status);
        Assert.Equal(409,(await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.CancelExpiredParkingContractAsync(
            fixture.Owner,contract.Id,new("Reason",contract.Version+1),default))).Status);
        Assert.Equal(0,cancellation.Calls);
        await fixture.Service.CancelExpiredParkingContractAsync(fixture.Owner,contract.Id,new(new string('x',400),contract.Version),default);
        Assert.Equal(1,cancellation.Calls);
        Assert.Equal(RemoteContractStatus.REJECTED,(await fixture.Db.Contracts.AsNoTracking().SingleAsync()).Status);
        Assert.Single(await fixture.Db.Events.Where(x=>x.Type=="PARKING_CONTRACT_CANCELLED_BY_ADMIN").ToArrayAsync());
        Assert.Equal(409,(await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.CancelExpiredParkingContractAsync(
            fixture.Owner,contract.Id,new("Retry",contract.Version),default))).Status);
        Assert.Equal(1,cancellation.Calls);
    }

    [Fact]
    public async Task Admin_cancellation_failure_keeps_contract_expired_without_a_success_event()
    {
        var cancellation=new CancellationProbe {Fail=true};
        await using var fixture=new Fixture(cancellation);
        var contract=new RemoteContract {CreatorId=fixture.Owner,ResidentId=fixture.Resident,ParkingBuyerUserId=fixture.Resident,
            Status=RemoteContractStatus.EXPIRED};
        fixture.Db.Contracts.Add(contract);await fixture.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<RemoteContractException>(()=>fixture.Service.CancelExpiredParkingContractAsync(
            fixture.Owner,contract.Id,new("Reason",contract.Version),default));
        Assert.Equal(RemoteContractStatus.EXPIRED,(await fixture.Db.Contracts.AsNoTracking().SingleAsync()).Status);
        Assert.Empty(await fixture.Db.Events.ToArrayAsync());
    }

    private sealed class CancellationProbe : IParkingReservationCancellation
    {
        public Task CancelDraftAsync(Guid id, Guid admin, Guid buyer, CancellationToken ct) => throw new NotSupportedException();
        public int Calls; public bool Fail;
        public Task CancelAsync(Guid purchaseId,Guid admin,Guid buyer,string reason,CancellationToken ct)
        {
            Calls++;
            if(Fail)throw new RemoteContractException(409,"parking_state_changed","Fixture blocked");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Reject_requires_reason_and_length_limit()
    {
        await using var fixture = new Fixture();
        var contract = await fixture.AddPendingContractAsync(fixture.Resident);

        foreach (var bad in new string?[] { null, "", "   " })
        {
            var error = await Assert.ThrowsAsync<RemoteContractException>(
                () => fixture.Service.RejectAsync(fixture.Resident, contract.Id, bad, default));
            Assert.Equal("reject_reason_required", error.Code);
        }
        var tooLong = await Assert.ThrowsAsync<RemoteContractException>(
            () => fixture.Service.RejectAsync(fixture.Resident, contract.Id, new string('a', 501), default));
        Assert.Equal("reject_reason_too_long", tooLong.Code);
        Assert.Equal(RemoteContractStatus.PENDING_RESIDENT_SIGNATURE,
            (await fixture.Db.Contracts.FindAsync(contract.Id))!.Status);
    }

    [Fact]
    public async Task Reject_wrong_resident_or_wrong_status_is_blocked()
    {
        await using var fixture = new Fixture();
        var contract = await fixture.AddPendingContractAsync(fixture.Resident);
        var stranger = Guid.NewGuid();

        var wrongResident = await Assert.ThrowsAsync<RemoteContractException>(
            () => fixture.Service.RejectAsync(stranger, contract.Id, "Không đồng ý", default));
        Assert.Equal(404, wrongResident.Status);

        var adminReject = await Assert.ThrowsAsync<RemoteContractException>(
            () => fixture.Service.RejectAsync(fixture.Owner, contract.Id, "Không đồng ý", default));
        Assert.Equal(404, adminReject.Status);

        var storedContract = await fixture.Db.Contracts.FindAsync(contract.Id);
        storedContract!.Status = RemoteContractStatus.COMPLETED;
        await fixture.Db.SaveChangesAsync();
        var completed = await Assert.ThrowsAsync<RemoteContractException>(
            () => fixture.Service.RejectAsync(fixture.Resident, contract.Id, "Không đồng ý", default));
        Assert.Equal("contract_not_pending", completed.Code);
    }

    [Fact]
    public async Task Reject_persists_reason_and_blocks_old_session()
    {
        await using var fixture = new Fixture();
        var contract = await fixture.AddPendingContractAsync(fixture.Resident);
        var challenge = await fixture.Service.BeginSigningAsync(fixture.Resident, false, contract.Id,
            new BeginSignature(SignatureMethod.TYPE, null, "Resident", "Arial"), default);

        await fixture.Service.RejectAsync(fixture.Resident, contract.Id, "  Nội dung hợp đồng không đúng.  ", default);

        var stored = await fixture.Db.Contracts.FindAsync(contract.Id);
        Assert.Equal(RemoteContractStatus.REJECTED, stored!.Status);
        var audit = await fixture.Db.Events.SingleAsync(x => x.ContractId == contract.Id && x.Type == "CONTRACT_REJECTED");
        Assert.Equal(fixture.Resident, audit.ActorId);
        Assert.Equal("Nội dung hợp đồng không đúng.", ReasonOf(audit.Metadata));

        var session = await fixture.Db.SigningSessions.SingleAsync(x => x.ContractId == contract.Id);
        Assert.True(session.ExpiresAt <= DateTimeOffset.UtcNow);

        var verify = await Assert.ThrowsAsync<RemoteContractException>(
            () => fixture.Service.VerifyAndFinalizeAsync(fixture.Resident, false, contract.Id,
                new VerifySignature(challenge.SessionId, "123456"), default));
        Assert.Contains(verify.Code, new[] { "signing_session_expired", "signing_not_available", "contract_expired", "signing_context_changed" });
        Assert.Equal(RemoteContractStatus.REJECTED, (await fixture.Db.Contracts.FindAsync(contract.Id))!.Status);
    }

    private static string? ReasonOf(string metadata)
    {
        using var json = JsonDocument.Parse(metadata);
        return json.RootElement.TryGetProperty("reason", out var value) ? value.GetString() : null;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public Guid Owner { get; } = Guid.NewGuid();
        public Guid Resident { get; } = Guid.NewGuid();
        public RemoteOnlineSignDbContext Db { get; }
        public MemoryStorage Storage { get; } = new();
        public CountingOtp Otp { get; } = new();
        public RemoteContractService Service { get; }

        public Fixture(IParkingReservationCancellation? cancellation=null)
        {
            Db = new(new DbContextOptionsBuilder<RemoteOnlineSignDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
            Service = new(Db, Storage, Otp, new PdfSignatureStamper(), NullLogger<RemoteContractService>.Instance,
                new RemoteTestAccountAccess(), new RemoteTestAccountDirectory(), new RemoteTestResidentScope(),
                new RemoteContractCodeGenerator(Db), parkingCancellation:cancellation);
        }

        public async Task<RemoteContract> AddPendingContractAsync(Guid residentId, RemoteSigningMode mode = RemoteSigningMode.PRE_SIGNED_INVESTOR)
        {
            var contract = new RemoteContract
            {
                CreatorId = Owner, SigningMode = mode,
                Status = RemoteContractStatus.PENDING_RESIDENT_SIGNATURE,
                Deadline = DateTimeOffset.UtcNow.AddDays(7),
                ResidentId = residentId, ContractName = "Hợp đồng kiểm thử"
            };
            Db.Contracts.Add(contract);
            await Db.SaveChangesAsync();
            await UploadPdfAsync(contract);
            if (mode == RemoteSigningMode.INVESTOR_AND_RESIDENT)
                await Db.SignatureFields.AddAsync(new ContractSignatureField { ContractId = contract.Id, Role = SignatureRole.INVESTOR, Page = 1, X = 10, Y = 10, Width = 100, Height = 30 });
            await Db.SignatureFields.AddAsync(new ContractSignatureField { ContractId = contract.Id, Role = SignatureRole.RESIDENT, Page = 1, X = 10, Y = 50, Width = 100, Height = 30 });
            await Db.SaveChangesAsync();
            return contract;
        }

        private async Task UploadPdfAsync(RemoteContract contract)
        {
            var bytes = Pdf();
            var key = "test/" + Guid.NewGuid().ToString("N");
            Storage.Data[key] = bytes;
            Db.Documents.Add(new ContractDocument
            {
                ContractId = contract.Id, StorageKey = key,
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                Size = bytes.Length, PageCount = 1
            });
            await Db.SaveChangesAsync();
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class CountingOtp : IPrivilegedActionOtp
    {
        public int RequestCalls;
        public int VerifyCalls;
        private readonly Dictionary<Guid, (Guid User, string Purpose, string Binding)> challenges = new();

        public Task<PrivilegedActionChallengeResult> RequestAsync(Guid userId, string purpose, string payloadHash, CancellationToken ct)
        {
            RequestCalls++;
            var id = Guid.NewGuid();
            challenges[id] = (userId, purpose, payloadHash);
            return Task.FromResult(new PrivilegedActionChallengeResult(id,
                DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddSeconds(30), "***"));
        }

        public Task VerifyAsync(Guid userId, Guid challengeId, string purpose, string payloadHash, string code, CancellationToken ct)
        {
            VerifyCalls++;
            if (!challenges.TryGetValue(challengeId, out var c) || c.User != userId || c.Purpose != purpose || c.Binding != payloadHash || code != "123456")
                throw new InvalidOperationException("OTP rejected");
            challenges.Remove(challengeId);
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryStorage : IRemotePdfStorage
    {
        public Dictionary<string, byte[]> Data { get; } = new();
        public Task<StoredPdf> PutOriginalAsync(Guid contractId, Stream content, long length, CancellationToken ct) => Put(content, ct);
        public Task<StoredPdf> PutDerivedAsync(Guid contractId, string purpose, Stream content, long length, CancellationToken ct) => Put(content, ct);
        private async Task<StoredPdf> Put(Stream content, CancellationToken ct)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, ct);
            var bytes = copy.ToArray();
            var key = "derived/" + Guid.NewGuid().ToString("N");
            Data[key] = bytes;
            return new StoredPdf(key, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length);
        }
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct) =>
            Data.TryGetValue(key, out var bytes)
                ? Task.FromResult<Stream>(new MemoryStream(bytes, writable: false))
                : throw new FileNotFoundException();
        public Task<bool> ExistsWithHashAsync(string key, string hash, CancellationToken ct) => Task.FromResult(true);
        public Task DeleteIfUnreferencedAsync(string key, CancellationToken ct) { Data.Remove(key); return Task.CompletedTask; }
    }

    private static byte[] Pdf()
    {
        using var document = new PdfDocument();
        document.AddPage();
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }
}
