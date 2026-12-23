using Shared.Contracts.Enums;

namespace Shared.Contracts.Dtos;

public record CreateTicketRequest(
    string RequesterId,
    string RequesterName,
    string Title,
    string Description,
    TicketPriority Priority = TicketPriority.Medium);

public record UpdateTicketStatusRequest(
    TicketStatus Status,
    string? Actor = null,
    string? Note = null,
    string? AssignedGroup = null,
    string? Assignee = null);

public record TicketHistoryDto(
    Guid Id,
    Guid TicketId,
    string EventType,
    TicketStatus? FromStatus,
    TicketStatus ToStatus,
    string? AssignedGroup,
    string? Assignee,
    string Actor,
    string? Note,
    string CorrelationId,
    DateTimeOffset OccurredAt);

public record TicketResponse(
    Guid Id,
    string RequesterId,
    string RequesterName,
    string Title,
    string Description,
    TicketPriority Priority,
    TicketStatus Status,
    string? AssignedGroup,
    string? Assignee,
    string CorrelationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public record TicketDetailResponse(
    Guid Id,
    string RequesterId,
    string RequesterName,
    string Title,
    string Description,
    TicketPriority Priority,
    TicketStatus Status,
    string? AssignedGroup,
    string? Assignee,
    string CorrelationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<TicketHistoryDto> History);

public record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public record NotificationMessage(
    Guid EventId,
    string EventType,
    Guid TicketId,
    string RequesterId,
    string Title,
    TicketPriority Priority,
    TicketStatus Status,
    TicketStatus? PreviousStatus,
    string? AssignedGroup,
    string? Assignee,
    string Message,
    string CorrelationId,
    DateTimeOffset OccurredAt);
