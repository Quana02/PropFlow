namespace PropFlow.Modules.Authentication.Application;

public sealed record AccountEmailDetached(string Address, string Username);

public interface IAccountEmailDetachedSender
{
    Task SendAsync(AccountEmailDetached notice, CancellationToken ct);
}
