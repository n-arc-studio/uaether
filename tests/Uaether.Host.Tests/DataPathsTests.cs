namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="DataPaths"/> のテスト。Windows サービス（CWD が System32）と AppImage（任意の CWD）で
/// データファイルが意図しない場所に書かれないことを保証する（→ docs/RELEASE.md）。
/// </summary>
public sealed class DataPathsTests
{
    private static string DefaultRoot => Path.Combine(AppContext.BaseDirectory, "data");

    [Fact]
    public void DataRoot_WithoutOverride_IsBaseDirectoryData()
    {
        Assert.Equal(DefaultRoot, DataPaths.DataRoot);
    }

    [Theory]
    [InlineData("audit.db")]
    [InlineData("sub/audit.db")]
    [InlineData(".\\nested\\audit.db")]
    public void Resolve_RelativePath_ResolvesUnderDataRoot(string configured)
    {
        var expected = Path.GetFullPath(Path.Combine(DefaultRoot, configured));

        Assert.Equal(expected, DataPaths.Resolve(configured, "fallback.db"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_WithoutConfiguredValue_UsesFallbackUnderDataRoot(string? configured)
    {
        var expected = Path.GetFullPath(Path.Combine(DefaultRoot, "audit.db"));

        Assert.Equal(expected, DataPaths.Resolve(configured, "audit.db"));
    }

    [Fact]
    public void Resolve_AbsolutePath_IsReturnedUnchanged()
    {
        var absolute = Path.IsPathRooted("/tmp/uaether/audit.db")
            ? "/tmp/uaether/audit.db"
            : Path.Combine(Path.GetPathRoot(AppContext.BaseDirectory)!, "tmp", "uaether", "audit.db");

        Assert.Equal(absolute, DataPaths.Resolve(absolute, "audit.db"));
    }

    [Fact]
    public void Resolve_TrimsSurroundingWhitespace()
    {
        var expected = Path.GetFullPath(Path.Combine(DefaultRoot, "audit.db"));

        Assert.Equal(expected, DataPaths.Resolve($"  {expected}  ", "audit.db"));
    }

    [Fact]
    public void SetDataRoot_RelativePath_ResolvesUnderNewRoot()
    {
        // AppImage とコンテナは Uaether:DataRoot、Windows サービスは ProgramData を渡す（→ docs/RELEASE.md）
        var root = Path.Combine(Path.GetTempPath(), $"uaether-dataroot-{Guid.NewGuid():N}");
        try
        {
            DataPaths.SetDataRoot(root);

            Assert.Equal(root, DataPaths.DataRoot);
            Assert.Equal(Path.Combine(root, "audit.db"), DataPaths.Resolve(null, "audit.db"));
        }
        finally
        {
            DataPaths.SetDataRoot(DefaultRoot);
        }
    }
}
