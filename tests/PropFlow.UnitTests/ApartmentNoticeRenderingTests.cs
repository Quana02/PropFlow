using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Web.Client.Features.Communication.Components;
using PropFlow.Web.Client.Features.Communication.Services;
using PropFlow.Web.Client.Services.Api;

namespace PropFlow.UnitTests;

public sealed class ApartmentNoticeRenderingTests
{
    [Fact]
    public async Task Email_retry_accepts_no_content_response()
    {
        using var http = new HttpClient(new Transport { RetryResponse = true }) { BaseAddress = new("https://test.invalid/") };
        var result = await new ApartmentNoticeApi(new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance))
            .RetryAsync(Guid.NewGuid(), Guid.NewGuid(), default);
        Assert.True(result.IsSuccess);
    }
    [Fact]
    public async Task Composer_keeps_draft_on_close_clears_only_on_cancel_and_rechecks_changed_audience()
    {
        var handler = new Transport();
        using var http = new HttpClient(handler) { BaseAddress = new("https://test.invalid/") };
        var api = new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance);
        var capture = new Capture();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton<ApartmentNoticeApi>()
            .AddSingleton<IComponentActivator>(capture).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ApartmentNoticeWorkspace>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["ApartmentId"] = handler.Unit }));
            var component = capture.Component!;
            await Invoke(component, "OpenComposer");
            Set(component, "title", "Thông báo thử"); Set(component, "content", "Nội dung đang soạn");
            var requestId = Get(component, "requestId");
            await Invoke(component, "Close");
            await Invoke(component, "OpenComposer");
            Assert.Equal("Nội dung đang soạn", Get(component, "content"));
            Assert.Equal(requestId, Get(component, "requestId"));
            Rerender(component);
            var html = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("HGT-P01", html);
            Assert.Contains("Chủ sở hữu", html);
            Assert.Contains("Sẽ tạo thông báo", html);
            Assert.DoesNotMatch("<input[^>]*disabled", html);
            Assert.DoesNotMatch("<textarea[^>]*disabled", html);
            Assert.DoesNotMatch("<button[^>]*disabled[^>]*aria-label=\"Đóng", html);
            Set(component, "sending", true); Rerender(component);
            Assert.Matches("<input[^>]*disabled", root.ToHtmlString());
            Assert.Matches("<textarea[^>]*disabled", root.ToHtmlString());
            Set(component, "sending", false); Rerender(component);
            Assert.DoesNotContain("@if", html);
            await Invoke(component, "Send"); // Server rejects stale preview, then the component refreshes it.
            Assert.Equal(3, handler.ContextReads);
            Assert.Equal("Nội dung đang soạn", Get(component, "content"));
            Assert.Equal(requestId, Get(component, "requestId"));
            Assert.Equal("Đã đổi người nhận", Get(component, "error"));
            await Invoke(component, "Discard");
            Assert.Equal("", Get(component, "title")); Assert.Equal("", Get(component, "content"));
            Assert.NotEqual(requestId, Get(component, "requestId"));
        });
    }

    [Fact]
    public async Task Resident_reader_encodes_user_content_and_identifies_apartment()
    {
        var handler = new Transport();
        using var http = new HttpClient(handler) { BaseAddress = new("https://test.invalid/") };
        await using var services = new ServiceCollection().AddLogging()
            .AddSingleton(new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance)).AddSingleton<ApartmentNoticeApi>()
            .AddSingleton<NavigationManager, Navigation>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<ApartmentNoticeReader>(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["NoticeId"] = Guid.NewGuid() }))).ToHtmlString());
        Assert.Contains("HGT-P01", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("09/12/2026 10:00", html);
    }
    private static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Get(object component, string name) => component.GetType().GetField(name, Flags)!.GetValue(component);
    private static void Set(object component, string name, object value) => component.GetType().GetField(name, Flags)!.SetValue(component, value);
    private static async Task Invoke(object component, string method)
    {
        if (component.GetType().GetMethod(method, Flags)!.Invoke(component, null) is Task task) await task;
    }
    private static void Rerender(object component) => typeof(ComponentBase).GetMethod("StateHasChanged", Flags)!.Invoke(component, null);
    private sealed class Capture : IComponentActivator
    {
        public ApartmentNoticeWorkspace? Component;
        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)Activator.CreateInstance(type)!;
            if (component is ApartmentNoticeWorkspace workspace) Component = workspace;
            return component;
        }
    }
    private sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://test.invalid/", "https://test.invalid/resident");
        protected override void NavigateToCore(string uri, bool forceLoad) => Uri = ToAbsoluteUri(uri).ToString();
    }
    private sealed class Transport : HttpMessageHandler
    {
        public Guid Unit = Guid.NewGuid();
        public int ContextReads;
        public bool RetryResponse;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (RetryResponse) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { title = "Đã đổi người nhận", detail = "Đã đổi người nhận", code = "notice_context_changed" }) });
            object result;
            if (request.RequestUri!.AbsolutePath.EndsWith("/context"))
            {
                ContextReads++;
                result = new ApartmentNoticeContext(Unit, "HGT-P01", 28, "ACTIVE", "Asia/Ho_Chi_Minh", new('A', 64),
                    [new(Guid.NewGuid(), "RES-1", "Cư dân", ["OWNER"], "ACTIVE", Guid.NewGuid(), "ACTIVE", true, "READY", "a***@gmail.com", null)], [], []);
            }
            else result = new ApartmentNoticeDetail(Guid.NewGuid(), "TB-TEST", Unit, "HGT-P01", 28, "Tiêu đề", "<script>alert('test')</script>",
                "Quản lý", new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero), "Asia/Ho_Chi_Minh", null, []);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(result, result.GetType()) });
        }
    }
}
