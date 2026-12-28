namespace Larrat.Core.Entities;

[Flags]
public enum GroupPermissions
{
    None = 0,
    ManageChannels = 1,
    ManageRoles = 2,
    KickMembers = 4,
    BanMembers = 8,
    ManageInvites = 16,
    ManageMessages = 32,
    ManageVoiceChat = 64,
    Administrator = 128
}

public class GroupCustomRole
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#F5C518";
    public bool IsAdministrator { get; set; }
    public GroupPermissions Permissions { get; set; } = GroupPermissions.None;
    public int Position { get; set; }
    public bool IsDefault { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class GroupBan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }
    public string BannedByUserId { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime BannedAt { get; set; } = DateTime.UtcNow;
}

public class GroupInvite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? CustomSlug { get; set; }
    public string CreatedByUserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; } // null = permanente
    public int? MaxUses { get; set; }
    public int UseCount { get; set; }
    public bool IsRevoked { get; set; }
}

public enum GroupEventType
{
    Joined,
    Left,
    Kicked,
    Banned,
    Unbanned
}

public class GroupAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public string TargetUserId { get; set; } = string.Empty;
    public string TargetDisplayName { get; set; } = string.Empty;
    public string? ActorUserId { get; set; }
    public string? ActorDisplayName { get; set; }
    public GroupEventType EventType { get; set; }
    public string? Details { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
