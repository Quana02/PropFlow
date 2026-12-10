using Microsoft.JSInterop;

namespace PropFlow.BillingCycleTests;

// Static render fixtures do not run browser code; imported modules still need a disposable handle.
internal sealed class StaticRenderJs : IJSRuntime, IJSObjectReference
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) =>
        ValueTask.FromResult(typeof(T) == typeof(IJSObjectReference) ? (T)(object)this : default!);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) =>
        InvokeAsync<T>(identifier, args);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
