using System.Text.Json.Serialization;
using BlueAdmin.Api.Auth;
using BlueAdmin.Api.Events;
using BlueAdmin.Api.Http;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Me;
using BlueAdmin.Infrastructure;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.Infrastructure.Sessions;
using BlueID.AspNetCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace BlueAdmin.Api;

public static class BlueAdminHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddEnvironmentVariables("BA_");
        configure?.Invoke(builder);

        builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration).WriteTo.Console());

        var options = builder.Configuration.Get<BlueAdminOptions>() ?? new BlueAdminOptions();
        builder.Services.Configure<BlueAdminOptions>(builder.Configuration);
        if (string.IsNullOrWhiteSpace(options.BlueId.Issuer)) throw new InvalidOperationException("BA_BLUEID__ISSUER is required.");
        var keyPem = options.BlueId.KeyPem ?? (options.BlueId.KeyFile is { Length: > 0 } f ? File.ReadAllText(f) : null);
        if (string.IsNullOrWhiteSpace(keyPem)) throw new InvalidOperationException("BA_BLUEID__KEYFILE (private key of the blueadmin client, request B-01) is required.");
        builder.Services.PostConfigure<BlueAdminOptions>(o => o.BlueId.KeyPem = keyPem);

        builder.Services.AddBlueAdminInfrastructure(builder.Configuration, options);

        // Shared BlueID stores (several BlueAdmin processes) registered before AddBlueId (BlueID docs/11 section 7).
        builder.Services.AddSingleton<IBlueIdRevocations, ValkeyRevocations>();
        builder.Services.AddSingleton<IBlueIdEventStore, ValkeyEventStore>();
        builder.Services.AddBlueId(o =>
        {
            o.Issuer = options.BlueId.Issuer;
            o.Resource = string.IsNullOrWhiteSpace(options.BlueId.Resource) ? options.BlueId.Issuer.TrimEnd('/') + "/blueadmin" : options.BlueId.Resource;
            o.ClientId = options.BlueId.ClientId;
            o.PrivateKeyPem = keyPem;
            o.KeyId = options.BlueId.KeyId;
            o.BackchannelHandler = DependencyInjection.CreateHandler(options.BlueId.CaFile);
        });
        builder.Services.AddScoped<IBlueIdEventHandler, SessionEndingEvents>();

        builder.Services.AddDataProtection()
            .SetApplicationName("blueadmin")
            .PersistKeysToStackExchangeRedis(() => DependencyInjection.Valkey(builder.Configuration).Value.GetDatabase(), "ba:dp-keys");

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<CurrentAdmin>();
        builder.Services.AddScoped<ICurrentAdmin>(sp => sp.GetRequiredService<CurrentAdmin>());
        builder.Services.AddScoped<ICurrentSession>(sp => sp.GetRequiredService<CurrentAdmin>());
        builder.Services.AddScoped<ICurrentSessionId>(sp => sp.GetRequiredService<CurrentAdmin>());

        builder.Services.AddBlueAdminAuth(options);
        builder.Services.AddAuthorization();
        builder.Services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<GetMe>().AddOpenBehavior(typeof(RetryOnConflict<,>)));
        builder.Services.AddScoped<BlueAdmin.Application.Features.Sites.SiteOwnerNames>();
        builder.Services.AddControllers().AddApplicationPart(typeof(BlueAdminHost).Assembly).AddJsonOptions(j =>
        {
            j.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            j.JsonSerializerOptions.Converters.Add(new BlueAdmin.Api.Http.UndefinedJsonElementAsNull());
            j.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        });
        // The admin API described for scripts and tools (A-009): only /api, served to signed-in admins at /api/openapi.json.
        builder.Services.AddOpenApi("v1", o =>
        {
            o.ShouldInclude = d => d.RelativePath?.StartsWith("api/", StringComparison.Ordinal) == true;
            o.AddDocumentTransformer((doc, _, _) =>
            {
                doc.Info.Title = "BlueAdmin API";
                doc.Info.Version = "v1";
                doc.Info.Description = "Admin center API. Same permissions, validation and audit as the web pages; scripts send a BlueID access token of the blueadmin-cli client (device code, BlueID 1.31) as Authorization: Bearer; the web's cookie session needs the X-BA-CSRF header on writes.";
                return Task.CompletedTask;
            });
        });
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            // Only a proxy on a private or loopback network (Caddy in the compose network) may set the client IP and scheme;
            // the IP goes into the audit log, so it must not be spoofable from outside.
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
            foreach (var net in TrustedProxyNetworks)
            {
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
            }
        });
        builder.Services.AddBlueAdminJobs(builder.Configuration, options);

        var app = builder.Build();
        app.UseForwardedHeaders();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseMiddleware<CsrfMiddleware>();
        app.UseMiddleware<UnitScopeMiddleware>();
        app.UseAuthorization();
        app.Use(ErrorHandlingMiddleware.MarkReachedAsync);

        app.MapGet("/healthz", () => Results.Ok(new { status = "OPERATIONAL" })).AllowAnonymous();
        app.MapSignIn();
        app.MapBackchannelLogout();
        app.MapBlueIdEvents("/blueid/events");
        app.MapControllers();
        app.MapBlueAdminJobs();
        Task Spa(HttpContext ctx)
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.StatusCode = 404;
                return ctx.Response.WriteAsJsonAsync(new { code = "not_found" });
            }
            var index = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html");
            if (!File.Exists(index))
            {
                ctx.Response.StatusCode = 404;
                return Task.CompletedTask;
            }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            return ctx.Response.SendFileAsync(index);
        }

        // The default fallback ("{*path:nonfile}") leaves addresses with a dot to the static files, so a detail page whose key has one
        // (a domain's page, an opaque BlueID id) answered an empty 404 when opened directly (BUG-003). Those pages get their own
        // fallback; nothing static lives under them. A catch-all "{*path}" is not used: a matched endpoint stops the static files.
        app.MapFallback(Spa).WithMetadata(StaticShell.Instance);
        foreach (var prefix in SpaDetailPrefixes) app.MapFallback(prefix + "/{*rest}", Spa).WithMetadata(StaticShell.Instance);
        return app;
    }

    /// <summary>Pages of the web app with a key in their address (web/src router).</summary>
    internal static readonly string[] SpaDetailPrefixes =
        ["users", "groups", "messages", "support", "health/incidents", "operator/support", "settings/services", "setup/domains"];

    private static readonly string[] TrustedProxyNetworks = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7"];

    public static async Task MigrateAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
        var status = await SchemaStatus.ReadAsync(db);
        if (status.Unknown.Count > 0)
        {
            // An older image on a newer schema (rollback without restoring the backup): refuse unless the operator said otherwise.
            if (!app.Configuration.GetValue<bool>(nameof(BlueAdminOptions.AllowNewerSchema))) throw new SchemaNewerThanBuildException(status.Unknown);
            app.Logger.LogWarning("Starting on a newer schema ({Migrations}) because AllowNewerSchema is set", string.Join(", ", status.Unknown));
        }
        await db.Database.MigrateAsync();
    }

    /// <summary>
    /// <c>dotnet BlueAdmin.Api.dll migrations</c>: prints this build's migrations against the database as JSON and changes nothing
    /// (deploy/upgrade.sh reads it before applying). Exit code 0, or 3 when the database is newer than this build.
    /// </summary>
    public static async Task<int> PrintMigrationsAsync(WebApplication app, TextWriter output)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var status = await SchemaStatus.ReadAsync(scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>());
        await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(
            new { known = status.Known, applied = status.Applied, pending = status.Pending, unknown = status.Unknown }));
        return status.Unknown.Count > 0 ? 3 : 0;
    }
}
