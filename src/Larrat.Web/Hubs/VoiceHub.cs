using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Larrat.Core.Services;
using Larrat.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Larrat.Web.Hubs;

[Authorize]
public class VoiceHub : Hub
{
    private readonly IGroupService _groupService;
    private readonly IVoiceRoomTracker _voiceTracker;
    private readonly IChatEventBus _eventBus;

    public VoiceHub(
        IGroupService groupService,
        IVoiceRoomTracker voiceTracker,
        IChatEventBus eventBus)
    {
        _groupService = groupService;
        _voiceTracker = voiceTracker;
        _eventBus = eventBus;
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (!string.IsNullOrEmpty(userId))
        {
            var roomId = _voiceTracker.LeaveCurrentRoom(userId);
            if (!string.IsNullOrEmpty(roomId))
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"voice-{roomId}");
                await Clients.Group($"voice-{roomId}").SendAsync("ParticipantLeft", roomId, userId);

                if (Guid.TryParse(roomId, out var roomGuid))
                {
                    await _groupService.LeaveVoiceRoomAsync(roomGuid, userId);
                    await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
                }
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinVoiceRoom(string voiceRoomId)
    {
        var userId = GetUserId();
        var displayName = Context.User?.FindFirstValue("displayName")
            ?? Context.User?.Identity?.Name
            ?? "Usuário";

        if (!Guid.TryParse(voiceRoomId, out var roomGuid))
            throw new HubException("Sala de voz inválida.");

        if (!await _groupService.IsUserInVoiceRoomAsync(userId, roomGuid))
            throw new HubException("Acesso negado à sala de voz.");

        var joinedDb = await _groupService.JoinVoiceRoomAsync(roomGuid, userId);
        if (!joinedDb)
            throw new HubException("A sala de voz está cheia ou indisponível.");

        var previousRoom = _voiceTracker.LeaveCurrentRoom(userId);
        if (!string.IsNullOrEmpty(previousRoom) && previousRoom != voiceRoomId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"voice-{previousRoom}");
            await Clients.Group($"voice-{previousRoom}").SendAsync("ParticipantLeft", previousRoom, userId);
            if (Guid.TryParse(previousRoom, out var prevGuid))
                await _eventBus.PublishVoiceRoomChangedAsync(prevGuid);
        }

        var existingParticipants = _voiceTracker.JoinRoom(voiceRoomId, userId, displayName, Context.ConnectionId);
        await Groups.AddToGroupAsync(Context.ConnectionId, $"voice-{voiceRoomId}");

        await Clients.Caller.SendAsync("RoomParticipants", voiceRoomId, existingParticipants);
        await Clients.OthersInGroup($"voice-{voiceRoomId}").SendAsync("ParticipantJoined", voiceRoomId, userId);
        await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
    }

    public async Task LeaveVoiceRoom(string voiceRoomId)
    {
        var userId = GetUserId();
        _voiceTracker.LeaveRoom(voiceRoomId, userId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"voice-{voiceRoomId}");
        await Clients.Group($"voice-{voiceRoomId}").SendAsync("ParticipantLeft", voiceRoomId, userId);

        if (Guid.TryParse(voiceRoomId, out var roomGuid))
        {
            await _groupService.LeaveVoiceRoomAsync(roomGuid, userId);
            await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
        }
    }

    public async Task SendOffer(string targetUserId, string voiceRoomId, string sdpOffer)
    {
        var senderId = GetUserId();
        var targetConnId = _voiceTracker.GetConnectionId(targetUserId);
        if (targetConnId != null)
            await Clients.Client(targetConnId).SendAsync("ReceiveOffer", senderId, voiceRoomId, sdpOffer);
    }

    public async Task SendAnswer(string targetUserId, string voiceRoomId, string sdpAnswer)
    {
        var senderId = GetUserId();
        var targetConnId = _voiceTracker.GetConnectionId(targetUserId);
        if (targetConnId != null)
            await Clients.Client(targetConnId).SendAsync("ReceiveAnswer", senderId, voiceRoomId, sdpAnswer);
    }

    public async Task SendIceCandidate(string targetUserId, string voiceRoomId, string candidateJson)
    {
        var senderId = GetUserId();
        var targetConnId = _voiceTracker.GetConnectionId(targetUserId);
        if (targetConnId != null)
            await Clients.Client(targetConnId).SendAsync("ReceiveIceCandidate", senderId, voiceRoomId, candidateJson);
    }

    public async Task ToggleMute(string voiceRoomId, bool isMuted)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(voiceRoomId, out var roomGuid)) return;
        if (!await _groupService.IsUserInVoiceRoomAsync(userId, roomGuid)) return;

        _voiceTracker.SetMute(voiceRoomId, userId, isMuted);
        await Clients.OthersInGroup($"voice-{voiceRoomId}").SendAsync("ParticipantMuteChanged", userId, isMuted);
        await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
    }

    public async Task ToggleVideo(string voiceRoomId, bool isVideoEnabled)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(voiceRoomId, out var roomGuid)) return;
        if (!await _groupService.IsUserInVoiceRoomAsync(userId, roomGuid)) return;

        _voiceTracker.SetVideo(voiceRoomId, userId, isVideoEnabled);
        await Clients.OthersInGroup($"voice-{voiceRoomId}").SendAsync("ParticipantVideoChanged", userId, isVideoEnabled);
        await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
    }

    public async Task ToggleScreenShare(string voiceRoomId, bool isSharing, string? screenStreamId = null)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(voiceRoomId, out var roomGuid)) return;
        if (!await _groupService.IsUserInVoiceRoomAsync(userId, roomGuid)) return;

        _voiceTracker.SetScreenSharing(voiceRoomId, userId, isSharing);
        await Clients.OthersInGroup($"voice-{voiceRoomId}").SendAsync("ParticipantScreenShareChanged", userId, isSharing, screenStreamId);
        await _eventBus.PublishVoiceRoomChangedAsync(roomGuid);
    }

    public async Task CreateSubRoom(string parentVoiceRoomId, string subRoomName)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(parentVoiceRoomId, out var roomGuid))
            throw new HubException("Sala de voz inválida.");

        if (!await _groupService.IsUserInVoiceRoomAsync(userId, roomGuid))
            throw new HubException("Acesso negado à sala de voz.");

        var subRoom = await _groupService.CreateSubRoomAsync(roomGuid, subRoomName, userId);
        await Clients.Group($"voice-{parentVoiceRoomId}").SendAsync("SubRoomCreated", new
        {
            id = subRoom.Id,
            name = subRoom.Name,
            parentVoiceRoomId,
            createdByUserId = userId
        });
    }

    private string GetUserId()
        => Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub)
           ?? throw new HubException("Usuário não autenticado.");
}
