namespace Shared.Contracts.Constants;

public static class CorrelationConstants
{
    public const string HeaderName = "X-Correlation-Id";
    public const string MessageHeaderName = "x-correlation-id";
    public const string RetryCountHeaderName = "x-retry-count";
    public const string EventIdHeaderName = "x-event-id";
    public const string EventTypeHeaderName = "x-event-type";
    public const string ErrorHeaderName = "x-last-error";
    public const string FailedAtHeaderName = "x-failed-at";
}
