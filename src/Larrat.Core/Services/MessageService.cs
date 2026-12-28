using Larrat.Core.Data;
using Larrat.Core.DTOs;
using Larrat.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Larrat.Core.Services;

public interface IMessageService
{
    Task<Message> SendChannelMessageAsync(string senderId, Guid channelId, string encryptedContent, string iv, string authTag, MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null);
    Task<MessageDto> SendChannelMessageDtoAsync(string senderId, Guid channelId, string encryptedContent, string iv, string authTag, MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null);
    Task<Message> SendDirectMessageAsync(string senderId, Guid conversationId, string encryptedContent, string iv, string authTag, MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null);
    Task<MessageDto> SendDirectMessageDtoAsync(string senderId, Guid conversationId, string encryptedContent, string iv, string authTag, MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null);
    Task<MessageDto> SendVoiceRoomMessageDtoAsync(string senderId, Guid voiceRoomId, string encryptedContent, string iv, string authTag, bool senderIsAdmin = false, string? senderRoleColor = null);
    Task<List<Message>> GetChannelMessagesAsync(Guid channelId, int page = 1, int pageSize = 50);
    Task<List<MessageDto>> GetChannelMessagesDtoAsync(Guid channelId, DateTime? beforeSentAt = null, int pageSize = 50);
    Task<List<Message>> GetDirectMessagesAsync(Guid conversationId, int page = 1, int pageSize = 50);
    Task<List<MessageDto>> GetDirectMessagesDtoAsync(Guid conversationId, DateTime? beforeSentAt = null, int pageSize = 50);
    Task<List<MessageDto>> GetVoiceRoomMessagesDtoAsync(Guid voiceRoomId, int pageSize = 100);
    Task<DirectConversation> GetOrCreateDirectConversationAsync(string userId1, string userId2);
    Task<List<DirectConversationDto>> GetUserDirectConversationsAsync(string userId);
    Task<bool> IsUserInConversationAsync(string userId, Guid conversationId);
    Task<bool> MarkMessagesAsReadAsync(string userId, Guid conversationId);
    Task AddReactionAsync(Guid messageId, string userId, string emoji);
    Task RemoveReactionAsync(Guid messageId, string userId, string emoji);
    Task<bool> EditMessageAsync(Guid messageId, string requestingUserId, string encryptedContent, string iv, string authTag);
    Task<bool> DeleteMessageAsync(Guid messageId, string requestingUserId, bool isAdminOverride = false);
}

public class MessageService : IMessageService
{
    private readonly LarratDbContext _db;

    public MessageService(LarratDbContext db)
    {
        _db = db;
    }

