using Shared.Contracts.Enums;

namespace Support.Infrastructure.Entities;

public class TicketHistory
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public TicketStatus? FromStatus { get; set; }
    public TicketStatus ToStatus { get; set; }
    public string? AssignedGroup { get; set; }
    public string? Assignee { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }

    public Ticket? Ticket { get; set; }
}
