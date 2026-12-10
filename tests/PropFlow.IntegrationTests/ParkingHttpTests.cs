using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Persistence;
using PropFlow.Modules.PropertyAssets.Presentation.Controllers;
using PropFlow.Web.Client.Features.Facility.Services;
using PropFlow.Web.Client.Services.Api;
using ParkingPurchases = PropFlow.Web.Client.Features.Facility.Components.ParkingPurchases;
using ParkingResidents = PropFlow.Web.Client.Features.Facility.Pages.ParkingResidents;

namespace PropFlow.IntegrationTests;

[Trait("Feature","FE-04-Parking-ScopeExtension")]
public sealed partial class ParkingHttpTests
{
    [Fact]
    public async Task Parking_usage_for_an_area_paginates_eight_spaces_after_filtering()
    {
        await using var app = await Start();
        await using var scope = app.Services.CreateAsyncScope();
        var workspace = scope.ServiceProvider.GetRequiredService<ParkingWorkspace>();
        var manager = Guid.NewGuid();
        var area = await workspace.CreateAsync(new("Bãi E"), manager, default);
        var spaces = Enumerable.Range(1, 18).Select(number => new ParkingShape(
            Guid.NewGuid(), "SPACE", $"E-{number:00}", 20 + (number - 1) % 9 * 100, 20 + (number - 1) / 9 * 160, 75, 130)).ToArray();
        var draft = await workspace.SaveAsync(area.Id, new(area.Version, area.Name, new ParkingDrawing(1000, 400, spaces)), manager, default);
        await workspace.PublishAsync(area.Id, new(draft.Version), manager, default);

        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Role", "MANAGER");
        client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        var url = $"/api/v1/parking-areas/usage?areaId={area.Id:D}";
        for (var page = 1; page <= 3; page++)
        {
            var result = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&page={page}"))!;
            Assert.Equal(page, result.Page);
            Assert.Equal(3, result.TotalPages);
            Assert.Equal(18, result.TotalSpaces);
            Assert.Equal(spaces.Skip((page - 1) * 8).Take(8).Select(space => space.Label),
                result.Items.Select(item => item.SpaceLabel));
        }

        var filtered = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&search=E-1&page=2"))!;
        Assert.Equal(2, filtered.TotalPages);
        Assert.Equal(9, filtered.TotalSpaces);
        Assert.Equal("E-18", Assert.Single(filtered.Items).SpaceLabel);

        var db = scope.ServiceProvider.GetRequiredService<PropertyAssetsDbContext>();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        void AddRight(ParkingShape space, string status, int? months, DateTimeOffset? end = null)
        {
            var purchase = (ParkingPurchase)Activator.CreateInstance(typeof(ParkingPurchase), nonPublic: true)!;
            db.Entry(purchase).CurrentValues.SetValues(new
            {
                Id = Guid.NewGuid(), AreaId = area.Id, SpaceId = space.Id, SpaceLabel = space.Label,
                ResidentId = Guid.NewGuid(), ResidentName = "Cư dân thử", ApartmentId = Guid.NewGuid(),
                CreatedAt = start, Status = status, UsageMonths = months,
                SoldAt = months is null ? start : (DateTimeOffset?)null,
                UsageStartsAt = months is not null ? start : (DateTimeOffset?)null, UsageEndsAt = end
            });
            db.Add(purchase);
        }

        AddRight(spaces[0], ParkingPurchaseStatus.UsageEnded, 1, start.AddMonths(1));
        AddRight(spaces[0], ParkingPurchaseStatus.Sold, null);
        foreach (var space in spaces.Skip(1).Take(8))
            AddRight(space, ParkingPurchaseStatus.ActiveUsage, 12, start.AddYears(1));
        await db.SaveChangesAsync();

        var rentals = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&usageType=RENT"))!;
        Assert.Equal(9, rentals.TotalSpaces);
        Assert.Equal(2, rentals.TotalPages);
        Assert.Equal(8, rentals.Items.Length);
        Assert.Equal(ParkingPurchaseStatus.UsageEnded, Assert.Single(Assert.Single(rentals.Items[0].Residents).Rights).Status);
        var lastRentals = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&usageType=RENT&page=2"))!;
        Assert.Equal("E-09", Assert.Single(lastRentals.Items).SpaceLabel);

        var purchased = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&usageType=PURCHASE"))!;
        var sold = Assert.Single(purchased.Items);
        Assert.Equal("E-01", sold.SpaceLabel);
        Assert.Equal(ParkingPurchaseStatus.Sold, Assert.Single(Assert.Single(sold.Residents).Rights).Status);

        var noRentals = (await client.GetFromJsonAsync<ParkingSpaceUsagePage>($"{url}&usageType=RENT&search=E-01&from=2026-02-02"))!;
        Assert.Empty(noRentals.Items);
        using var invalidType = await client.GetAsync($"{url}&usageType=UNKNOWN");
        Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task Parking_directory_opens_a_lot_then_a_space_and_sends_the_history_range()
    {
        var area = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var first = new ResidentParkingRight(Guid.NewGuid(), area, "Bãi A", Guid.NewGuid(), "A-01", "DEMO-101",
            ParkingPurchaseStatus.ActiveUsage, 1, now.AddMonths(-1), now.AddDays(3), []);
        var oldRental = first with
        {
            Id = Guid.NewGuid(), Status = ParkingPurchaseStatus.UsageEnded, StartsAt = now.AddMonths(-2), EndsAt = now.AddMonths(-1)
        };
        var second = first with { Id = Guid.NewGuid(), SpaceId = Guid.NewGuid(), SpaceLabel = "A-02" };
        var payload = new ParkingSpaceUsagePage(
            [new(first.SpaceId, area, first.AreaName, first.SpaceLabel,
                [new(Guid.NewGuid(), "Cư dân hiện tại", [first]), new(Guid.NewGuid(), "Cư dân từng thuê", [oldRental])]),
             new(second.SpaceId, area, second.AreaName, second.SpaceLabel, [new(Guid.NewGuid(), "Cư dân ô khác", [second])]),
             new(Guid.NewGuid(), area, first.AreaName, "A-03", [])],
            Page: 1, TotalPages: 2, TotalSpaces: 25);
        var from = DateOnly.FromDateTime(now.AddDays(-10).UtcDateTime);
        var to = from.AddDays(2);
        var queriedHistory = false;
        using var transport = new ParkingUiTransport(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/api/v1/parking-areas")
            {
                Assert.Contains("includeUsageHistory=true", uri.Query);
                return new ParkingAreaSummary[] { new(area, first.AreaName, true, 25, 0, 0, 0) };
            }
            Assert.Equal("/api/v1/parking-areas/usage", uri.AbsolutePath);
            Assert.Contains($"areaId={area:D}", uri.Query);
            if (!uri.Query.Contains("&from=", StringComparison.Ordinal)) return payload;
            Assert.Contains($"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", uri.Query);
            Assert.Contains("&usageType=RENT", uri.Query);
            queriedHistory = true;
            var space = payload.Items[0];
            return payload with { Items = [space with { Residents = [space.Residents[0]] }], TotalPages = 1, TotalSpaces = 1 };
        });
        using var client = new HttpClient(transport) { BaseAddress = new Uri("https://example.invalid/") };
        var capture = new ParkingPageActivator();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<AuthenticatedApiClient>(provider => new(client, provider.GetRequiredService<ILogger<ApiClient>>()))
            .AddSingleton<ParkingApi>()
            .AddSingleton<IComponentActivator>(capture)
            .AddSingleton<IJSRuntime, StaticParkingJs>()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ParkingResidents>();
            string Markup() => WebUtility.HtmlDecode(root.ToHtmlString());
            var page = capture.Page!;
            Task Click(string name, params object[] args) => EventCallback.Factory.Create(page, async () =>
            {
                var result = typeof(ParkingResidents).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, args);
                if (result is Task work) await work;
            }).InvokeAsync();

