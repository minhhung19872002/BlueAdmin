using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Security;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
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

    /// <summary>
    /// Spec 8 / lesson 1: the declared permission is enforced when the endpoint is called, not only present as metadata.
    /// Every endpoint answers 401 without a session, 403 to a signed-in person without an admin role, and an operator-only
    /// endpoint answers 403 to a tenant's global admin.
    /// </summary>
    [Fact]
    public async Task Every_endpoint_refuses_callers_without_its_permission()
    {
        var endpoints = fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null && !IsFrameworkFallback(e))
            .ToList();
        using var anonymous = fx.Anonymous();
        using var plain = await fx.SignInAsync(fx.PlainUser);
        using var global = await fx.SignInAsync(fx.GlobalAdmin);
        var noRoles = new HashSet<string>();
        var globalRoles = new HashSet<string> { BlueAdmin.Application.Security.AdminRoles.GlobalAdmin };
        var wrong = new List<string>();
        foreach (var e in endpoints)
        {
            var url = "/" + string.Join('/', e.RoutePattern.PathSegments.Select(Segment));
            var permissions = e.Metadata.GetOrderedMetadata<RequirePermissionAttribute>().Select(p => p.Permission).ToList();
            foreach (var method in e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                var verb = new HttpMethod(method);
                var multipart = e.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") == true;
                // An upload only matches its route with a form body; anything else would test the router, not the permission.
                Task<HttpResponseMessage> Send(AdminBrowser b) => multipart
                    ? b.SendRawAsync(verb, url, new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.txt" } })
                    : b.SendAsync(verb, url);
                var a = await Send(anonymous);
                if ((int)a.StatusCode != 401 && !IsCsrfRefusal(a, await a.Content.ReadAsStringAsync()))
                    wrong.Add($"{method} {url} anonymous → {(int)a.StatusCode} {await a.Content.ReadAsStringAsync()}");
                if (permissions.Count == 0) continue;
                if (!permissions.All(p => PermissionMap.Has(noRoles, p)))
                {
                    var r = await Send(plain);
                    if ((int)r.StatusCode != 403) wrong.Add($"{method} {url} no role → {(int)r.StatusCode}");
                }
                if (!permissions.All(p => PermissionMap.Has(globalRoles, p)))
                {
                    var r = await Send(global);
                    if ((int)r.StatusCode != 403) wrong.Add($"{method} {url} global admin → {(int)r.StatusCode}");
                }
            }
        }
        endpoints.Should().HaveCountGreaterThan(100);
        wrong.Should().BeEmpty();

        // The check above trusts the declaration; this list does not. A person without an admin role reaches only these
        // (spec 6: the admin center is for administrators). Widening an endpoint to SignedIn must change this list on purpose.
        var openToEveryone = endpoints
            .Where(e => e.Metadata.GetOrderedMetadata<RequirePermissionAttribute>() is { Count: > 0 } p
                ? p.All(x => PermissionMap.Has(noRoles, x.Permission))
                : e.Metadata.GetMetadata<IAuthorizeData>() is not null)
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => $"{m} /{e.RoutePattern.RawText!.TrimStart('/')}"))
            .Order(StringComparer.Ordinal)
            .ToList();
        openToEveryone.Should().Equal("GET /api/me", "POST /api/feedback", "POST /api/session/leave-partner", "POST /api/session/signout", "PUT /api/me/prefs");

        // Endpoints under /api that skip the admin session altogether check their caller themselves; each is listed on purpose.
        var anonymousApi = fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null && ("/" + e.RoutePattern.RawText!.TrimStart('/')).StartsWith("/api/", StringComparison.Ordinal))
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => $"{m} /{e.RoutePattern.RawText!.TrimStart('/')}"))
            .Order(StringComparer.Ordinal)
            .ToList();
        anonymousApi.Should().Equal("GET /api/launcher/messages", "GET /api/launcher/tiles", "POST /api/launcher/messages/{id:guid}/events");
    }

    private static string Segment(RoutePatternPathSegment s) => string.Concat(s.Parts.Select(p => p switch
    {
        RoutePatternLiteralPart l => l.Content,
        RoutePatternParameterPart q when q.ParameterPolicies.Any(x => x.Content is "guid") => "3f2504e0-4f89-41d3-9a0c-0305e82c3301",
        RoutePatternParameterPart q when q.ParameterPolicies.Any(x => x.Content is "int" or "long") => "1",
        RoutePatternParameterPart => "x1",
        RoutePatternSeparatorPart sep => sep.Content,
        _ => "",
    }));

    // A write without a session is refused by the CSRF check before the permission filter — still refused.
    private static bool IsCsrfRefusal(HttpResponseMessage r, string body) => (int)r.StatusCode == 403 && body.Contains("csrf_failed", StringComparison.Ordinal);

    private static bool IsFrameworkFallback(RouteEndpoint e) => e.RoutePattern.RawText == "{*path:nonfile}" || e.DisplayName?.StartsWith("Fallback", StringComparison.Ordinal) == true;
}
