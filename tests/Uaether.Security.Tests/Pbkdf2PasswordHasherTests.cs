namespace Uaether.Security.Tests;

public class Pbkdf2PasswordHasherTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new();

    [Fact]
    public void Hash_ReturnsSelfDescribingFormat()
    {
        var hash = _hasher.Hash("correct horse battery staple");
        Assert.StartsWith("pbkdf2$sha256$", hash, StringComparison.Ordinal);
        Assert.Equal(5, hash.Split('$').Length);
    }

    [Fact]
    public void Hash_Verify_RoundTrips()
    {
        const string password = "s3cret-passphrase";
        var hash = _hasher.Hash(password);
        Assert.True(_hasher.Verify(password, hash));
    }

    [Fact]
    public void Hash_Verify_WrongPassword_ReturnsFalse()
    {
        var hash = _hasher.Hash("right-password");
        Assert.False(_hasher.Verify("wrong-password", hash));
    }

    [Fact]
    public void Hash_SamePassword_ProducesDifferentSalt()
    {
        var first = _hasher.Hash("same");
        var second = _hasher.Hash("same");
        Assert.NotEqual(first, second);
        Assert.True(_hasher.Verify("same", first));
        Assert.True(_hasher.Verify("same", second));
    }

    [Fact]
    public void Hash_Verify_MalformedHash_ReturnsFalse()
    {
        Assert.False(_hasher.Verify("x", "not-a-valid-hash"));
        Assert.False(_hasher.Verify("x", "pbkdf2$md5$1$aa$bb"));
    }
}
