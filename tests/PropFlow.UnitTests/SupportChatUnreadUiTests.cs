using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PropFlow.Web.Client.Features.Communication.SupportChat;
using PropFlow.Web.Client.Services.Api;
using PropFlow.Web.Client.Services.Authentication;

namespace PropFlow.UnitTests;

public sealed class SupportChatUnreadUiTests
{
    [Fact]
    public async Task Red_dot_follows_server_unread_count_and_never_leaks_between_accounts()
    {
        using var http = new HttpClient { BaseAddress = new("https://unread.test/") };
        var session = new AuthSession(new ApiClient(http, NullLogger<ApiClient>.Instance));
        var owner = Guid.NewGuid(); var other = Guid.NewGuid(); var unread = new SupportChatUnreadState();
        void SignIn(Guid id) => session.Accept(new("test-token", DateTimeOffset.UtcNow.AddMinutes(10), new(id,"manager","Manager",null,null,"ACTIVE",true,"MANAGER",["MANAGE_OPERATIONS"])));
        SignIn(owner);
        await using var services = new ServiceCollection().AddLogging().AddSingleton(session).AddSingleton(unread).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ManagerSupportChatIcon>();
            Assert.DoesNotContain("support-chat-unread-dot", root.ToHtmlString());
            unread.Update(owner,2); Assert.Contains("support-chat-unread-dot",root.ToHtmlString());
            Assert.Contains("2 tin",System.Net.WebUtility.HtmlDecode(root.ToHtmlString()));
            unread.Update(owner,1);Assert.Contains("support-chat-unread-dot",root.ToHtmlString());
            unread.Update(owner,0);Assert.DoesNotContain("support-chat-unread-dot",root.ToHtmlString());
            unread.Update(owner,3);SignIn(other);Assert.DoesNotContain("support-chat-unread-dot",root.ToHtmlString());
            unread.Update(owner,4);Assert.DoesNotContain("support-chat-unread-dot",root.ToHtmlString());
            unread.Update(other,1);Assert.Contains("support-chat-unread-dot",root.ToHtmlString());
            session.UpdateUser(session.User! with { Permissions = [] });Assert.DoesNotContain("support-chat-unread-dot",root.ToHtmlString());
            session.Clear();Assert.DoesNotContain("support-chat-unread-dot",root.ToHtmlString());
        });
    }
}
