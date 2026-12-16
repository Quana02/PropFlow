using Microsoft.Extensions.Options;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Infrastructure;

namespace PropFlow.IntegrationTests;

public sealed class ApartmentNoticeSmtpTransportTests
{
    [Fact]
    public async Task Actual_smtp_transport_preserves_apartment_and_encodes_user_content()
    {
        await using var sink=new ApartmentNoticeSmtpSink();
        var transport=new ApartmentNoticeSmtpTransport(Options.Create(new FinanceMailOptions
        {
            Enabled=true,Host="127.0.0.1",Port=sink.Port,EnableSsl=false,From="test@example.invalid"
        }));
        var result=await transport.SendAsync(new(Guid.NewGuid(),"alice@propflow.local","NOTICE-P01",2,
            "Thông báo kiểm tra","<script>unsafe</script> & nội dung","Manager",DateTimeOffset.UtcNow,"Asia/Ho_Chi_Minh"),default);
        Assert.Equal("ACCEPTED",result.Status);
        Assert.Contains("alice@propflow.local",Assert.Single(sink.Recipients),StringComparison.OrdinalIgnoreCase);
        var html=ApartmentNoticeSmtpSink.Body(Assert.Single(sink.Messages));
        Assert.Contains("NOTICE-P01",html);
        Assert.Contains("&lt;script&gt;unsafe&lt;/script&gt;",html);
        Assert.DoesNotContain("<script>",html);
    }
}
