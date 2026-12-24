using System.Security.Cryptography;

namespace Uaether.Security.Tests;

public sealed class FileSecretStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storePath;
    private readonly FileSecretStore _store;

    public FileSecretStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "uaether-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _storePath = Path.Combine(_tempDir, "secrets.json");
        var keyPath = Path.Combine(_tempDir, "uaether.key");
        File.WriteAllText(keyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        _store = new FileSecretStore(_storePath, new AesGcmSecretProtector(keyPath));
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

    [Fact]
    public void SetSecret_TryGet_RoundTrips()
    {
        _store.SetSecret("broker.password", "hunter2");
        Assert.True(_store.TryGet("broker.password", out var plaintext));
        Assert.Equal("hunter2", plaintext);
    }

    [Fact]
    public void SetSecret_FileOnDiskContainsNoPlaintext()
    {
        const string secret = "plaintext-should-not-appear";
        _store.SetSecret("conn.secret", secret);

        var raw = File.ReadAllText(_storePath);
        Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
    }

    [Fact]
    public void TryGetMasked_ReturnsMask_NotPlaintext()
    {
        _store.SetSecret("conn.secret", "topsecretvalue");
        Assert.True(_store.TryGetMasked("conn.secret", out var masked));
        Assert.Equal(FileSecretStore.Mask, masked);
        Assert.DoesNotContain("topsecretvalue", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void GetNames_ListsNamesWithoutValues()
    {
        _store.SetSecret("a", "1");
        _store.SetSecret("b", "2");
        var names = _store.GetNames();
        Assert.Equal(2, names.Count);
        Assert.Contains("a", names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("b", names, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Remove_DeletesSecret()
    {
        _store.SetSecret("gone", "x");
        Assert.True(_store.Remove("gone"));
        Assert.False(_store.TryGet("gone", out _));
        Assert.False(_store.Remove("gone"));
    }

    [Fact]
    public void Persistence_ReloadsEncryptedValues()
    {
        _store.SetSecret("persist", "value123");

        // 同じファイルを別のストアインスタンスで開き直して復号できること。
        var keyPath = Path.Combine(_tempDir, "uaether.key");
        var reopened = new FileSecretStore(_storePath, new AesGcmSecretProtector(keyPath));
        Assert.True(reopened.TryGet("persist", out var plaintext));
        Assert.Equal("value123", plaintext);
    }
}