            Assert.Contains(first.AreaName, Markup());
            Assert.DoesNotContain("A-01", Markup());
            await Click("PickAreaAsync", area.ToString());
            Assert.Contains("A-01", Markup());
            Assert.Contains("A-02", Markup());
            Assert.Contains("Trang 1 / 2", Markup());
            var markup = Markup();
            var listStart = markup.IndexOf("aria-label=\"Danh sách ô đỗ\"", StringComparison.Ordinal);
            Assert.True(listStart >= 0);
            var listEnd = markup.IndexOf("</ul>", listStart, StringComparison.Ordinal);
            var pagination = markup.IndexOf("aria-label=\"Phân trang ô đỗ\"", StringComparison.Ordinal);
            Assert.True(listEnd >= 0 && pagination > listEnd);
            Assert.Contains("Từ ngày", Markup());
            Assert.Contains("Hình thức sử dụng", Markup());
            Assert.Contains("Cư dân hiện tại", Markup());
            Assert.Contains("Cư dân ô khác", Markup());
            Assert.Contains("Chưa có hồ sơ", Markup());
            Assert.DoesNotContain("Cư dân từng thuê", Markup());
            Assert.DoesNotContain("Hồ sơ ô A-01", Markup());

            await Click("SelectSpace", first.SpaceId);
            Assert.Contains("Cư dân hiện tại", Markup());
            Assert.Contains("Cư dân từng thuê", Markup());
            Assert.Contains("Hồ sơ ô A-01", Markup());
            Assert.DoesNotContain("Hồ sơ ô A-02", Markup());
            Assert.Contains("Sắp hết hạn", Markup());
            Assert.Contains("Đã hết hạn", Markup());
            Assert.Contains("Hạn thuê", Markup());
            Assert.Contains("aria-expanded=\"false\"", Markup());
            Assert.DoesNotContain(">Lịch sử gia hạn<", Markup());

