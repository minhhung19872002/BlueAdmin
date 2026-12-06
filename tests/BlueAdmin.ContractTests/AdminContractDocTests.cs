using BlueAdmin.Application.Integrations.Products;
using FluentAssertions;

namespace BlueAdmin.ContractTests;

/// <summary>The code and the published admin contract (docs/05-hop-dong-quan-tri.md) say the same version and endpoints.</summary>
public sealed class AdminContractDocTests
{
    private static string Doc()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BlueAdmin.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "docs", "05-hop-dong-quan-tri.md"));
    }

    [Fact]
    public void Major_version_matches_the_document()
    {
        Doc().Should().Contain("Phiên bản hợp đồng: " + AdminContract.Major + ".0");
        Doc().Should().Contain(AdminContract.Header);
    }

    [Theory]
    [InlineData("/blueadmin/v1/summary")]
    [InlineData("/blueadmin/v1/health")]
    [InlineData("/users/{sub}/card")]
    [InlineData("/users/{sub}/provisioning")]
    [InlineData("/users/{sub}/offboarding")]
    [InlineData("/domains/{domain}/records")]
    [InlineData("/reports/{name}")]
    [InlineData("/settings")]
    [InlineData("/audit")]
    [InlineData("/links")]
    public void Every_endpoint_BlueAdmin_calls_is_documented(string path) => Doc().Should().Contain(path);
}
