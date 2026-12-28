using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Larrat.Core.Data;
using Larrat.Core.DTOs;
using Larrat.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Group = Larrat.Core.Entities.Group;

namespace Larrat.Core.Services;

public interface IGroupService
{
    Task<Group> CreateGroupAsync(string ownerId, string name, string? description = null);
    Task<Channel> AddChannelAsync(Guid groupId, string name, string requestingUserId);
    Task<VoiceRoom> AddVoiceRoomAsync(Guid groupId, string name, string requestingUserId);
    Task<VoiceSubRoom> CreateSubRoomAsync(Guid voiceRoomId, string name, string creatorUserId);
    Task<bool> JoinGroupByInviteAsync(string userId, string inviteCode);
    Task<JoinInviteResult> JoinGroupByInviteOrSlugAsync(string userId, string codeOrSlug);
    Task<bool> AddMemberAsync(Guid groupId, string targetUserId, string requestingUserId, GroupRole role = GroupRole.Member);
    Task<bool> RemoveMemberAsync(Guid groupId, string targetUserId, string requestingUserId);
    Task<List<Group>> GetUserGroupsAsync(string userId);
    Task<List<GroupSummaryDto>> GetUserGroupSummariesAsync(string userId);
    Task<Group?> GetGroupWithDetailsAsync(Guid groupId);
    Task<GroupDetailsDto?> GetGroupDetailsDtoAsync(Guid groupId, string requestingUserId);
    Task<string> RegenerateInviteCodeAsync(Guid groupId, string requestingUserId);
    Task<bool> JoinVoiceRoomAsync(Guid voiceRoomId, string userId);
    Task<bool> LeaveVoiceRoomAsync(Guid voiceRoomId, string userId);
    Task<bool> IsUserInGroupAsync(string userId, Guid groupId);
    Task<bool> IsUserInChannelAsync(string userId, Guid channelId);
    Task<bool> IsUserInVoiceRoomAsync(string userId, Guid voiceRoomId);
    Task<bool> HasPermissionAsync(string userId, Guid groupId, GroupPermissions permission);
    Task<GroupPermissions> GetUserPermissionsAsync(string userId, Guid groupId);

    // Descoberta inteligente de usuários (Item 1)
    Task<List<UserSummaryDto>> SearchUsersAsync(string query, string excludeUserId, int limit = 15);
    Task<List<UserDiscoveryDto>> SearchUsersSmartAsync(string query, string currentUserId, int limit = 15);
    Task<UserDiscoveryDto?> FindUserByFriendCodeAsync(string codeOrLink, string excludeUserId);

    // Configurações de servidor, cargos, expulsões, bans, convites e auditoria (Item 2)
    Task UpdateGroupGeneralSettingsAsync(Guid groupId, string requestingUserId, string name, string? description, Guid? systemChannelId, string? welcomeTemplate, string? farewellTemplate);
    Task<GroupCustomRoleDto> CreateRoleAsync(Guid groupId, string requestingUserId, string name, string colorHex, bool isAdmin, GroupPermissions permissions);
    Task<bool> UpdateRoleAsync(Guid groupId, Guid roleId, string requestingUserId, string name, string colorHex, bool isAdmin, GroupPermissions permissions);
    Task<bool> DeleteRoleAsync(Guid groupId, Guid roleId, string requestingUserId);
    Task<bool> AssignMemberRoleAsync(Guid groupId, string targetUserId, Guid? roleId, string requestingUserId);
    Task<(bool Success, string? Error, MessageDto? SystemMessage)> KickMemberAsync(Guid groupId, string targetUserId, string requestingUserId, string? reason);
    Task<(bool Success, string? Error, MessageDto? SystemMessage)> BanMemberAsync(Guid groupId, string targetUserId, string requestingUserId, string? reason);
    Task<bool> UnbanUserAsync(Guid groupId, string targetUserId, string requestingUserId);
    Task<List<GroupBanDto>> GetBansAsync(Guid groupId, string requestingUserId);
    Task<(bool Success, GroupInviteDto? Invite, string? Error)> CreateInviteAsync(Guid groupId, string requestingUserId, string durationKey, string? customSlug, int? maxUses = null);
    Task<List<GroupInviteDto>> GetInvitesAsync(Guid groupId, string requestingUserId);
    Task<bool> RevokeInviteAsync(Guid groupId, Guid inviteId, string requestingUserId);
    Task<(bool Success, MessageDto? SystemMessage)> LeaveGroupAsync(Guid groupId, string userId);
    Task<List<GroupAuditLogDto>> GetAuditLogsAsync(Guid groupId, string requestingUserId, int limit = 50);

    // Chat de call (Item 3)
    Task<bool> SetVoiceRoomChatModeAsync(Guid voiceRoomId, string requestingUserId, bool isPermanent);
}

public class GroupService : IGroupService
{
    private readonly LarratDbContext _db;

    public GroupService(LarratDbContext db)
    {
        _db = db;
    }

