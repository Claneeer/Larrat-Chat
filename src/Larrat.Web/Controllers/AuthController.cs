using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Larrat.Core.Data;
using Larrat.Core.Entities;
using Larrat.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Larrat.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ITokenService _tokenService;
    private readonly IUserProfileService _profileService;
    private readonly IConfiguration _config;
    private readonly LarratDbContext _db;
    private readonly IWebHostEnvironment _env;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ITokenService tokenService,
        IUserProfileService profileService,
        IConfiguration config,
        LarratDbContext db,
        IWebHostEnvironment env)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _profileService = profileService;
        _config = config;
        _db = db;
        _env = env;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return BadRequest(new { error = "E-mail e senha são obrigatórios." });

        var user = await _userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
            return Unauthorized(new { error = "E-mail ou senha incorretos." });

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
            return StatusCode(429, new { error = "Conta temporariamente bloqueada por excesso de tentativas. Tente novamente mais tarde." });

        if (!result.Succeeded)
            return Unauthorized(new { error = "E-mail ou senha incorretos." });

        await _signInManager.SignInAsync(user, isPersistent: true);
        var (accessToken, refreshToken) = await IssueTokensAsync(user);

        return Ok(new
        {
            accessToken,
            refreshToken,
            user = new
            {
                id = user.Id,
                displayName = user.DisplayName,
                email = user.Email,
                avatarUrl = user.AvatarUrl
            }
        });
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.DisplayName) ||
            string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.UserName) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { error = "Todos os campos são obrigatórios." });
        }

        var user = new ApplicationUser
        {
            UserName = request.UserName.Trim(),
            Email = request.Email.Trim(),
            DisplayName = request.DisplayName.Trim(),
            FriendCode = await _profileService.GenerateUniqueFriendCodeAsync(),
            Status = UserStatus.Online,
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)) });
        }

        await _userManager.AddToRoleAsync(user, "User");

        if (_env.IsDevelopment())
        {
            var defaultGroup = await _db.Groups.FirstOrDefaultAsync(g => g.Name == "Larrat Geral");
            if (defaultGroup is not null)
            {
                _db.GroupMembers.Add(new GroupMember
                {
                    GroupId = defaultGroup.Id,
                    UserId = user.Id,
                    Role = GroupRole.Member
                });
                await _db.SaveChangesAsync();
            }
        }

        await _signInManager.SignInAsync(user, isPersistent: true);
        var (accessToken, refreshToken) = await IssueTokensAsync(user);

        return Ok(new
        {
            accessToken,
            refreshToken,
            user = new
            {
                id = user.Id,
                displayName = user.DisplayName,
                email = user.Email,
                avatarUrl = user.AvatarUrl
            }
        });
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.AccessToken) || string.IsNullOrWhiteSpace(request.RefreshToken))
            return BadRequest(new { error = "Tokens inválidos." });

        var principal = _tokenService.GetPrincipalFromExpiredToken(request.AccessToken);
        var userId = principal?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized(new { error = "Token inválido." });

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null ||
            string.IsNullOrEmpty(user.RefreshTokenHash) ||
            user.RefreshTokenExpiresAt is null ||
            user.RefreshTokenExpiresAt <= DateTime.UtcNow)
        {
            return Unauthorized(new { error = "Refresh token expirado ou inválido." });
        }

        var providedHash = _tokenService.HashRefreshToken(request.RefreshToken);
        if (!string.Equals(user.RefreshTokenHash, providedHash, StringComparison.Ordinal))
            return Unauthorized(new { error = "Refresh token inválido." });

        await _signInManager.SignInAsync(user, isPersistent: true);
        var (newAccessToken, newRefreshToken) = await IssueTokensAsync(user);

        return Ok(new
        {
            accessToken = newAccessToken,
            refreshToken = newRefreshToken
        });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (!string.IsNullOrEmpty(userId))
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is not null)
            {
                user.RefreshTokenHash = null;
                user.RefreshTokenExpiresAt = null;
                user.Status = UserStatus.Offline;
                user.LastSeenAt = DateTime.UtcNow;
                await _userManager.UpdateAsync(user);
            }
        }

        await _signInManager.SignOutAsync();
        return Ok(new { ok = true });
    }

    [HttpGet("token")]
    [Authorize]
    public async Task<IActionResult> GetShortLivedToken()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
            return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var accessToken = _tokenService.GenerateAccessToken(user, roles);
        return Ok(new { accessToken });
    }

    private async Task<(string accessToken, string refreshToken)> IssueTokensAsync(ApplicationUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var accessToken = _tokenService.GenerateAccessToken(user, roles);
        var refreshToken = _tokenService.GenerateRefreshToken();

        var refreshDays = int.TryParse(_config["JwtSettings:RefreshTokenExpiryDays"], out var days) ? days : 30;
        user.RefreshTokenHash = _tokenService.HashRefreshToken(refreshToken);
        user.RefreshTokenExpiresAt = DateTime.UtcNow.AddDays(refreshDays);
        user.Status = UserStatus.Online;
        user.LastSeenAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        return (accessToken, refreshToken);
    }

    public sealed record LoginRequest(string Email, string Password);
    public sealed record RegisterRequest(string DisplayName, string Email, string UserName, string Password);
    public sealed record RefreshRequest(string AccessToken, string RefreshToken);
}
