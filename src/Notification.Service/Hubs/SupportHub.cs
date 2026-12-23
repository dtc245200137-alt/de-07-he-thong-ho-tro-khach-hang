using Microsoft.AspNetCore.SignalR;

namespace Notification.Service.Hubs;

public sealed class SupportHub(ILogger<SupportHub> logger) : Hub
{
    public const string AllTicketsGroup = "all-tickets";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.GetHttpContext()?.Request.Query["userId"].FirstOrDefault();
        await Groups.AddToGroupAsync(Context.ConnectionId, AllTicketsGroup);

        if (!string.IsNullOrWhiteSpace(userId))
        {
            var groupName = GetUserGroup(userId);
            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
            logger.LogInformation("SignalR client {ConnectionId} connected and joined {UserGroup}",
                Context.ConnectionId, groupName);
        }
        else
        {
            logger.LogInformation("SignalR client {ConnectionId} connected to {AllGroup}",
                Context.ConnectionId, AllTicketsGroup);
        }

        await base.OnConnectedAsync();
    }

    public Task JoinUserGroup(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Task.CompletedTask;
        }

        return Groups.AddToGroupAsync(Context.ConnectionId, GetUserGroup(userId));
    }

    public Task LeaveUserGroup(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Task.CompletedTask;
        }

        return Groups.RemoveFromGroupAsync(Context.ConnectionId, GetUserGroup(userId));
    }

    public Task JoinTicketGroup(string ticketId)
    {
        if (string.IsNullOrWhiteSpace(ticketId))
        {
            return Task.CompletedTask;
        }

        return Groups.AddToGroupAsync(Context.ConnectionId, GetTicketGroup(ticketId));
    }

    public Task LeaveTicketGroup(string ticketId)
    {
        if (string.IsNullOrWhiteSpace(ticketId))
        {
            return Task.CompletedTask;
        }

        return Groups.RemoveFromGroupAsync(Context.ConnectionId, GetTicketGroup(ticketId));
    }

    public static string GetUserGroup(string userId) => $"user:{userId.Trim()}";
    public static string GetTicketGroup(Guid ticketId) => $"ticket:{ticketId}";
    public static string GetTicketGroup(string ticketId) => $"ticket:{ticketId.Trim()}";
}
