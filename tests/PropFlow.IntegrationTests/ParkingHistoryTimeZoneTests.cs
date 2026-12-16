using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Services.Api;
using ParkingResidents = PropFlow.Web.Client.Features.Facility.Pages.ParkingResidents;

namespace PropFlow.IntegrationTests;

public sealed partial class ParkingHttpTests
{
    [Fact]
    public async Task Resident_and_space_history_endpoints_return_the_same_building_time_zone()
    {
        await using var app = await Start("America/New_York");
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Role", "MANAGER");
        client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        foreach (var endpoint in new[] { "residents", "usage" })
        {
            using var response = await client.GetAsync($"/api/v1/parking-areas/{endpoint}");
            response.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("America/New_York", body.RootElement.GetProperty("timeZoneId").GetString());
        }
        await app.StopAsync();
    }

    [Fact]
    public async Task Resident_parking_history_displays_dates_in_the_building_time_zone()
    {
        var residentId = Guid.NewGuid();
        var purchasedAt = DateTimeOffset.Parse("2026-12-10T01:00:00Z");
        var right = new ResidentParkingRight(Guid.NewGuid(), Guid.NewGuid(), "Bãi A", Guid.NewGuid(), "A-01",
            "DEMO-101", ParkingPurchaseStatus.Sold, null, purchasedAt, null, []);
        var payload = new
        {
            Items = new[] { new ParkingResidentView(residentId, "Cư dân thử", [right]) },
            Page = 1, TotalPages = 1, TotalResidents = 1, TimeZoneId = "America/New_York"
        };
        using var transport = new ParkingUiTransport("/api/v1/parking-areas/residents", payload);
        using var client = new HttpClient(transport) { BaseAddress = new Uri("https://example.invalid/") };
        var capture = new ParkingPageActivator(residentId);
        await using var services = new ServiceCollection().AddLogging()
            .AddSingleton<AuthenticatedApiClient>(provider => new(client, provider.GetRequiredService<ILogger<ApiClient>>()))
            .AddSingleton<ParkingApi>().AddSingleton<IComponentActivator>(capture)
            .AddSingleton<IJSRuntime, StaticParkingJs>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ParkingResidents>();
            var markup = WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.Contains("09/12/2026", markup);
            Assert.DoesNotContain("10/12/2026", markup);
        });
    }
}
