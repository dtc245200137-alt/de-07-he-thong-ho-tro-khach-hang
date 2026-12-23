using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts.Constants;
using Shared.Contracts.Dtos;
using Shared.Contracts.Enums;
using Shared.Contracts.Events;
using Shared.Contracts.Messaging;
using Support.Api.Middleware;
using Support.Api.Services;
using Support.Infrastructure;
using Support.Infrastructure.Data;
using Support.Infrastructure.Entities;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddOpenApi();
builder.Services.AddSupportDatabase(builder.Configuration);
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "http://localhost:5085")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders(CorrelationConstants.HeaderName);
    });
});

var app = builder.Build();

await DatabaseInitializer.InitializeAsync(app.Services, app.Logger);

app.UseCors();
app.UseMiddleware<CorrelationIdMiddleware>();
app.MapOpenApi();

app.MapGet("/", () => Results.Ok(new
{
    service = "Support.Api",
    status = "running",
    openApi = "/openapi/v1.json",
    health = "/health"
}));

app.MapGet("/health", async (SupportDbContext db, IRabbitMqPublisher publisher, CancellationToken ct) =>
{
    var dbHealthy = false;
    try
    {
        dbHealthy = await db.Database.CanConnectAsync(ct);
    }
    catch
    {
        dbHealthy = false;
    }

    var rabbitHealthy = await publisher.IsHealthyAsync(ct);
    var statusCode = dbHealthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;

    return Results.Json(new
    {
        service = "Support.Api",
        status = dbHealthy && rabbitHealthy ? "Healthy" : (dbHealthy ? "Degraded" : "Unhealthy"),
        checks = new
        {
            postgresql = dbHealthy ? "Healthy" : "Unhealthy",
            rabbitmq = rabbitHealthy ? "Healthy" : "Unhealthy"
        },
        timestamp = DateTimeOffset.UtcNow
    }, statusCode: statusCode);
});

app.MapPost("/tickets", async (
    CreateTicketRequest request,
    HttpContext httpContext,
    SupportDbContext db,
    IRabbitMqPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.RequesterId) ||
        string.IsNullOrWhiteSpace(request.RequesterName) ||
        string.IsNullOrWhiteSpace(request.Title) ||
        string.IsNullOrWhiteSpace(request.Description))
    {
        return Results.BadRequest(new
        {
            error = "RequesterId, RequesterName, Title, and Description are required."
        });
    }

    var now = DateTimeOffset.UtcNow;
    var correlationId = httpContext.GetCorrelationId();
    var ticket = new Ticket
    {
        Id = Guid.NewGuid(),
        RequesterId = request.RequesterId.Trim(),
        RequesterName = request.RequesterName.Trim(),
        Title = request.Title.Trim(),
        Description = request.Description.Trim(),
        Priority = request.Priority,
        Status = TicketStatus.New,
        CorrelationId = correlationId,
        CreatedAt = now,
        UpdatedAt = now,
        History =
        [
            new TicketHistory
            {
                Id = Guid.NewGuid(),
                EventType = "TicketCreated",
                FromStatus = null,
                ToStatus = TicketStatus.New,
                Actor = request.RequesterName.Trim(),
                Note = "Ticket created and queued for automatic assignment.",
                CorrelationId = correlationId,
                OccurredAt = now
            }
        ]
    };

    db.Tickets.Add(ticket);
    await db.SaveChangesAsync(ct);

    var createdEvent = new TicketCreatedEvent(
        EventId: Guid.NewGuid(),
        TicketId: ticket.Id,
        RequesterId: ticket.RequesterId,
        RequesterName: ticket.RequesterName,
        Title: ticket.Title,
        Description: ticket.Description,
        Priority: ticket.Priority,
        Status: ticket.Status,
        CorrelationId: correlationId,
        OccurredAt: now);

    var publishStatus = "Published";
    try
    {
        await publisher.PublishAsync(RabbitMqTopology.TicketCreatedRoutingKey, createdEvent, ct);
    }
    catch (Exception ex)
    {
        publishStatus = "PendingBrokerRecovery";
        logger.LogError(ex, "Ticket {TicketId} saved to DB, but publishing TicketCreatedEvent failed. CorrelationId={CorrelationId}",
            ticket.Id, correlationId);
    }

    logger.LogInformation(
        "Created ticket {TicketId} for user {RequesterId} with priority {Priority}. PublishStatus={PublishStatus}",
        ticket.Id, ticket.RequesterId, ticket.Priority, publishStatus);

    return Results.Created($"/tickets/{ticket.Id}", MapToTicketResponse(ticket));
});

app.MapGet("/tickets", async (
    TicketStatus? status,
    TicketPriority? priority,
    string? search,
    int page = 1,
    int pageSize = 20,
    SupportDbContext db = default!,
    CancellationToken ct = default) =>
{
    page = Math.Max(1, page);
    pageSize = Math.Clamp(pageSize, 1, 100);

    var query = db.Tickets.AsNoTracking().AsQueryable();

    if (status.HasValue)
    {
        query = query.Where(t => t.Status == status.Value);
    }

    if (priority.HasValue)
    {
        query = query.Where(t => t.Priority == priority.Value);
    }

    if (!string.IsNullOrWhiteSpace(search))
    {
        var term = search.Trim().ToLower();
        query = query.Where(t =>
            t.Title.ToLower().Contains(term) ||
            t.Description.ToLower().Contains(term) ||
            t.RequesterName.ToLower().Contains(term) ||
            t.RequesterId.ToLower().Contains(term));
    }

    var totalCount = await query.CountAsync(ct);
    var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

    var entities = await query
        .OrderByDescending(t => t.UpdatedAt)
        .Skip((page - 1) * pageSize)
        .Take(pageSize)
        .ToListAsync(ct);

    var items = entities.Select(MapToTicketResponse).ToList();

    return Results.Ok(new PagedResponse<TicketResponse>(items, page, pageSize, totalCount, totalPages));
});

