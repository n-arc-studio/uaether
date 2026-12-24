namespace Uaether.Security.Tests;

public class InMemoryAuthorizationServiceTests
{
    private static InMemoryAuthorizationService CreateService()
    {
        var roles = new[]
        {
            new Role { Id = "anonymous", Permissions = new HashSet<PermissionType> { PermissionType.Read } },
            new Role { Id = "operator", Permissions = new HashSet<PermissionType> { PermissionType.Read, PermissionType.Write, PermissionType.Call } },
            new Role { Id = "admin", Permissions = new HashSet<PermissionType> { PermissionType.Admin } },
        };
        var users = new[]
        {
            new UserAccount { Id = "alice", RoleIds = ["operator"], PasswordHash = "h" },
            new UserAccount { Id = "root", RoleIds = ["admin"], PasswordHash = "h" },
        };
        return new InMemoryAuthorizationService(users, roles);
    }

    [Fact]
    public void AdminRole_ImpliesAllPermissions()
    {
        var service = CreateService();
        Assert.True(service.HasPermission("root", PermissionType.Write));
        Assert.True(service.HasPermission("root", PermissionType.FleetAdmin));
        Assert.True(service.HasPermission("root", PermissionType.DriverEdit));
    }

    [Fact]
    public void OperatorRole_AllowsWriteAndCall_ButNotAdmin()
    {
        var service = CreateService();
        Assert.True(service.HasPermission("alice", PermissionType.Write));
        Assert.True(service.HasPermission("alice", PermissionType.Call));
        Assert.False(service.HasPermission("alice", PermissionType.Admin));
        Assert.False(service.HasPermission("alice", PermissionType.AddressSpaceEdit));
    }

    [Fact]
    public void NullUserId_UsesAnonymousRole()
    {
        var service = CreateService();
        Assert.True(service.HasPermission(null, PermissionType.Read));
        Assert.False(service.HasPermission(null, PermissionType.Write));
        Assert.False(service.HasPermission(string.Empty, PermissionType.Call));
    }

    [Fact]
    public void UnknownUser_FallsBackToAnonymousRole()
    {
        var service = CreateService();
        // SDK の匿名識別子など未知のユーザーは匿名ロール（Read のみ）にフォールバックする。
        Assert.True(service.HasPermission("Anonymous", PermissionType.Read));
        Assert.False(service.HasPermission("nobody", PermissionType.Write));
    }

    [Fact]
    public async Task CheckAsync_MatchesSyncResult()
    {
        var service = CreateService();
        Assert.True(await service.CheckAsync("alice", PermissionType.Write));
        Assert.False(await service.CheckAsync(null, PermissionType.Write));
    }
}
