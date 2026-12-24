using System.Security.Cryptography;

namespace Uaether.Security.Tests;

public sealed class AesGcmSecretProtectorTests : IDisposable
{
    private readonly string _tempDir;

    public AesGcmSecretProtectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "uaether-secret-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
            // クリーンアップ失敗は無視。
        }
    }

    private string CreateKeyFile()
    {
        var path = Path.Combine(_tempDir, "uaether.key");
        File.WriteAllText(path, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        return path;
    }

    [Fact]
    public void Protect_Unprotect_RoundTrips()
    {
        var protector = new AesGcmSecretProtector(CreateKeyFile());
        const string secret = "mqtt://user:pa55w0rd@broker:8883";
        var protectedValue = protector.Protect(secret);
        Assert.True(protector.IsProtected(protectedValue));
        Assert.Equal(secret, protector.Unprotect(protectedValue));
    }

    [Fact]
    public void Protect_OutputContainsNoPlaintext()
    {
        var protector = new AesGcmSecretProtector(CreateKeyFile());
        const string secret = "super-secret-token-12345";
        var protectedValue = protector.Protect(secret);
        Assert.DoesNotContain(secret, protectedValue, StringComparison.Ordinal);
    }

    [Fact]
    public void Protect_SameInput_ProducesDifferentCiphertext()
    {
        var protector = new AesGcmSecretProtector(CreateKeyFile());
        Assert.NotEqual(protector.Protect("same"), protector.Protect("same"));
    }

    [Fact]
    public void Unprotect_WrongKey_Throws()
    {
        var protector = new AesGcmSecretProtector(CreateKeyFile());
        var protectedValue = protector.Protect("value");

        var other = new AesGcmSecretProtector(CreateKeyFile());
        Assert.Throws<SecretProtectionException>(() => other.Unprotect(protectedValue));
    }

    [Fact]
    public void Protect_MissingKeyFile_Throws()
    {
        var path = Path.Combine(_tempDir, "missing.key");
        var protector = new AesGcmSecretProtector(path);
        Assert.Throws<SecretProtectionException>(() => protector.Protect("value"));
    }

    [Fact]
    public void Unprotect_UnprotectedValue_Throws()
    {
        var protector = new AesGcmSecretProtector(CreateKeyFile());
        Assert.Throws<SecretProtectionException>(() => protector.Unprotect("plain text"));
    }
}
