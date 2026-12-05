using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PropFlow.Modules.Communication.Application.SupportChat;
using PropFlow.Modules.Communication.Contracts;
using PropFlow.Modules.Communication.Infrastructure;
using PropFlow.Modules.Communication.Presentation;

namespace PropFlow.IntegrationTests;

[Trait("Feature", "FE-13-ScopeExtension-SupportChat")]
public sealed class SupportChatRealtimeTests(SupportChatDatabaseFixture database) : IClassFixture<SupportChatDatabaseFixture>
{
    [Fact]
    public async Task ManagerReceivesRealtimeForMultipleSessionsAndResidentCanReturnAfterClosure()
    {
        var directory = new SupportChatTestDirectory();
        var manager = directory.Manager(); var first = directory.Resident(); var second = directory.Resident();
        using var server = Server(directory);
        using var managerApi = Client(server, "MANAGER", manager);
        using var firstApi = Client(server, "RESIDENT", first);
        using var secondApi = Client(server, "RESIDENT", second);
        await using var hub = Hub(server, "MANAGER", manager);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30)); var ct = deadline.Token;
        var changes = System.Threading.Channels.Channel.CreateUnbounded<Guid>();
        using var watch = hub.On<Guid>("SupportChatChanged", id => changes.Writer.TryWrite(id));
        await hub.StartAsync(ct);
        while ((await managerApi.GetFromJsonAsync<SupportAvailabilityView>("/api/v1/support-chat/availability", ct))?.Connected != true)
            await Task.Delay(25, ct);
        using var ready = await managerApi.PutAsJsonAsync("/api/v1/support-chat/availability", new ChatAvailabilityRequest(true), ct);
        ready.EnsureSuccessStatusCode();
        async Task<SupportConversationView> Start(HttpClient api)
        {
            using var response = await api.PostAsJsonAsync("/api/v1/support-chat/conversations", new ChatSendRequest(Guid.NewGuid(), "Nội dung test đã gửi"), ct);
            response.EnsureSuccessStatusCode();
            var chat = (await response.Content.ReadFromJsonAsync<SupportConversationView>(ct))!;
            Assert.Equal("ACTIVE", chat.Status);
            while (await changes.Reader.ReadAsync(ct) != chat.Id) { }
            return chat;
        }
        var one = await Start(firstApi); var two = await Start(secondApi);
        Assert.NotEqual(one.Id, two.Id);
        var available = await managerApi.GetFromJsonAsync<SupportAvailabilityView>("/api/v1/support-chat/availability", ct);
        Assert.Equal(2, available!.ActiveConversationCount);
        Assert.Equal(2, available.UnreadMessageCount);
        var unread = (await managerApi.GetFromJsonAsync<SupportMessagePage>($"/api/v1/support-chat/conversations/{one.Id}/messages", ct))!.Items.Single(x => x.Kind == "RESIDENT");
        using var receipt = await managerApi.PostAsJsonAsync($"/api/v1/support-chat/conversations/{one.Id}/messages/receipts", new ChatMessageReceipt([unread.Id], true), ct);
        receipt.EnsureSuccessStatusCode();
        while (await changes.Reader.ReadAsync(ct) != one.Id) { }
        Assert.Equal(1, (await managerApi.GetFromJsonAsync<SupportAvailabilityView>("/api/v1/support-chat/availability", ct))!.UnreadMessageCount);

        using var closed = await managerApi.PostAsync($"/api/v1/support-chat/conversations/{one.Id}/close", null, ct);
        closed.EnsureSuccessStatusCode();
        var newSession = await Start(firstApi);
        Assert.NotEqual(one.Id, newSession.Id);
        Assert.Equal("ACTIVE", (await managerApi.GetFromJsonAsync<SupportConversationView>($"/api/v1/support-chat/conversations/{two.Id}", ct))!.Status);
        using var forbidden = await secondApi.GetAsync($"/api/v1/support-chat/conversations/{newSession.Id}/messages", ct);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        using var reply = await managerApi.PostAsJsonAsync($"/api/v1/support-chat/conversations/{newSession.Id}/messages", new ChatSendRequest(Guid.NewGuid(), "Trả lời đúng phiên mới"), ct);
        reply.EnsureSuccessStatusCode();
        var otherHistory = await secondApi.GetFromJsonAsync<SupportMessagePage>($"/api/v1/support-chat/conversations/{two.Id}/messages", ct);
        Assert.DoesNotContain(otherHistory!.Items, message => message.Text == "Trả lời đúng phiên mới");
    }

    [Theory]
    [InlineData("RESIDENT", HttpStatusCode.OK)] [InlineData("MANAGER", HttpStatusCode.OK)]
    [InlineData("STAFF", HttpStatusCode.Forbidden)] [InlineData("ADMIN", HttpStatusCode.Forbidden)]
    [InlineData("ACCOUNTANT", HttpStatusCode.Forbidden)] [InlineData("", HttpStatusCode.Unauthorized)]
    public async Task HttpChatOnlyAllowsResidentsAndManagers(string role, HttpStatusCode expected)
    {
        var directory = new SupportChatTestDirectory(); var actor = role == "MANAGER" ? directory.Manager() : directory.Resident();
        using var server = Server(directory); using var client = Client(server, role, actor);
        using var list = await client.GetAsync("/api/v1/support-chat/conversations"); Assert.Equal(expected, list.StatusCode);
        using var availability = await client.GetAsync("/api/v1/support-chat/availability");
        Assert.Equal(role == "MANAGER" ? HttpStatusCode.OK : role.Length == 0 ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, availability.StatusCode);
    }

    [Fact]
    public async Task RecallManyRejectsMixedConversationAtomicallyAndCanBeRetried()
    {
        var directory = new SupportChatTestDirectory();
        using var server = Server(directory);
        using var residentApi = Client(server, "RESIDENT", directory.Resident());
        using var otherApi = Client(server, "RESIDENT", directory.Resident());
        using var start = await residentApi.PostAsJsonAsync("/api/v1/support-chat/conversations",
            new ChatSendRequest(Guid.NewGuid(), "Tin thứ nhất"));
        start.EnsureSuccessStatusCode();
        var chat = (await start.Content.ReadFromJsonAsync<SupportConversationView>())!;
        var path = $"/api/v1/support-chat/conversations/{chat.Id}/messages";
        using var send = await residentApi.PostAsJsonAsync(path, new ChatSendRequest(Guid.NewGuid(), "Tin thứ hai"));
        send.EnsureSuccessStatusCode();
        using var otherStart = await otherApi.PostAsJsonAsync("/api/v1/support-chat/conversations",
            new ChatSendRequest(Guid.NewGuid(), "Tin ở hội thoại khác"));
        otherStart.EnsureSuccessStatusCode();
        var other = (await otherStart.Content.ReadFromJsonAsync<SupportConversationView>())!;
        var foreign = Assert.Single((await otherApi.GetFromJsonAsync<SupportMessagePage>(
            $"/api/v1/support-chat/conversations/{other.Id}/messages"))!.Items, m => m.Kind == "RESIDENT");

        var original = (await ReadHistory()).Where(m => m.Kind == "RESIDENT").ToArray();
        Assert.Equal(2, original.Length);
        using var rejected = await residentApi.PutAsJsonAsync(path + "/recall",
            new ChatMessageSelection([original[0].Id, foreign.Id]));
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        Assert.All((await ReadHistory()).Where(m => m.Kind == "RESIDENT"), m => Assert.Null(m.RecalledAt));

        var selection = new ChatMessageSelection(original.Select(m => m.Id).ToArray());
        using var success = await residentApi.PutAsJsonAsync(path + "/recall", selection);
        success.EnsureSuccessStatusCode();
        var recalled = (await ReadHistory()).Where(m => m.Kind == "RESIDENT").ToArray();
        Assert.All(recalled, m =>
        {
            Assert.NotNull(m.RecalledAt);
            Assert.Equal("Tin nhắn đã được thu hồi", m.Text);
        });
        using var retry = await residentApi.PutAsJsonAsync(path + "/recall", selection);
        retry.EnsureSuccessStatusCode();
        Assert.Equal(recalled, (await ReadHistory()).Where(m => m.Kind == "RESIDENT").ToArray());

        async Task<IReadOnlyList<SupportMessageView>> ReadHistory() =>
            (await residentApi.GetFromJsonAsync<SupportMessagePage>(path))!.Items;
    }

    [Fact]
    public async Task RecipientReceiptEndpointUpdatesMessageDetailsAndNotifiesTheSender()
    {
        var directory = new SupportChatTestDirectory();
        var manager = directory.Manager();
        var resident = directory.Resident();
        var stranger = directory.Resident();
        using var server = Server(directory);
        using var managerApi = Client(server, "MANAGER", manager);
        using var residentApi = Client(server, "RESIDENT", resident);
        using var strangerApi = Client(server, "RESIDENT", stranger);
        await using var managerHub = Hub(server, "MANAGER", manager);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        await managerHub.StartAsync(ct);
        while ((await managerApi.GetFromJsonAsync<SupportAvailabilityView>("/api/v1/support-chat/availability", ct))?.Connected != true)
            await Task.Delay(50, ct);
        using var ready = await managerApi.PutAsJsonAsync("/api/v1/support-chat/availability", new ChatAvailabilityRequest(true), ct);
        ready.EnsureSuccessStatusCode();
        using var started = await residentApi.PostAsJsonAsync("/api/v1/support-chat/conversations",
            new ChatSendRequest(Guid.NewGuid(), "Cần hỗ trợ"), ct);
        started.EnsureSuccessStatusCode();
        var chat = (await started.Content.ReadFromJsonAsync<SupportConversationView>(ct))!;
        Assert.Equal("ACTIVE", chat.Status);
        var messagesPath = $"/api/v1/support-chat/conversations/{chat.Id}/messages";
        using var posted = await managerApi.PostAsJsonAsync(messagesPath, new ChatSendRequest(Guid.NewGuid(), "Mình sẽ hỗ trợ"), ct);
        posted.EnsureSuccessStatusCode();
        var sent = (await posted.Content.ReadFromJsonAsync<SupportMessageView>(ct))!;
        Assert.Null(sent.DeliveredAt);

        var update = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = managerHub.On<Guid>("SupportChatChanged", id => update.TrySetResult(id));
        var receipt = new ChatMessageReceipt([sent.Id], Seen: true);
        using var forbidden = await strangerApi.PostAsJsonAsync(messagesPath + "/receipts", receipt, ct);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        using var acknowledged = await residentApi.PostAsJsonAsync(messagesPath + "/receipts", receipt, ct);
        acknowledged.EnsureSuccessStatusCode();
        Assert.Equal(chat.Id, await update.Task.WaitAsync(ct));
        var detail = (await managerApi.GetFromJsonAsync<SupportMessageView>(messagesPath + $"/{sent.Id}", ct))!;
        Assert.NotNull(detail.DeliveredAt);
        Assert.Equal(detail.DeliveredAt, detail.SeenAt);
    }

    [Fact]
    public async Task RealSignalRDoesNotDeliverLegacyUnsentDraftToAnyManager()
    {
        var directory = new SupportChatTestDirectory();
        var manager = directory.Manager(); var otherManager = directory.Manager(); var resident = directory.Resident(); var stranger = directory.Resident();
        using var server = Server(directory);
        using var managerApi = Client(server, "MANAGER", manager); using var residentApi = Client(server, "RESIDENT", resident); using var strangerApi = Client(server, "RESIDENT", stranger);
        await using var managerHub = Hub(server, "MANAGER", manager); await using var otherHub = Hub(server, "MANAGER", otherManager); await using var residentHub = Hub(server, "RESIDENT", resident);
        var managerFrames = new ConcurrentQueue<SupportDraft>(); var otherFrames = new ConcurrentQueue<SupportDraft>();
        managerHub.On<SupportDraft>("SupportChatDraft", draft => managerFrames.Enqueue(draft));
        otherHub.On<SupportDraft>("SupportChatDraft", draft => otherFrames.Enqueue(draft));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await managerHub.StartAsync(timeout.Token); await otherHub.StartAsync(timeout.Token); await residentHub.StartAsync(timeout.Token);
        for (var i = 0; i < 30; i++)
        {
            var state = await managerApi.GetFromJsonAsync<SupportAvailabilityView>("/api/v1/support-chat/availability", timeout.Token);
            if (state?.Connected == true) break;
            await Task.Delay(50, timeout.Token);
        }
        using var ready = await managerApi.PutAsJsonAsync("/api/v1/support-chat/availability", new ChatAvailabilityRequest(true), timeout.Token);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        using var opened = await residentApi.PostAsJsonAsync("/api/v1/support-chat/conversations", new ChatSendRequest(Guid.NewGuid(), "Cần hỗ trợ sửa chữa"), timeout.Token);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        var chat = (await opened.Content.ReadFromJsonAsync<SupportConversationView>(timeout.Token))!; Assert.Equal("ACTIVE", chat.Status);
        using var blocked = await strangerApi.GetAsync($"/api/v1/support-chat/conversations/{chat.Id}/messages", timeout.Token); Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
        await residentHub.InvokeAsync("ResidentDraft", chat.Id, 1L, "BẢN NHÁP CHƯA GỬI", timeout.Token);
        await Task.Delay(200, timeout.Token);
        Assert.Empty(managerFrames); Assert.Empty(otherFrames);
        await using (var db = database.CreateDb())
        { Assert.DoesNotContain(await db.SupportMessages.Where(x => x.ConversationId == chat.Id).ToArrayAsync(timeout.Token), x => x.Text.Contains("BẢN NHÁP")); }
        using var closed = await managerApi.PostAsync($"/api/v1/support-chat/conversations/{chat.Id}/close", null, timeout.Token); Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        await residentHub.InvokeAsync("ResidentDraft", chat.Id, 2L, "KHÔNG ĐƯỢC TRUYỀN SAU KHI KẾT THÚC", timeout.Token);
        Assert.Empty(managerFrames); Assert.Empty(otherFrames);
    }

    private TestServer Server(SupportChatTestDirectory directory) => new(new WebHostBuilder().ConfigureLogging(l => l.ClearProviders()).ConfigureServices(services =>
    {
        services.AddAuthentication("SupportTest").AddScheme<AuthenticationSchemeOptions, TestAuth>("SupportTest", _ => { });
        services.AddAuthorization(options => {
            options.AddPolicy(SupportChatPolicies.Use, p => p.RequireAssertion(c => SupportChatPolicies.CanUse(c.User)));
            options.AddPolicy(SupportChatPolicies.Manager, p => p.RequireAssertion(c => SupportChatPolicies.IsManager(c.User)));
            options.AddPolicy(SupportChatPolicies.Resident, p => p.RequireAssertion(c => SupportChatPolicies.IsResident(c.User)));
        });
        services.AddRateLimiter(options =>
        {
            options.AddFixedWindowLimiter(SupportChatPolicies.RateLimit, l => { l.PermitLimit = 100; l.Window = TimeSpan.FromMinutes(1); });
            options.AddFixedWindowLimiter(SupportChatPolicies.ReceiptRateLimit, l => { l.PermitLimit = 120; l.Window = TimeSpan.FromMinutes(1); });
        });
        services.AddSignalR(); services.AddSingleton<IUserIdProvider, TestUserId>(); services.AddSingleton<SupportChatFrameGate>();
        services.AddControllers().ConfigureApplicationPartManager(m => m.ApplicationParts.Clear()).AddApplicationPart(typeof(SupportChatController).Assembly);
        services.AddScoped(_ => database.CreateDb()); services.AddSingleton<ISupportChatActors>(directory);
        services.AddSingleton(TimeProvider.System); services.AddSingleton<ISupportChatRealtime, SupportChatRealtime>(); services.AddScoped<ISupportChat, SupportChatService>();
    }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter();
        app.UseEndpoints(e => { e.MapControllers(); e.MapHub<SupportChatHub>("/hubs/support-chat"); }); }));
    private static HttpClient Client(TestServer server, string role, Guid actor)
    { var client = server.CreateClient(); if (role.Length > 0) { client.DefaultRequestHeaders.Add("X-Test-Role", role); client.DefaultRequestHeaders.Add("X-Test-Actor", actor.ToString()); } return client; }
    private static HubConnection Hub(TestServer server, string role, Guid actor) => new HubConnectionBuilder().WithUrl("http://localhost/hubs/support-chat", options => {
        options.Transports = HttpTransportType.LongPolling; options.HttpMessageHandlerFactory = _ => server.CreateHandler();
        options.Headers["X-Test-Role"] = role; options.Headers["X-Test-Actor"] = actor.ToString();
    }).Build();
    private sealed class TestUserId : IUserIdProvider { public string? GetUserId(HubConnectionContext connection) => connection.User?.FindFirstValue("sub"); }
    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].FirstOrDefault(); var actor = Request.Headers["X-Test-Actor"].FirstOrDefault();
            if (role is null || !Guid.TryParse(actor, out _)) return Task.FromResult(AuthenticateResult.NoResult());
            var permission = role == "MANAGER" ? "MANAGE_OPERATIONS" : "USE_RESIDENT_SERVICES";
            var user = new ClaimsPrincipal(new ClaimsIdentity([new("sub", actor), new(ClaimTypes.Role, role), new("permission", permission)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new(user, Scheme.Name)));
        }
    }
}
