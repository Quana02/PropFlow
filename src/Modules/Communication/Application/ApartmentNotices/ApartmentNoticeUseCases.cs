using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.Residents.Contracts;

namespace PropFlow.Modules.Communication.Application.ApartmentNotices;

public sealed class ApartmentNoticeFailure(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed record ApartmentNoticeAudience(ApartmentNoticeContext Context, IReadOnlyDictionary<Guid, NotificationAccount> Accounts);

public interface IApartmentNoticeStore
{
    Task<ApartmentNoticeDetail?> FindRequestAsync(Guid actor, Guid requestId, string payloadHash, CancellationToken ct);
    Task<ApartmentNoticeDetail> SendAsync(Guid actor, string senderName, SendApartmentNotice input, string payloadHash,
        ApartmentNoticeAudience audience, DateTimeOffset now, CancellationToken ct);
    Task<ApartmentNoticeHistory> HistoryAsync(Guid apartmentId, int page, CancellationToken ct);
    Task<ApartmentNoticeDetail?> DetailAsync(Guid id, Guid actor, bool manager, CancellationToken ct);
    Task RetryAsync(Guid noticeId, Guid recipientId, CancellationToken ct);
}

public static class ApartmentNoticeEmailSafety
{
    public static bool IsReserved(string address)
    {
        if (!MailAddress.TryCreate(address, out var parsed)) return false;
        var host = parsed.Host.TrimEnd('.');
        return host.Equals("example", StringComparison.OrdinalIgnoreCase) || host.Equals("invalid", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)
            || new[] { "example.com", "example.net", "example.org" }.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Canonical(string email) => email.Trim().ToUpperInvariant();
    public static string EmailStatus(NotificationAccount account)
    {
        if (string.IsNullOrWhiteSpace(account.Email) || !MailAddress.TryCreate(account.Email, out var mail)
            || !string.Equals(mail.Address, account.Email.Trim(), StringComparison.OrdinalIgnoreCase)) return "INVALID_EMAIL";
        if (IsReserved(account.Email)) return "DEMO_ADDRESS";
        return account.EmailVerified ? "READY" : "UNVERIFIED_EMAIL";
    }
    public static string? Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || !MailAddress.TryCreate(email, out var parsed)) return null;
        return parsed.User[..1] + "***@" + parsed.Host;
    }
}

public sealed class ApartmentNoticeUseCases(IApartmentNoticeSource apartments, IResidentApartmentNoticeSource residents,
    IAccountNotificationDirectory accounts, IApartmentNoticeStore store, ICurrentBuildingTimeZone zone, TimeProvider clock)
{
    public async Task<ApartmentNoticeAudience> AudienceAsync(Guid apartmentId, CancellationToken ct)
    {
        var timeZone = await zone.GetAsync(ct);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZone)).DateTime);
        var unit = await apartments.ReadAsync(apartmentId, date, ct)
            ?? throw new ApartmentNoticeFailure(404, "apartment_not_found", "Không tìm thấy căn hộ.");
        var parties = await residents.ReadAsync(apartmentId, unit.Owners.Select(x => x.ResidentId).Distinct().ToArray(), date, ct);
        var contacts = await accounts.ReadAsync(parties.Where(x => x.UserId.HasValue).Select(x => x.UserId!.Value).Distinct().ToArray(), ct);
        var people = parties.OrderBy(x => x.Id).Select(person =>
        {
            var account = person.UserId is Guid uid ? contacts.GetValueOrDefault(uid) : null;
            var active = person.IsEligible && account is { Status: "ACTIVE", Role: "RESIDENT" };
            var reason = !person.IsEligible ? "Không thuộc đối tượng đủ điều kiện của căn hộ."
                : person.UserId is null ? "Chưa liên kết tài khoản cư dân."
                : !active ? "Tài khoản không còn hoạt động hoặc không có quyền cư dân." : null;
            var relations = (person.IsOwner ? new[] { "OWNER" } : Array.Empty<string>())
                .Concat(person.Residencies.Select(x => x.HouseholdRole + ":" + x.ResidencyType)).Distinct().Order().ToArray();
            return new ApartmentNoticePerson(person.Id, person.ResidentCode, person.FullName, relations,
                person.Status, person.UserId, account?.Status, active,
                active ? ApartmentNoticeEmailSafety.EmailStatus(account!) : "INELIGIBLE",
                ApartmentNoticeEmailSafety.Mask(account?.Email), reason);
        }).ToArray();
        // Compare authoritative identities, relationships and contact revisions, not only counts or visible labels.
        var revision = ApartmentNoticeEmailSafety.Hash(JsonSerializer.Serialize(new { Date = date, TimeZone = timeZone, Unit = unit,
            Parties = parties.OrderBy(x => x.Id), Contacts = contacts.Values.OrderBy(x => x.Id) }));
        var households = parties.SelectMany(x => x.Residencies).OrderBy(x => x.Id)
            .Select(x => new ApartmentNoticeHousehold(x.Id, x.ResidentId, x.HouseholdHeadResidencyId, x.HouseholdRole,
                x.ResidencyType, x.RelationshipToHead, x.StartDate, x.EndDate)).ToArray();
        var owners = unit.Owners.Select(x => new ApartmentNoticeOwner(x.Id, x.ResidentId,
            parties.FirstOrDefault(p => p.Id == x.ResidentId)?.FullName ?? "Hồ sơ cư dân không còn khả dụng", x.StartDate)).ToArray();
        return new(new(unit.Id, unit.UnitNumber, unit.FloorNumber, unit.Status, timeZone, revision, people, households, owners), contacts);
    }

    public async Task<ApartmentNoticeDetail> SendAsync(Guid apartmentId, Guid actor, SendApartmentNotice request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200
            || request.Title.Any(char.IsControl) || string.IsNullOrWhiteSpace(request.Content) || request.Content.Trim().Length > 10000)
            throw new ApartmentNoticeFailure(400, "invalid_apartment_notice", "Nhập tiêu đề tối đa 200 ký tự và nội dung tối đa 10.000 ký tự.");
        var input = request with { Title = request.Title.Trim().Normalize(), Content = request.Content.Trim().Normalize() };
        var payloadHash = ApartmentNoticeEmailSafety.Hash(JsonSerializer.Serialize(new { ApartmentId = apartmentId, input.Title, input.Content }));
        var previous = await store.FindRequestAsync(actor, input.RequestId, payloadHash, ct);
        if (previous is not null) return previous;
        var audience = await AudienceAsync(apartmentId, ct);
        if (audience.Context.Revision != input.ContextRevision)
            throw new ApartmentNoticeFailure(409, "notice_context_changed", "Thông tin căn hộ hoặc người nhận đã thay đổi. Vui lòng kiểm tra danh sách người nhận rồi bấm gửi lại.");
        if (audience.Context.ApartmentStatus != "ACTIVE")
            throw new ApartmentNoticeFailure(409, "apartment_inactive", "Không thể gửi mới cho căn hộ đang ngừng quản lý.");
        if (!audience.Context.People.Any(x => x.ReceivesInApp))
            throw new ApartmentNoticeFailure(409, "notice_no_recipient", "Căn hộ chưa có tài khoản cư dân đủ điều kiện nhận thông báo.");
        var sender = (await accounts.ReadAsync([actor], ct)).GetValueOrDefault(actor);
        return await store.SendAsync(actor, sender?.DisplayName ?? "Ban quản lý", input, payloadHash, audience, clock.GetUtcNow(), ct);
    }
}
