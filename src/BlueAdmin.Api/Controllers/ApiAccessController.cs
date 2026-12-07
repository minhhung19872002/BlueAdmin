using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Api.Controllers;

/// <summary>How a script reaches the admin API (A-009, BlueID 1.31 contract 3.5 "Script gọi BlueAdmin"); the page "Admin API" shows it.</summary>
[ApiController]
[Route("api/api-access")]
public sealed class ApiAccessController(IOptions<BlueAdminOptions> options, IPublicUrl publicUrl) : ControllerBase
{
    public sealed record ApiAccessDto(bool Enabled, string Issuer, string DeviceEndpoint, string TokenEndpoint, string? ClientId, string Scope, string Resource, string ApiBase, string OpenApiUrl);

    [HttpGet]
    [RequirePermission(Permission.AdminCenter)]
    public ApiAccessDto Get()
    {
        var bid = options.Value.BlueId;
        var issuer = bid.Issuer.TrimEnd('/');
        var site = publicUrl.Value.TrimEnd('/');
        return new ApiAccessDto(!string.IsNullOrWhiteSpace(bid.CliClientId), issuer + "/", issuer + "/connect/device", issuer + "/connect/token",
            string.IsNullOrWhiteSpace(bid.CliClientId) ? null : bid.CliClientId, "openid offline_access " + bid.CliScope,
            string.IsNullOrWhiteSpace(bid.Resource) ? issuer + "/blueadmin" : bid.Resource, site + "/api", site + "/api/openapi.json");
    }
}
