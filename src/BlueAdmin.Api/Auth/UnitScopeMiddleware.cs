using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Sessions;

namespace BlueAdmin.Api.Auth;

/// <summary>
/// Finds the unit-scoped roles of an /api caller before permissions are checked (docs/11 M-146). Someone who may write every user already
/// gains nothing from a unit role and is not looked up; neither is a support session.
/// </summary>
public sealed class UnitScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ICurrentAdmin admin, IUnitAccess access)
    {
        if (context.Request.Path.StartsWithSegments("/api") && admin.IsAuthenticated && !admin.IsSupportSession && !admin.Has(Permission.UsersWrite)
            && await access.GetAsync(context.RequestAborted) is { } scope)
        {
            context.Items[typeof(UnitScope)] = scope;
        }
        await next(context);
    }
}
