using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using PropFlow.Web.Client.Features.Communication.EmergencyCalls;
using PropFlow.Web.Client.Services.Api;
using PropFlow.Web.Client.Services.Authentication;

namespace PropFlow.UnitTests;

[Trait("Feature", "Emergency call transport recovery")]
[Collection(EmergencyCallTransportCollection.Name)]
public sealed class EmergencyCallTransportTests
{
    [Fact]
    public async Task Failed_transport_fallback_does_not_crash_activation_and_polling_recovers()
    {
        var rejectTransports = 1;
        var rejectedRequests = 0;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/hubs/emergency-calls" && Volatile.Read(ref rejectTransports) == 1)
            {
                Interlocked.Increment(ref rejectedRequests);
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            }
            else await next(context);
        });
        app.MapHub<FixtureHub>("/hubs/emergency-calls");
        await app.StartAsync();
        using var handler = new ReadOnlyApi();
        using var http = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.Single()) };
        await using var session = new AuthSession(new ApiClient(http, NullLogger<ApiClient>.Instance));
        session.Accept(new("fixture-token", DateTimeOffset.UtcNow.AddMinutes(5),
            new(Guid.NewGuid(), "fixture", "Cư dân fixture", null, null, "ACTIVE", true, "RESIDENT", [])));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Api:BaseUrl"] = app.Urls.Single() }).Build();
        await using var client = new EmergencyCallClient(
            new EmergencyCallApi(new AuthenticatedApiClient(http, NullLogger<ApiClient>.Instance)),
            session, configuration, new FixtureNavigation(), new BrowserStub(), NullLogger<EmergencyCallClient>.Instance);

        // This fixture uses real sockets and the client's five-second connection deadline.
        // Allow runner scheduling overhead without competing with CPU-heavy unit tests.
        await client.ActivateAsync(default).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(Volatile.Read(ref rejectedRequests) > 0, "The fixture must reject a real transport before recovery.");
        Assert.False(client.Connected);
        Assert.Null(client.Current);
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObserveConnection()
        {
            if (client.Connected) connected.TrySetResult();
        }
        client.Changed += ObserveConnection;
        Interlocked.Exchange(ref rejectTransports, 0);
        try
        {
            // No second Activate/Start call: only the production polling loop can reconnect.
            await connected.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally { client.Changed -= ObserveConnection; }
        Assert.True(client.Connected);
        Assert.Equal(0, handler.WriteRequests);
        Assert.Null(client.Current);
    }

    public sealed class FixtureHub : Hub { }
    private sealed class FixtureNavigation : NavigationManager
    {
        public FixtureNavigation() => Initialize("https://example.invalid/", "https://example.invalid/");
    }
    private sealed class BrowserStub : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string name, object?[]? args) =>
            ValueTask.FromResult(name is "import" or "create" ? (T)(object)this : default!);
        public ValueTask<T> InvokeAsync<T>(string name, CancellationToken ct, object?[]? args) => InvokeAsync<T>(name, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
    private sealed class ReadOnlyApi : HttpMessageHandler
    {
        public int WriteRequests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method != HttpMethod.Get) WriteRequests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { call = (object?)null }) });
        }
    }
}

// Real-time transport deadlines should not race unrelated CPU-heavy fixtures on CI.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EmergencyCallTransportCollection
{
    public const string Name = "Emergency call live transport";
}
