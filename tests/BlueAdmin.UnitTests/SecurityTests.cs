using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Audit;
using FluentAssertions;

namespace BlueAdmin.UnitTests;

public sealed class SecurityTests
{
    private static HashSet<string> R(params string[] roles) => new(roles, StringComparer.Ordinal);

    [Fact]
    public void Global_admin_has_every_tenant_permission_but_not_operator()
    {
        var all = PermissionMap.All(R(AdminRoles.GlobalAdmin));
        all.Should().Contain([Permission.UsersWrite, Permission.LicensesWrite, Permission.SettingsWrite, Permission.AuditRead]);
        all.Should().NotContain(Permission.Operator);
    }

    [Fact]
    public void Global_reader_reads_but_never_writes()
    {
        var all = PermissionMap.All(R(AdminRoles.GlobalReader));
        all.Should().Contain(Permission.UsersRead);
        all.Select(p => p.ToString()).Should().NotContain(p => p.EndsWith("Write", StringComparison.Ordinal));
    }

    [Fact]
    public void No_role_means_no_admin_center()
    {
        PermissionMap.All(R()).Should().Equal(Permission.SignedIn);
        Navigation.For(R()).Should().BeEmpty();
        PermissionMap.All(R("SOMETHING_UNKNOWN")).Should().Equal(Permission.SignedIn);
    }

    [Fact]
    public void Navigation_keeps_parent_only_with_visible_children()
    {
        var nav = Navigation.For(R(AdminRoles.BillingAdmin));
        nav.Select(n => n.Key).Should().Contain("billing").And.NotContain("users");
        nav.Single(n => n.Key == "billing").Children.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("/users", "/users")]
    [InlineData("//evil.test", "/")]
    [InlineData("/\\evil.test", "/")]
    [InlineData("https://evil.test", "/")]
    [InlineData(null, "/")]
    public void Return_url_is_local_only(string? input, string expected) => SignInEndpoints.SafeReturn(input).Should().Be(expected);

    [Fact]
    public void Audit_hash_changes_with_any_field_and_with_previous_hash()
    {
        var a = new AdminAction { TenantId = "t", ActorSub = "s", Action = "users.create", Result = ActionResult.Success, Seq = 1, PrevHash = "0" };
        var h1 = a.ComputeHash();
        a.Action = "users.delete";
        a.ComputeHash().Should().NotBe(h1);
        a.Action = "users.create";
        a.ComputeHash().Should().Be(h1);
        a.PrevHash = "1";
        a.ComputeHash().Should().NotBe(h1);
        AdminAction.ChainOf(null).Should().Be("-platform-");
    }
}