            typeof(ParkingResidents).GetField("fromInput", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, from);
            typeof(ParkingResidents).GetField("toInput", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, to);
            typeof(ParkingResidents).GetField("usageTypeInput", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, ParkingUsageType.Rent);
            await Click("ApplyFiltersAsync");
            Assert.True(queriedHistory);
            Assert.Contains("Cư dân hiện tại", Markup());
            Assert.DoesNotContain("Cư dân từng thuê", Markup());
            Assert.DoesNotContain("A-02", Markup());
            Assert.DoesNotContain("Phân trang ô đỗ", Markup());
            Assert.Contains(">Lịch sử gia hạn<", Markup());
            await Click("ClearFiltersAsync");
            Assert.Contains("A-02", Markup());
        });
    }

    [Theory]
    [InlineData("manager", "/api/v1/parking-purchases", false)]
    [InlineData("resident", "/api/v1/resident/parking-purchases", true)]
    public async Task Purchase_cards_show_deposit_payment_for_residents_without_handover_controls(
        string scope, string endpoint, bool showsDepositLink)
    {
        var invoice = Guid.NewGuid();
        var purchase = new ParkingPurchaseView(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "P-001",
            Guid.NewGuid(), "Cư dân thử", 10_000, ParkingPurchaseStatus.Sold, DateTimeOffset.UtcNow.AddDays(1),
            null, null, null, false, false);
        using var transport = new ParkingUiTransport(endpoint, new[] { purchase, purchase with
        {
            Id = Guid.NewGuid(), SpaceLabel = "P-002", Status = ParkingPurchaseStatus.Requested,
            DepositVnd = 5_000, DepositInvoiceId = invoice, CanCancel = true
        }});
        using var client = new HttpClient(transport) { BaseAddress = new Uri("https://example.invalid/") };
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<NavigationManager, ParkingUiNavigation>()
            .AddSingleton<AuthenticatedApiClient>(provider => new(client, provider.GetRequiredService<ILogger<ApiClient>>()))
            .AddSingleton<ParkingApi>()
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var markup = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<ParkingPurchases>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ParkingPurchases.Scope)] = scope,
                [nameof(ParkingPurchases.BackPath)] = "/"
            }));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
        Assert.Contains("Đã mua", markup);
        Assert.DoesNotContain("Phân công bàn giao", markup);
        Assert.DoesNotContain("Đăng ký xe", markup);
        Assert.Equal(showsDepositLink, markup.Contains($"/resident/billing?invoice={invoice}", StringComparison.Ordinal));
    }

    private sealed class ParkingUiNavigation : NavigationManager
    {
        public ParkingUiNavigation() => Initialize("https://example.invalid/", "https://example.invalid/");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }

    private sealed class ParkingPageActivator(Guid? residentId = null) : IComponentActivator
    {
        public ParkingResidents? Page { get; private set; }

        public IComponent CreateInstance(Type componentType) =>
            componentType == typeof(ParkingResidents) ? Page = new ParkingResidents { ResidentId = residentId } : (IComponent)Activator.CreateInstance(componentType)!;
    }

    private sealed class StaticParkingJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException(identifier);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new NotSupportedException(identifier);
    }

    private sealed class ParkingUiTransport(Func<HttpRequestMessage, object> respond) : HttpMessageHandler
    {
        public ParkingUiTransport(string endpoint, object payload) : this(request =>
        {
            Assert.Equal(endpoint, request.RequestUri!.AbsolutePath);
            return payload;
        }) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(respond(request)) });
    }

    [Fact]
    public async Task Parking_handover_and_vehicle_routes_are_removed()
    {
        await using var app = await Start();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Role", "MANAGER");
        client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        var purchase = Guid.NewGuid();
        using var staffOptions = await client.GetAsync("/api/v1/parking-purchases/staff-options");
        using var staffList = await client.GetAsync("/api/v1/staff/parking-purchases");
        using var assign = await client.PutAsJsonAsync($"/api/v1/parking-purchases/{purchase}/staff", new { StaffUserId = Guid.NewGuid() });
        using var operations = await client.PostAsJsonAsync($"/api/v1/staff/parking-purchases/{purchase}/operations", new { Kind = "HANDOVER" });
        using var vehicle = await client.PutAsJsonAsync($"/api/v1/resident/parking-purchases/{purchase}/vehicle", new { Plate = "43A12345" });
        Assert.All(new[] { staffOptions, staffList, assign, operations, vehicle },
            response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        await app.StopAsync();
    }

    [Theory]
    [InlineData("MANAGER", HttpStatusCode.OK)]
    [InlineData("ADMIN", HttpStatusCode.Forbidden)]
    [InlineData("RESIDENT", HttpStatusCode.Forbidden)]
    [InlineData("STAFF", HttpStatusCode.Forbidden)]
    public async Task Parking_resident_directory_requires_parking_management_permission(string role, HttpStatusCode expected)
    {
        await using var app = await Start();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Role", role);
        client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        using var response = await client.GetAsync("/api/v1/parking-areas/residents");
        using var usage = await client.GetAsync("/api/v1/parking-areas/usage");
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected, usage.StatusCode);
        if (response.IsSuccessStatusCode)
        {
            var page = Assert.IsType<ParkingResidentsPage>(await response.Content.ReadFromJsonAsync<ParkingResidentsPage>());
            Assert.Empty(page.Items);
            var usagePage = Assert.IsType<ParkingSpaceUsagePage>(await usage.Content.ReadFromJsonAsync<ParkingSpaceUsagePage>());
            Assert.Empty(usagePage.Items);
            using var invalid = await client.GetAsync("/api/v1/parking-areas/usage?from=2026-12-20&to=2026-12-19");
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        await app.StopAsync();
    }

    [Theory]
    [InlineData("MANAGER")]
    [InlineData("RESIDENT")]
    [InlineData("STAFF")]
    public async Task Only_admin_can_process_a_parking_purchase(string role)
    {
        await using var app = await Start();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Role", role);
        client.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        const string queue = "/api/v1/admin/parking-purchases";
        var purchase = $"{queue}/{Guid.NewGuid()}";
        using var upload = new MultipartFormDataContent();
        upload.Add(new ByteArrayContent("%PDF-1.4"u8.ToArray()), "file", "contract.pdf");
        using var list = await client.GetAsync(queue);
        using var create = await client.PutAsync($"{purchase}/contract", upload);
        using var resume = await client.PostAsync($"{purchase}/contract", null);
        using var reject = await client.PostAsJsonAsync($"{purchase}/reject", new ParkingPurchaseDecision("Từ chối"));
        using var invoice = await client.PostAsync($"{purchase}/invoice", null);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, resume.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reject.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, invoice.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task Manager_can_remove_a_published_drawing_and_republish_the_preserved_draft()
    {
        await using var app = await Start();
        using var manager = app.GetTestClient();
        manager.DefaultRequestHeaders.Add("X-Role", "MANAGER");
        manager.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        const string root = "/api/v1/parking-areas";
        using var created = await manager.PostAsJsonAsync(root, new CreateParkingArea("Bãi đỗ B1"));
        var area = (await created.Content.ReadFromJsonAsync<ParkingAreaView>())!;
        var url = $"{root}/{area.Id}";
        string RemovalUrl(Guid version) => $"{url}/published?expectedVersion={version:D}";

        using var upload = new MultipartFormDataContent();
        var file = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII="));
        file.Headers.ContentType = new("image/png");
        upload.Add(file, "file", "parking.png");
        upload.Add(new StringContent(area.Version.ToString()), "expectedVersion");
        using var imported = await manager.PostAsync($"{url}/import", upload);
        imported.EnsureSuccessStatusCode();
        area = (await imported.Content.ReadFromJsonAsync<ParkingImportResult>())!.Area;

        using var published = await manager.PostAsJsonAsync($"{url}/publish", new PublishParkingDrawing(area.Version));
        published.EnsureSuccessStatusCode();
        area = (await published.Content.ReadFromJsonAsync<ParkingAreaView>())!;
        Assert.NotNull(area.PublishedSource);
        var space = Assert.Single(area.Spaces);
        var publishedVersion = area.Version;

        using var resident = app.GetTestClient();
        resident.DefaultRequestHeaders.Add("X-Role", "RESIDENT");
        resident.DefaultRequestHeaders.Add("X-Permission", "MANAGE_OPERATIONS");
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.DeleteAsync(RemovalUrl(area.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.DeleteAsync($"{url}/published")).StatusCode);

        foreach (var status in new[] { "IN_USE", "MAINTENANCE", "AVAILABLE" })
        {
            using var changed = await manager.PutAsJsonAsync($"{url}/spaces/{space.Id}", new ChangeParkingSpace(area.Version, status, ""));
            changed.EnsureSuccessStatusCode();
            area = (await changed.Content.ReadFromJsonAsync<ParkingAreaView>())!;
            if (status != "AVAILABLE")
                Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteAsync(RemovalUrl(area.Version))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteAsync(RemovalUrl(publishedVersion))).StatusCode);
        using var removed = await manager.DeleteAsync(RemovalUrl(area.Version));
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var current = (await manager.GetFromJsonAsync<ParkingAreaView>(url))!;
        Assert.Null(current.Published);
        Assert.Null(current.PublishedSource);
        Assert.Null(current.PublishedAt);
        Assert.Empty(current.Spaces);
        Assert.NotEqual(area.Version, current.Version);
        Assert.Equal(area.DraftSource, current.DraftSource);
        Assert.Equal(area.Draft.Shapes.Select(shape => shape.Id), current.Draft.Shapes.Select(shape => shape.Id));
        var summary = Assert.Single((await manager.GetFromJsonAsync<ParkingAreaSummary[]>(root))!);
        Assert.False(summary.Published);
        Assert.Equal(0, summary.Total);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync(RemovalUrl(current.Version))).StatusCode);
        var history = (await manager.GetFromJsonAsync<ParkingActionView[]>($"{url}/history"))!;
        Assert.Single(history, action => action.Action == "PUBLISHED_DRAWING_REMOVED");
        Assert.Single(history, action => action.Action == "PUBLISHED");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PropertyAssetsDbContext>();
            Assert.Equal(space.Id, (await db.Set<ParkingSpace>().SingleAsync(entry => entry.Archived)).Id);
            Assert.Equal(area.PublishedSource!.Id, (await db.Set<ParkingRevision>().SingleAsync()).SourceId);
        }

        using var republished = await manager.PostAsJsonAsync($"{url}/publish", new PublishParkingDrawing(current.Version));
        republished.EnsureSuccessStatusCode();
        current = (await republished.Content.ReadFromJsonAsync<ParkingAreaView>())!;
        Assert.Equal(space, Assert.Single(current.Spaces));
        await app.StopAsync();
    }

    [Fact]
    public async Task Manager_can_import_review_publish_and_update_status_other_roles_cannot_read_sources_or_write()
    {
        await using var app=await Start();using var client=app.GetTestClient();const string root="/api/v1/parking-areas";
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(root)).StatusCode);
        foreach(var role in new[]{"STAFF","RESIDENT","ACCOUNTANT","ADMIN"})
        {client.DefaultRequestHeaders.Remove("X-Role");client.DefaultRequestHeaders.Add("X-Role",role);Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(root)).StatusCode);}
        client.DefaultRequestHeaders.Remove("X-Role");client.DefaultRequestHeaders.Add("X-Role","MANAGER");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(root)).StatusCode);client.DefaultRequestHeaders.Add("X-Permission","MANAGE_OPERATIONS");
        var area=(await(await client.PostAsJsonAsync(root,new CreateParkingArea("B1"))).Content.ReadFromJsonAsync<ParkingAreaView>())!;
        using var content=new MultipartFormDataContent();var file=new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l9sAAAAASUVORK5CYII="));
        file.Headers.ContentType=new("image/png");content.Add(file,"file","plan.png");content.Add(new StringContent(area.Version.ToString()),"expectedVersion");content.Add(new StringContent("1"),"page");
        var imported=await client.PostAsync($"{root}/{area.Id}/import",content);Assert.Equal(HttpStatusCode.OK,imported.StatusCode);
        var result=(await imported.Content.ReadFromJsonAsync<ParkingImportResult>())!;Assert.True(result.Recognized);Assert.Null(result.Area.Published);area=result.Area;
        Assert.NotNull(area.Draft.RecognitionReview);Assert.Equal(1,area.Draft.RecognitionReview.SourceCheckedObjects);Assert.Contains(area.Draft.Shapes[0].Id,Assert.Single(area.Draft.RecognitionReview.Issues).ShapeIds);
        Assert.Equal(4,Assert.Single(area.Draft.Shapes).Outline!.Length);
        var trace=new ParkingShape(Guid.NewGuid(),"TRACE","",250,200,200,30,0,null,[[new(0,0),new(1,0),new(1,1),new(0,1)]]);
        var scale=new ParkingScale(new(10,10),new(110,10),10,"m");
        var reviewed=area.Draft with{Shapes=[area.Draft.Shapes[0] with{NeedsReview=true},trace],Scale=scale};
        area=(await(await client.PutAsJsonAsync($"{root}/{area.Id}/draft",new SaveParkingDrawing(area.Version,"B1",reviewed))).Content.ReadFromJsonAsync<ParkingAreaView>())!;
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync($"{root}/{area.Id}/publish",new PublishParkingDrawing(area.Version))).StatusCode);
        reviewed=reviewed with{Shapes=reviewed.Shapes.Select(x=>x with{NeedsReview=false}).ToArray()};
        var bay = reviewed.Shapes[0];
        var overlapping = bay with { Id = Guid.NewGuid(), Label = "Ô chồng" };
        var url = $"{root}/{area.Id}";
        using var overlapSaved = await client.PutAsJsonAsync($"{url}/draft", new SaveParkingDrawing(area.Version, "B1", reviewed with { Shapes = [bay, overlapping, trace] }));
        overlapSaved.EnsureSuccessStatusCode();
        area = (await overlapSaved.Content.ReadFromJsonAsync<ParkingAreaView>())!;
        using var overlapRejected = await client.PostAsJsonAsync($"{url}/publish", new PublishParkingDrawing(area.Version));
        Assert.Equal(HttpStatusCode.BadRequest, overlapRejected.StatusCode);
        var overlapProblem = (await overlapRejected.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        Assert.Contains("chồng lên nhau", overlapProblem.Title);
        Assert.Equal(new[] { bay.Id, overlapping.Id }, overlapProblem.Errors["shapeIds"].Select(Guid.Parse));
        Assert.Null((await client.GetFromJsonAsync<ParkingAreaView>(url))!.Published);
        area=(await(await client.PutAsJsonAsync($"{root}/{area.Id}/draft",new SaveParkingDrawing(area.Version,"B1",reviewed))).Content.ReadFromJsonAsync<ParkingAreaView>())!;
        var source=await client.GetAsync($"{root}/{area.Id}/sources/{area.DraftSource!.Id}");Assert.Equal(HttpStatusCode.OK,source.StatusCode);Assert.True(source.Headers.CacheControl!.NoStore);
        var published=await client.PostAsJsonAsync($"{root}/{area.Id}/publish",new PublishParkingDrawing(area.Version));Assert.Equal(HttpStatusCode.OK,published.StatusCode);
        area=(await published.Content.ReadFromJsonAsync<ParkingAreaView>())!;var stale=area.Version;var space=Assert.Single(area.Spaces);
        Assert.Equal(result.Area.Draft.Shapes[0].Outline,area.Published!.Shapes[0].Outline);
        Assert.Equal(scale,area.Published.Scale);Assert.Equal(trace.Contours![0],area.Published.Shapes.Single(x=>x.Kind=="TRACE").Contours![0]);
        var changed=await client.PutAsJsonAsync($"{root}/{area.Id}/spaces/{space.Id}",new ChangeParkingSpace(area.Version,"IN_USE","Kiểm tra thủ công"));Assert.Equal(HttpStatusCode.OK,changed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync($"{root}/{area.Id}/draft",new SaveParkingDrawing(stale,"B1",ParkingDrawing.Empty))).StatusCode);
        area=(await changed.Content.ReadFromJsonAsync<ParkingAreaView>())!;
        area=(await(await client.PutAsJsonAsync($"{root}/{area.Id}/draft",new SaveParkingDrawing(area.Version,"B1",ParkingDrawing.Empty))).Content.ReadFromJsonAsync<ParkingAreaView>())!;
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync($"{root}/{area.Id}/publish",new PublishParkingDrawing(area.Version))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync($"{root}/{area.Id}/history")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Role");client.DefaultRequestHeaders.Add("X-Role","RESIDENT");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync($"{root}/{area.Id}/sources/{result.Area.DraftSource!.Id}")).StatusCode);
        await app.StopAsync();
    }
    private static async Task<WebApplication> Start(string? timeZoneId = null)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Testing"});builder.WebHost.UseTestServer();
        builder.Services.AddLogging(x=>x.ClearProviders());builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions,Auth>("test",_=>{});
        builder.Services.AddAuthorization(x=>x.AddPolicy(PropertyAssetsAuthorizationPolicies.Manage,p=>p.RequireRole("MANAGER").RequireClaim("permission","MANAGE_OPERATIONS")));
        builder.Services.AddRateLimiter(x=>x.AddFixedWindowLimiter("parking-recognition",o=>{o.PermitLimit=4;o.Window=TimeSpan.FromMinutes(1);}));
        var name=Guid.NewGuid().ToString();builder.Services.AddDbContext<PropertyAssetsDbContext>(x=>x.UseInMemoryDatabase(name));
        if (timeZoneId is not null) builder.Services.AddSingleton<ICurrentBuildingTimeZone>(new ParkingTimeZone(timeZoneId));
        builder.Services.AddScoped<IParkingStore,EfParkingStore>();builder.Services.AddScoped<ParkingWorkspace>();builder.Services.AddSingleton(TimeProvider.System);builder.Services.AddSingleton<IParkingPlanRecognition,Reader>();
        builder.Services.AddControllers().AddApplicationPart(typeof(ParkingController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options=>options.CustomSchemaIds(type=>type.FullName?.Replace('+','.')??type.Name));
        var app=builder.Build();app.UseAuthentication();app.UseAuthorization();app.UseRateLimiter();app.UseSwagger();app.MapControllers();await app.StartAsync();return app;
    }
    private sealed class ParkingTimeZone(string id) : ICurrentBuildingTimeZone
    {
        public Task<string> GetAsync(CancellationToken ct) => Task.FromResult(id);
    }
    private sealed class Reader:IParkingPlanRecognition
    {
        public Task<ParkingRecognition> ReadAsync(byte[] bytes,string type,int page,CancellationToken ct)
        {
            var shape=new ParkingShape(Guid.NewGuid(),"SPACE","P-001",30,30,70,100,0,[new(0,0),new(1,.1),new(1,1),new(0,.9)]);
            return Task.FromResult(new ParkingRecognition(new(600,400,[shape],RecognitionReview:new(1,1,0,0,[new("source_edges","Cần đối chiếu đường bao.",[shape.Id])])),"Đã dựng bản nháp."));
        }
    }
    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if(!Request.Headers.TryGetValue("X-Role",out var role))return Task.FromResult(AuthenticateResult.NoResult());
            var claims=new List<Claim>{new(ClaimTypes.Role,role!),new("sub","083485b5-2dcc-45cb-bae4-92fec9b89625")};
            if(Request.Headers.TryGetValue("X-Permission",out var permission))claims.Add(new("permission",permission!));
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name)),Scheme.Name)));
        }
    }
}
