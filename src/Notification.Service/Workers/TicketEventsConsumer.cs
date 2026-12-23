using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Notification.Service.Hubs;
using Notification.Service.Services;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts.Constants;
using Shared.Contracts.Dtos;
using Shared.Contracts.Events;
using Shared.Contracts.Messaging;

namespace Notification.Service.Workers;

public sealed class TicketEventsConsumer(
    IHubContext<SupportHub> hubContext,
    NotificationStore store,
    IOptions<RabbitMqOptions> options,
    ILogger<TicketEventsConsumer> logger) : BackgroundService
{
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
                logger.LogWarning(ex, "Notification.Service lost connection to RabbitMQ ({Host}:{Port}). Reconnecting in 5s...",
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

        _connection = await factory.CreateConnectionAsync("Notification.Service", stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await _channel.DeclareSupportTopologyAsync(_options.RetryDelayMs, stoppingToken);
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += async (_, ea) => await HandleMessageAsync(ea, stoppingToken);

        await _channel.BasicConsumeAsync(
            queue: RabbitMqTopology.NotificationQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("Notification.Service subscribed to queue {Queue} at {Host}:{Port}",
            RabbitMqTopology.NotificationQueue, _options.Host, _options.Port);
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

        var eventType = ea.BasicProperties.GetHeaderString(CorrelationConstants.EventTypeHeaderName)
            ?? ea.BasicProperties.Type
            ?? string.Empty;

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId,
            ["EventType"] = eventType,
            ["DeliveryTag"] = ea.DeliveryTag
        });

        try
        {
            var notification = MapEventToNotification(eventType, ea.Body.Span);
            if (notification is null)
            {
                logger.LogWarning("Skipping unknown event type '{EventType}' on notification queue.", eventType);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                return;
            }

            if (!store.TryMarkProcessed(notification.EventId))
            {
                logger.LogInformation("Duplicate notification event {EventId} skipped.", notification.EventId);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                return;
            }

            store.Add(notification);

            var groups = new[]
            {
                SupportHub.GetUserGroup(notification.RequesterId),
                SupportHub.GetTicketGroup(notification.TicketId),
                SupportHub.AllTicketsGroup
            };

            // Send once to AllTicketsGroup and targeted groups via SignalR
            await hubContext.Clients
                .Groups(groups)
                .SendAsync("TicketEvent", notification, stoppingToken);

            await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);

            logger.LogInformation(
                "Broadcasted {EventType} for ticket {TicketId} (user={RequesterId}, status={Status}) via SignalR.",
                notification.EventType, notification.TicketId, notification.RequesterId, notification.Status);
        }
        catch (Exception ex)
        {
            await HandleFailureWithRetryOrDlqAsync(channel, ea, correlationId, ex, stoppingToken);
        }
    }

    private static NotificationMessage? MapEventToNotification(string eventType, ReadOnlySpan<byte> body)
    {
        switch (eventType)
        {
            case "TicketCreated":
            {
                var evt = JsonSerializer.Deserialize<TicketCreatedEvent>(body, JsonOptions);
                if (evt is null) return null;
                return new NotificationMessage(
                    evt.EventId,
                    evt.EventType,
                    evt.TicketId,
                    evt.RequesterId,
                    evt.Title,
                    evt.Priority,
                    evt.Status,
                    null,
                    null,
                    null,
                    $"Ticket '{evt.Title}' was created by {evt.RequesterName}.",
                    evt.CorrelationId,
                    evt.OccurredAt);
            }
            case "TicketAssigned":
            {
                var evt = JsonSerializer.Deserialize<TicketAssignedEvent>(body, JsonOptions);
                if (evt is null) return null;
                return new NotificationMessage(
                    evt.EventId,
                    evt.EventType,
                    evt.TicketId,
                    evt.RequesterId,
                    evt.Title,
                    evt.Priority,
                    evt.Status,
                    evt.PreviousStatus,
                    evt.AssignedGroup,
                    evt.Assignee,
                    $"Ticket '{evt.Title}' assigned to {evt.AssignedGroup} ({evt.Assignee}).",
                    evt.CorrelationId,
                    evt.OccurredAt);
            }
            case "TicketStatusChanged":
            {
                var evt = JsonSerializer.Deserialize<TicketStatusChangedEvent>(body, JsonOptions);
                if (evt is null) return null;
                return new NotificationMessage(
                    evt.EventId,
                    evt.EventType,
                    evt.TicketId,
                    evt.RequesterId,
                    evt.Title,
                    evt.Priority,
                    evt.Status,
                    evt.PreviousStatus,
                    evt.AssignedGroup,
                    evt.Assignee,
                    $"Ticket '{evt.Title}' changed from {evt.PreviousStatus} to {evt.Status} by {evt.Actor}.",
                    evt.CorrelationId,
                    evt.OccurredAt);
            }
            default:
                return null;
        }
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
                routingKey: RabbitMqTopology.NotificationRetryRoutingKey,
                mandatory: false,
                basicProperties: retryProps,
                body: ea.Body.ToArray(),
                cancellationToken: stoppingToken);

            logger.LogWarning(ex,
                "Notification processing failed (attempt {Retry}/{MaxRetries}). Routed to retry queue {RetryQueue}.",
                nextRetry, _options.MaxRetries, RabbitMqTopology.NotificationRetryQueue);
        }
        else
        {
            var headers = ea.BasicProperties.CloneHeaders();
            headers[CorrelationConstants.MessageHeaderName] = Encoding.UTF8.GetBytes(correlationId);
            headers[CorrelationConstants.ErrorHeaderName] = Encoding.UTF8.GetBytes(ex.Message);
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
                routingKey: RabbitMqTopology.NotificationDlqRoutingKey,
                mandatory: false,
                basicProperties: dlqProps,
                body: ea.Body.ToArray(),
                cancellationToken: stoppingToken);

            logger.LogError(ex, "Notification exhausted retries and was moved to DLQ {Dlq}.",
                RabbitMqTopology.NotificationDlq);
        }

        await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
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