    public async Task<Message> SendChannelMessageAsync(
        string senderId, Guid channelId, string encryptedContent, string iv, string authTag,
        MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null)
    {
        var message = new Message
        {
            SenderId = senderId,
            ChannelId = channelId,
            EncryptedContent = encryptedContent,
            IV = iv,
            AuthTag = authTag,
            Type = type,
            AttachmentId = attachmentId,
            ReplyToMessageId = replyToId,
            Status = MessageStatus.Sent,
            SentAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        return await _db.Messages.AsNoTracking()
            .Include(m => m.Sender)
            .Include(m => m.Attachment)
            .Include(m => m.ReplyToMessage).ThenInclude(r => r!.Sender)
            .FirstAsync(m => m.Id == message.Id);
    }

    public async Task<MessageDto> SendChannelMessageDtoAsync(
        string senderId, Guid channelId, string encryptedContent, string iv, string authTag,
        MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null)
    {
        var message = new Message
        {
            SenderId = senderId,
            ChannelId = channelId,
            EncryptedContent = encryptedContent,
            IV = iv,
            AuthTag = authTag,
            Type = type,
            AttachmentId = attachmentId,
            ReplyToMessageId = replyToId,
            Status = MessageStatus.Sent,
            SentAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        return await ProjectMessageByIdAsync(message.Id);
    }

    public async Task<Message> SendDirectMessageAsync(
        string senderId, Guid conversationId, string encryptedContent, string iv, string authTag,
        MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null)
    {
        var message = new Message
        {
            SenderId = senderId,
            DirectConversationId = conversationId,
            EncryptedContent = encryptedContent,
            IV = iv,
            AuthTag = authTag,
            Type = type,
            AttachmentId = attachmentId,
            ReplyToMessageId = replyToId,
            Status = MessageStatus.Delivered,
            SentAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        var conversation = await _db.DirectConversations.FindAsync(conversationId);
        if (conversation != null) conversation.LastMessageAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return await _db.Messages.AsNoTracking()
            .Include(m => m.Sender)
            .Include(m => m.Attachment)
            .FirstAsync(m => m.Id == message.Id);
    }

    public async Task<MessageDto> SendDirectMessageDtoAsync(
        string senderId, Guid conversationId, string encryptedContent, string iv, string authTag,
        MessageType type = MessageType.Text, Guid? attachmentId = null, Guid? replyToId = null)
    {
        var message = new Message
        {
            SenderId = senderId,
            DirectConversationId = conversationId,
            EncryptedContent = encryptedContent,
            IV = iv,
            AuthTag = authTag,
            Type = type,
            AttachmentId = attachmentId,
            ReplyToMessageId = replyToId,
            Status = MessageStatus.Delivered,
            SentAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        var conversation = await _db.DirectConversations.FindAsync(conversationId);
        if (conversation != null) conversation.LastMessageAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return await ProjectMessageByIdAsync(message.Id);
    }

    public async Task<MessageDto> SendVoiceRoomMessageDtoAsync(
        string senderId, Guid voiceRoomId, string encryptedContent, string iv, string authTag,
        bool senderIsAdmin = false, string? senderRoleColor = null)
    {
        var message = new Message
        {
            SenderId = senderId,
            VoiceRoomId = voiceRoomId,
            EncryptedContent = encryptedContent,
            IV = iv,
            AuthTag = authTag,
            Type = MessageType.Text,
            Status = MessageStatus.Sent,
            SentAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        var dto = await ProjectMessageByIdAsync(message.Id);
        dto.SenderIsAdmin = senderIsAdmin;
        dto.SenderRoleColor = senderRoleColor;
        return dto;
    }

    public async Task<List<Message>> GetChannelMessagesAsync(Guid channelId, int page = 1, int pageSize = 50)
    {
        var items = await _db.Messages.AsNoTracking().AsSplitQuery()
            .Where(m => m.ChannelId == channelId && !m.IsDeleted)
            .OrderByDescending(m => m.SentAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(m => m.Sender)
            .Include(m => m.Attachment)
            .Include(m => m.Reactions).ThenInclude(r => r.User)
            .Include(m => m.ReplyToMessage).ThenInclude(r => r!.Sender)
            .ToListAsync();

        items.Reverse();
        return items;
    }

    public async Task<List<MessageDto>> GetChannelMessagesDtoAsync(Guid channelId, DateTime? beforeSentAt = null, int pageSize = 50)
    {
        var query = _db.Messages.AsNoTracking()
            .Where(m => m.ChannelId == channelId && !m.IsDeleted);

        if (beforeSentAt.HasValue)
            query = query.Where(m => m.SentAt < beforeSentAt.Value);

        var items = await ProjectMessages(query
                .OrderByDescending(m => m.SentAt)
                .Take(Math.Clamp(pageSize, 1, 100)))
            .ToListAsync();

        items.Reverse();
        return items;
    }

    public async Task<List<Message>> GetDirectMessagesAsync(Guid conversationId, int page = 1, int pageSize = 50)
    {
        var items = await _db.Messages.AsNoTracking().AsSplitQuery()
            .Where(m => m.DirectConversationId == conversationId && !m.IsDeleted)
            .OrderByDescending(m => m.SentAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(m => m.Sender)
            .Include(m => m.Attachment)
            .Include(m => m.Reactions).ThenInclude(r => r.User)
            .ToListAsync();

        items.Reverse();
        return items;
    }

    public async Task<List<MessageDto>> GetDirectMessagesDtoAsync(Guid conversationId, DateTime? beforeSentAt = null, int pageSize = 50)
    {
        var query = _db.Messages.AsNoTracking()
            .Where(m => m.DirectConversationId == conversationId && !m.IsDeleted);

        if (beforeSentAt.HasValue)
            query = query.Where(m => m.SentAt < beforeSentAt.Value);

        var items = await ProjectMessages(query
                .OrderByDescending(m => m.SentAt)
                .Take(Math.Clamp(pageSize, 1, 100)))
            .ToListAsync();

        items.Reverse();
        return items;
    }

    public async Task<List<MessageDto>> GetVoiceRoomMessagesDtoAsync(Guid voiceRoomId, int pageSize = 100)
    {
        var items = await ProjectMessages(_db.Messages.AsNoTracking()
                .Where(m => m.VoiceRoomId == voiceRoomId && !m.IsDeleted)
                .OrderByDescending(m => m.SentAt)
                .Take(Math.Clamp(pageSize, 1, 200)))
            .ToListAsync();

        items.Reverse();
        return items;
    }

    public async Task<DirectConversation> GetOrCreateDirectConversationAsync(string userId1, string userId2)
    {
        var existing = await _db.DirectConversations
            .Where(dc => dc.Participants.Any(p => p.UserId == userId1)
                      && dc.Participants.Any(p => p.UserId == userId2))
            .Include(dc => dc.Participants)
            .FirstOrDefaultAsync();

        if (existing != null) return existing;

        var conversation = new DirectConversation();
        conversation.Participants.Add(new DirectConversationParticipant { UserId = userId1 });
        conversation.Participants.Add(new DirectConversationParticipant { UserId = userId2 });

        _db.DirectConversations.Add(conversation);
        await _db.SaveChangesAsync();
        return conversation;
    }

    public async Task<List<DirectConversationDto>> GetUserDirectConversationsAsync(string userId)
    {
        return await _db.DirectConversations.AsNoTracking()
            .Where(dc => dc.Participants.Any(p => p.UserId == userId))
            .OrderByDescending(dc => dc.LastMessageAt ?? dc.CreatedAt)
            .Select(dc => new DirectConversationDto
            {
                Id = dc.Id,
                LastMessageAt = dc.LastMessageAt,
                OtherUser = dc.Participants
                    .Where(p => p.UserId != userId)
                    .Select(p => new UserSummaryDto
                    {
                        Id = p.UserId,
                        DisplayName = p.User != null ? p.User.DisplayName : "Usuário",
                        UserName = p.User != null ? p.User.UserName : null,
                        AvatarUrl = p.User != null ? p.User.AvatarUrl : null,
                        FriendCode = p.User != null ? p.User.FriendCode : "",
                        Bio = p.User != null ? p.User.Bio : null,
                        ProfileBannerUrl = p.User != null ? p.User.ProfileBannerUrl : null,
                        StatusMessage = p.User != null ? p.User.StatusMessage : null,
                        Status = p.User != null ? p.User.Status : UserStatus.Offline
                    })
                    .FirstOrDefault() ?? new UserSummaryDto { Id = userId, DisplayName = "Anotações" }
            })
            .ToListAsync();
    }

    public Task<bool> IsUserInConversationAsync(string userId, Guid conversationId)
        => _db.DirectConversationParticipants.AsNoTracking()
            .AnyAsync(p => p.DirectConversationId == conversationId && p.UserId == userId);

    public async Task<bool> MarkMessagesAsReadAsync(string userId, Guid conversationId)
    {
        var participant = await _db.DirectConversationParticipants
            .FirstOrDefaultAsync(p => p.DirectConversationId == conversationId && p.UserId == userId);
        if (participant == null) return false;

        participant.LastReadAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task AddReactionAsync(Guid messageId, string userId, string emoji)
    {
        if (!await _db.MessageReactions.AnyAsync(r => r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji))
        {
            _db.MessageReactions.Add(new MessageReaction { MessageId = messageId, UserId = userId, Emoji = emoji });
            await _db.SaveChangesAsync();
        }
    }

    public async Task RemoveReactionAsync(Guid messageId, string userId, string emoji)
    {
        var reaction = await _db.MessageReactions
            .FirstOrDefaultAsync(r => r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji);
        if (reaction != null)
        {
            _db.MessageReactions.Remove(reaction);
            await _db.SaveChangesAsync();
        }
    }

    public async Task<bool> EditMessageAsync(Guid messageId, string requestingUserId, string encryptedContent, string iv, string authTag)
    {
        var message = await _db.Messages.FindAsync(messageId);
        if (message == null || message.SenderId != requestingUserId || message.IsDeleted)
            return false;

        message.EncryptedContent = encryptedContent;
        message.IV = iv;
        message.AuthTag = authTag;
        message.IsEdited = true;
        message.EditedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteMessageAsync(Guid messageId, string requestingUserId, bool isAdminOverride = false)
    {
        var message = await _db.Messages.FindAsync(messageId);
        if (message == null) return false;
        if (!isAdminOverride && message.SenderId != requestingUserId) return false;

        message.IsDeleted = true;
        message.EncryptedContent = null;
        message.IV = null;
        message.AuthTag = null;
        await _db.SaveChangesAsync();
        return true;
    }

    private Task<MessageDto> ProjectMessageByIdAsync(Guid messageId)
        => ProjectMessages(_db.Messages.AsNoTracking().Where(m => m.Id == messageId)).FirstAsync();

    private static IQueryable<MessageDto> ProjectMessages(IQueryable<Message> query)
    {
        return query.Select(m => new MessageDto
        {
            Id = m.Id,
            ChannelId = m.ChannelId,
            DirectConversationId = m.DirectConversationId,
            VoiceRoomId = m.VoiceRoomId,
            SenderId = m.SenderId,
            SenderName = m.Type == MessageType.System ? "Sistema" : (m.Sender != null ? m.Sender.DisplayName : "Usuário"),
            SenderAvatar = m.Sender != null ? m.Sender.AvatarUrl : null,
            EncryptedContent = m.EncryptedContent,
            IV = m.IV,
            AuthTag = m.AuthTag,
            Type = m.Type,
            Status = m.Status,
            IsEdited = m.IsEdited,
            IsDeleted = m.IsDeleted,
            SentAt = m.SentAt,
            EditedAt = m.EditedAt,
            Attachment = m.Attachment == null ? null : new AttachmentDto
            {
                Id = m.Attachment.Id,
                FileName = m.Attachment.OriginalFileName,
                ContentType = m.Attachment.ContentType,
                SizeBytes = m.Attachment.FileSizeBytes,
                Category = m.Attachment.Category,
                AudioDurationSeconds = m.Attachment.AudioDurationSeconds,
                ImageWidth = m.Attachment.ImageWidth,
                ImageHeight = m.Attachment.ImageHeight
            },
            ReplyTo = m.ReplyToMessage == null ? null : new ReplyPreviewDto
            {
                Id = m.ReplyToMessage.Id,
                SenderName = m.ReplyToMessage.Sender != null ? m.ReplyToMessage.Sender.DisplayName : "Usuário",
                Type = m.ReplyToMessage.Type,
                IsDeleted = m.ReplyToMessage.IsDeleted
            },
            Reactions = m.Reactions.Select(r => new ReactionDto
            {
                UserId = r.UserId,
                DisplayName = r.User != null ? r.User.DisplayName : "Usuário",
                Emoji = r.Emoji
            }).ToList()
        });
    }
}
