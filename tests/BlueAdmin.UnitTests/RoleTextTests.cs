using System.Text.Json;
using BlueAdmin.Application.Security;
using FluentAssertions;
using Xunit;

namespace BlueAdmin.UnitTests;

/// <summary>The Roles page names what each role allows; a permission without a text would show its code name.</summary>
public class RoleTextTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("vi")]
    public void Every_role_and_permission_shown_has_a_name(string language)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "BlueAdmin.slnx"))) root = root.Parent;
        using var texts = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "web", "src", "i18n", language + ".json")));
        var roles = texts.RootElement.GetProperty("roles");
        IEnumerable<string> Missing(string section, IEnumerable<string> keys) => keys.Where(k => !roles.GetProperty(section).TryGetProperty(k, out _));

        var known = AdminRoles.Known.Where(r => r != AdminRoles.PlatformOperator).ToList();
        var permissions = PermissionMap.All(known.ToHashSet(StringComparer.Ordinal)).Where(p => p is not (Permission.SignedIn or Permission.AdminCenter)).Select(p => p.ToString());
        Missing("permission", permissions).Should().BeEmpty();
        Missing("name", known).Should().BeEmpty();
        Missing("description", known).Should().BeEmpty();
    }
}
