using Larrat.Core.Data;
using Larrat.Core.Entities;
using Larrat.Core.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Larrat.Tests;

public class NewFeaturesTests
{
    private static LarratDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<LarratDbContext>()
            .UseInMemoryDatabase($"larrat-feat-{Guid.NewGuid():N}")
            .Options;
        return new LarratDbContext(options);
    }

    [Fact]
    public async Task SearchUsersSmart_EmptyQueryReturnsEmpty_AndPrioritizesGroupThenFof()
    {
        await using var db = CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "me", DisplayName = "Eu", UserName = "me", FriendCode = "LR-AAAA-0001" },
            new ApplicationUser { Id = "peer", DisplayName = "Ana Grupo", UserName = "anag", FriendCode = "LR-AAAA-0002" },
            new ApplicationUser { Id = "fof", DisplayName = "Bruno FOF", UserName = "brunof", FriendCode = "LR-AAAA-0003" },
            new ApplicationUser { Id = "stranger", DisplayName = "Carlos Outro", UserName = "carlosc", FriendCode = "LR-AAAA-0004" }
        );
        await db.SaveChangesAsync();

        var groupService = new GroupService(db);
        var myGroup = await groupService.CreateGroupAsync("me", "Meu Grupo");
        await groupService.AddMemberAsync(myGroup.Id, "peer", "me");

        // peer e fof compartilham um grupo separado -> fof é amigo de amigo
        var peerGroup = await groupService.CreateGroupAsync("peer", "Grupo da Ana");
        await groupService.AddMemberAsync(peerGroup.Id, "fof", "peer");

        // Busca vazia NÃO deve listar todos os usuários
        var empty = await groupService.SearchUsersSmartAsync("", "me");
        Assert.Empty(empty);

        // Todos contêm "o" no DisplayName: Ana Grupo (1), Bruno FOF (2), Carlos Outro (3)
        var results = await groupService.SearchUsersSmartAsync("o", "me");
        Assert.Equal(3, results.Count);
        Assert.Equal("peer", results[0].Id);
        Assert.Equal("No seu grupo", results[0].RelationLabel);
        Assert.Equal("fof", results[1].Id);
        Assert.Equal("Amigo de amigo", results[1].RelationLabel);
        Assert.Equal("stranger", results[2].Id);
        Assert.Equal("Usuário", results[2].RelationLabel);

        // Busca por FriendCode ou link /u/...
        var byCode = await groupService.FindUserByFriendCodeAsync("LR-AAAA-0004", "me");
        Assert.NotNull(byCode);
        Assert.Equal("stranger", byCode!.Id);

        var byLink = await groupService.FindUserByFriendCodeAsync("https://larrat.local/u/LR-AAAA-0003", "me");
        Assert.NotNull(byLink);
        Assert.Equal("fof", byLink!.Id);
    }

    [Fact]
    public async Task ServerSettings_RolesBanInvitesAndAuditLog_WorkCorrectly()
    {
        await using var db = CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "owner", DisplayName = "Dono", UserName = "dono", FriendCode = "LR-1111-1111" },
            new ApplicationUser { Id = "u1", DisplayName = "Membro1", UserName = "m1", FriendCode = "LR-2222-2222" },
            new ApplicationUser { Id = "u2", DisplayName = "Membro2", UserName = "m2", FriendCode = "LR-3333-3333" }
        );
        await db.SaveChangesAsync();

        var groupService = new GroupService(db);
        var group = await groupService.CreateGroupAsync("owner", "Servidor Teste");

        // Cria cargo moderador com Kick/Ban
        var modRole = await groupService.CreateRoleAsync(
            group.Id, "owner", "Mod", "#3BA55C", isAdmin: false,
            GroupPermissions.KickMembers | GroupPermissions.BanMembers | GroupPermissions.ManageVoiceChat);

        // Cria convite temporário 2h com URL personalizada
        var (ok, invite, err) = await groupService.CreateInviteAsync(group.Id, "owner", "2h", "srv-teste");
        Assert.True(ok, err);
        Assert.NotNull(invite);
        Assert.NotNull(invite!.ExpiresAt);
        Assert.Equal("srv-teste", invite.CustomSlug);

        // Entra via custom slug
        var join = await groupService.JoinGroupByInviteOrSlugAsync("u1", "/invite/srv-teste");
        Assert.True(join.Success);
        Assert.NotNull(join.SystemMessage);

        // Atribui cargo e verifica permissão
        Assert.True(await groupService.AssignMemberRoleAsync(group.Id, "u1", modRole.Id, "owner"));
        Assert.True(await groupService.HasPermissionAsync("u1", group.Id, GroupPermissions.KickMembers));
        Assert.False(await groupService.HasPermissionAsync("u1", group.Id, GroupPermissions.ManageRoles));

        // Bane u2 e impede reentrada pelo convite
        var banRes = await groupService.BanMemberAsync(group.Id, "u2", "owner", "Spam");
        Assert.True(banRes.Success);
        var blockedJoin = await groupService.JoinGroupByInviteOrSlugAsync("u2", invite.Code);
        Assert.False(blockedJoin.Success);

        // Desbane u2 e permite entrar
        Assert.True(await groupService.UnbanUserAsync(group.Id, "u2", "owner"));
        var unblockedJoin = await groupService.JoinGroupByInviteOrSlugAsync("u2", invite.Code);
        Assert.True(unblockedJoin.Success);

        // Registro de auditoria deve conter as ações
        var logs = await groupService.GetAuditLogsAsync(group.Id, "owner");
        Assert.Contains(logs, l => l.EventType == GroupEventType.Joined && l.TargetUserId == "u1");
        Assert.Contains(logs, l => l.EventType == GroupEventType.Banned && l.TargetUserId == "u2");
        Assert.Contains(logs, l => l.EventType == GroupEventType.Unbanned && l.TargetUserId == "u2");
    }

    [Fact]
    public async Task VoiceRoomChatMode_OnlyAdminOrPermissionCanChange_AndPermanentPersists()
    {
        await using var db = CreateDbContext();
        db.Users.AddRange(
            new ApplicationUser { Id = "owner", DisplayName = "Dono", UserName = "dono", FriendCode = "LR-7777-7777" },
            new ApplicationUser { Id = "member", DisplayName = "Comum", UserName = "comum", FriendCode = "LR-8888-8888" }
        );
        await db.SaveChangesAsync();

        var groupService = new GroupService(db);
        var messageService = new MessageService(db);
        var group = await groupService.CreateGroupAsync("owner", "Call Server");
        await groupService.AddMemberAsync(group.Id, "member", "owner");
        var roomId = group.VoiceRooms.First().Id;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            groupService.SetVoiceRoomChatModeAsync(roomId, "member", true));

        Assert.True(await groupService.SetVoiceRoomChatModeAsync(roomId, "owner", true));

        var msg = await messageService.SendVoiceRoomMessageDtoAsync("owner", roomId, "cipher", "iv", "tag", senderIsAdmin: true);
        Assert.True(msg.SenderIsAdmin);

        var loaded = await messageService.GetVoiceRoomMessagesDtoAsync(roomId);
        Assert.Single(loaded);
        Assert.Equal(msg.Id, loaded[0].Id);
    }
}
