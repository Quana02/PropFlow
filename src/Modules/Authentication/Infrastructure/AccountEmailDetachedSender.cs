using System.Net;
using System.Net.Mail;
using System.Text;
using PropFlow.Modules.Authentication.Application;

namespace PropFlow.Modules.Authentication.Infrastructure;

public sealed class AccountEmailDetachedSender(AuthMailOptions options) : IAccountEmailDetachedSender
{
    public static MailMessage CreateMessage(string from, AccountEmailDetached notice) => new(from, notice.Address)
    {
        SubjectEncoding = Encoding.UTF8,
        BodyEncoding = Encoding.UTF8,
        Subject = "PropFlow — Email không còn liên kết với tài khoản",
        Body = $"Xin chào,\n\nTài khoản {notice.Username} trên PropFlow đã hoàn tất thay đổi email. " +
            "Tài khoản này không còn liên kết với địa chỉ email đang nhận thông báo này. " +
            "Các mã OTP và thông tin khôi phục mật khẩu tiếp theo sẽ không được gửi đến địa chỉ này nữa.\n\n" +
            "Nếu bạn không yêu cầu thay đổi, vui lòng liên hệ Ban quản lý chung cư để được kiểm tra và hỗ trợ.\n\n" +
            "Đây là thông báo xác nhận, bạn không cần cung cấp mật khẩu hoặc mã OTP để phản hồi.\n\nTrân trọng,\nHệ thống PropFlow."
    };

    public async Task SendAsync(AccountEmailDetached notice, CancellationToken ct)
    {
        using var client = new SmtpClient(options.Host, options.Port)
        {
            EnableSsl = true, Credentials = new NetworkCredential(options.Username, options.Password), Timeout = 15000
        };
        using var mail = CreateMessage(options.From, notice);
        await client.SendMailAsync(mail, ct);
    }
}
