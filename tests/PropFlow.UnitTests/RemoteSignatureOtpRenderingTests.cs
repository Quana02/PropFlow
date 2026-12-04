using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using PropFlow.Web.Client.Features.RemoteOnlineSign.Components;

namespace PropFlow.UnitTests;

public sealed class RemoteSignatureOtpRenderingTests
{
    [Theory]
    [InlineData("a***@example.invalid")]
    [InlineData(null)]
    public async Task Email_hint_renders_without_literal_Razor_code(string? maskedEmail)
    {
        var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime, NoJs>().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<RemoteSignatureOtpModal>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["MaskedEmail"] = maskedEmail }))).ToHtmlString());
        Assert.DoesNotContain("@if", html);
        Assert.DoesNotContain("string.IsNullOrWhiteSpace", html);
        if (maskedEmail is not null) Assert.Contains(maskedEmail, html);
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException();
    }
}
