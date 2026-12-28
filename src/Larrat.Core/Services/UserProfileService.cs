using Larrat.Core.Data;
using Larrat.Core.DTOs;
using Larrat.Core.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Larrat.Core.Services;

public interface IUserProfileService
{
    Task<UserProfileDto?> GetProfileAsync(string userId);
    Task<UserSummaryDto?> GetMiniProfileAsync(string targetUserId);
    Task<(bool Success, string? Error)> UpdateProfileAsync(string userId, string displayName, string? bio, string? statusMessage, string? profileBannerUrl);
    Task<(bool Success, string? Error)> ChangePasswordAsync(string userId, string currentPassword, string newPassword);
    Task<string> GenerateUniqueFriendCodeAsync();
}

public class UserProfileService : IUserProfileService
{
    private readonly LarratDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public UserProfileService(LarratDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public async Task<UserProfileDto?> GetProfileAsync(string userId)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserProfileDto
            {
                Id = u.Id,
                DisplayName = u.DisplayName,
                UserName = u.UserName,
                Email = u.Email,
                AvatarUrl = u.AvatarUrl,
                StatusMessage = u.StatusMessage,
                FriendCode = u.FriendCode,
                Bio = u.Bio,
                ProfileBannerUrl = u.ProfileBannerUrl
            })
            .FirstOrDefaultAsync();

        return user;
    }

    public async Task<UserSummaryDto?> GetMiniProfileAsync(string targetUserId)
    {
        return await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == targetUserId)
            .Select(u => new UserSummaryDto
            {
                Id = u.Id,
                DisplayName = u.DisplayName,
                UserName = u.UserName,
                AvatarUrl = u.AvatarUrl,
                FriendCode = u.FriendCode,
                Bio = u.Bio,
                ProfileBannerUrl = u.ProfileBannerUrl,
                StatusMessage = u.StatusMessage,
                Status = u.Status
            })
            .FirstOrDefaultAsync();
    }

    public async Task<(bool Success, string? Error)> UpdateProfileAsync(
        string userId,
        string displayName,
        string? bio,
        string? statusMessage,
        string? profileBannerUrl)
    {
        var trimmedName = displayName?.Trim() ?? string.Empty;
        if (trimmedName.Length < 2 || trimmedName.Length > 100)
            return (false, "O nome de exibição deve ter entre 2 e 100 caracteres.");

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
            return (false, "Usuário não encontrado.");

        user.DisplayName = trimmedName;
        user.Bio = string.IsNullOrWhiteSpace(bio) ? null : bio.Trim()[..Math.Min(bio.Trim().Length, 500)];
        user.StatusMessage = string.IsNullOrWhiteSpace(statusMessage) ? null : statusMessage.Trim()[..Math.Min(statusMessage.Trim().Length, 200)];
        user.ProfileBannerUrl = NormalizeBanner(profileBannerUrl);

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return (false, string.Join(" ", result.Errors.Select(e => e.Description)));

        return (true, null);
    }

    public async Task<(bool Success, string? Error)> ChangePasswordAsync(
        string userId,
        string currentPassword,
        string newPassword)
    {
        if (string.IsNullOrWhiteSpace(currentPassword))
            return (false, "Informe a senha atual.");

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            return (false, "A nova senha deve ter pelo menos 6 caracteres.");

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
            return (false, "Usuário não encontrado.");

        var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            var msg = result.Errors.Any(e => e.Code == "PasswordMismatch")
                ? "A senha atual está incorreta."
                : string.Join(" ", result.Errors.Select(e => e.Description));
            return (false, msg);
        }

        return (true, null);
    }

    public async Task<string> GenerateUniqueFriendCodeAsync()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            var candidate = DbInitializer.GenerateFriendCode();
            var exists = await _db.Users.AsNoTracking().AnyAsync(u => u.FriendCode == candidate);
            if (!exists)
                return candidate;
        }

        return $"LR-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    private static string? NormalizeBanner(string? banner)
    {
        if (string.IsNullOrWhiteSpace(banner))
            return null;

        var value = banner.Trim();
        // Aceita gradientes seguros, URLs http(s) ou caminhos locais /api/files/...
        if (value.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("/api/files/", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            (value.StartsWith('#') && value.Length <= 9))
        {
            return value[..Math.Min(value.Length, 500)];
        }

        return null;
    }
}
