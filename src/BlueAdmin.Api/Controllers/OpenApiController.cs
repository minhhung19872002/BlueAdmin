using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace BlueAdmin.Api.Controllers;

/// <summary>The OpenAPI description of <c>/api</c> (A-009), for scripts and tools of a signed-in admin.</summary>
[ApiController]
[Route("api/openapi.json")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class OpenApiController([FromKeyedServices("v1")] IOpenApiDocumentProvider documents) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.AdminCenter)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var doc = await documents.GetOpenApiDocumentAsync(ct);
        var json = await doc.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, ct);
        return Content(json, "application/json");
    }
}
