using System.Reflection;
using Microsoft.JSInterop;
using PropFlow.Web.Client.Layout.Shared;
using Microsoft.AspNetCore.Components;
using PropFlow.Web.Client.Services.Authentication;
using PropFlow.Web.Client.Services.Api;
using Microsoft.Extensions.Logging.Abstractions;

namespace PropFlow.UnitTests;

public sealed class AppShellLifetimeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Navigation_during_module_import_skips_initializing_detached_shell(bool useAmbient)
    {
        var js = new DeferredModule();
        var shell = new ShellProbe(useAmbient);
        typeof(AppShell).GetProperty("JS", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, js);
        typeof(AppShell).GetProperty("Navigation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, new Navigation());
        using var http = new HttpClient();
        typeof(AppShell).GetProperty("Session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell,
            new AuthSession(new ApiClient(http, NullLogger<ApiClient>.Instance)));

        var initialization = shell.Render();
        var disposal = shell.DisposeAsync().AsTask();
        js.Imported.SetResult(js);
        await Task.WhenAll(initialization, disposal);

        Assert.Equal(0, js.InitializeCalls);
        Assert.Equal(1, js.ModuleDisposals);
    }

    private sealed class ShellProbe : AppShell
    {
        public ShellProbe(bool useAmbient)
        {
            ShowAmbientBackground = useAmbient;
            ShowWeatherAndClock = !useAmbient;
        }

        public Task Render() => OnAfterRenderAsync(firstRender: true);
    }

    private sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://fixture.invalid/", "https://fixture.invalid/account");
    }

    private sealed class DeferredModule : IJSRuntime, IJSObjectReference
    {
        public TaskCompletionSource<IJSObjectReference> Imported { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int InitializeCalls { get; private set; }
        public int ModuleDisposals { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import") return (TValue)await Imported.Task;
            Assert.Equal("initialize", identifier);
            InitializeCalls++;
            return (TValue)(object)this;
        }

        public ValueTask DisposeAsync()
        {
            ModuleDisposals++;
            return ValueTask.CompletedTask;
        }
    }
}
