using BlueAdmin.Api.Auth;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>Spec principle 2 / CLAUDE.md: every endpoint states who may call it.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class ScanTests(BlueAdminFixture fx)
{
    [Fact]
    public void Every_endpoint_declares_a_permission_or_anonymous()
    {
        var endpoints = fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        endpoints.Should().NotBeEmpty();
        var undeclared = endpoints
            .Where(e => e.Metadata.GetMetadata<RequirePermissionAttribute>() is null
                        && e.Metadata.GetMetadata<IAllowAnonymous>() is null
                        && e.Metadata.GetMetadata<IAuthorizeData>() is null
                        && !IsFrameworkFallback(e))
            .Select(e => e.DisplayName + " " + e.RoutePattern.RawText)
            .ToList();
        undeclared.Should().BeEmpty();
    }

    [Fact]
    public void Every_api_write_is_under_api_so_csrf_applies()
    {
        var endpoints = fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var writes = endpoints.Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Any(m => m is "POST" or "PUT" or "PATCH" or "DELETE") == true)
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => e.RoutePattern.RawText ?? "")
            .ToList();
        writes.Should().OnlyContain(p => p.StartsWith("api/", StringComparison.Ordinal) || p.StartsWith("/api/", StringComparison.Ordinal));
    }

    private static bool IsFrameworkFallback(RouteEndpoint e) => e.RoutePattern.RawText == "{*path:nonfile}" || e.DisplayName?.StartsWith("Fallback", StringComparison.Ordinal) == true;
}
