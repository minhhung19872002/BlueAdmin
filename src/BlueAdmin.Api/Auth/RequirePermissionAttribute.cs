using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Api.Auth;

/// <summary>Server-side permission check of an endpoint (spec principle 2). Every action declares one (scan test).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequirePermissionAttribute(Permission permission) : Attribute, IAsyncAuthorizationFilter
{
    public Permission Permission { get; } = permission;

    /// <summary>Also open to an admin whose role covers only some organizational units (docs/11 M-146). Set it only where the data comes
    /// from BlueID /admin/v1, which refuses people outside the units.</summary>
    public bool UnitScoped { get; init; }

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var admin = context.HttpContext.RequestServices.GetRequiredService<ICurrentAdmin>();
        if (!admin.IsAuthenticated)
        {
            context.Result = new ObjectResult(new { code = "unauthenticated" }) { StatusCode = 401 };
        }
        else if (!(UnitScoped ? admin.HasInUnit(Permission) : admin.Has(Permission)))
        {
            context.Result = new ObjectResult(new { code = "forbidden", permission = Permission.ToString() }) { StatusCode = 403 };
        }
        return Task.CompletedTask;
    }
}

/// <summary>Sensitive action: the BlueID sign-in must be recent (spec 8, <c>max_age</c>); else 401 <c>reauth_required</c>.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequireRecentSignInAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var admin = context.HttpContext.RequestServices.GetRequiredService<ICurrentAdmin>();
        var window = context.HttpContext.RequestServices.GetRequiredService<IOptions<BlueAdminOptions>>().Value.BlueId.SensitiveMaxAgeSeconds;
        var clock = context.HttpContext.RequestServices.GetRequiredService<IClock>();
        if (admin.IsAuthenticated && (admin.AuthTime is null || clock.UtcNow - admin.AuthTime.Value > TimeSpan.FromSeconds(window)))
        {
            context.Result = new ObjectResult(new { code = "reauth_required" }) { StatusCode = 401 };
        }
        return Task.CompletedTask;
    }
}
