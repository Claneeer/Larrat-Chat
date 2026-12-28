using System.Collections.Concurrent;
using Larrat.Core.DTOs;

namespace Larrat.Web.Services;

public sealed class VoiceParticipantState
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ConnectionId { get; set; } = string.Empty;
    public bool IsMuted { get; set; }
    public bool IsVideoEnabled { get; set; }
    public bool IsScreenSharing { get; set; }
}

public interface IVoiceRoomTracker
{
    IReadOnlyList<string> JoinRoom(string roomId, string userId, string displayName, string connectionId);
    bool LeaveRoom(string roomId, string userId);
    string? LeaveCurrentRoom(string userId);
    string? GetConnectionId(string userId);
    IReadOnlyList<VoiceParticipantState> GetRoomParticipants(string roomId);
    void SetMute(string roomId, string userId, bool isMuted);
    void SetVideo(string roomId, string userId, bool isVideoEnabled);
    void SetScreenSharing(string roomId, string userId, bool isSharing);

    // Chat temporário da call (em memória, limpo automaticamente quando todos saem)
    void AddTemporaryMessage(string roomId, MessageDto message);
    IReadOnlyList<MessageDto> GetTemporaryMessages(string roomId);
    void DeleteTemporaryMessage(string roomId, Guid messageId);
    void ClearTemporaryMessages(string roomId);
}

public sealed class VoiceRoomTracker : IVoiceRoomTracker
{
    private const int MaxTempMessagesPerRoom = 150;

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, VoiceParticipantState>> _rooms = new();
    private readonly ConcurrentDictionary<string, string> _userRooms = new();
    private readonly ConcurrentDictionary<string, string> _userConnections = new();
    private readonly ConcurrentDictionary<string, List<MessageDto>> _temporaryMessages = new();
    private readonly object _tempLock = new();

    public IReadOnlyList<string> JoinRoom(string roomId, string userId, string displayName, string connectionId)
    {
        LeaveCurrentRoom(userId);

        var room = _rooms.GetOrAdd(roomId, _ => new ConcurrentDictionary<string, VoiceParticipantState>());
        var existing = room.Keys.Where(id => id != userId).ToArray();

        room[userId] = new VoiceParticipantState
        {
            UserId = userId,
            DisplayName = displayName,
            ConnectionId = connectionId
        };

        _userRooms[userId] = roomId;
        _userConnections[userId] = connectionId;

        return existing;
    }

    public bool LeaveRoom(string roomId, string userId)
    {
        var removed = false;
        if (_rooms.TryGetValue(roomId, out var room))
        {
            removed = room.TryRemove(userId, out _);
            if (room.IsEmpty)
            {
                _rooms.TryRemove(roomId, out _);
                ClearTemporaryMessages(roomId);
            }
        }

        if (_userRooms.TryGetValue(userId, out var currentRoom) && currentRoom == roomId)
        {
            _userRooms.TryRemove(userId, out _);
            _userConnections.TryRemove(userId, out _);
        }

        return removed;
    }

    public string? LeaveCurrentRoom(string userId)
    {
        if (_userRooms.TryGetValue(userId, out var roomId))
        {
            LeaveRoom(roomId, userId);
            return roomId;
        }

        return null;
    }

    public string? GetConnectionId(string userId)
        => _userConnections.TryGetValue(userId, out var connId) ? connId : null;

    public IReadOnlyList<VoiceParticipantState> GetRoomParticipants(string roomId)
        => _rooms.TryGetValue(roomId, out var room) ? room.Values.ToArray() : Array.Empty<VoiceParticipantState>();

    public void SetMute(string roomId, string userId, bool isMuted)
    {
        if (_rooms.TryGetValue(roomId, out var room) && room.TryGetValue(userId, out var state))
            state.IsMuted = isMuted;
    }

    public void SetVideo(string roomId, string userId, bool isVideoEnabled)
    {
        if (_rooms.TryGetValue(roomId, out var room) && room.TryGetValue(userId, out var state))
            state.IsVideoEnabled = isVideoEnabled;
    }

    public void SetScreenSharing(string roomId, string userId, bool isSharing)
    {
        if (_rooms.TryGetValue(roomId, out var room) && room.TryGetValue(userId, out var state))
            state.IsScreenSharing = isSharing;
    }

    public void AddTemporaryMessage(string roomId, MessageDto message)
    {
        lock (_tempLock)
        {
            var list = _temporaryMessages.GetOrAdd(roomId, _ => new List<MessageDto>());
            list.Add(message);
            if (list.Count > MaxTempMessagesPerRoom)
            {
                list.RemoveRange(0, list.Count - MaxTempMessagesPerRoom);
            }
        }
    }

    public IReadOnlyList<MessageDto> GetTemporaryMessages(string roomId)
    {
        lock (_tempLock)
        {
            return _temporaryMessages.TryGetValue(roomId, out var list)
                ? list.ToArray()
                : Array.Empty<MessageDto>();
        }
    }

    public void DeleteTemporaryMessage(string roomId, Guid messageId)
    {
        lock (_tempLock)
        {
            if (_temporaryMessages.TryGetValue(roomId, out var list))
            {
                list.RemoveAll(m => m.Id == messageId);
            }
        }
    }

    public void ClearTemporaryMessages(string roomId)
    {
        lock (_tempLock)
        {
            _temporaryMessages.TryRemove(roomId, out _);
        }
    }
}
