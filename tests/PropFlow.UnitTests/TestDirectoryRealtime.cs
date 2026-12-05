using PropFlow.Web.Client.Shared.Services;

namespace PropFlow.UnitTests;

internal sealed class TestDirectoryRealtime : IDirectoryRealtimeClient
{
    public event Func<Task>? Changed;
    public Task EnsureStartedAsync() => Task.CompletedTask;
    public async Task RaiseAsync()
    {
        if (Changed is not { } handlers) return;
        foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>()) await handler();
    }
}
