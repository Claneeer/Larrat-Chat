using Larrat.Core.DTOs;

namespace Larrat.Web.Services;

public interface IChatEventBus
{
    event Func<Guid, MessageDto, Task>? OnChannelMessage;
    event Func<Guid, MessageDto, Task>? OnDirectMessage;
    event Func<Guid, Guid, Task>? OnMessageDeleted;
    event Func<Guid, Guid, string, string, string, Task>? OnMessageEdited;
    event Func<Guid, Guid, string, string, string, bool, Task>? OnReactionChanged;
    event Func<Guid, string, string, bool, Task>? OnUserTyping;
    event Func<string, bool, Task>? OnUserStatusChanged;
    event Func<Guid, Task>? OnVoiceRoomChanged;
    event Func<Guid, MessageDto, Task>? OnVoiceMessage;
    event Func<Guid, bool, Task>? OnVoiceChatModeChanged;
    event Func<Guid, Guid, Task>? OnVoiceMessageDeleted;

    Task PublishChannelMessageAsync(Guid channelId, MessageDto message);
    Task PublishDirectMessageAsync(Guid conversationId, MessageDto message);
    Task PublishMessageDeletedAsync(Guid scopeId, Guid messageId);
    Task PublishMessageEditedAsync(Guid scopeId, Guid messageId, string encryptedContent, string iv, string authTag);
    Task PublishReactionChangedAsync(Guid scopeId, Guid messageId, string userId, string displayName, string emoji, bool added);
    Task PublishUserTypingAsync(Guid channelId, string userId, string displayName, bool isTyping);
    Task PublishUserStatusChangedAsync(string userId, bool isOnline);
    Task PublishVoiceRoomChangedAsync(Guid voiceRoomId);
    Task PublishVoiceMessageAsync(Guid voiceRoomId, MessageDto message);
    Task PublishVoiceChatModeChangedAsync(Guid voiceRoomId, bool isPermanent);
    Task PublishVoiceMessageDeletedAsync(Guid voiceRoomId, Guid messageId);
}

public sealed class ChatEventBus : IChatEventBus
{
    public event Func<Guid, MessageDto, Task>? OnChannelMessage;
    public event Func<Guid, MessageDto, Task>? OnDirectMessage;
    public event Func<Guid, Guid, Task>? OnMessageDeleted;
    public event Func<Guid, Guid, string, string, string, Task>? OnMessageEdited;
    public event Func<Guid, Guid, string, string, string, bool, Task>? OnReactionChanged;
    public event Func<Guid, string, string, bool, Task>? OnUserTyping;
    public event Func<string, bool, Task>? OnUserStatusChanged;
    public event Func<Guid, Task>? OnVoiceRoomChanged;
    public event Func<Guid, MessageDto, Task>? OnVoiceMessage;
    public event Func<Guid, bool, Task>? OnVoiceChatModeChanged;
    public event Func<Guid, Guid, Task>? OnVoiceMessageDeleted;

    public Task PublishChannelMessageAsync(Guid channelId, MessageDto message)
        => InvokeSafelyAsync(OnChannelMessage, h => h(channelId, message));

    public Task PublishDirectMessageAsync(Guid conversationId, MessageDto message)
        => InvokeSafelyAsync(OnDirectMessage, h => h(conversationId, message));

    public Task PublishMessageDeletedAsync(Guid scopeId, Guid messageId)
        => InvokeSafelyAsync(OnMessageDeleted, h => h(scopeId, messageId));

    public Task PublishMessageEditedAsync(Guid scopeId, Guid messageId, string encryptedContent, string iv, string authTag)
        => InvokeSafelyAsync(OnMessageEdited, h => h(scopeId, messageId, encryptedContent, iv, authTag));

    public Task PublishReactionChangedAsync(Guid scopeId, Guid messageId, string userId, string displayName, string emoji, bool added)
        => InvokeSafelyAsync(OnReactionChanged, h => h(scopeId, messageId, userId, displayName, emoji, added));

    public Task PublishUserTypingAsync(Guid channelId, string userId, string displayName, bool isTyping)
        => InvokeSafelyAsync(OnUserTyping, h => h(channelId, userId, displayName, isTyping));

    public Task PublishUserStatusChangedAsync(string userId, bool isOnline)
        => InvokeSafelyAsync(OnUserStatusChanged, h => h(userId, isOnline));

    public Task PublishVoiceRoomChangedAsync(Guid voiceRoomId)
        => InvokeSafelyAsync(OnVoiceRoomChanged, h => h(voiceRoomId));

    public Task PublishVoiceMessageAsync(Guid voiceRoomId, MessageDto message)
        => InvokeSafelyAsync(OnVoiceMessage, h => h(voiceRoomId, message));

    public Task PublishVoiceChatModeChangedAsync(Guid voiceRoomId, bool isPermanent)
        => InvokeSafelyAsync(OnVoiceChatModeChanged, h => h(voiceRoomId, isPermanent));

    public Task PublishVoiceMessageDeletedAsync(Guid voiceRoomId, Guid messageId)
        => InvokeSafelyAsync(OnVoiceMessageDeleted, h => h(voiceRoomId, messageId));

    private static async Task InvokeSafelyAsync<TDelegate>(TDelegate? multicast, Func<TDelegate, Task> invoker)
        where TDelegate : Delegate
    {
        if (multicast is null) return;

        foreach (var handler in multicast.GetInvocationList())
        {
            try { await invoker((TDelegate)handler); }
            catch { /* Isola falhas de circuits individuais desconectados */ }
        }
    }
}
