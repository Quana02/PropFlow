using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PropFlow.Modules.Apartments.Contracts;
using PropFlow.Modules.Apartments.Infrastructure.Persistence;
using PropFlow.Modules.Apartments.Presentation;

namespace PropFlow.IntegrationTests;

public sealed partial class ApartmentManagementHttpTests
{
    [Fact]
    public async Task Ownership_add_conflict_end_and_readd_refresh_both_directory_connections()
    {
        using var manager = await ClientAsync("MANAGER");
        var apartment = await SeedApartmentAsync("SINGLE-");
        var first = await SeedResidentAsync("First owner realtime");
        var second = await SeedResidentAsync("Second owner realtime");
        var a = Channel.CreateUnbounded<Guid>(); var b = Channel.CreateUnbounded<Guid>();
        await using var apartmentTab = DirectoryConnection(manager);
        await using var residentTab = DirectoryConnection(manager);
        using var watchA = apartmentTab.On<Guid>("DirectoryUpdated", id => a.Writer.TryWrite(id));
        using var watchB = residentTab.On<Guid>("DirectoryUpdated", id => b.Writer.TryWrite(id));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await apartmentTab.StartAsync(timeout.Token); await residentTab.StartAsync(timeout.Token);
        await apartmentTab.InvokeAsync("Ready", timeout.Token); await residentTab.InvokeAsync("Ready", timeout.Token);
        async Task Both() { Assert.Equal(Guid.Empty, await a.Reader.ReadAsync(timeout.Token)); Assert.Equal(Guid.Empty, await b.Reader.ReadAsync(timeout.Token)); }
        using var added = await manager.PostAsJsonAsync($"api/v1/apartments/{apartment}/owners", new ChangeApartmentOwnerRequest(first.Id, Today));
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode); await Both();
        using var conflict = await manager.PostAsJsonAsync($"api/v1/apartments/{apartment}/owners", new ChangeApartmentOwnerRequest(second.Id, Today));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("apartment_has_current_owner", await conflict.Content.ReadAsStringAsync());
        Assert.Empty((await manager.GetFromJsonAsync<System.Text.Json.JsonElement[]>($"api/v1/apartments/owner-candidates?apartmentId={apartment}"))!);
        Guid ownership;
        await using (var scope = database.Factory.Services.CreateAsyncScope())
            ownership = await scope.ServiceProvider.GetRequiredService<ApartmentsDbContext>().ApartmentOwnerships
                .Where(x => x.ApartmentUnitId == apartment && x.EndDate == null).Select(x => x.Id).SingleAsync();
        using var ended = await manager.PatchAsJsonAsync($"api/v1/apartments/{apartment}/owners/{ownership}/end", new EndApartmentOwnershipRequest(Today));
        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode); await Both();
        using var readded = await manager.PostAsJsonAsync($"api/v1/apartments/{apartment}/owners", new ChangeApartmentOwnerRequest(second.Id, Today));
        Assert.Equal(HttpStatusCode.NoContent, readded.StatusCode); await Both();
        await using var verify = database.Factory.Services.CreateAsyncScope();
        var owners = await verify.ServiceProvider.GetRequiredService<ApartmentsDbContext>().ApartmentOwnerships.Where(x => x.ApartmentUnitId == apartment).ToListAsync();
        Assert.Equal(2, owners.Count); Assert.NotNull(owners.Single(x => x.OwnerResidentId == first.Id).EndDate);
        Assert.Null(owners.Single(x => x.OwnerResidentId == second.Id).EndDate);
    }

    [Theory]
    [InlineData("RESIDENT")]
    [InlineData("ADMIN")]
    public async Task Directory_hub_denies_actors_without_directory_read_permission(string role)
    {
        using var client = await ClientAsync(role);
        using var response = await client.PostAsync("hubs/directories/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private HubConnection DirectoryConnection(HttpClient client) => new HubConnectionBuilder()
        .WithUrl("http://localhost/hubs/directories", options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => database.Factory.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(client.DefaultRequestHeaders.Authorization?.Parameter);
        }).Build();
}