    public async Task<Group> CreateGroupAsync(string ownerId, string name, string? description = null)
    {
        var defaultChannel = new Channel { Name = "geral", IsDefault = true, Position = 0 };
        var adminRole = new GroupCustomRole
        {
            Name = "Administrador",
            ColorHex = "#F5C518",
            IsAdministrator = true,
            Permissions = GroupPermissions.Administrator,
            Position = 0
        };
        var memberRole = new GroupCustomRole
        {
            Name = "Membro",
            ColorHex = "#B8B8B8",
            IsAdministrator = false,
            Permissions = GroupPermissions.None,
            Position = 1,
            IsDefault = true
        };
        var inviteCode = GenerateInviteCode();

        var group = new Group
        {
            Name = name.Trim(),
            Description = description?.Trim(),
            OwnerId = ownerId,
            InviteCode = inviteCode,
            SystemChannelId = defaultChannel.Id,
            WelcomeMessageTemplate = "Bem-vindo(a), {user}, ao servidor {server}!",
            FarewellMessageTemplate = "{user} saiu do servidor {server}."
        };

        group.Channels.Add(defaultChannel);
        group.VoiceRooms.Add(new VoiceRoom { Name = "Voz Geral", Position = 0, MaxParticipants = 8, IsChatPermanent = false });
        group.CustomRoles.Add(adminRole);
        group.CustomRoles.Add(memberRole);
        group.Members.Add(new GroupMember { UserId = ownerId, Role = GroupRole.Owner, CustomRoleId = adminRole.Id });
        group.Invites.Add(new GroupInvite { Code = inviteCode, CreatedByUserId = ownerId, ExpiresAt = null });

        var ownerName = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.DisplayName).FirstOrDefaultAsync() ?? "Usuário";
        group.AuditLogs.Add(new GroupAuditLog
        {
            TargetUserId = ownerId,
            TargetDisplayName = ownerName,
            EventType = GroupEventType.Joined,
            Details = "Criou o servidor"
        });