app.MapGet("/tickets/{id:guid}", async (Guid id, SupportDbContext db, CancellationToken ct) =>
{
    var ticket = await db.Tickets
        .AsNoTracking()
        .Include(t => t.History.OrderBy(h => h.OccurredAt))
        .FirstOrDefaultAsync(t => t.Id == id, ct);

    if (ticket is null)
    {
        return Results.NotFound(new { error = $"Ticket '{id}' was not found." });
    }

    return Results.Ok(MapToTicketDetailResponse(ticket));
});

app.MapPatch("/tickets/{id:guid}/status", async (
    Guid id,
    UpdateTicketStatusRequest request,
    HttpContext httpContext,
    SupportDbContext db,
    IRabbitMqPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == id, ct);
    if (ticket is null)
    {
        return Results.NotFound(new { error = $"Ticket '{id}' was not found." });
    }

    if (!TicketRules.CanTransition(ticket.Status, request.Status))
    {
        var allowed = TicketRules.GetNextAllowedStatuses(ticket.Status);
        return Results.BadRequest(new
        {
            error = $"Invalid status transition from '{ticket.Status}' to '{request.Status}'.",
            currentStatus = ticket.Status,
            allowedNextStatuses = allowed
        });
    }

    var now = DateTimeOffset.UtcNow;
    var previousStatus = ticket.Status;
    var correlationId = httpContext.GetCorrelationId();
    var actor = string.IsNullOrWhiteSpace(request.Actor) ? "support-agent" : request.Actor.Trim();

    ticket.Status = request.Status;
    if (!string.IsNullOrWhiteSpace(request.AssignedGroup))
    {
        ticket.AssignedGroup = request.AssignedGroup.Trim();
    }

    if (!string.IsNullOrWhiteSpace(request.Assignee))
    {
        ticket.Assignee = request.Assignee.Trim();
    }

    ticket.UpdatedAt = now;

    var historyEntry = new TicketHistory
    {
        Id = Guid.NewGuid(),
        TicketId = ticket.Id,
        EventType = "TicketStatusChanged",
        FromStatus = previousStatus,
        ToStatus = ticket.Status,
        AssignedGroup = ticket.AssignedGroup,
        Assignee = ticket.Assignee,
        Actor = actor,
        Note = string.IsNullOrWhiteSpace(request.Note)
            ? $"Status changed from {previousStatus} to {ticket.Status}."
            : request.Note.Trim(),
        CorrelationId = correlationId,
        OccurredAt = now
    };

    db.TicketHistory.Add(historyEntry);
    await db.SaveChangesAsync(ct);

    var statusEvent = new TicketStatusChangedEvent(
        EventId: Guid.NewGuid(),
        TicketId: ticket.Id,
        RequesterId: ticket.RequesterId,
        Title: ticket.Title,
        Priority: ticket.Priority,
        PreviousStatus: previousStatus,
        Status: ticket.Status,
        AssignedGroup: ticket.AssignedGroup,
        Assignee: ticket.Assignee,
        Actor: actor,
        Note: historyEntry.Note,
        CorrelationId: correlationId,
        OccurredAt: now);

    try
    {
        await publisher.PublishAsync(RabbitMqTopology.TicketStatusChangedRoutingKey, statusEvent, ct);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Ticket {TicketId} status updated in DB, but publishing TicketStatusChangedEvent failed.", ticket.Id);
    }

    return Results.Ok(MapToTicketResponse(ticket));
});

app.MapGet("/users/{userId}/tickets", async (string userId, SupportDbContext db, CancellationToken ct) =>
{
    var normalized = userId.Trim();
    var entities = await db.Tickets
        .AsNoTracking()
        .Where(t => t.RequesterId == normalized)
        .OrderByDescending(t => t.UpdatedAt)
        .ToListAsync(ct);

    return Results.Ok(entities.Select(MapToTicketResponse).ToList());
});

app.Run();

static TicketResponse MapToTicketResponse(Ticket t) => new(
    t.Id,
    t.RequesterId,
    t.RequesterName,
    t.Title,
    t.Description,
    t.Priority,
    t.Status,
    t.AssignedGroup,
    t.Assignee,
    t.CorrelationId,
    t.CreatedAt,
    t.UpdatedAt);

static TicketDetailResponse MapToTicketDetailResponse(Ticket t) => new(
    t.Id,
    t.RequesterId,
    t.RequesterName,
    t.Title,
    t.Description,
    t.Priority,
    t.Status,
    t.AssignedGroup,
    t.Assignee,
    t.CorrelationId,
    t.CreatedAt,
    t.UpdatedAt,
    t.History.Select(h => new TicketHistoryDto(
        h.Id,
        h.TicketId,
        h.EventType,
        h.FromStatus,
        h.ToStatus,
        h.AssignedGroup,
        h.Assignee,
        h.Actor,
        h.Note,
        h.CorrelationId,
        h.OccurredAt)).ToList());
