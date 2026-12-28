using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Larrat.Core.Entities;
using Larrat.Core.Services;
using Larrat.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Larrat.Web.Hubs;

[Authorize]
public class ChatHub : Hub
{
    private readonly IMessageService _messageService;
    private readonly IGroupService _groupService;
    private readonly IPresenceTracker _presenceTracker;
    private readonly IChatEventBus _eventBus;

    public ChatHub(
        IMessageService messageService,
        IGroupService groupService,
        IPresenceTracker presenceTracker,
        IChatEventBus eventBus)
    {
        _messageService = messageService;
        _groupService = groupService;
        _presenceTracker = presenceTracker;
        _eventBus = eventBus;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        var cameOnline = _presenceTracker.Connect(userId, Context.ConnectionId);
        if (cameOnline)
        {
            await Clients.Others.SendAsync("UserStatusChanged", userId, "Online");
            await _eventBus.PublishUserStatusChangedAsync(userId, true);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        var wentOffline = _presenceTracker.Disconnect(userId, Context.ConnectionId);
        if (wentOffline)
        {
            await Clients.Others.SendAsync("UserStatusChanged", userId, "Offline");
            await _eventBus.PublishUserStatusChangedAsync(userId, false);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinChannel(string channelId)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(channelId, out var channelGuid))
            throw new HubException("Canal inválido.");

        if (!await _groupService.IsUserInChannelAsync(userId, channelGuid))
            throw new HubException("Acesso negado ao canal.");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"channel-{channelId}");
    }

    public async Task LeaveChannel(string channelId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"channel-{channelId}");
    }

    public async Task SendChannelMessage(
        string channelId,
        string encryptedContent,
        string iv,
        string authTag,
        string messageType = "Text",
        string? attachmentId = null,
        string? replyToId = null)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(channelId, out var channelGuid))
            throw new HubException("Canal inválido.");

        if (!await _groupService.IsUserInChannelAsync(userId, channelGuid))
            throw new HubException("Acesso negado ao canal.");

        var type = Enum.TryParse<MessageType>(messageType, out var mt) ? mt : MessageType.Text;
        Guid? attGuid = Guid.TryParse(attachmentId, out var parsedAtt) ? parsedAtt : null;
        Guid? replyGuid = Guid.TryParse(replyToId, out var parsedReply) ? parsedReply : null;

        var dto = await _messageService.SendChannelMessageDtoAsync(
            userId, channelGuid, encryptedContent, iv, authTag, type, attGuid, replyGuid);

        await Clients.Group($"channel-{channelId}").SendAsync("ReceiveChannelMessage", dto);
        await _eventBus.PublishChannelMessageAsync(channelGuid, dto);
    }

    public async Task SendDirectMessage(
        string conversationId,
        string targetUserId,
        string encryptedContent,
        string iv,
        string authTag,
        string messageType = "Text",
        string? attachmentId = null,
        string? replyToId = null)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(conversationId, out var convGuid))
            throw new HubException("Conversa inválida.");

        if (!await _messageService.IsUserInConversationAsync(userId, convGuid))
            throw new HubException("Acesso negado à conversa.");

        var type = Enum.TryParse<MessageType>(messageType, out var mt) ? mt : MessageType.Text;
        Guid? attGuid = Guid.TryParse(attachmentId, out var parsedAtt) ? parsedAtt : null;
        Guid? replyGuid = Guid.TryParse(replyToId, out var parsedReply) ? parsedReply : null;

        var dto = await _messageService.SendDirectMessageDtoAsync(
            userId, convGuid, encryptedContent, iv, authTag, type, attGuid, replyGuid);

        await DeliverToUserAsync(targetUserId, "ReceiveDirectMessage", dto);
        await Clients.Caller.SendAsync("ReceiveDirectMessage", dto);
        await _eventBus.PublishDirectMessageAsync(convGuid, dto);
    }

    public async Task SendTyping(string channelId, bool isTyping)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(channelId, out var channelGuid))
            return;

        if (!await _groupService.IsUserInChannelAsync(userId, channelGuid))
            return;

        var displayName = Context.User?.FindFirstValue("displayName") ?? "Usuário";
        await Clients.OthersInGroup($"channel-{channelId}").SendAsync("UserTyping", channelId, userId, displayName, isTyping);
        await _eventBus.PublishUserTypingAsync(channelGuid, userId, displayName, isTyping);
    }

    public async Task AddReaction(string messageId, string emoji, string channelId)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(messageId, out var msgGuid) || !Guid.TryParse(channelId, out var channelGuid))
            throw new HubException("Parâmetros inválidos.");

        if (!await _groupService.IsUserInChannelAsync(userId, channelGuid))
            throw new HubException("Acesso negado ao canal.");

        var displayName = Context.User?.FindFirstValue("displayName") ?? "Usuário";
        await _messageService.AddReactionAsync(msgGuid, userId, emoji);
        await Clients.Group($"channel-{channelId}").SendAsync("ReactionAdded", messageId, userId, displayName, emoji);
        await _eventBus.PublishReactionChangedAsync(channelGuid, msgGuid, userId, displayName, emoji, true);
    }

    public async Task RemoveReaction(string messageId, string emoji, string channelId)
    {
        var userId = GetUserId();
        if (!Guid.TryParse(messageId, out var msgGuid) || !Guid.TryParse(channelId, out var channelGuid))
            throw new HubException("Parâmetros inválidos.");

        if (!await _groupService.IsUserInChannelAsync(userId, channelGuid))
            throw new HubException("Acesso negado ao canal.");

        var displayName = Context.User?.FindFirstValue("displayName") ?? "Usuário";
        await _messageService.RemoveReactionAsync(msgGuid, userId, emoji);
        await Clients.Group($"channel-{channelId}").SendAsync("ReactionRemoved", messageId, userId, displayName, emoji);
        await _eventBus.PublishReactionChangedAsync(channelGuid, msgGuid, userId, displayName, emoji, false);
    }

    private string GetUserId()
        => Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub)
           ?? throw new HubException("Usuário não autenticado.");

    private async Task DeliverToUserAsync(string targetUserId, string method, object payload)
    {
        foreach (var connId in _presenceTracker.GetConnections(targetUserId))
        {
            await Clients.Client(connId).SendAsync(method, payload);
        }
    }
}
