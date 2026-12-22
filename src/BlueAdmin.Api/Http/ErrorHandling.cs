using BlueAdmin.Application.Abstractions;
using Npgsql;
using StackExchange.Redis;

namespace BlueAdmin.Api.Http;

/// <summary>Errors leave BlueAdmin with a stable <c>code</c> (spec 0.7); the UI translates codes, the server never sends text.</summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (AppException ex) when (!ctx.Response.HasStarted)
        {
            ctx.Response.StatusCode = ex.Status;
            await ctx.Response.WriteAsJsonAsync(new { code = ex.Code, field = ex.Field });
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // Client went away.
        }
        catch (Exception ex) when (!ctx.Response.HasStarted && (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) && StoreIsAway(ex))
        {
            // Valkey or PostgreSQL did not answer for a moment (D26): worth asking again, unlike a fault of ours.
            // Reads only: a write may already be made at the other end when the store fails, so nobody is invited to repeat it.
            log.LogWarning(ex, "A store did not answer on {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = 503;
            ctx.Response.Headers.RetryAfter = "5";
            await ctx.Response.WriteAsJsonAsync(new { code = "temporarily_unavailable", traceId = ctx.TraceIdentifier });
        }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            log.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = 500;
            await ctx.Response.WriteAsJsonAsync(new { code = "internal_error", traceId = ctx.TraceIdentifier });
        }
    }

    private static bool StoreIsAway(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is RedisTimeoutException or RedisConnectionException or NpgsqlException { IsTransient: true }) return true;
        }
        return false;
    }
}
