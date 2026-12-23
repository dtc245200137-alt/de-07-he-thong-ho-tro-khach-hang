using System.Text;
using RabbitMQ.Client;
using Shared.Contracts.Constants;

namespace Shared.Contracts.Messaging;

public static class RabbitMqTopologyExtensions
{
    public static async Task DeclareSupportTopologyAsync(
        this IChannel channel,
        int retryDelayMs = 5000,
        CancellationToken cancellationToken = default)
    {
        // Exchanges
        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqTopology.EventsExchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqTopology.RetryExchange,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            exchange: RabbitMqTopology.DeadLetterExchange,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        // Assignment Worker queues: main -> retry (TTL -> requeue to main only) -> DLQ
        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.AssignmentQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.AssignmentQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.TicketCreatedRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.AssignmentQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.AssignmentRequeueRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.AssignmentRetryQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-message-ttl"] = retryDelayMs,
                ["x-dead-letter-exchange"] = RabbitMqTopology.EventsExchange,
                ["x-dead-letter-routing-key"] = RabbitMqTopology.AssignmentRequeueRoutingKey
            },
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.AssignmentRetryQueue,
            exchange: RabbitMqTopology.RetryExchange,
            routingKey: RabbitMqTopology.AssignmentRetryRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.AssignmentDlq,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.AssignmentDlq,
            exchange: RabbitMqTopology.DeadLetterExchange,
            routingKey: RabbitMqTopology.AssignmentDlqRoutingKey,
            cancellationToken: cancellationToken);

        // Notification Service queues: main -> retry (TTL -> requeue to main only) -> DLQ
        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.NotificationQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.TicketCreatedRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.TicketAssignedRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.TicketStatusChangedRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationQueue,
            exchange: RabbitMqTopology.EventsExchange,
            routingKey: RabbitMqTopology.NotificationRequeueRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.NotificationRetryQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-message-ttl"] = retryDelayMs,
                ["x-dead-letter-exchange"] = RabbitMqTopology.EventsExchange,
                ["x-dead-letter-routing-key"] = RabbitMqTopology.NotificationRequeueRoutingKey
            },
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationRetryQueue,
            exchange: RabbitMqTopology.RetryExchange,
            routingKey: RabbitMqTopology.NotificationRetryRoutingKey,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: RabbitMqTopology.NotificationDlq,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: RabbitMqTopology.NotificationDlq,
            exchange: RabbitMqTopology.DeadLetterExchange,
            routingKey: RabbitMqTopology.NotificationDlqRoutingKey,
            cancellationToken: cancellationToken);
    }

    public static string? GetHeaderString(this IReadOnlyBasicProperties? properties, string key)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            ReadOnlyMemory<byte> memory => Encoding.UTF8.GetString(memory.Span),
            string str => str,
            _ => value.ToString()
        };
    }

    public static int GetRetryCount(this IReadOnlyBasicProperties? properties)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue(CorrelationConstants.RetryCountHeaderName, out var value) || value is null)
        {
            return 0;
        }

        return value switch
        {
            int i => i,
            long l => (int)l,
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => 0
        };
    }

    public static Dictionary<string, object?> CloneHeaders(this IReadOnlyBasicProperties? properties)
    {
        var headers = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (properties?.Headers is null)
        {
            return headers;
        }

        foreach (var kv in properties.Headers)
        {
            headers[kv.Key] = kv.Value;
        }

        return headers;
    }
}
