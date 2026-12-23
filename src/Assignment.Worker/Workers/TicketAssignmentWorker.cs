using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Assignment.Worker.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts.Constants;
using Shared.Contracts.Enums;
using Shared.Contracts.Events;
using Shared.Contracts.Messaging;
using Support.Infrastructure.Data;
using Support.Infrastructure.Entities;

namespace Assignment.Worker.Workers;

public sealed class TicketAssignmentWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    ILogger<TicketAssignmentWorker> logger) : BackgroundService
{
    public const string ConsumerName = "Assignment.Worker";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly RabbitMqOptions _options = options.Value;
    private IConnection? _connection;
    private IChannel? _channel;

    public bool IsConnected => _connection is { IsOpen: true } && _channel is { IsOpen: true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndConsumeAsync(stoppingToken);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Assignment.Worker lost connection to RabbitMQ ({Host}:{Port}). Reconnecting in 5s...",
                    _options.Host, _options.Port);
                await DisposeRabbitAsync();
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ConnectAndConsumeAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            VirtualHost = _options.VirtualHost,
            UserName = _options.Username,
            Password = _options.Password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };

        _connection = await factory.CreateConnectionAsync("Assignment.Worker", stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await _channel.DeclareSupportTopologyAsync(_options.RetryDelayMs, stoppingToken);
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 5, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (_, ea) => await HandleMessageAsync(ea, stoppingToken);

        await _channel.BasicConsumeAsync(
            queue: RabbitMqTopology.AssignmentQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("Assignment.Worker subscribed to queue {Queue} at {Host}:{Port}",
            RabbitMqTopology.AssignmentQueue, _options.Host, _options.Port);
    }

    private async Task HandleMessageAsync(BasicDeliverEventArgs ea, CancellationToken stoppingToken)
    {
        var channel = _channel;
        if (channel is null)
        {
            return;
        }

        var correlationId = ea.BasicProperties.GetHeaderString(CorrelationConstants.MessageHeaderName)
            ?? ea.BasicProperties.CorrelationId
            ?? Guid.NewGuid().ToString("N");

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId,
            ["Consumer"] = ConsumerName,
            ["DeliveryTag"] = ea.DeliveryTag
        });

        try
        {
            var ticketCreated = JsonSerializer.Deserialize<TicketCreatedEvent>(ea.Body.Span, JsonOptions);
            if (ticketCreated is null)
            {
                await SendToDeadLetterAsync(channel, ea, correlationId, "Deserialization returned null.", stoppingToken);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                return;
            }

            if (ticketCreated.Title.Contains("[SIMULATE_POISON]", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated processing failure for retry/DLQ verification.");
            }

            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SupportDbContext>();

            var alreadyProcessed = await db.ProcessedEvents.AnyAsync(
                p => p.EventId == ticketCreated.EventId && p.ConsumerName == ConsumerName,
                stoppingToken);

            if (alreadyProcessed)
            {
                logger.LogInformation(
                    "Duplicate event {EventId} for ticket {TicketId} skipped (idempotent consumer).",
                    ticketCreated.EventId, ticketCreated.TicketId);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                return;
            }

            var ticket = await db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketCreated.TicketId, stoppingToken);
            if (ticket is null)
            {
                throw new InvalidOperationException($"Ticket '{ticketCreated.TicketId}' not found yet in database.");
            }

            var decision = AssignmentRuleEngine.Evaluate(ticket.Title, ticket.Description, ticket.Priority);
            var now = DateTimeOffset.UtcNow;
            var previousStatus = ticket.Status;

            if (ticket.Status == TicketStatus.New)
            {
                ticket.Status = TicketStatus.Assigned;
            }

            ticket.AssignedGroup = decision.Group;
            ticket.Assignee = decision.Assignee;
            ticket.UpdatedAt = now;

            db.TicketHistory.Add(new TicketHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticket.Id,
                EventType = "TicketAssigned",
                FromStatus = previousStatus,
                ToStatus = ticket.Status,
                AssignedGroup = decision.Group,
                Assignee = decision.Assignee,
                Actor = ConsumerName,
                Note = $"{decision.Reason} Assigned to {decision.Group} ({decision.Assignee}).",
                CorrelationId = correlationId,
                OccurredAt = now
            });

            db.ProcessedEvents.Add(new ProcessedEvent
            {
                EventId = ticketCreated.EventId,
                ConsumerName = ConsumerName,
                EventType = ticketCreated.EventType,
                CorrelationId = correlationId,
                ProcessedAt = now
            });

            await db.SaveChangesAsync(stoppingToken);

            var assignedEvent = new TicketAssignedEvent(
                EventId: Guid.NewGuid(),
                TicketId: ticket.Id,
                RequesterId: ticket.RequesterId,
                Title: ticket.Title,
                Priority: ticket.Priority,
                PreviousStatus: previousStatus,
                Status: ticket.Status,
                AssignedGroup: decision.Group,
                Assignee: decision.Assignee,
                Reason: decision.Reason,
                CorrelationId: correlationId,
                OccurredAt: now);

            await PublishAssignedEventAsync(channel, assignedEvent, stoppingToken);
            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);

            logger.LogInformation(
                "Assigned ticket {TicketId} to {Group} ({Assignee}). EventId={EventId}, Reason={Reason}",
                ticket.Id, decision.Group, decision.Assignee, ticketCreated.EventId, decision.Reason);
        }
        catch (Exception ex)
        {
            await HandleFailureWithRetryOrDlqAsync(channel, ea, correlationId, ex, stoppingToken);
        }
    }

    private async Task PublishAssignedEventAsync(
        IChannel channel,
        TicketAssignedEvent @event,
        CancellationToken stoppingToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(@event, JsonOptions);
        var props = new BasicProperties
        {
            Persistent = true,
            DeliveryMode = DeliveryModes.Persistent,
            ContentType = "application/json",
            MessageId = @event.EventId.ToString(),
            Type = @event.EventType,
            CorrelationId = @event.CorrelationId,
            Timestamp = new AmqpTimestamp(@event.OccurredAt.ToUnixTimeSeconds()),
            Headers = new Dictionary<string, object?>
            {
                [CorrelationConstants.MessageHeaderName] = Encoding.UTF8.GetBytes(@event.CorrelationId),
                [CorrelationConstants.EventIdHeaderName] = Encoding.UTF8.GetBytes(@event.EventId.ToString()),
                [CorrelationConstants.EventTypeHeaderName] = Encoding.UTF8.GetBytes(@event.EventType),
                [CorrelationConstants.RetryCountHeaderName] = 0
            }
        };

        await channel.BasicPublishAsync(
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.TicketAssignedRoutingKey,
            mandatory: false,
            basicProperties: props,
            body: payload,
            cancellationToken: stoppingToken);
    }

    private async Task HandleFailureWithRetryOrDlqAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        string correlationId,
        Exception ex,
        CancellationToken stoppingToken)
    {
        var retryCount = ea.BasicProperties.GetRetryCount();
        if (retryCount < _options.MaxRetries)
        {
            var nextRetry = retryCount + 1;
            var headers = ea.BasicProperties.CloneHeaders();
            headers[CorrelationConstants.RetryCountHeaderName] = nextRetry;
            headers[CorrelationConstants.MessageHeaderName] = Encoding.UTF8.GetBytes(correlationId);
            headers[CorrelationConstants.ErrorHeaderName] = Encoding.UTF8.GetBytes(ex.Message);

            var retryProps = new BasicProperties
            {
                Persistent = true,
                DeliveryMode = DeliveryModes.Persistent,
                ContentType = ea.BasicProperties.ContentType ?? "application/json",
                MessageId = ea.BasicProperties.MessageId,
                Type = ea.BasicProperties.Type,
                CorrelationId = correlationId,
                Headers = headers
            };

            await channel.BasicPublishAsync(
                exchange: RabbitMqTopology.RetryExchange,
                routingKey: RabbitMqTopology.AssignmentRetryRoutingKey,
                mandatory: false,
                basicProperties: retryProps,
                body: ea.Body.ToArray(),
                cancellationToken: stoppingToken);

            logger.LogWarning(ex,
                "Assignment processing failed (attempt {Retry}/{MaxRetries}). Routed to retry queue {RetryQueue}.",
                nextRetry, _options.MaxRetries, RabbitMqTopology.AssignmentRetryQueue);
        }
        else
        {
            await SendToDeadLetterAsync(channel, ea, correlationId, ex.Message, stoppingToken);
        }

        await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
    }

    private async Task SendToDeadLetterAsync(
        IChannel channel,
        BasicDeliverEventArgs ea,
        string correlationId,
        string errorMessage,
        CancellationToken stoppingToken)
    {
        var headers = ea.BasicProperties.CloneHeaders();
        headers[CorrelationConstants.MessageHeaderName] = Encoding.UTF8.GetBytes(correlationId);
        headers[CorrelationConstants.ErrorHeaderName] = Encoding.UTF8.GetBytes(errorMessage);
        headers[CorrelationConstants.FailedAtHeaderName] = Encoding.UTF8.GetBytes(DateTimeOffset.UtcNow.ToString("O"));

        var dlqProps = new BasicProperties
        {
            Persistent = true,
            DeliveryMode = DeliveryModes.Persistent,
            ContentType = ea.BasicProperties.ContentType ?? "application/json",
            MessageId = ea.BasicProperties.MessageId,
            Type = ea.BasicProperties.Type,
            CorrelationId = correlationId,
            Headers = headers
        };

        await channel.BasicPublishAsync(
            exchange: RabbitMqTopology.DeadLetterExchange,
            routingKey: RabbitMqTopology.AssignmentDlqRoutingKey,
            mandatory: false,
            basicProperties: dlqProps,
            body: ea.Body.ToArray(),
            cancellationToken: stoppingToken);

        logger.LogError(
            "Message exhausted retries and was moved to DLQ {Dlq}. Error={Error}",
            RabbitMqTopology.AssignmentDlq, errorMessage);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await DisposeRabbitAsync();
    }

    private async Task DisposeRabbitAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
            _channel = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }
}
