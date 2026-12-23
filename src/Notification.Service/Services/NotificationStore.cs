using System.Collections.Concurrent;
using Shared.Contracts.Dtos;

namespace Notification.Service.Services;

public sealed class NotificationStore
{
    private const int MaxRecentItems = 100;
    private const int MaxProcessedIds = 5000;

    private readonly ConcurrentQueue<NotificationMessage> _recent = new();
    private readonly ConcurrentDictionary<Guid, byte> _processedIds = new();
    private readonly ConcurrentQueue<Guid> _processedOrder = new();

    public bool TryMarkProcessed(Guid eventId)
    {
        if (!_processedIds.TryAdd(eventId, 1))
        {
            return false;
        }

        _processedOrder.Enqueue(eventId);
        while (_processedOrder.Count > MaxProcessedIds && _processedOrder.TryDequeue(out var oldest))
        {
            _processedIds.TryRemove(oldest, out _);
        }

        return true;
    }

    public void Add(NotificationMessage message)
    {
        _recent.Enqueue(message);
        while (_recent.Count > MaxRecentItems && _recent.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<NotificationMessage> GetRecent(string? userId = null, int limit = 50)
    {
        var items = _recent.ToArray().Reverse();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var normalized = userId.Trim();
            items = items.Where(x => string.Equals(x.RequesterId, normalized, StringComparison.OrdinalIgnoreCase));
        }

        return items.Take(Math.Clamp(limit, 1, MaxRecentItems)).ToList();
    }
}
