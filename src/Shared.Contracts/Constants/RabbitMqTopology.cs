namespace Shared.Contracts.Constants;

public static class RabbitMqTopology
{
    // Main domain events topic exchange
    public const string EventsExchange = "support.events";

    // Retry and dead-letter exchanges
    public const string RetryExchange = "support.retry";
    public const string DeadLetterExchange = "support.dlx";

    // Routing keys
    public const string TicketCreatedRoutingKey = "ticket.created";
    public const string TicketAssignedRoutingKey = "ticket.assigned";
    public const string TicketStatusChangedRoutingKey = "ticket.status.changed";

    // Retry & DLQ routing keys
    public const string AssignmentRetryRoutingKey = "ticket.assignment.retry";
    public const string AssignmentDlqRoutingKey = "ticket.assignment.dlq";
    public const string NotificationRetryRoutingKey = "ticket.notification.retry";
    public const string NotificationDlqRoutingKey = "ticket.notification.dlq";

    // Queues for Assignment.Worker
    public const string AssignmentQueue = "ticket.assignment.queue";
    public const string AssignmentRetryQueue = "ticket.assignment.retry.queue";
    public const string AssignmentDlq = "ticket.assignment.dlq";

    // Queues for Notification.Service
    public const string NotificationQueue = "ticket.notification.queue";
    public const string NotificationRetryQueue = "ticket.notification.retry.queue";
    public const string NotificationDlq = "ticket.notification.dlq";

    // Direct routing key used by retry queue TTL dead-letter back ONLY to the failed consumer queue
    public const string AssignmentRequeueRoutingKey = "ticket.assignment.requeue";
    public const string NotificationRequeueRoutingKey = "ticket.notification.requeue";
}
