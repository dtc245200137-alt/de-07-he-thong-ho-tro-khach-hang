using Shared.Contracts.Enums;

namespace Shared.Contracts.Events;

public interface ITicketEvent
{
    Guid EventId { get; }
    string EventType { get; }
    Guid TicketId { get; }
    string RequesterId { get; }
    string CorrelationId { get; }
    DateTimeOffset OccurredAt { get; }
}

public record TicketCreatedEvent(
    Guid EventId,
    Guid TicketId,
    string RequesterId,
    string RequesterName,
    string Title,
    string Description,
    TicketPriority Priority,
    TicketStatus Status,
    string CorrelationId,
    DateTimeOffset OccurredAt) : ITicketEvent
{
    public string EventType => "TicketCreated";
}

public record TicketAssignedEvent(
    Guid EventId,
    Guid TicketId,
    string RequesterId,
    string Title,
    TicketPriority Priority,
    TicketStatus PreviousStatus,
    TicketStatus Status,
    string AssignedGroup,
    string Assignee,
    string Reason,
    string CorrelationId,
    DateTimeOffset OccurredAt) : ITicketEvent
{
    public string EventType => "TicketAssigned";
}

public record TicketStatusChangedEvent(
    Guid EventId,
    Guid TicketId,
    string RequesterId,
    string Title,
    TicketPriority Priority,
    TicketStatus PreviousStatus,
    TicketStatus Status,
    string? AssignedGroup,
    string? Assignee,
    string Actor,
    string? Note,
    string CorrelationId,
    DateTimeOffset OccurredAt) : ITicketEvent
{
    public string EventType => "TicketStatusChanged";
}
