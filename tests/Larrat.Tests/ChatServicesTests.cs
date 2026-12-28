using Larrat.Core.Data;
using Larrat.Core.Entities;
using Larrat.Core.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Larrat.Tests;

public class ChatServicesTests
{
    private static LarratDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<LarratDbContext>()
            .UseInMemoryDatabase($"larrat-test-{Guid.NewGuid():N}")
            .Options;

        return new LarratDbContext(options);
    }

    [Fact]
    public async Task GroupService_CreateGroup_SetsMembershipCorrectly()
    {
        await using var db = CreateDbContext();
        db.Users.Add(new ApplicationUser { Id = "owner-1", DisplayName = "Owner", UserName = "owner" });
        db.Users.Add(new ApplicationUser { Id = "outsider-1", DisplayName = "Outsider", UserName = "outsider" });
        await db.SaveChangesAsync();

        var groupService = new GroupService(db);
        var group = await groupService.CreateGroupAsync("owner-1", "Equipe", "Grupo de teste");
        var defaultChannelId = group.Channels.First().Id;

        Assert.True(await groupService.IsUserInGroupAsync("owner-1", group.Id));
        Assert.True(await groupService.IsUserInChannelAsync("owner-1", defaultChannelId));
        Assert.False(await groupService.IsUserInGroupAsync("outsider-1", group.Id));
        Assert.False(await groupService.IsUserInChannelAsync("outsider-1", defaultChannelId));
    }

    [Fact]
    public async Task MessageService_SendPaginateReactEditAndDelete_WorksAsExpected()
    {
        await using var db = CreateDbContext();
        db.Users.Add(new ApplicationUser { Id = "u1", DisplayName = "Alice", UserName = "alice" });
        db.Users.Add(new ApplicationUser { Id = "u2", DisplayName = "Bob", UserName = "bob" });
        await db.SaveChangesAsync();

        var groupService = new GroupService(db);
        var messageService = new MessageService(db);

        var group = await groupService.CreateGroupAsync("u1", "Chat");
        var channelId = group.Channels.First().Id;

        var m1 = await messageService.SendChannelMessageDtoAsync("u1", channelId, "c1", "iv1", "tag1");
        await Task.Delay(5);
        var m2 = await messageService.SendChannelMessageDtoAsync("u1", channelId, "c2", "iv2", "tag2");

        var latest = await messageService.GetChannelMessagesDtoAsync(channelId, beforeSentAt: null, pageSize: 1);
        Assert.Single(latest);
        Assert.Equal(m2.Id, latest[0].Id);

        var older = await messageService.GetChannelMessagesDtoAsync(channelId, beforeSentAt: latest[0].SentAt, pageSize: 1);
        Assert.Single(older);
        Assert.Equal(m1.Id, older[0].Id);

        await messageService.AddReactionAsync(m2.Id, "u2", "👍");
        var withReaction = await messageService.GetChannelMessagesDtoAsync(channelId, beforeSentAt: null, pageSize: 1);
        Assert.Single(withReaction[0].Reactions);

        Assert.True(await messageService.EditMessageAsync(m2.Id, "u1", "c2-edit", "iv2", "tag2"));
        Assert.False(await messageService.EditMessageAsync(m2.Id, "u2", "hacked", "iv2", "tag2"));

        Assert.False(await messageService.DeleteMessageAsync(m2.Id, "u2"));
        Assert.True(await messageService.DeleteMessageAsync(m2.Id, "u1"));
    }
}
