using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Larrat.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Larrat.Web.Controllers;

/// <summary>
/// Controller para upload/download de arquivos com validação de acesso e Range Requests.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class FilesController : ControllerBase
{
    private readonly IFileService _fileService;
    private readonly ILogger<FilesController> _logger;

    public FilesController(IFileService fileService, ILogger<FilesController> logger)
    {
        _fileService = fileService;
        _logger = logger;
    }

    [HttpPost("upload")]
    [EnableRateLimiting("upload")]
    [RequestSizeLimit(157_286_400)] // Limite rígido validado também em _fileService.MaxFileSizeBytes
    public async Task<IActionResult> Upload([FromForm] IFormFile file)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Nenhum arquivo enviado." });

        if (file.Length > _fileService.MaxFileSizeBytes)
        {
            var limitMb = _fileService.MaxFileSizeBytes / 1024 / 1024;
            return BadRequest(new { error = $"Arquivo excede o limite de {limitMb}MB." });
        }

        try
        {
            var attachment = await _fileService.UploadAsync(file, userId);
            return Ok(new
            {
                id = attachment.Id,
                fileName = attachment.OriginalFileName,
                contentType = attachment.ContentType,
                sizeBytes = attachment.FileSizeBytes,
                category = attachment.Category.ToString(),
                audioDuration = attachment.AudioDurationSeconds,
                imageDimensions = attachment.ImageWidth.HasValue
                    ? new { width = attachment.ImageWidth, height = attachment.ImageHeight }
                    : null
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro no upload de arquivo do usuário {UserId}", userId);
            return StatusCode(500, new { error = "Erro interno no upload." });
        }
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var attachment = await _fileService.GetByIdAsync(id);
        if (attachment is null) return NotFound();

        if (!await _fileService.CanUserAccessFileAsync(userId, id))
            return Forbid();

        var path = _fileService.GetAbsolutePath(attachment);
        if (!System.IO.File.Exists(path)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, attachment.ContentType, attachment.OriginalFileName, enableRangeProcessing: true);
    }

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        var attachment = await _fileService.GetByIdAsync(id);
        if (attachment is null) return NotFound();

        if (!await _fileService.CanUserAccessFileAsync(userId, id))
            return Forbid();

        var path = _fileService.GetAbsolutePath(attachment);
        if (!System.IO.File.Exists(path)) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";

        // Bloqueia renderização inline de tipos perigosos (ex.: HTML/SVG)
        if (!_fileService.IsSafeForInlinePreview(attachment.ContentType))
        {
            return PhysicalFile(path, "application/octet-stream", attachment.OriginalFileName, enableRangeProcessing: true);
        }

        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(path, attachment.ContentType, enableRangeProcessing: true);
    }

    private string? GetUserId()
        => User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
}
