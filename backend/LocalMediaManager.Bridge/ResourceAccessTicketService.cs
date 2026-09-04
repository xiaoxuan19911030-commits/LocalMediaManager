using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LocalMediaManager.Bridge;

public sealed record ResourceAccessTicket(string Token, long ResourceId, DateTimeOffset ExpiresAt, string Purpose, string ResourceType);

public sealed class ResourceAccessTicketService
{
    private readonly ConcurrentDictionary<string, ResourceAccessTicket> tickets = new(StringComparer.Ordinal);

    public ResourceAccessTicket Issue(long resourceId, string purpose = "stream", TimeSpan? lifetime = null, string resourceType = "video")
    {
        if (resourceId <= 0) throw new ArgumentOutOfRangeException(nameof(resourceId));
        if (purpose is not ("stream" or "image")) throw new ArgumentException("不支持的资源访问用途。", nameof(purpose));
        if (resourceType is not ("video" or "movie" or "asset" or "actor")) throw new ArgumentException("不支持的资源类型。", nameof(resourceType));
        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var ticket = new ResourceAccessTicket(token, resourceId, DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(2)), purpose, resourceType);
        tickets[token] = ticket;
        return ticket;
    }

    public bool Validate(string token, long resourceId, string purpose, string resourceType = "video")
    {
        if (string.IsNullOrWhiteSpace(token) || !tickets.TryGetValue(token, out var ticket)) return false;
        if (ticket.ExpiresAt <= DateTimeOffset.UtcNow) {
            tickets.TryRemove(token, out _);
            return false;
        }
        return ticket.ResourceId == resourceId && ticket.Purpose == purpose && ticket.ResourceType == resourceType;
    }
}
