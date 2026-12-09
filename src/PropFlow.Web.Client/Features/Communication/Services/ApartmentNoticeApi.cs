using PropFlow.Modules.Communication.Contracts;
using PropFlow.Web.Client.Services.Api;

namespace PropFlow.Web.Client.Features.Communication.Services;

public sealed class ApartmentNoticeApi(AuthenticatedApiClient api)
{
    private const string Root = "api/v1/apartment-notices";
    public Task<ApiResult<ApartmentNoticeContext>> ContextAsync(Guid id, CancellationToken ct) =>
        api.SendAsync<ApartmentNoticeContext>(HttpMethod.Get, $"{Root}/apartments/{id}/context", ct: ct);
    public Task<ApiResult<ApartmentNoticeDetail>> SendAsync(Guid id, SendApartmentNotice input, CancellationToken ct) =>
        api.SendAsync<ApartmentNoticeDetail>(HttpMethod.Post, $"{Root}/apartments/{id}", input, ct: ct);
    public Task<ApiResult<ApartmentNoticeHistory>> HistoryAsync(Guid id, int page, CancellationToken ct) =>
        api.SendAsync<ApartmentNoticeHistory>(HttpMethod.Get, $"{Root}/apartments/{id}/history?page={page}", ct: ct);
    public Task<ApiResult<ApartmentNoticeDetail>> DetailAsync(Guid id, CancellationToken ct) =>
        api.SendAsync<ApartmentNoticeDetail>(HttpMethod.Get, $"{Root}/{id}", ct: ct);
    public Task<ApiResult<EmptyResponse>> RetryAsync(Guid id, Guid recipientId, CancellationToken ct) =>
        api.SendAsync<EmptyResponse>(HttpMethod.Post, $"{Root}/{id}/recipients/{recipientId}/retry", ct: ct);
}

public static class ApartmentNoticeLabels
{
    public static string Email(string value) => value switch
    {
        "READY" => "Sẵn sàng gửi email", "PENDING" => "Chờ gửi", "SENDING" => "Đang gửi", "ACCEPTED" => "SMTP đã chấp nhận",
        "RETRY" => "Chờ thử lại", "FAILED" => "Gửi thất bại", "UNKNOWN" => "Chưa rõ kết quả gửi",
        "BLOCKED" => "Bị chặn", "INELIGIBLE" => "Không thuộc người nhận", "DEMO_ADDRESS" => "Email mẫu — không gửi",
        "UNVERIFIED_EMAIL" => "Email chưa xác minh", "INVALID_EMAIL" => "Chưa có email hợp lệ", _ => value
    };
    public static string Reason(string? value) => value switch
    {
        null => "", "DEMO_ADDRESS" => "Địa chỉ email mẫu đã được chặn.", "UNVERIFIED_EMAIL" => "Email tài khoản chưa được xác minh.",
        "INVALID_EMAIL" => "Chưa có địa chỉ email hợp lệ.", "EMAIL_CHANGED" => "Email đã thay đổi sau khi gửi; không tự chuyển sang địa chỉ khác.",
        "ACCOUNT_UNAVAILABLE" => "Tài khoản hoặc liên kết cư dân không còn đủ điều kiện.",
        "SMTP_UNAVAILABLE" => "Dịch vụ email chưa sẵn sàng.", "SMTP_TEMPORARY_FAILURE" => "SMTP tạm thời chưa nhận email.",
        "SMTP_REJECTED" => "SMTP từ chối email.", "SMTP_CONFIGURATION_ERROR" => "Dịch vụ gửi email gặp lỗi cấu hình.",
        "SMTP_RESULT_UNKNOWN" => "Chưa xác định SMTP đã nhận hay chưa. Không tự gửi lại để tránh trùng.",
        "EMAIL_SNAPSHOT_UNAVAILABLE" => "Không đọc được địa chỉ nhận đã lưu.", "DELIVERY_UNAVAILABLE" => "Chưa kiểm tra được điều kiện gửi.", _ => value
    };
    public static string Relationship(string value) => value switch
    {
        "OWNER" => "Chủ sở hữu", "HOUSEHOLD_HEAD:TENANT" => "Chủ hộ thuê", "HOUSEHOLD_HEAD:OWNER_OCCUPIED" => "Chủ hộ đang ở căn sở hữu",
        "HOUSEHOLD_HEAD:AUTHORIZED_OCCUPANT" => "Chủ hộ cư trú được phép", "HOUSEHOLD_MEMBER:TENANT" => "Thành viên hộ thuê",
        "HOUSEHOLD_MEMBER:OWNER_OCCUPIED" => "Thành viên đang ở căn sở hữu", "HOUSEHOLD_MEMBER:AUTHORIZED_OCCUPANT" => "Thành viên cư trú được phép", _ => value
    };
    public static string Time(DateTimeOffset value, string zone) => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(value, zone).ToString("dd/MM/yyyy HH:mm");
}
