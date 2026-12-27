using System.Net;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Apps;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Web;
using FluentAssertions;
using Xunit;

namespace BlueAdmin.UnitTests;

/// <summary>Reading an add-in manifest from an address (docs/11 M-203) must not open a way into the network BlueAdmin runs in.</summary>
public sealed class ManifestSourceTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1111", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.17.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::", false)]
    public void Only_public_addresses_are_reached(string address, bool allowed) => ManifestSource.IsPublic(IPAddress.Parse(address)).Should().Be(allowed);

    [Theory]
    [InlineData("https://127.0.0.1/a.json")]
    [InlineData("https://localhost/a.json")]
    [InlineData("https://[::1]/a.json")]
    [InlineData("https://8.8.8.8:8443/a.json")]
    public async Task The_connection_itself_is_refused(string url)
    {
        using var client = new HttpClient(ManifestSource.CreateHandler());
        (await client.Invoking(c => c.GetAsync(new Uri(url))).Should().ThrowAsync<HttpRequestException>()).Which.Message.Should().MatchRegex("public internet|port 443");
    }

    [Theory]
    [InlineData(null, "manifest_url_invalid")]
    [InlineData("addins.example.vn/a.json", "manifest_url_invalid")]
    [InlineData("http://addins.example.vn/a.json", "manifest_url_invalid")]
    [InlineData("https://addins.example.vn:8443/a.json", "manifest_url_invalid")]
    [InlineData("https://user:pw@addins.example.vn/a.json", "manifest_url_invalid")]
    [InlineData("https://addins.example.vn/page.html", "manifest_invalid")]
    public async Task Refuses_other_addresses_and_what_is_not_a_manifest(string? url, string code) =>
        (await new ReadAddinManifestHandler(new Page()).Invoking(h => h.Handle(new ReadAddinManifest(url), default)).Should().ThrowAsync<AppException>()).Which.Code.Should().Be(code);

    private sealed class Page : IManifestSource
    {
        public Task<string> ReadAsync(Uri address, CancellationToken ct) => Task.FromResult("<html></html>");
    }
}
