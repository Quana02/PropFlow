using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Features.Apartment.Services;
using PropFlow.Web.Client.Features.Authentication.Pages;
using PropFlow.Web.Client.Features.Authentication.Services;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Features.Resident.Management.Pages;
using PropFlow.Web.Client.Features.Resident.Shared.Models;
using PropFlow.Web.Client.Features.Resident.Shared.Services;
using PropFlow.Web.Client.Services.Api;
using PropFlow.Web.Client.Services.Authentication;
using PropFlow.Web.Client.Shared.Feedback;
using static PropFlow.UnitTests.AccountAvatarTests;

namespace PropFlow.UnitTests;

public sealed class ResidentEmailEditorUiTests
{
    [Theory]
    [InlineData(ParkingPurchaseStatus.Sold, true, true)]
    [InlineData(ParkingPurchaseStatus.UsageEnded, true, true)]
    [InlineData(null, true, false)]
    [InlineData(ParkingPurchaseStatus.ActiveUsage, false, false)]
    public async Task Parking_link_appears_before_edit_only_for_a_resident_with_parking_history(string? status, bool canManageParking, bool visible)
    {
        using var transport = new Transport { ParkingStatus = status, CanManageParking = canManageParking };
        await Render<ResidentDetail>(transport, (_, html) =>
        {
            var markup = html();
            var link = $"/operations/parking/residents?residentId={transport.ResidentId:D}";
            Assert.Equal(visible, markup.Contains(link, StringComparison.Ordinal));
            if (visible)
            {
                var actions = markup.IndexOf("class=\"hero-actions\"", StringComparison.Ordinal);
                var parking = markup.IndexOf(link, StringComparison.Ordinal);
                var edit = markup.IndexOf("Chỉnh sửa</button>", StringComparison.Ordinal);
                Assert.True(actions >= 0 && actions < parking && parking < edit);
            }
            Assert.Equal(canManageParking ? 1 : 0, transport.ParkingRequests);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Single_editor_explains_verification_and_blocks_save_without_identity_confirmation()
    {
        using var transport = new Transport();
        await Render<ResidentDetail>(transport, async (page, html) =>
        {
            Invoke(page, "OpenEdit");
            var edit = Field<UpdateResidentRequest>(page, "edit");
            edit.Email = "new@example.invalid";
            Refresh(page);
            Assert.Contains("Lưu và gửi mã xác minh", html());
            Assert.Contains("cập nhật đồng thời hồ sơ và tài khoản", html());
            if (Environment.GetEnvironmentVariable("PROPFLOW_EMAIL_EDITOR_PREVIEW_FILE") is { Length: > 0 } preview)
                await File.WriteAllTextAsync(preview, html());
            Assert.DoesNotContain("Đổi email nhận OTP</a>", html());
            await (Task)Invoke(page, "SaveEdit")!;
            Refresh(page);
            Assert.Equal(0, transport.Updates);
            Assert.Contains("Vui lòng xác nhận đã đối chiếu", html());
        });
    }

    [Fact]
    public async Task Save_uses_one_profile_request_and_renders_pending_email_instead_of_successful_email_change()
    {
        using var transport = new Transport();
        await Render<ResidentDetail>(transport, async (page, html) =>
        {
            Invoke(page, "OpenEdit");
            var edit = Field<UpdateResidentRequest>(page, "edit");
            edit.Email = "new@example.invalid";
            edit.IdentityCheckedInPerson = true;
            await (Task)Invoke(page, "SaveEdit")!;
            Refresh(page);
            Assert.Equal(1, transport.Updates);
            Assert.Equal("new@example.invalid", transport.LastUpdate!.Email);
            Assert.True(transport.LastUpdate.IdentityCheckedInPerson);
            Assert.Contains("Đang chờ xác minh email mới", html());
            Assert.Contains("old@example.invalid", html());
            Assert.Equal(0, transport.SeparateEmailRequests);
        });
    }

    [Fact]
    public async Task Resident_verification_has_prefilled_readonly_email_and_only_asks_for_password_and_code()
    {
        using var transport = new Transport();
        await Render<VerifyResidentEmail>(transport, (page, html) =>
        {
            var rendered = html();
            Assert.Matches("id=\"resident-new-email\"[^>]*readonly", rendered);
            Assert.Contains("value=\"new@example.invalid\"", rendered);
            Assert.Contains("id=\"resident-email-password\"", rendered);
            Assert.Contains("id=\"resident-email-code\"", rendered);
            Assert.Contains("email cũ sẽ nhận thông báo", rendered);
            return Task.CompletedTask;
        });
    }

    private static object? Invoke(object instance, string method) => instance.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, null);
    private static T Field<T>(object instance, string name) => (T)instance.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
    private static void Refresh(object instance) => typeof(ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, null);

    private static async Task Render<T>(Transport transport, Func<T, Func<string>, Task> test) where T : IComponent
    {
        using var http = new HttpClient(transport) { BaseAddress = new("https://email-editor.test/") };
        var api = new ApiClient(http, NullLogger<ApiClient>.Instance);
        var session = new AuthSession(api);
        session.Accept(new("test-token", DateTimeOffset.UtcNow.AddMinutes(10), new(Guid.NewGuid(), "manager", "Quản lý", "manager@example.invalid", null, "ACTIVE", true, "MANAGER",
            transport.CanManageParking ? ["MANAGE_OPERATIONS"] : [])));
        var capture = new Capture();
        await using var services = new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton(session)
            .AddSingleton<PropFlow.Web.Client.Shared.Services.IDirectoryRealtimeClient, TestDirectoryRealtime>()
            .AddSingleton(new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance))
            .AddSingleton<AuthenticationService>().AddSingleton<ToastService>()
            .AddSingleton<ParkingApi>()
            .AddSingleton<IResidentApiClient, ResidentApiClient>()
            .AddSingleton(Proxy.Make<IApartmentApiClient>((_, _) => throw new NotSupportedException()))
            .AddSingleton<IJSRuntime, NoJavaScript>().AddSingleton<NavigationManager, Navigation>()
            .AddSingleton<IComponentActivator>(capture).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = typeof(T) == typeof(ResidentDetail)
                ? ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(ResidentDetail.Id)] = transport.ResidentId }) : ParameterView.Empty;
            var root = await renderer.RenderComponentAsync<T>(parameters);
            await test((T)capture.Instances[typeof(T)], () => WebUtility.HtmlDecode(root.ToHtmlString()));
        });
    }
    private sealed class Capture : IComponentActivator
    {
        public Dictionary<Type, IComponent> Instances { get; } = [];
        public IComponent CreateInstance(Type type) { var component = (IComponent)Activator.CreateInstance(type)!; Instances[type] = component; return component; }
    }
    private sealed class NoJavaScript : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException(identifier);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
    private sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://email-editor.test/", "https://email-editor.test/residents");
    }
    private sealed class Transport : HttpMessageHandler
    {
        public Guid ResidentId { get; } = Guid.NewGuid();
        public string? ParkingStatus { get; init; }
        public bool CanManageParking { get; init; }
        public int ParkingRequests { get; private set; }
        public int Updates, SeparateEmailRequests;
        public UpdateResidentRequest? LastUpdate;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/v1/parking-areas/residents")
            {
                ParkingRequests++;
                Assert.Contains($"residentId={ResidentId:D}", request.RequestUri.Query);
                ParkingResidentView[] items = ParkingStatus is { } status
                    ? [new(ResidentId, "Cư dân", [new(Guid.NewGuid(), Guid.NewGuid(), "B1", Guid.NewGuid(), "P-01", null, status,
                        status == ParkingPurchaseStatus.Sold ? null : 1, DateTimeOffset.UtcNow.AddMonths(-2), null, [])])]
                    : [];
                return Json(new ParkingResidentsPage(items, 1, 1, items.Length));
            }
            if (path == "/api/v1/auth/resident-email-change") return Json(new ResidentEmailChangePending(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(5), "new@example.invalid"));
            if (path == "/api/v1/auth/resident-accounts") return Json(new ResidentAccountPage([
                new(ResidentId, "CD-TEST", "Cư dân", "old@example.invalid", [], "resident", "OLD@EXAMPLE.INVALID", "ACTIVE", true, true,
                    Updates > 0 ? "NEW@EXAMPLE.INVALID" : null, Updates > 0 ? DateTimeOffset.UtcNow.AddMinutes(5) : null)], 1, 1, 20));
            if (path == $"/api/v1/residents/{ResidentId}" && request.Method == HttpMethod.Get) return Json(new ResidentDetailResponse(
                ResidentId, "CD-TEST", "Cư dân", new DateOnly(1990, 1, 1), "Nam", "Việt Nam", "CCCD", "012345678901", null, null,
                "0901234567", "old@example.invalid", null, "ACTIVE", true, [], []));
            if (path == $"/api/v1/residents/{ResidentId}" && request.Method == HttpMethod.Put)
            {
                Updates++; LastUpdate = await request.Content!.ReadFromJsonAsync<UpdateResidentRequest>(ct);
                return new(HttpStatusCode.Accepted);
            }
            if (path.Contains("email-change") && request.Method == HttpMethod.Post) SeparateEmailRequests++;
            throw new InvalidOperationException(path);
        }
        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
