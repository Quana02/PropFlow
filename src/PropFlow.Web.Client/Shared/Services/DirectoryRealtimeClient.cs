using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.SignalR.Client;
using PropFlow.Web.Client.Services.Authentication;

namespace PropFlow.Web.Client.Shared.Services;

public interface IDirectoryRealtimeClient
{
    event Func<Task>? Changed;
    Task EnsureStartedAsync();
}

public sealed class DirectoryRealtimeClient : IDirectoryRealtimeClient, IAsyncDisposable
{
    private readonly AuthSession session;
    private readonly IConfiguration configuration;
    private readonly NavigationManager navigation;
    private readonly ILogger<DirectoryRealtimeClient> logger;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private HubConnection? connection;
    private string? owner;
    private string? Identity => session.User is { } user ? $"{user.Id}:{user.Role}:{string.Join(",", user.Permissions.Order(StringComparer.Ordinal))}" : null;
    private bool disposed;
    private Task? loop;
    public event Func<Task>? Changed;

    public DirectoryRealtimeClient(AuthSession session, IConfiguration configuration, NavigationManager navigation, ILogger<DirectoryRealtimeClient> logger)
    {
        this.session = session; this.configuration = configuration; this.navigation = navigation; this.logger = logger;
        session.AuthenticationStateChanged += AuthenticationChanged;
    }

    public async Task EnsureStartedAsync()
    {
        if (disposed) return;
        await session.InitializeAsync();
        await gate.WaitAsync(lifetime.Token);
        try
        {
            if (disposed || session.User?.Role is not ("MANAGER" or "STAFF" or "ACCOUNTANT")) return;
            if (owner != Identity)
            {
                var old = connection; connection = null;
                if (old is not null) await old.DisposeAsync();
                owner = Identity;
            }
            if (connection?.State is HubConnectionState.Connected or HubConnectionState.Connecting or HubConnectionState.Reconnecting) return;
            if (connection is null)
            {
                var apiBase = new Uri(new Uri(navigation.BaseUri), configuration["Api:BaseUrl"] ?? throw new InvalidOperationException("Thiếu cấu hình API."));
                var created = new HubConnectionBuilder().WithUrl(new Uri(apiBase, "hubs/directories"), options => options.AccessTokenProvider = session.GetValidAccessTokenAsync)
                    .WithAutomaticReconnect().Build();
                session.ObserveTransport(created);
                created.On<Guid>("DirectoryUpdated", _ => Refresh());
                created.Reconnected += async _ => { await created.InvokeAsync("Ready", lifetime.Token); await Refresh(); };
                connection = created;
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await connection.StartAsync(deadline.Token);
            await connection.InvokeAsync("Ready", deadline.Token);
            // Reconcile writes committed between the page's first read and joining the hub.
            await Refresh();
        }
        catch (Exception exception) when (!disposed)
        { logger.LogDebug("Directory realtime deferred ({Kind}).", exception.GetType().Name); }
        finally { gate.Release(); if (!disposed && loop is null) loop = Reconcile(); }
    }

    private async Task Refresh()
    {
        if (disposed || owner != Identity) return;
        var handlers = Changed;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
            try { await handler(); }
            catch (Exception exception) { logger.LogDebug("Directory refresh deferred ({Kind}).", exception.GetType().Name); }
    }

    private async Task Reconcile()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token))
            {
                if (Changed is null) continue;
                var disconnected = connection?.State != HubConnectionState.Connected;
                await EnsureStartedAsync();
                if (disconnected) await Refresh();
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    private void AuthenticationChanged(Task<AuthenticationState> state) => _ = ResetSession();
    private async Task ResetSession()
    {
        try
        {
            if (disposed || owner == Identity) return;
            await gate.WaitAsync(lifetime.Token);
            try { owner = null; var old = connection; connection = null; if (old is not null) await old.DisposeAsync(); }
            finally { gate.Release(); }
            if (!disposed && Changed is not null) await EnsureStartedAsync();
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception exception) { logger.LogDebug("Directory session reset deferred ({Kind}).", exception.GetType().Name); }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true; lifetime.Cancel();
        session.AuthenticationStateChanged -= AuthenticationChanged;
        if (loop is not null) await loop;
        await gate.WaitAsync();
        try { if (connection is not null) await connection.DisposeAsync(); }
        finally { gate.Release(); lifetime.Dispose(); }
    }
}
