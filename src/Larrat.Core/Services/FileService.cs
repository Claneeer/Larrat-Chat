using System.Security.Cryptography;
using Larrat.Core.Data;
using Larrat.Core.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Larrat.Core.Services;

public interface IFileService
{
    long MaxFileSizeBytes { get; }
    Task<FileAttachment> UploadAsync(IFormFile file, string uploaderUserId);
    Task<FileAttachment?> GetByIdAsync(Guid id);
    Task<bool> CanUserAccessFileAsync(string userId, Guid attachmentId);
    bool IsSafeForInlinePreview(string contentType);
    string GetAbsolutePath(FileAttachment attachment);
    Task<bool> VerifyChecksumAsync(Guid attachmentId);
}

public class FileService : IFileService
{
    private const long AbsoluteHardMaxBytes = 150L * 1024 * 1024; // 150 MB
    private static readonly HashSet<string> SafeInlineContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png",
        "image/jpeg",
        "image/jpg",
        "image/webp",
        "image/gif",
        "video/mp4",
        "video/webm",
        "application/pdf"
    };

    private readonly LarratDbContext _db;
    private readonly string _uploadRoot;
    private readonly long _maxFileSizeBytes;
    private bool _rootEnsured;

    public long MaxFileSizeBytes => _maxFileSizeBytes;

    public FileService(LarratDbContext db, IConfiguration config)
    {
        _db = db;
        _uploadRoot = config["FileStorage:UploadRoot"] ?? "uploads";

        var configuredMb = int.TryParse(config["FileStorage:MaxFileSizeMB"], out var mb) ? mb : 25;
        configuredMb = Math.Clamp(configuredMb, 1, 150);
        _maxFileSizeBytes = Math.Min(configuredMb * 1024L * 1024L, AbsoluteHardMaxBytes);
    }

    public async Task<FileAttachment> UploadAsync(IFormFile file, string uploaderUserId)
    {
        if (file.Length <= 0)
            throw new InvalidOperationException("O arquivo está vazio.");

        if (file.Length > _maxFileSizeBytes)
        {
            var limitMb = _maxFileSizeBytes / 1024 / 1024;
            var actualMb = file.Length / 1024.0 / 1024.0;
            throw new InvalidOperationException($"Arquivo excede o limite de {limitMb}MB. Tamanho: {actualMb:F1}MB");
        }

        EnsureRootDirectory();

        var sanitizedExt = SanitizeExtension(Path.GetExtension(file.FileName));
        var storedFileName = Guid.NewGuid().ToString("N") + sanitizedExt;
        var contentType = NormalizeContentType(file.ContentType);
        var category = GetFileCategory(contentType);
        var relativePath = Path.Combine(category.ToString().ToLowerInvariant(), storedFileName);
        var absolutePath = Path.Combine(_uploadRoot, relativePath);

        Directory.CreateDirectory(Path.GetDirectoryName(absolutePath)!);

        string checksum;
        try
        {
            using var sha256 = SHA256.Create();
            await using var fileStream = new FileStream(
                absolutePath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 65536,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var cryptoStream = new CryptoStream(fileStream, sha256, CryptoStreamMode.Write);
            await file.CopyToAsync(cryptoStream);
            await cryptoStream.FlushFinalBlockAsync();
            checksum = Convert.ToHexString(sha256.Hash!).ToLowerInvariant();
        }
        catch
        {
            TryDeleteFile(absolutePath);
            throw;
        }

        var attachment = new FileAttachment
        {
            OriginalFileName = Path.GetFileName(file.FileName),
            StoredFileName = storedFileName,
            ContentType = contentType,
            FileSizeBytes = file.Length,
            UploaderUserId = uploaderUserId,
            StoragePath = relativePath,
            Category = category,
            ChecksumSha256 = checksum
        };

        try
        {
            _db.FileAttachments.Add(attachment);
            await _db.SaveChangesAsync();
            return attachment;
        }
        catch
        {
            TryDeleteFile(absolutePath);
            throw;
        }
    }

    public async Task<FileAttachment?> GetByIdAsync(Guid id)
    {
        return await _db.FileAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == id);
    }

    public async Task<bool> CanUserAccessFileAsync(string userId, Guid attachmentId)
    {
        var attachment = await _db.FileAttachments
            .AsNoTracking()
            .Where(f => f.Id == attachmentId)
            .Select(f => new { f.Id, f.UploaderUserId })
            .FirstOrDefaultAsync();

        if (attachment is null)
            return false;

        if (attachment.UploaderUserId == userId)
            return true;

        var hasChannelAccess = await _db.Messages
            .AsNoTracking()
            .AnyAsync(m =>
                m.AttachmentId == attachmentId &&
                m.ChannelId != null &&
                m.Channel!.Group!.Members.Any(gm => gm.UserId == userId));

        if (hasChannelAccess)
            return true;

        return await _db.Messages
            .AsNoTracking()
            .AnyAsync(m =>
                m.AttachmentId == attachmentId &&
                m.DirectConversationId != null &&
                m.DirectConversation!.Participants.Any(p => p.UserId == userId));
    }

    public bool IsSafeForInlinePreview(string contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return false;

        if (contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            return true;

        return SafeInlineContentTypes.Contains(contentType);
    }

    public string GetAbsolutePath(FileAttachment attachment)
    {
        var fullRoot = Path.GetFullPath(_uploadRoot);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, attachment.StoragePath));

        if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Caminho de arquivo inválido.");

        return fullPath;
    }

    public async Task<bool> VerifyChecksumAsync(Guid attachmentId)
    {
        var attachment = await _db.FileAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == attachmentId);
        if (attachment == null) return false;

        var path = GetAbsolutePath(attachment);
        if (!File.Exists(path)) return false;

        using var sha256 = SHA256.Create();
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 65536,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = Convert.ToHexString(await sha256.ComputeHashAsync(stream)).ToLowerInvariant();
        return hash == attachment.ChecksumSha256;
    }

    private void EnsureRootDirectory()
    {
        if (_rootEnsured) return;
        Directory.CreateDirectory(_uploadRoot);
        _rootEnsured = true;
    }

    private static string SanitizeExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext) || ext.Length > 15)
            return string.Empty;

        var chars = ext.Where(c => char.IsLetterOrDigit(c) || c == '.').ToArray();
        return chars.Length > 0 && chars[0] == '.' ? new string(chars).ToLowerInvariant() : string.Empty;
    }

    private static string NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return "application/octet-stream";

        var clean = contentType.Split(';')[0].Trim().ToLowerInvariant();
        if (clean is "text/html" or "application/xhtml+xml" or "image/svg+xml" or "text/javascript" or "application/javascript")
            return "application/octet-stream";

        return clean;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignora falha ao limpar arquivo temporário
        }
    }

    private static FileCategory GetFileCategory(string contentType)
    {
        if (contentType.StartsWith("image/")) return FileCategory.Image;
        if (contentType.StartsWith("audio/")) return FileCategory.Audio;
        if (contentType.StartsWith("video/")) return FileCategory.Video;
        if (contentType == "application/pdf" || contentType.Contains("document") || contentType.StartsWith("text/"))
            return FileCategory.Document;
        return FileCategory.Other;
    }
}
