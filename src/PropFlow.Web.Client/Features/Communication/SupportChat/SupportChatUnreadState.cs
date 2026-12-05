namespace PropFlow.Web.Client.Features.Communication.SupportChat;

// Server receipts remain authoritative; no unread state is persisted in browser storage.
public sealed class SupportChatUnreadState
{
    private Guid owner;
    private int count;
    public event Action? Changed;
    public int CountFor(Guid? userId) => userId == owner ? count : 0;
    public void Update(Guid userId, int unreadCount)
    {
        unreadCount = Math.Max(0, unreadCount);
        if (owner == userId && count == unreadCount) return;
        owner = userId; count = unreadCount; Changed?.Invoke();
    }
}
