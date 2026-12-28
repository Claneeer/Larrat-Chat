using Larrat.Core.Entities;

namespace Larrat.Core.DTOs;

public sealed class UserSummaryDto
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? AvatarUrl { get; set; }
    public string FriendCode { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? ProfileBannerUrl { get; set; }
    public string? StatusMessage { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Offline;
}

public sealed class UserDiscoveryDto
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? AvatarUrl { get; set; }
    public string FriendCode { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? ProfileBannerUrl { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Offline;
    public string RelationLabel { get; set; } = "Usuário";
    public int Priority { get; set; } = 3;
}

public sealed class UserProfileDto
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public string? AvatarUrl { get; set; }
    public string? StatusMessage { get; set; }
    public string FriendCode { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? ProfileBannerUrl { get; set; }
}

public sealed class AttachmentDto
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public FileCategory Category { get; set; } = FileCategory.Other;
    public double? AudioDurationSeconds { get; set; }
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
}

public sealed class ReactionDto
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Emoji { get; set; } = string.Empty;
}

public sealed class ReplyPreviewDto
{
    public Guid Id { get; set; }
    public string SenderName { get; set; } = string.Empty;
    public MessageType Type { get; set; }
    public bool IsDeleted { get; set; }
}

public sealed class MessageDto
{
    public Guid Id { get; set; }
    public Guid? ChannelId { get; set; }
    public Guid? DirectConversationId { get; set; }
    public Guid? VoiceRoomId { get; set; }
    public string SenderId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string? SenderAvatar { get; set; }
    public bool SenderIsAdmin { get; set; }
    public string? SenderRoleColor { get; set; }
    public string? EncryptedContent { get; set; }
    public string? IV { get; set; }
    public string? AuthTag { get; set; }
    public MessageType Type { get; set; } = MessageType.Text;
    public MessageStatus Status { get; set; } = MessageStatus.Sent;
    public AttachmentDto? Attachment { get; set; }
    public ReplyPreviewDto? ReplyTo { get; set; }
    public bool IsEdited { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime? EditedAt { get; set; }
    public List<ReactionDto> Reactions { get; set; } = new();
}

public sealed class ChannelDto
{
    public Guid Id { get; set; }
    public Guid GroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Topic { get; set; }
    public int Position { get; set; }
    public bool IsDefault { get; set; }
}

public sealed class VoiceParticipantDto
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsMuted { get; set; }
    public bool IsVideoEnabled { get; set; }
    public bool IsScreenSharing { get; set; }
}

public sealed class VoiceRoomDto
{
    public Guid Id { get; set; }
    public Guid GroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Position { get; set; }
    public int MaxParticipants { get; set; } = 8;
    public bool IsChatPermanent { get; set; }
    public List<VoiceParticipantDto> Participants { get; set; } = new();
}

public sealed class GroupCustomRoleDto
{
    public Guid Id { get; set; }
    public Guid GroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#F5C518";
    public bool IsAdministrator { get; set; }
    public GroupPermissions Permissions { get; set; }
    public int Position { get; set; }
    public bool IsDefault { get; set; }
}

public sealed class MemberDto
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? AvatarUrl { get; set; }
    public string FriendCode { get; set; } = string.Empty;
    public string? Bio { get; set; }
    public string? ProfileBannerUrl { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Offline;
    public GroupRole Role { get; set; } = GroupRole.Member;
    public Guid? CustomRoleId { get; set; }
    public string? CustomRoleName { get; set; }
    public string? CustomRoleColor { get; set; }
    public bool IsAdministrator { get; set; }
    public GroupPermissions Permissions { get; set; }
}

public sealed class GroupBanDto
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime BannedAt { get; set; }
}

public sealed class GroupInviteDto
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? CustomSlug { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int? MaxUses { get; set; }
    public int UseCount { get; set; }
    public bool IsRevoked { get; set; }
    public bool IsExpired => ExpiresAt.HasValue && ExpiresAt.Value <= DateTime.UtcNow;
}

public sealed class GroupAuditLogDto
{
    public Guid Id { get; set; }
    public string TargetUserId { get; set; } = string.Empty;
    public string TargetDisplayName { get; set; } = string.Empty;
    public string? ActorDisplayName { get; set; }
    public GroupEventType EventType { get; set; }
    public string? Details { get; set; }
    public DateTime OccurredAt { get; set; }
}

public sealed class GroupSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public Guid? DefaultChannelId { get; set; }
}

public sealed class GroupDetailsDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? AvatarUrl { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string? InviteCode { get; set; }
    public Guid? SystemChannelId { get; set; }
    public string? WelcomeMessageTemplate { get; set; }
    public string? FarewellMessageTemplate { get; set; }
    public bool IsOwner { get; set; }
    public GroupPermissions MyPermissions { get; set; }
    public List<ChannelDto> Channels { get; set; } = new();
    public List<VoiceRoomDto> VoiceRooms { get; set; } = new();
    public List<MemberDto> Members { get; set; } = new();
    public List<GroupCustomRoleDto> CustomRoles { get; set; } = new();
}

public sealed class DirectConversationDto
{
    public Guid Id { get; set; }
    public DateTime? LastMessageAt { get; set; }
    public UserSummaryDto OtherUser { get; set; } = new();
}

public sealed record JoinInviteResult(bool Success, Guid? GroupId, string? Error, MessageDto? SystemMessage = null);
