namespace Uaether.Security.Tests;

public sealed class FileCertificateTrustStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _path;
    private readonly FileCertificateTrustStore _store;

    public FileCertificateTrustStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "uaether-trust-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _path = Path.Combine(_tempDir, "cert-trustlist.json");
        _store = new FileCertificateTrustStore(_path);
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
    public void AddPending_AppearsInPendingQueue()
    {
        _store.AddPending("AA:BB:CC", "CN=client-a", "urn:client:a");
        var pending = _store.GetPending();
        Assert.Single(pending);
        Assert.Equal("AA:BB:CC", pending[0].Fingerprint);
        Assert.Equal(CertificateTrustState.Pending, pending[0].State);
    }

    [Fact]
    public void Approve_MarksTrusted()
    {
        _store.AddPending("AA:BB:CC", "CN=client-a", "urn:client:a");
        Assert.False(_store.IsTrusted("AA:BB:CC"));

        Assert.True(_store.Approve("AA:BB:CC"));
        Assert.True(_store.IsTrusted("AA:BB:CC"));
        Assert.Empty(_store.GetPending());
    }

    [Fact]
    public void Reject_MarksNotTrusted()
    {
        _store.AddPending("DD:EE:FF", "CN=client-b", "urn:client:b");
        Assert.True(_store.Reject("DD:EE:FF"));
        Assert.False(_store.IsTrusted("DD:EE:FF"));
        Assert.Empty(_store.GetPending());
    }

    [Fact]
    public void AddPending_ExistingFingerprint_NotDuplicated()
    {
        _store.AddPending("AA:BB:CC", "CN=client-a", "urn:client:a");
        _store.AddPending("AA:BB:CC", "CN=client-a-again", "urn:client:a");
        Assert.Single(_store.GetPending());
    }

    [Fact]
    public void Persistence_ReloadsStates()
    {
        _store.AddPending("11:22:33", "CN=c", "urn:c");
        _store.Approve("11:22:33");

        var reopened = new FileCertificateTrustStore(_path);
        Assert.True(reopened.IsTrusted("11:22:33"));
    }

    [Fact]
    public void Approve_UnknownFingerprint_ReturnsFalse()
    {
        Assert.False(_store.Approve("not-present"));
    }
}
