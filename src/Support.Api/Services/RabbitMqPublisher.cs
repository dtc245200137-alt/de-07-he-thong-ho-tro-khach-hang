using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Shared.Contracts.Constants;
using Shared.Contracts.Events;
using Shared.Contracts.Messaging;

namespace Support.Api.Services;

public interface IRabbitMqPublisher : IAsyncDisposable
{
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default);
    Task PublishAsync<TEvent>(string routingKey, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : class, ITicketEvent;
}

public sealed class RabbitMqPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqPublisher> logger) : IRabbitMqPublisher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureConnectedAsync(cancellationToken);
            return _connection is { IsOpen: true } && _channel is { IsOpen: true };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RabbitMQ health check failed");
            return false;
        }
    }

    public async Task PublishAsync<TEvent>(
        string routingKey,
        TEvent @event,
        CancellationToken cancellationToken = default)
        where TEvent : class, ITicketEvent
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            await EnsureConnectedCoreAsync(cancellationToken);

            var payload = JsonSerializer.SerializeToUtf8Bytes(@event, JsonOptions);
            var properties = new BasicProperties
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

            await _channel!.BasicPublishAsync(
                exchange: RabbitMqTopology.EventsExchange,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: payload,
                cancellationToken: cancellationToken);

            logger.LogInformation(
                "Published event {EventType} ({EventId}) for ticket {TicketId} with routing key {RoutingKey} and CorrelationId {CorrelationId}",
                @event.EventType,
                @event.EventId,
                @event.TicketId,
                routingKey,
                @event.CorrelationId);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            await EnsureConnectedCoreAsync(cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task EnsureConnectedCoreAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return;
        }

        await CloseCoreAsync();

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

        _connection = await factory.CreateConnectionAsync("Support.Api-Publisher", cancellationToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await _channel.DeclareSupportTopologyAsync(_options.RetryDelayMs, cancellationToken);

        logger.LogInformation("Connected to RabbitMQ at {Host}:{Port} and declared topology", _options.Host, _options.Port);
    }

    private async Task CloseCoreAsync()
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

    public async ValueTask DisposeAsync()
    {
        await CloseCoreAsync();
        _lock.Dispose();
    }
}