        _db.Groups.Add(group);
        await _db.SaveChangesAsync();
        return group;
    }

    public async Task<Channel> AddChannelAsync(Guid groupId, string name, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageChannels);

        var maxPos = await _db.Channels.AsNoTracking()
            .Where(c => c.GroupId == groupId)
            .MaxAsync(c => (int?)c.Position) ?? -1;

        var channel = new Channel
        {
            GroupId = groupId,
            Name = name.Trim().ToLowerInvariant().Replace(' ', '-'),
            Position = maxPos + 1
        };

        _db.Channels.Add(channel);
        await _db.SaveChangesAsync();
        return channel;
    }

    public async Task<VoiceRoom> AddVoiceRoomAsync(Guid groupId, string name, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageChannels);

        var maxPos = await _db.VoiceRooms.AsNoTracking()
            .Where(v => v.GroupId == groupId)
            .MaxAsync(v => (int?)v.Position) ?? -1;

        var room = new VoiceRoom
        {
            GroupId = groupId,
            Name = name.Trim(),
            Position = maxPos + 1,
            MaxParticipants = 8,
            IsChatPermanent = false
        };

        _db.VoiceRooms.Add(room);
        await _db.SaveChangesAsync();
        return room;
    }

    public async Task<VoiceSubRoom> CreateSubRoomAsync(Guid voiceRoomId, string name, string creatorUserId)
    {
        if (!await IsUserInVoiceRoomAsync(creatorUserId, voiceRoomId))
            throw new UnauthorizedAccessException("Você não tem permissão para criar sub-sala nesta sala de voz.");

        var subRoom = new VoiceSubRoom
        {
            ParentVoiceRoomId = voiceRoomId,
            Name = name.Trim(),
            CreatedByUserId = creatorUserId,
            IsTemporary = true
        };

        _db.VoiceSubRooms.Add(subRoom);
        await _db.SaveChangesAsync();
        return subRoom;
    }

    public async Task<bool> JoinGroupByInviteAsync(string userId, string inviteCode)
    {
        var result = await JoinGroupByInviteOrSlugAsync(userId, inviteCode);
        return result.Success;
    }

    public async Task<JoinInviteResult> JoinGroupByInviteOrSlugAsync(string userId, string codeOrSlug)
    {
        var raw = (codeOrSlug ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
            return new JoinInviteResult(false, null, "Informe um código ou link de convite.");

        // Extrai apenas o código/slug caso o usuário cole uma URL (/invite/...)
        var inviteIdx = raw.LastIndexOf("/invite/", StringComparison.OrdinalIgnoreCase);
        if (inviteIdx >= 0)
            raw = raw[(inviteIdx + "/invite/".Length)..].Trim('/');

        var upper = raw.ToUpperInvariant();
        var lower = raw.ToLowerInvariant();

        var invite = await _db.GroupInvites
            .Include(i => i.Group)
                .ThenInclude(g => g!.Members)
            .FirstOrDefaultAsync(i =>
                i.Code == upper ||
                (i.CustomSlug != null && i.CustomSlug == lower));

        Group? group = invite?.Group;
        if (invite != null)
        {
            if (invite.IsRevoked)
                return new JoinInviteResult(false, null, "Este convite foi revogado.");
            if (invite.ExpiresAt.HasValue && invite.ExpiresAt.Value <= DateTime.UtcNow)
                return new JoinInviteResult(false, null, "Este convite expirou.");
            if (invite.MaxUses.HasValue && invite.UseCount >= invite.MaxUses.Value)
                return new JoinInviteResult(false, null, "Este convite atingiu o limite de usos.");
        }
        else
        {
            group = await _db.Groups
                .Include(g => g.Members)
                .FirstOrDefaultAsync(g => g.InviteCode == upper);
        }

        if (group == null)
            return new JoinInviteResult(false, null, "Convite inválido ou não encontrado.");

        var isBanned = await _db.GroupBans.AsNoTracking()
            .AnyAsync(b => b.GroupId == group.Id && b.UserId == userId);
        if (isBanned)
            return new JoinInviteResult(false, null, "Você está banido deste servidor.");

        if (group.Members.Any(m => m.UserId == userId))
            return new JoinInviteResult(true, group.Id, null);

        var defaultRoleId = await _db.GroupCustomRoles.AsNoTracking()
            .Where(r => r.GroupId == group.Id && r.IsDefault)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync();

        var userName = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync() ?? "Usuário";

        _db.GroupMembers.Add(new GroupMember
        {
            GroupId = group.Id,
            UserId = userId,
            Role = GroupRole.Member,
            CustomRoleId = defaultRoleId
        });

        if (invite != null)
            invite.UseCount++;

        _db.GroupAuditLogs.Add(new GroupAuditLog
        {
            GroupId = group.Id,
            TargetUserId = userId,
            TargetDisplayName = userName,
            EventType = GroupEventType.Joined,
            Details = invite != null ? $"Entrou via convite {invite.CustomSlug ?? invite.Code}" : "Entrou via convite"
        });

        MessageDto? sysMsg = null;
        if (group.SystemChannelId.HasValue && !string.IsNullOrWhiteSpace(group.WelcomeMessageTemplate))
        {
            var text = group.WelcomeMessageTemplate
                .Replace("{user}", userName, StringComparison.OrdinalIgnoreCase)
                .Replace("{server}", group.Name, StringComparison.OrdinalIgnoreCase);

            var msgEntity = new Message
            {
                SenderId = userId,
                ChannelId = group.SystemChannelId.Value,
                EncryptedContent = text,
                Type = MessageType.System,
                Status = MessageStatus.Sent,
                SentAt = DateTime.UtcNow
            };
            _db.Messages.Add(msgEntity);
            sysMsg = new MessageDto
            {
                Id = msgEntity.Id,
                ChannelId = msgEntity.ChannelId,
                SenderId = userId,
                SenderName = "Sistema",
                EncryptedContent = text,
                Type = MessageType.System,
                SentAt = msgEntity.SentAt
            };
        }

        await _db.SaveChangesAsync();
        return new JoinInviteResult(true, group.Id, null, sysMsg);
    }

    public async Task<bool> AddMemberAsync(Guid groupId, string targetUserId, string requestingUserId, GroupRole role = GroupRole.Member)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageRoles);

        if (await _db.GroupMembers.AnyAsync(m => m.GroupId == groupId && m.UserId == targetUserId))
            return false;

        _db.GroupMembers.Add(new GroupMember { GroupId = groupId, UserId = targetUserId, Role = role });
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> RemoveMemberAsync(Guid groupId, string targetUserId, string requestingUserId)
    {
        var member = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == targetUserId);
        if (member == null) return false;

        if (requestingUserId != targetUserId)
            await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.KickMembers);

        _db.GroupMembers.Remove(member);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<List<Group>> GetUserGroupsAsync(string userId)
    {
        return await _db.Groups
            .AsNoTracking()
            .AsSplitQuery()
            .Where(g => g.Members.Any(m => m.UserId == userId))
            .Include(g => g.Channels.OrderBy(c => c.Position))
            .Include(g => g.VoiceRooms.OrderBy(v => v.Position))
                .ThenInclude(v => v.Participants)
                    .ThenInclude(p => p.User)
            .OrderBy(g => g.Name)
            .ToListAsync();
    }

    public async Task<List<GroupSummaryDto>> GetUserGroupSummariesAsync(string userId)
    {
        return await _db.Groups
            .AsNoTracking()
            .Where(g => g.Members.Any(m => m.UserId == userId))
            .OrderBy(g => g.Name)
            .Select(g => new GroupSummaryDto
            {
                Id = g.Id,
                Name = g.Name,
                AvatarUrl = g.AvatarUrl,
                DefaultChannelId = g.Channels
                    .OrderByDescending(c => c.IsDefault)
                    .ThenBy(c => c.Position)
                    .Select(c => (Guid?)c.Id)
                    .FirstOrDefault()
            })
            .ToListAsync();
    }

    public async Task<Group?> GetGroupWithDetailsAsync(Guid groupId)
    {
        return await _db.Groups
            .AsNoTracking()
            .AsSplitQuery()
            .Include(g => g.Owner)
            .Include(g => g.Members).ThenInclude(m => m.User)
            .Include(g => g.Channels.OrderBy(c => c.Position))
            .Include(g => g.VoiceRooms.OrderBy(v => v.Position))
                .ThenInclude(v => v.Participants).ThenInclude(p => p.User)
            .FirstOrDefaultAsync(g => g.Id == groupId);
    }

    public async Task<GroupDetailsDto?> GetGroupDetailsDtoAsync(Guid groupId, string requestingUserId)
    {
        var isMember = await _db.GroupMembers.AsNoTracking()
            .AnyAsync(m => m.GroupId == groupId && m.UserId == requestingUserId);
        if (!isMember) return null;

        var group = await _db.Groups
            .AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new GroupDetailsDto
            {
                Id = g.Id,
                Name = g.Name,
                Description = g.Description,
                AvatarUrl = g.AvatarUrl,
                OwnerId = g.OwnerId,
                InviteCode = g.InviteCode,
                SystemChannelId = g.SystemChannelId,
                WelcomeMessageTemplate = g.WelcomeMessageTemplate,
                FarewellMessageTemplate = g.FarewellMessageTemplate,
                IsOwner = g.OwnerId == requestingUserId,
                Channels = g.Channels
                    .OrderBy(c => c.Position)
                    .Select(c => new ChannelDto
                    {
                        Id = c.Id,
                        GroupId = c.GroupId,
                        Name = c.Name,
                        Topic = c.Topic,
                        Position = c.Position,
                        IsDefault = c.IsDefault
                    }).ToList(),
                VoiceRooms = g.VoiceRooms
                    .OrderBy(v => v.Position)
                    .Select(v => new VoiceRoomDto
                    {
                        Id = v.Id,
                        GroupId = v.GroupId,
                        Name = v.Name,
                        Position = v.Position,
                        MaxParticipants = v.MaxParticipants,
                        IsChatPermanent = v.IsChatPermanent,
                        Participants = v.Participants
                            .Select(p => new VoiceParticipantDto
                            {
                                UserId = p.UserId,
                                DisplayName = p.User != null ? p.User.DisplayName : "Usuário",
                                IsMuted = p.IsMuted,
                                IsVideoEnabled = p.IsVideoEnabled,
                                IsScreenSharing = p.IsScreenSharing
                            }).ToList()
                    }).ToList(),
                CustomRoles = g.CustomRoles
                    .OrderBy(r => r.Position)
                    .Select(r => new GroupCustomRoleDto
                    {
                        Id = r.Id,
                        GroupId = r.GroupId,
                        Name = r.Name,
                        ColorHex = r.ColorHex,
                        IsAdministrator = r.IsAdministrator,
                        Permissions = r.Permissions,
                        Position = r.Position,
                        IsDefault = r.IsDefault
                    }).ToList(),
                Members = g.Members
                    .OrderBy(m => m.Role)
                    .ThenBy(m => m.User != null ? m.User.DisplayName : "")
                    .Select(m => new MemberDto
                    {
                        UserId = m.UserId,
                        DisplayName = m.User != null ? m.User.DisplayName : "Usuário",
                        UserName = m.User != null ? m.User.UserName : null,
                        AvatarUrl = m.User != null ? m.User.AvatarUrl : null,
                        FriendCode = m.User != null ? m.User.FriendCode : "",
                        Bio = m.User != null ? m.User.Bio : null,
                        ProfileBannerUrl = m.User != null ? m.User.ProfileBannerUrl : null,
                        Status = m.User != null ? m.User.Status : UserStatus.Offline,
                        Role = m.Role,
                        CustomRoleId = m.CustomRoleId,
                        CustomRoleName = m.CustomRole != null ? m.CustomRole.Name : null,
                        CustomRoleColor = m.CustomRole != null ? m.CustomRole.ColorHex : null,
                        IsAdministrator = m.Role == GroupRole.Owner || m.Role == GroupRole.Admin || (m.CustomRole != null && m.CustomRole.IsAdministrator),
                        Permissions = m.Role == GroupRole.Owner || m.Role == GroupRole.Admin
                            ? GroupPermissions.Administrator
                            : (m.CustomRole != null ? m.CustomRole.Permissions : GroupPermissions.None)
                    }).ToList()
            })
            .FirstOrDefaultAsync();

        if (group != null)
        {
            group.MyPermissions = await GetUserPermissionsAsync(requestingUserId, groupId);
        }

        return group;
    }

    public async Task<string> RegenerateInviteCodeAsync(Guid groupId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageInvites);
        var group = await _db.Groups.FindAsync(groupId)
            ?? throw new InvalidOperationException("Grupo não encontrado.");
        group.InviteCode = GenerateInviteCode();
        await _db.SaveChangesAsync();
        return group.InviteCode;
    }

    public async Task<bool> JoinVoiceRoomAsync(Guid voiceRoomId, string userId)
    {
        var room = await _db.VoiceRooms.AsNoTracking()
            .Where(v => v.Id == voiceRoomId)
            .Select(v => new { v.Id, v.MaxParticipants, Count = v.Participants.Count(p => p.UserId != userId) })
            .FirstOrDefaultAsync();

        if (room is null || room.Count >= room.MaxParticipants)
            return false;

        var existing = await _db.VoiceRoomParticipants.Where(p => p.UserId == userId).ToListAsync();
        _db.VoiceRoomParticipants.RemoveRange(existing);
        _db.VoiceRoomParticipants.Add(new VoiceRoomParticipant { VoiceRoomId = voiceRoomId, UserId = userId });
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> LeaveVoiceRoomAsync(Guid voiceRoomId, string userId)
    {
        var participant = await _db.VoiceRoomParticipants
            .FirstOrDefaultAsync(p => p.VoiceRoomId == voiceRoomId && p.UserId == userId);
        if (participant == null) return false;

        _db.VoiceRoomParticipants.Remove(participant);
        await _db.SaveChangesAsync();
        return true;
    }

    public Task<bool> IsUserInGroupAsync(string userId, Guid groupId)
        => _db.GroupMembers.AsNoTracking().AnyAsync(m => m.GroupId == groupId && m.UserId == userId);

    public Task<bool> IsUserInChannelAsync(string userId, Guid channelId)
        => _db.Channels.AsNoTracking().AnyAsync(c => c.Id == channelId && c.Group!.Members.Any(m => m.UserId == userId));

    public Task<bool> IsUserInVoiceRoomAsync(string userId, Guid voiceRoomId)
        => _db.VoiceRooms.AsNoTracking().AnyAsync(v => v.Id == voiceRoomId && v.Group!.Members.Any(m => m.UserId == userId));

    public async Task<GroupPermissions> GetUserPermissionsAsync(string userId, Guid groupId)
    {
        var member = await _db.GroupMembers.AsNoTracking()
            .Where(m => m.GroupId == groupId && m.UserId == userId)
            .Select(m => new
            {
                m.Role,
                IsCustomAdmin = m.CustomRole != null && m.CustomRole.IsAdministrator,
                CustomPerms = m.CustomRole != null ? m.CustomRole.Permissions : GroupPermissions.None
            })
            .FirstOrDefaultAsync();

        if (member == null) return GroupPermissions.None;
        if (member.Role == GroupRole.Owner || member.Role == GroupRole.Admin || member.IsCustomAdmin)
            return GroupPermissions.Administrator;

        return member.CustomPerms;
    }

    public async Task<bool> HasPermissionAsync(string userId, Guid groupId, GroupPermissions permission)
    {
        var perms = await GetUserPermissionsAsync(userId, groupId);
        if (perms.HasFlag(GroupPermissions.Administrator)) return true;
        return perms.HasFlag(permission);
    }

    // ───────── Descoberta Inteligente (Item 1) ─────────

    public async Task<List<UserSummaryDto>> SearchUsersAsync(string query, string excludeUserId, int limit = 15)
    {
        var smart = await SearchUsersSmartAsync(query, excludeUserId, limit);
        return smart.Select(u => new UserSummaryDto
        {
            Id = u.Id,
            DisplayName = u.DisplayName,
            UserName = u.UserName,
            AvatarUrl = u.AvatarUrl,
            FriendCode = u.FriendCode,
            Bio = u.Bio,
            ProfileBannerUrl = u.ProfileBannerUrl,
            Status = u.Status
        }).ToList();
    }

    public async Task<List<UserDiscoveryDto>> SearchUsersSmartAsync(string query, string currentUserId, int limit = 15)
    {
        var term = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(term))
            return new List<UserDiscoveryDto>(); // Não exibe todos os usuários sem pesquisa

        var myGroupIds = await _db.GroupMembers.AsNoTracking()
            .Where(m => m.UserId == currentUserId)
            .Select(m => m.GroupId)
            .ToListAsync();

        var groupPeerIds = (await _db.GroupMembers.AsNoTracking()
            .Where(m => myGroupIds.Contains(m.GroupId) && m.UserId != currentUserId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync()).ToHashSet();

        var myDmPeerIds = await _db.DirectConversationParticipants.AsNoTracking()
            .Where(p => p.UserId != currentUserId &&
                        _db.DirectConversationParticipants.Any(mp => mp.DirectConversationId == p.DirectConversationId && mp.UserId == currentUserId))
            .Select(p => p.UserId)
            .Distinct()
            .ToListAsync();

        var directNetworkIds = new HashSet<string>(groupPeerIds);
        foreach (var id in myDmPeerIds) directNetworkIds.Add(id);

        var fofIds = new HashSet<string>();
        if (directNetworkIds.Count > 0)
        {
            var peerGroupIds = await _db.GroupMembers.AsNoTracking()
                .Where(m => directNetworkIds.Contains(m.UserId))
                .Select(m => m.GroupId)
                .Distinct()
                .ToListAsync();

            var fofFromGroups = await _db.GroupMembers.AsNoTracking()
                .Where(m => peerGroupIds.Contains(m.GroupId) && m.UserId != currentUserId && !groupPeerIds.Contains(m.UserId))
                .Select(m => m.UserId)
                .Distinct()
                .ToListAsync();

            foreach (var id in fofFromGroups) fofIds.Add(id);

            var fofFromDms = await _db.DirectConversationParticipants.AsNoTracking()
                .Where(p => p.UserId != currentUserId && !groupPeerIds.Contains(p.UserId) &&
                            _db.DirectConversationParticipants.Any(mp => mp.DirectConversationId == p.DirectConversationId && directNetworkIds.Contains(mp.UserId)))
                .Select(p => p.UserId)
                .Distinct()
                .ToListAsync();

            foreach (var id in fofFromDms) fofIds.Add(id);
        }

        var matched = await _db.Users.AsNoTracking()
            .Where(u => u.Id != currentUserId &&
                        (u.DisplayName.ToLower().Contains(term) ||
                         (u.UserName != null && u.UserName.ToLower().Contains(term)) ||
                         (u.Email != null && u.Email.ToLower().Contains(term)) ||
                         u.FriendCode.ToLower().Contains(term)))
            .Take(Math.Clamp(limit * 3, 15, 100))
            .Select(u => new UserDiscoveryDto
            {
                Id = u.Id,
                DisplayName = u.DisplayName,
                UserName = u.UserName,
                AvatarUrl = u.AvatarUrl,
                FriendCode = u.FriendCode,
                Bio = u.Bio,
                ProfileBannerUrl = u.ProfileBannerUrl,
                Status = u.Status
            })
            .ToListAsync();

        foreach (var user in matched)
        {
            if (groupPeerIds.Contains(user.Id))
            {
                user.Priority = 1;
                user.RelationLabel = "No seu grupo";
            }
            else if (fofIds.Contains(user.Id))
            {
                user.Priority = 2;
                user.RelationLabel = "Amigo de amigo";
            }
            else
            {
                user.Priority = 3;
                user.RelationLabel = "Usuário";
            }
        }

        return matched
            .OrderBy(u => u.Priority)
            .ThenBy(u => u.DisplayName)
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();
    }

    public async Task<UserDiscoveryDto?> FindUserByFriendCodeAsync(string codeOrLink, string excludeUserId)
    {
        var raw = (codeOrLink ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw)) return null;

        var uIdx = raw.LastIndexOf("/u/", StringComparison.OrdinalIgnoreCase);
        if (uIdx >= 0)
            raw = raw[(uIdx + "/u/".Length)..].Trim('/');

        var normalized = raw.ToUpperInvariant();

        return await _db.Users.AsNoTracking()
            .Where(u => u.Id != excludeUserId && u.FriendCode.ToUpper() == normalized)
            .Select(u => new UserDiscoveryDto
            {
                Id = u.Id,
                DisplayName = u.DisplayName,
                UserName = u.UserName,
                AvatarUrl = u.AvatarUrl,
                FriendCode = u.FriendCode,
                Bio = u.Bio,
                ProfileBannerUrl = u.ProfileBannerUrl,
                Status = u.Status,
                RelationLabel = "Por código",
                Priority = 1
            })
            .FirstOrDefaultAsync();
    }

    // ───────── Configurações de Servidor, Cargos, Bans, Convites e Auditoria (Item 2) ─────────

    public async Task UpdateGroupGeneralSettingsAsync(
        Guid groupId,
        string requestingUserId,
        string name,
        string? description,
        Guid? systemChannelId,
        string? welcomeTemplate,
        string? farewellTemplate)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.Administrator);
        var group = await _db.Groups.FindAsync(groupId)
            ?? throw new InvalidOperationException("Grupo não encontrado.");

        if (!string.IsNullOrWhiteSpace(name))
            group.Name = name.Trim();
        group.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        group.SystemChannelId = systemChannelId;
        group.WelcomeMessageTemplate = string.IsNullOrWhiteSpace(welcomeTemplate) ? null : welcomeTemplate.Trim();
        group.FarewellMessageTemplate = string.IsNullOrWhiteSpace(farewellTemplate) ? null : farewellTemplate.Trim();
        await _db.SaveChangesAsync();
    }

    public async Task<GroupCustomRoleDto> CreateRoleAsync(
        Guid groupId,
        string requestingUserId,
        string name,
        string colorHex,
        bool isAdmin,
        GroupPermissions permissions)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageRoles);

        var maxPos = await _db.GroupCustomRoles.AsNoTracking()
            .Where(r => r.GroupId == groupId)
            .MaxAsync(r => (int?)r.Position) ?? -1;

        var role = new GroupCustomRole
        {
            GroupId = groupId,
            Name = name.Trim(),
            ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#F5C518" : colorHex.Trim(),
            IsAdministrator = isAdmin,
            Permissions = isAdmin ? GroupPermissions.Administrator : permissions,
            Position = maxPos + 1
        };

        _db.GroupCustomRoles.Add(role);
        await _db.SaveChangesAsync();

        return new GroupCustomRoleDto
        {
            Id = role.Id,
            GroupId = role.GroupId,
            Name = role.Name,
            ColorHex = role.ColorHex,
            IsAdministrator = role.IsAdministrator,
            Permissions = role.Permissions,
            Position = role.Position,
            IsDefault = role.IsDefault
        };
    }

    public async Task<bool> UpdateRoleAsync(
        Guid groupId,
        Guid roleId,
        string requestingUserId,
        string name,
        string colorHex,
        bool isAdmin,
        GroupPermissions permissions)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageRoles);
        var role = await _db.GroupCustomRoles.FirstOrDefaultAsync(r => r.Id == roleId && r.GroupId == groupId);
        if (role == null) return false;

        role.Name = name.Trim();
        role.ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#F5C518" : colorHex.Trim();
        role.IsAdministrator = isAdmin;
        role.Permissions = isAdmin ? GroupPermissions.Administrator : permissions;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteRoleAsync(Guid groupId, Guid roleId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageRoles);
        var role = await _db.GroupCustomRoles.FirstOrDefaultAsync(r => r.Id == roleId && r.GroupId == groupId);
        if (role == null || role.IsDefault) return false;

        _db.GroupCustomRoles.Remove(role);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> AssignMemberRoleAsync(Guid groupId, string targetUserId, Guid? roleId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageRoles);
        var member = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == targetUserId);
        if (member == null) return false;

        member.CustomRoleId = roleId;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(bool Success, string? Error, MessageDto? SystemMessage)> KickMemberAsync(
        Guid groupId, string targetUserId, string requestingUserId, string? reason)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.KickMembers);

        var group = await _db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
        if (group == null) return (false, "Servidor não encontrado.", null);
        if (group.OwnerId == targetUserId) return (false, "Não é possível expulsar o dono do servidor.", null);

        var member = await _db.GroupMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == targetUserId);
        if (member == null) return (false, "Membro não encontrado.", null);

        var actorName = await _db.Users.AsNoTracking().Where(u => u.Id == requestingUserId).Select(u => u.DisplayName).FirstOrDefaultAsync();
        var targetName = member.User?.DisplayName ?? "Usuário";

        _db.GroupMembers.Remove(member);
        _db.GroupAuditLogs.Add(new GroupAuditLog
        {
            GroupId = groupId,
            TargetUserId = targetUserId,
            TargetDisplayName = targetName,
            ActorUserId = requestingUserId,
            ActorDisplayName = actorName,
            EventType = GroupEventType.Kicked,
            Details = string.IsNullOrWhiteSpace(reason) ? "Expulso do servidor" : reason.Trim()
        });

        var sysMsg = CreateFarewellSystemMessageIfConfigured(group, targetUserId, targetName, "foi expulso(a) do servidor");
        await _db.SaveChangesAsync();
        return (true, null, sysMsg);
    }

    public async Task<(bool Success, string? Error, MessageDto? SystemMessage)> BanMemberAsync(
        Guid groupId, string targetUserId, string requestingUserId, string? reason)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.BanMembers);

        var group = await _db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
        if (group == null) return (false, "Servidor não encontrado.", null);
        if (group.OwnerId == targetUserId) return (false, "Não é possível banir o dono do servidor.", null);

        var actorName = await _db.Users.AsNoTracking().Where(u => u.Id == requestingUserId).Select(u => u.DisplayName).FirstOrDefaultAsync();
        var targetName = await _db.Users.AsNoTracking().Where(u => u.Id == targetUserId).Select(u => u.DisplayName).FirstOrDefaultAsync() ?? "Usuário";

        var member = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == targetUserId);
        if (member != null) _db.GroupMembers.Remove(member);

        if (!await _db.GroupBans.AnyAsync(b => b.GroupId == groupId && b.UserId == targetUserId))
        {
            _db.GroupBans.Add(new GroupBan
            {
                GroupId = groupId,
                UserId = targetUserId,
                BannedByUserId = requestingUserId,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
            });
        }

        _db.GroupAuditLogs.Add(new GroupAuditLog
        {
            GroupId = groupId,
            TargetUserId = targetUserId,
            TargetDisplayName = targetName,
            ActorUserId = requestingUserId,
            ActorDisplayName = actorName,
            EventType = GroupEventType.Banned,
            Details = string.IsNullOrWhiteSpace(reason) ? "Banido do servidor" : reason.Trim()
        });

        var sysMsg = CreateFarewellSystemMessageIfConfigured(group, targetUserId, targetName, "foi banido(a) do servidor");
        await _db.SaveChangesAsync();
        return (true, null, sysMsg);
    }

    public async Task<bool> UnbanUserAsync(Guid groupId, string targetUserId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.BanMembers);
        var ban = await _db.GroupBans.Include(b => b.User).FirstOrDefaultAsync(b => b.GroupId == groupId && b.UserId == targetUserId);
        if (ban == null) return false;

        var actorName = await _db.Users.AsNoTracking().Where(u => u.Id == requestingUserId).Select(u => u.DisplayName).FirstOrDefaultAsync();
        _db.GroupBans.Remove(ban);
        _db.GroupAuditLogs.Add(new GroupAuditLog
        {
            GroupId = groupId,
            TargetUserId = targetUserId,
            TargetDisplayName = ban.User?.DisplayName ?? "Usuário",
            ActorUserId = requestingUserId,
            ActorDisplayName = actorName,
            EventType = GroupEventType.Unbanned,
            Details = "Desbanido do servidor"
        });
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<List<GroupBanDto>> GetBansAsync(Guid groupId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.BanMembers);
        return await _db.GroupBans.AsNoTracking()
            .Where(b => b.GroupId == groupId)
            .OrderByDescending(b => b.BannedAt)
            .Select(b => new GroupBanDto
            {
                Id = b.Id,
                UserId = b.UserId,
                DisplayName = b.User != null ? b.User.DisplayName : "Usuário",
                Reason = b.Reason,
                BannedAt = b.BannedAt
            })
            .ToListAsync();
    }

    public async Task<(bool Success, GroupInviteDto? Invite, string? Error)> CreateInviteAsync(
        Guid groupId, string requestingUserId, string durationKey, string? customSlug, int? maxUses = null)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageInvites);

        string? normalizedSlug = null;
        if (!string.IsNullOrWhiteSpace(customSlug))
        {
            normalizedSlug = customSlug.Trim().ToLowerInvariant();
            if (!Regex.IsMatch(normalizedSlug, @"^[a-z0-9-]{3,40}$"))
                return (false, null, "A URL personalizada deve ter 3-40 caracteres (apenas letras minúsculas, números e hífen).");

            if (await _db.GroupInvites.AsNoTracking().AnyAsync(i => i.CustomSlug == normalizedSlug))
                return (false, null, "Esta URL personalizada já está em uso.");
        }

        DateTime? expiresAt = durationKey switch
        {
            "2h" => DateTime.UtcNow.AddHours(2),
            "5h" => DateTime.UtcNow.AddHours(5),
            "1d" => DateTime.UtcNow.AddDays(1),
            "3d" => DateTime.UtcNow.AddDays(3),
            "7d" => DateTime.UtcNow.AddDays(7),
            _ => null // permanente
        };

        var invite = new GroupInvite
        {
            GroupId = groupId,
            Code = GenerateInviteCode(),
            CustomSlug = normalizedSlug,
            CreatedByUserId = requestingUserId,
            ExpiresAt = expiresAt,
            MaxUses = maxUses is > 0 ? maxUses : null
        };

        _db.GroupInvites.Add(invite);
        await _db.SaveChangesAsync();

        return (true, new GroupInviteDto
        {
            Id = invite.Id,
            Code = invite.Code,
            CustomSlug = invite.CustomSlug,
            CreatedAt = invite.CreatedAt,
            ExpiresAt = invite.ExpiresAt,
            MaxUses = invite.MaxUses,
            UseCount = invite.UseCount,
            IsRevoked = invite.IsRevoked
        }, null);
    }

    public async Task<List<GroupInviteDto>> GetInvitesAsync(Guid groupId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageInvites);
        return await _db.GroupInvites.AsNoTracking()
            .Where(i => i.GroupId == groupId)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new GroupInviteDto
            {
                Id = i.Id,
                Code = i.Code,
                CustomSlug = i.CustomSlug,
                CreatedAt = i.CreatedAt,
                ExpiresAt = i.ExpiresAt,
                MaxUses = i.MaxUses,
                UseCount = i.UseCount,
                IsRevoked = i.IsRevoked
            })
            .ToListAsync();
    }

    public async Task<bool> RevokeInviteAsync(Guid groupId, Guid inviteId, string requestingUserId)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.ManageInvites);
        var invite = await _db.GroupInvites.FirstOrDefaultAsync(i => i.Id == inviteId && i.GroupId == groupId);
        if (invite == null) return false;

        invite.IsRevoked = true;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<(bool Success, MessageDto? SystemMessage)> LeaveGroupAsync(Guid groupId, string userId)
    {
        var group = await _db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId);
        var member = await _db.GroupMembers.Include(m => m.User).FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId);
        if (group == null || member == null || group.OwnerId == userId)
            return (false, null);

        var targetName = member.User?.DisplayName ?? "Usuário";
        _db.GroupMembers.Remove(member);
        _db.GroupAuditLogs.Add(new GroupAuditLog
        {
            GroupId = groupId,
            TargetUserId = userId,
            TargetDisplayName = targetName,
            EventType = GroupEventType.Left,
            Details = "Saiu do servidor"
        });

        var sysMsg = CreateFarewellSystemMessageIfConfigured(group, userId, targetName, null);
        await _db.SaveChangesAsync();
        return (true, sysMsg);
    }

    public async Task<List<GroupAuditLogDto>> GetAuditLogsAsync(Guid groupId, string requestingUserId, int limit = 50)
    {
        await AssertPermissionAsync(groupId, requestingUserId, GroupPermissions.Administrator);
        return await _db.GroupAuditLogs.AsNoTracking()
            .Where(a => a.GroupId == groupId)
            .OrderByDescending(a => a.OccurredAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(a => new GroupAuditLogDto
            {
                Id = a.Id,
                TargetUserId = a.TargetUserId,
                TargetDisplayName = a.TargetDisplayName,
                ActorDisplayName = a.ActorDisplayName,
                EventType = a.EventType,
                Details = a.Details,
                OccurredAt = a.OccurredAt
            })
            .ToListAsync();
    }

    // ───────── Chat da Call (Item 3) ─────────

    public async Task<bool> SetVoiceRoomChatModeAsync(Guid voiceRoomId, string requestingUserId, bool isPermanent)
    {
        var room = await _db.VoiceRooms.FirstOrDefaultAsync(v => v.Id == voiceRoomId);
        if (room == null) return false;

        await AssertPermissionAsync(room.GroupId, requestingUserId, GroupPermissions.ManageVoiceChat);
        room.IsChatPermanent = isPermanent;
        await _db.SaveChangesAsync();
        return true;
    }

    private MessageDto? CreateFarewellSystemMessageIfConfigured(Group group, string targetUserId, string targetName, string? overrideAction)
    {
        if (!group.SystemChannelId.HasValue) return null;

        string? text;
        if (!string.IsNullOrWhiteSpace(overrideAction))
        {
            text = $"{targetName} {overrideAction}.";
        }
        else if (!string.IsNullOrWhiteSpace(group.FarewellMessageTemplate))
        {
            text = group.FarewellMessageTemplate
                .Replace("{user}", targetName, StringComparison.OrdinalIgnoreCase)
                .Replace("{server}", group.Name, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            return null;
        }

        var msgEntity = new Message
        {
            SenderId = targetUserId,
            ChannelId = group.SystemChannelId.Value,
            EncryptedContent = text,
            Type = MessageType.System,
            Status = MessageStatus.Sent,
            SentAt = DateTime.UtcNow
        };
        _db.Messages.Add(msgEntity);

        return new MessageDto
        {
            Id = msgEntity.Id,
            ChannelId = msgEntity.ChannelId,
            SenderId = targetUserId,
            SenderName = "Sistema",
            EncryptedContent = text,
            Type = MessageType.System,
            SentAt = msgEntity.SentAt
        };
    }

    private async Task AssertPermissionAsync(Guid groupId, string userId, GroupPermissions requiredPermission)
    {
        if (!await HasPermissionAsync(userId, groupId, requiredPermission))
            throw new UnauthorizedAccessException("Você não tem permissão para realizar esta ação no servidor.");
    }

    private static string GenerateInviteCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var buffer = new char[8];
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        return new string(buffer);
    }
}
