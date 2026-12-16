using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Web.Client.Features.Facility.Components;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Services.Api;

namespace PropFlow.UnitTests;

public sealed class ParkingPurchaseDepositRenderingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Resident_can_open_deposit_invoice_or_see_pending_invoice_message(bool issued)
    {
        var invoice = Guid.NewGuid();
        var row = new ParkingPurchaseView(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "A01", Guid.NewGuid(),
            "Fixture resident", 1_000_000, ParkingPurchaseStatus.Requested, DateTimeOffset.UtcNow.AddDays(1),
            ContractId: null, InvoiceId: null, Reason: null, CanCancel: true, HasContractDraft: false,
            DepositVnd: 100_000, DepositInvoiceId: issued ? invoice : null);
        using var http = new HttpClient(new Transport(row)) { BaseAddress = new("https://test.invalid/") };
        var api = new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance);
        await using var services = new ServiceCollection().AddLogging().AddSingleton(api)
            .AddSingleton<ParkingApi>().AddSingleton<NavigationManager, Navigation>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ParkingPurchases>(ParameterView.FromDictionary(new Dictionary<string, object?>
            { ["Scope"] = "resident", ["BackPath"] = "/resident/parking" }))).ToHtmlString()));
        if (issued)
        {
            Assert.Contains("Thanh toán tiền cọc", html);
            Assert.Contains($"/resident/billing?invoice={invoice}", html);
        }
        else Assert.Contains("Đang tạo hóa đơn cọc", html);
    }

    private sealed class Transport(ParkingPurchaseView row) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { row }) });
    }
    private sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://test.invalid/", "https://test.invalid/resident/parking/purchases");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
}
