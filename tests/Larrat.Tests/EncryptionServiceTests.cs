using System.Security.Cryptography;
using Larrat.Core.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Larrat.Tests;

public class EncryptionServiceTests
{
    private static EncryptionService CreateService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EncryptionSettings:MasterKey"] = "TestMasterKey_ForUnitTests_32_Chars_Long"
            })
            .Build();

        return new EncryptionService(config);
    }

    [Fact]
    public void EncryptDecrypt_RoundTrip_ReturnsOriginalText()
    {
        var service = CreateService();
        var key = service.DeriveConversationKey("channel-123");
        var original = "Olá, Larrat Chat! 🚀 Mensagem com acentuação.";

        var encrypted = service.Encrypt(original, key);
        var decrypted = service.Decrypt(encrypted, key);

        Assert.Equal(original, decrypted);
        Assert.NotEqual(original, encrypted.CipherText);
    }

    [Fact]
    public void EncryptDecrypt_EmptyString_WorksWithoutException()
    {
        var service = CreateService();
        var key = service.DeriveConversationKey("channel-empty");

        var encrypted = service.Encrypt(string.Empty, key);
        var decrypted = service.Decrypt(encrypted, key);

        Assert.Equal(string.Empty, decrypted);
    }

    [Fact]
    public void Decrypt_TamperedAuthTag_ThrowsAuthenticationTagMismatch()
    {
        var service = CreateService();
        var key = service.DeriveConversationKey("channel-tamper");
        var encrypted = service.Encrypt("segredo", key);

        var tagBytes = Convert.FromBase64String(encrypted.AuthTag);
        tagBytes[0] ^= 0xFF;
        encrypted.AuthTag = Convert.ToBase64String(tagBytes);

        Assert.Throws<AuthenticationTagMismatchException>(() => service.Decrypt(encrypted, key));
    }

    [Fact]
    public void DeriveConversationKey_IsDeterministicAndIsolated()
    {
        var service = CreateService();
        var keyA1 = service.DeriveConversationKey("conv-A");
        var keyA2 = service.DeriveConversationKey("conv-A");
        var keyB = service.DeriveConversationKey("conv-B");

        Assert.Equal(keyA1, keyA2);
        Assert.NotEqual(keyA1, keyB);
    }
}
