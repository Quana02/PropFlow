using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using PropFlow.Modules.AiChatbot.Contracts;
using PropFlow.Web.Client.Features.AiChatbot.Pages;
using PropFlow.Web.Client.Features.AiChatbot.Services;
using PropFlow.Web.Client.Services.Api;

namespace PropFlow.UnitTests;

[Trait("Feature", "FE-12-ScopeExtension-Knowledge")]
public sealed class KnowledgeDocumentsUiTests
{
    private static readonly Guid DocumentId = Guid.Parse("e2932cd2-3183-42a9-84bb-ee533bdff691");

    [Theory]
    [InlineData("ADMIN", true)] [InlineData("MANAGER", true)] [InlineData("STAFF", false)]
    public async Task StaffReadsWhileAdminAndManagerCanCreate(string role, bool create)
    {
        var html = await Render(role, false);
        Assert.Contains("Tài liệu chung cư", html);
        Assert.Equal(create, html.Contains("+ Thêm tài liệu"));
        Assert.Contains(create ? "Chưa có tài liệu." : "Chưa có tài liệu được xuất bản.", html);
    }
    [Fact]
    public async Task ApiErrorIsVisibleAndNeverShownAsEmptySuccess()
    {
        var html = await Render("STAFF", true);
        Assert.Contains("Bạn không có quyền thực hiện thao tác này.", html);
        Assert.DoesNotContain("Chưa có tài liệu được xuất bản.", html);
    }

    [Theory]
    [InlineData("MANAGER", true)]
    [InlineData("STAFF", false)]
    public async Task ExistingDocumentOpensReadOnlyWithEditActionForManagers(string role, bool canEdit)
    {
        using var services = Services(role, false);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(KnowledgeDocumentWorkspace.DocumentId)] = DocumentId });
        var html = await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<KnowledgeDocumentWorkspace>(parameters)).ToHtmlString()));
        Assert.Contains("Quy trình vận hành", html);
        Assert.Contains("Nội dung đã lưu", html);
        Assert.Equal(canEdit, html.Contains("Chỉnh sửa"));
        Assert.Contains("contenteditable=\"false\"", html);
        Assert.DoesNotContain("knowledge-draft", html);
    }

    private static async Task<string> Render(string role, bool forbidden)
    {
        using var services = Services(role, forbidden);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () => WebUtility.HtmlDecode((await renderer.RenderComponentAsync<KnowledgeDocuments>(ParameterView.Empty)).ToHtmlString()));
    }

    private static ServiceProvider Services(string role, bool forbidden) => new ServiceCollection().AddLogging()
            .AddSingleton<NavigationManager, WorkspaceNavigation>()
            .AddSingleton<AuthenticationStateProvider>(new Authentication(role))
            .AddSingleton<IJSRuntime, NoJavaScript>()
            .AddSingleton<AuthenticatedApiClient>(sp => new(new HttpClient(new Response(forbidden)) { BaseAddress = new("https://test.invalid") }, sp.GetRequiredService<ILogger<ApiClient>>()))
            .AddSingleton<KnowledgeApiClient>().BuildServiceProvider();

    private sealed class WorkspaceNavigation : NavigationManager
    { public WorkspaceNavigation() => Initialize("https://test.invalid/", $"https://test.invalid/knowledge/documents/{DocumentId}"); }
    private sealed class Authentication(string role) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([
            new(ClaimTypes.Role, role), new("permission", role switch { "ADMIN" => "MANAGE_INTERNAL_ACCOUNTS", "MANAGER" => "MANAGE_OPERATIONS", _ => "PERFORM_ASSIGNED_OPERATIONS" })], "test"))));
    }
    private sealed class Response(bool forbidden) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (forbidden) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
            { Content = JsonContent.Create(new { title = "Bạn không có quyền thực hiện thao tác này.", code = "forbidden" }) });

            if (!request.RequestUri!.AbsolutePath.EndsWith(DocumentId.ToString(), StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new KnowledgeDocumentPage([], 0, 1, 12)) });

            var now = DateTimeOffset.UtcNow;
            var revision = new KnowledgeRevisionView(1, "Quy trình vận hành", "Nội dung đã lưu", "RESIDENT", now);
            var detail = new KnowledgeDocumentDetail(new(DocumentId, revision.Title, revision.Audience, 1, 1, Guid.NewGuid(), now), revision, [revision], []);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(detail) });
        }
    }
    private sealed class NoJavaScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new InvalidOperationException("Không gọi JavaScript khi tải trang.");
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken ct, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
