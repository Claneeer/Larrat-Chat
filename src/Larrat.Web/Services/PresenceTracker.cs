using System.Collections.Concurrent;

namespace Larrat.Web.Services;

public interface IPresenceTracker
{
    bool Connect(string userId, string connectionId);
    bool Disconnect(string userId, string connectionId);
    bool IsOnline(string userId);
    IReadOnlyCollection<string> GetConnections(string userId);
    IReadOnlyCollection<string> GetOnlineUsers();
}

/// <summary>
/// Rastreia conexões ativas por usuário de forma thread-safe sem locks globais.
/// Compartilhado entre ChatHub e Circuits Blazor Server.
/// </summary>
public sealed class PresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _connections = new();

    public bool Connect(string userId, string connectionId)
    {
        var userSet = _connections.GetOrAdd(userId, _ => new ConcurrentDictionary<string, byte>());
        var wasOffline = userSet.IsEmpty;
        userSet[connectionId] = 0;
        return wasOffline;
    }

    public bool Disconnect(string userId, string connectionId)
    {
        if (!_connections.TryGetValue(userId, out var userSet))
            return false;

        userSet.TryRemove(connectionId, out _);
        if (userSet.IsEmpty)
        {
            _connections.TryRemove(userId, out _);
            return true;
        }

        return false;
    }

    public bool IsOnline(string userId)
        => _connections.TryGetValue(userId, out var set) && !set.IsEmpty;

    public IReadOnlyCollection<string> GetConnections(string userId)
        => _connections.TryGetValue(userId, out var set) ? set.Keys.ToArray() : Array.Empty<string>();

    public IReadOnlyCollection<string> GetOnlineUsers()
        => _connections.Where(kv => !kv.Value.IsEmpty).Select(kv => kv.Key).ToArray();
}
