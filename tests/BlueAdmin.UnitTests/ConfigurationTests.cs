using System.Reflection;
using System.Text.RegularExpressions;
using BlueAdmin.Infrastructure.Notifications;
using BlueAdmin.Infrastructure.Options;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace BlueAdmin.UnitTests;

/// <summary>Spec lesson 6: a switch nobody reads is a dead switch. Every configuration property is read somewhere in src.</summary>
public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    [InlineData("https://id.example.com/admin", "https://id.example.com/admin")]
    public void An_address_nobody_filled_in_is_no_link(string? configured, string? shown)
    {
        var options = new BlueAdminOptions { PlatformAdminUrl = configured };
        options.BlueId.AdminUrl = configured;
        var settings = new AppSettings(Options.Create(options));
        (settings.BlueIdAdminUrl, settings.PlatformAdminUrl).Should().Be((shown, shown));
    }

    [Fact]
    public void Every_configuration_property_has_a_reader()
    {
        var root = RepoRoot();
        var optionsFile = Path.Combine(root, "src", "BlueAdmin.Infrastructure", "Options", "BlueAdminOptions.cs");
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !string.Equals(Path.GetFullPath(f), Path.GetFullPath(optionsFile), StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText)
            .ToList();

        var unread = OptionTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite).Select(p => (t, p)))
            .Where(x => !sources.Any(s => Regex.IsMatch(s, $@"(\.|nameof\(\w+\.){x.p.Name}\b")))
            .Select(x => $"{x.t.Name}.{x.p.Name}")
            .ToList();
        unread.Should().BeEmpty();
    }

    private static IEnumerable<Type> OptionTypes()
    {
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>([typeof(BlueAdminOptions)]);
        while (queue.TryDequeue(out var t))
        {
            if (!seen.Add(t)) continue;
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var inner = p.PropertyType.IsGenericType ? p.PropertyType.GetGenericArguments()[0] : p.PropertyType;
                if (inner.Namespace == typeof(BlueAdminOptions).Namespace) queue.Enqueue(inner);
            }
        }
        return seen;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueAdmin.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
