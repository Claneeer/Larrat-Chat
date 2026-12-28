using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Larrat.Core.Services;

/// <summary>
/// Serviço de criptografia AES-256-GCM em repouso (server-side).
/// A chave por conversa é derivada via HKDF-SHA256 a partir de uma chave mestra dedicada
/// (EncryptionSettings:MasterKey), separada da chave de assinatura JWT.
/// </summary>
public interface IEncryptionService
{
    EncryptedPayload Encrypt(string plainText, string conversationKeyBase64);
    string Decrypt(EncryptedPayload payload, string conversationKeyBase64);
    string DeriveConversationKey(string conversationId);
    string DeriveConversationKey(string masterKey, string conversationId);
}

public class EncryptedPayload
{
    public string CipherText { get; set; } = string.Empty;  // Base64
    public string IV { get; set; } = string.Empty;          // Base64 - 12 bytes para GCM
    public string AuthTag { get; set; } = string.Empty;     // Base64 - 16 bytes GCM tag
}

public class EncryptionService : IEncryptionService
{
    private const int MaxCachedKeys = 2048;
    private static readonly byte[] SaltBytes = SHA256.HashData(Encoding.UTF8.GetBytes("larrat-salt-v1"));

    private readonly string _masterKey;
    private readonly ConcurrentDictionary<string, string> _keyCache = new();

    public EncryptionService(IConfiguration? configuration = null)
    {
        _masterKey = configuration?["EncryptionSettings:MasterKey"]
            ?? configuration?["JwtSettings:SecretKey"]
            ?? string.Empty;
    }

    public string DeriveConversationKey(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(_masterKey))
        {
            throw new InvalidOperationException("EncryptionSettings:MasterKey não configurada.");
        }

        return DeriveConversationKey(_masterKey, conversationId);
    }

    public string DeriveConversationKey(string masterKey, string conversationId)
    {
        var cacheKey = $"{masterKey.Length}:{conversationId}";
        if (_masterKey == masterKey && _keyCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var masterKeyBytes = Encoding.UTF8.GetBytes(masterKey);
        var infoBytes = Encoding.UTF8.GetBytes($"larrat-chat-{conversationId}");

        var derivedKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKeyBytes, 32, SaltBytes, infoBytes);
        var derivedBase64 = Convert.ToBase64String(derivedKey);

        if (_masterKey == masterKey)
        {
            if (_keyCache.Count >= MaxCachedKeys)
            {
                _keyCache.Clear();
            }
            _keyCache[cacheKey] = derivedBase64;
        }

        return derivedBase64;
    }

    public EncryptedPayload Encrypt(string plainText, string conversationKeyBase64)
    {
        var keyBytes = Convert.FromBase64String(conversationKeyBase64);
        var plainBytes = Encoding.UTF8.GetBytes(plainText ?? string.Empty);

        var iv = new byte[12];
        RandomNumberGenerator.Fill(iv);

        var cipherText = new byte[plainBytes.Length];
        var authTag = new byte[16];

        using var aesGcm = new AesGcm(keyBytes, 16);
        aesGcm.Encrypt(iv, plainBytes, cipherText, authTag);

        return new EncryptedPayload
        {
            CipherText = Convert.ToBase64String(cipherText),
            IV = Convert.ToBase64String(iv),
            AuthTag = Convert.ToBase64String(authTag)
        };
    }

    public string Decrypt(EncryptedPayload payload, string conversationKeyBase64)
    {
        var keyBytes = Convert.FromBase64String(conversationKeyBase64);
        var cipherBytes = string.IsNullOrEmpty(payload.CipherText)
            ? Array.Empty<byte>()
            : Convert.FromBase64String(payload.CipherText);
        var iv = Convert.FromBase64String(payload.IV);
        var authTag = Convert.FromBase64String(payload.AuthTag);

        var plainBytes = new byte[cipherBytes.Length];

        using var aesGcm = new AesGcm(keyBytes, 16);
        aesGcm.Decrypt(iv, cipherBytes, authTag, plainBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }
}
