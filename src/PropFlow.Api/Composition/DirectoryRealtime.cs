using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.SignalR;
using PropFlow.Modules.Apartments.Presentation;
using PropFlow.Modules.Residents.Presentation;

namespace PropFlow.Api.Composition;

[Authorize(Policy = ApartmentsAuthorizationPolicies.Read)]
public sealed class DirectoryHub : Hub
{
    public const string Readers = "directory-readers";
    public const string Updated = "DirectoryUpdated";
    // Invocation is processed after OnConnectedAsync, so clients can await group readiness.
    public Task Ready() => Task.CompletedTask;
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, Readers);
        await base.OnConnectedAsync();
    }
}

// Composition boundary: invalidate both directories only after a successful committed HTTP action.
// No resident/owner data is included; each tab reloads through its existing authorized API.
public sealed class DirectoryChangeFilter(IHubContext<DirectoryHub> hub, ILogger<DirectoryChangeFilter> logger) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Exception is not null || context.HttpContext.Response.StatusCode is < 200 or >= 300 ||
            context.ActionDescriptor is not ControllerActionDescriptor action ||
            (action.ControllerTypeInfo.AsType() != typeof(ApartmentsController) && action.ControllerTypeInfo.AsType() != typeof(ResidentsController))) return;
        var method = context.HttpContext.Request.Method;
        if (method is not ("POST" or "PUT" or "PATCH" or "DELETE")) return;
        // Preview validates an upload without committing any directory data.
        if (context.HttpContext.Request.Path.Value?.Contains("/preview", StringComparison.OrdinalIgnoreCase) == true) return;
        try
        {
            await hub.Clients.Group(DirectoryHub.Readers).SendAsync(DirectoryHub.Updated, Guid.Empty, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // A realtime hint failure must not turn an already committed write into a failed response.
            logger.LogWarning("Directory realtime invalidation unavailable ({Kind}).", exception.GetType().Name);
        }
    }
}
