using Shared.Contracts.Enums;

namespace Shared.Contracts.Constants;

public static class TicketRules
{
    private static readonly Dictionary<TicketStatus, TicketStatus[]> AllowedTransitions = new()
    {
        [TicketStatus.New] = [TicketStatus.Assigned],
        [TicketStatus.Assigned] = [TicketStatus.InProgress],
        [TicketStatus.InProgress] = [TicketStatus.Resolved],
        [TicketStatus.Resolved] = []
    };

    public static bool CanTransition(TicketStatus current, TicketStatus next)
    {
        if (current == next)
        {
            return false;
        }

        return AllowedTransitions.TryGetValue(current, out var allowed) && allowed.Contains(next);
    }

    public static IReadOnlyCollection<TicketStatus> GetNextAllowedStatuses(TicketStatus current)
        => AllowedTransitions.TryGetValue(current, out var allowed) ? allowed : [];
}
