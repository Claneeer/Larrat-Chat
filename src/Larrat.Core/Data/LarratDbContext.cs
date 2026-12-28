using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Larrat.Core.Entities;

namespace Larrat.Core.Data;

public class LarratDbContext : IdentityDbContext<ApplicationUser>
{
    public LarratDbContext(DbContextOptions<LarratDbContext> options) : base(options) { }

    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<GroupCustomRole> GroupCustomRoles => Set<GroupCustomRole>();
    public DbSet<GroupBan> GroupBans => Set<GroupBan>();
    public DbSet<GroupInvite> GroupInvites => Set<GroupInvite>();
    public DbSet<GroupAuditLog> GroupAuditLogs => Set<GroupAuditLog>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<VoiceRoom> VoiceRooms => Set<VoiceRoom>();
    public DbSet<VoiceRoomParticipant> VoiceRoomParticipants => Set<VoiceRoomParticipant>();
    public DbSet<VoiceSubRoom> VoiceSubRooms => Set<VoiceSubRoom>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageReaction> MessageReactions => Set<MessageReaction>();
    public DbSet<DirectConversation> DirectConversations => Set<DirectConversation>();
    public DbSet<DirectConversationParticipant> DirectConversationParticipants => Set<DirectConversationParticipant>();
    public DbSet<FileAttachment> FileAttachments => Set<FileAttachment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // ApplicationUser
        builder.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(u => u.StatusMessage).HasMaxLength(200);
            e.Property(u => u.FriendCode).HasMaxLength(24).IsRequired();
            e.Property(u => u.Bio).HasMaxLength(500);
            e.Property(u => u.ProfileBannerUrl).HasMaxLength(500);
            e.HasIndex(u => u.FriendCode).IsUnique();
        });

        // Group
        builder.Entity<Group>(e =>
        {
            e.HasKey(g => g.Id);
            e.Property(g => g.Name).HasMaxLength(100).IsRequired();
            e.Property(g => g.Description).HasMaxLength(500);
            e.Property(g => g.WelcomeMessageTemplate).HasMaxLength(300);
            e.Property(g => g.FarewellMessageTemplate).HasMaxLength(300);
            e.HasOne(g => g.Owner).WithMany().HasForeignKey(g => g.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(g => g.Members).WithOne(m => m.Group).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.Channels).WithOne(c => c.Group).HasForeignKey(c => c.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.VoiceRooms).WithOne(v => v.Group).HasForeignKey(v => v.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.CustomRoles).WithOne(r => r.Group).HasForeignKey(r => r.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.Bans).WithOne(b => b.Group).HasForeignKey(b => b.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.Invites).WithOne(i => i.Group).HasForeignKey(i => i.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(g => g.AuditLogs).WithOne(a => a.Group).HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(g => g.InviteCode).IsUnique();
        });

        // GroupCustomRole
        builder.Entity<GroupCustomRole>(e =>
        {
            e.HasKey(r => r.Id);
            e.Property(r => r.Name).HasMaxLength(60).IsRequired();
            e.Property(r => r.ColorHex).HasMaxLength(16).IsRequired();
        });

        // GroupMember
        builder.Entity<GroupMember>(e =>
        {
            e.HasKey(m => m.Id);
            e.HasIndex(m => new { m.GroupId, m.UserId }).IsUnique();
            e.HasIndex(m => m.UserId);
            e.HasOne(m => m.User).WithMany(u => u.GroupMemberships).HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.CustomRole).WithMany().HasForeignKey(m => m.CustomRoleId).OnDelete(DeleteBehavior.SetNull);
        });

        // GroupBan
        builder.Entity<GroupBan>(e =>
        {
            e.HasKey(b => b.Id);
            e.Property(b => b.Reason).HasMaxLength(300);
            e.HasIndex(b => new { b.GroupId, b.UserId }).IsUnique();
            e.HasOne(b => b.User).WithMany().HasForeignKey(b => b.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // GroupInvite
        builder.Entity<GroupInvite>(e =>
        {
            e.HasKey(i => i.Id);
            e.Property(i => i.Code).HasMaxLength(24).IsRequired();
            e.Property(i => i.CustomSlug).HasMaxLength(60);
            e.HasIndex(i => i.Code).IsUnique();
            e.HasIndex(i => i.CustomSlug).IsUnique();
        });

        // GroupAuditLog
        builder.Entity<GroupAuditLog>(e =>
        {
            e.HasKey(a => a.Id);
            e.Property(a => a.TargetDisplayName).HasMaxLength(100);
            e.Property(a => a.ActorDisplayName).HasMaxLength(100);
            e.Property(a => a.Details).HasMaxLength(400);
            e.HasIndex(a => new { a.GroupId, a.OccurredAt });
        });

        // Channel
        builder.Entity<Channel>(e =>
        {
            e.HasKey(c => c.Id);
            e.Property(c => c.Name).HasMaxLength(100).IsRequired();
            e.HasMany(c => c.Messages).WithOne(m => m.Channel).HasForeignKey(m => m.ChannelId).OnDelete(DeleteBehavior.Cascade);
        });

        // VoiceRoom
        builder.Entity<VoiceRoom>(e =>
        {
            e.HasKey(v => v.Id);
            e.Property(v => v.Name).HasMaxLength(100).IsRequired();
            e.HasMany(v => v.Participants).WithOne(p => p.VoiceRoom).HasForeignKey(p => p.VoiceRoomId).OnDelete(DeleteBehavior.Cascade);
        });

        // VoiceRoomParticipant
        builder.Entity<VoiceRoomParticipant>(e =>
        {
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.VoiceRoomId, p.UserId }).IsUnique();
        });

        // VoiceSubRoom
        builder.Entity<VoiceSubRoom>(e =>
        {
            e.HasKey(v => v.Id);
            e.HasOne(v => v.ParentVoiceRoom).WithMany().HasForeignKey(v => v.ParentVoiceRoomId).OnDelete(DeleteBehavior.Cascade);
        });

        // Message
        builder.Entity<Message>(e =>
        {
            e.HasKey(m => m.Id);
            e.HasIndex(m => new { m.ChannelId, m.SentAt });
            e.HasIndex(m => new { m.DirectConversationId, m.SentAt });
            e.HasIndex(m => new { m.VoiceRoomId, m.SentAt });
            e.HasIndex(m => m.AttachmentId);
            e.HasOne(m => m.Sender).WithMany(u => u.SentMessages).HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(m => m.ReplyToMessage).WithMany().HasForeignKey(m => m.ReplyToMessageId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(m => m.Attachment).WithMany().HasForeignKey(m => m.AttachmentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(m => m.Channel).WithMany(c => c.Messages).HasForeignKey(m => m.ChannelId).OnDelete(DeleteBehavior.Cascade).IsRequired(false);
            e.HasOne(m => m.DirectConversation).WithMany(dc => dc.Messages).HasForeignKey(m => m.DirectConversationId).OnDelete(DeleteBehavior.Cascade).IsRequired(false);
            e.HasOne(m => m.VoiceRoom).WithMany().HasForeignKey(m => m.VoiceRoomId).OnDelete(DeleteBehavior.Cascade).IsRequired(false);
            e.HasMany(m => m.Reactions).WithOne(r => r.Message).HasForeignKey(r => r.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        // MessageReaction
        builder.Entity<MessageReaction>(e =>
        {
            e.HasKey(r => r.Id);
            e.HasIndex(r => new { r.MessageId, r.UserId, r.Emoji }).IsUnique();
        });

        // DirectConversation
        builder.Entity<DirectConversation>(e =>
        {
            e.HasKey(dc => dc.Id);
            e.HasMany(dc => dc.Participants).WithOne(p => p.DirectConversation).HasForeignKey(p => p.DirectConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        // DirectConversationParticipant
        builder.Entity<DirectConversationParticipant>(e =>
        {
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.DirectConversationId, p.UserId }).IsUnique();
            e.HasIndex(p => p.UserId);
            e.HasOne(p => p.User).WithMany(u => u.DirectConversations).HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // FileAttachment
        builder.Entity<FileAttachment>(e =>
        {
            e.HasKey(f => f.Id);
            e.Property(f => f.OriginalFileName).HasMaxLength(500).IsRequired();
            e.Property(f => f.ContentType).HasMaxLength(200).IsRequired();
            e.HasOne(f => f.Uploader).WithMany().HasForeignKey(f => f.UploaderUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
