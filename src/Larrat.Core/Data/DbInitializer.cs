using System.Security.Cryptography;
using Larrat.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Larrat.Core.Data;

public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, bool isDevelopment = false)
    {
        var dbContext = services.GetRequiredService<LarratDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();

        if (dbContext.Database.IsSqlite())
        {
            await dbContext.Database.EnsureCreatedAsync();
            await dbContext.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        }
        else
        {
            await EnsureDatabaseExistsAsync(dbContext);
            await dbContext.Database.MigrateAsync();
        }

        foreach (var roleName in new[] { "User", "Admin" })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }
        }

        // Backfill de FriendCode para usuários existentes sem código
        var usersWithoutCode = await dbContext.Users
            .Where(u => string.IsNullOrEmpty(u.FriendCode))
            .ToListAsync();
        if (usersWithoutCode.Count > 0)
        {
            foreach (var u in usersWithoutCode)
            {
                u.FriendCode = GenerateFriendCode();
            }
            await dbContext.SaveChangesAsync();
        }

        if (!isDevelopment)
        {
            return;
        }

        var seedUsers = new[]
        {
            new
            {
                Email = "Larrat@example.com",
                UserName = "Larrat@example.com",
                DisplayName = "Larrat",
                Password = "senha123",
                Role = "User",
                Bio = "Criador do servidor Larrat Geral. Fale comigo pelo código de identificação!",
                Banner = "linear-gradient(135deg, #1a1a1a 0%, #F5C518 100%)"
            },
            new
            {
                Email = "example@larrat.com",
                UserName = "example@larrat.com",
                DisplayName = "Example",
                Password = "senha321",
                Role = "User",
                Bio = "Conta de teste do Larrat Chat.",
                Banner = "linear-gradient(135deg, #0D0D0D 0%, #3A3A3A 60%, #D4A813 100%)"
            }
        };

        foreach (var seedUser in seedUsers)
        {
            var existingUser = await userManager.FindByEmailAsync(seedUser.Email);

            if (existingUser is null)
            {
                var user = new ApplicationUser
                {
                    UserName = seedUser.UserName,
                    Email = seedUser.Email,
                    DisplayName = seedUser.DisplayName,
                    EmailConfirmed = true,
                    Status = UserStatus.Offline,
                    CreatedAt = DateTime.UtcNow,
                    FriendCode = GenerateFriendCode(),
                    Bio = seedUser.Bio,
                    ProfileBannerUrl = seedUser.Banner
                };

                var result = await userManager.CreateAsync(user, seedUser.Password);
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Falha ao criar usuário {seedUser.Email}: {string.Join(", ", result.Errors.Select(e => e.Description))}");
                }

                if (!string.IsNullOrWhiteSpace(seedUser.Role))
                {
                    await userManager.AddToRoleAsync(user, seedUser.Role);
                }
            }
        }

        const string defaultGroupName = "Larrat Geral";
        var groupExists = await dbContext.Groups.AnyAsync(g => g.Name == defaultGroupName);
        if (!groupExists)
        {
            var owner = await userManager.FindByEmailAsync("Larrat@example.com");
            var member = await userManager.FindByEmailAsync("example@larrat.com");

            if (owner is null || member is null)
            {
                return;
            }

            var generalChannel = new Channel { Name = "geral", IsDefault = true, Position = 0 };
            var tipsChannel = new Channel { Name = "dicas", Position = 1 };
            var adminRole = new GroupCustomRole
            {
                Name = "Administrador",
                ColorHex = "#F5C518",
                IsAdministrator = true,
                Permissions = GroupPermissions.Administrator,
                Position = 0
            };
            var modRole = new GroupCustomRole
            {
                Name = "Moderador",
                ColorHex = "#3BA55C",
                IsAdministrator = false,
                Permissions = GroupPermissions.KickMembers | GroupPermissions.BanMembers | GroupPermissions.ManageMessages | GroupPermissions.ManageVoiceChat,
                Position = 1
            };
            var memberRole = new GroupCustomRole
            {
                Name = "Membro",
                ColorHex = "#B8B8B8",
                IsAdministrator = false,
                Permissions = GroupPermissions.None,
                Position = 2,
                IsDefault = true
            };

            var inviteCode = GenerateInviteCode();
            var defaultGroup = new Group
            {
                Name = defaultGroupName,
                Description = "Grupo principal de demonstração do Larrat Chat.",
                OwnerId = owner.Id,
                InviteCode = inviteCode,
                SystemChannelId = generalChannel.Id,
                WelcomeMessageTemplate = "Bem-vindo(a), {user}, ao servidor {server}!",
                FarewellMessageTemplate = "{user} saiu do servidor {server}.",
                CustomRoles = { adminRole, modRole, memberRole },
                Members =
                {
                    new GroupMember { UserId = owner.Id, Role = GroupRole.Owner, CustomRoleId = adminRole.Id },
                    new GroupMember { UserId = member.Id, Role = GroupRole.Member, CustomRoleId = memberRole.Id }
                },
                Channels = { generalChannel, tipsChannel },
                VoiceRooms =
                {
                    new VoiceRoom { Name = "Voz Geral", Position = 0, MaxParticipants = 8, IsChatPermanent = false }
                },
                Invites =
                {
                    new GroupInvite
                    {
                        Code = inviteCode,
                        CustomSlug = "larrat-geral",
                        CreatedByUserId = owner.Id,
                        ExpiresAt = null
                    }
                },
                AuditLogs =
                {
                    new GroupAuditLog
                    {
                        TargetUserId = owner.Id,
                        TargetDisplayName = owner.DisplayName,
                        EventType = GroupEventType.Joined,
                        Details = "Criou o servidor"
                    },
                    new GroupAuditLog
                    {
                        TargetUserId = member.Id,
                        TargetDisplayName = member.DisplayName,
                        EventType = GroupEventType.Joined,
                        Details = "Entrou no servidor inicial"
                    }
                }
            };

            dbContext.Groups.Add(defaultGroup);
            await dbContext.SaveChangesAsync();
        }
    }

    private static async Task EnsureDatabaseExistsAsync(LarratDbContext dbContext)
    {
        var connectionString = dbContext.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        var databaseName = builder.Database;
        if (string.IsNullOrWhiteSpace(databaseName) || databaseName.Equals("postgres", StringComparison.OrdinalIgnoreCase))
            return;

        builder.Database = "postgres";
        await using var adminConnection = new Npgsql.NpgsqlConnection(builder.ConnectionString);
        await adminConnection.OpenAsync();

        await using var command = adminConnection.CreateCommand();
        command.CommandText = @"SELECT 1 FROM pg_database WHERE datname = @databaseName;";
        command.Parameters.AddWithValue("@databaseName", databaseName);

        var exists = await command.ExecuteScalarAsync();
        if (exists is null)
        {
            await using var createCommand = adminConnection.CreateCommand();
            createCommand.CommandText = $"CREATE DATABASE \"{databaseName}\";";
            await createCommand.ExecuteNonQueryAsync();
        }
    }

    public static string GenerateInviteCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var buffer = new char[8];
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        return new string(buffer);
    }

    public static string GenerateFriendCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var p1 = new char[4];
        var p2 = new char[4];
        for (int i = 0; i < 4; i++)
        {
            p1[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
            p2[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }
        return $"LR-{new string(p1)}-{new string(p2)}";
    }
}
