using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Audit;
using BlueAdmin.Infrastructure.Integrations.BlueId;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Integrations.Products;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Database, Valkey, sessions, audit and every integration (D3).</summary>
    public static IServiceCollection AddBlueAdminInfrastructure(this IServiceCollection services, IConfiguration config, BlueAdminOptions options)
    {
        var db = config.GetConnectionString("Db") ?? throw new InvalidOperationException("BA_CONNECTIONSTRINGS__DB is required.");
        services.AddDbContext<BlueAdminDbContext>(o => o
            .UseNpgsql(db, n => n.MigrationsHistoryTable(SchemaStatus.HistoryTable, "public").EnableRetryOnFailure(3))
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IBlueAdminDb>(sp => sp.GetRequiredService<BlueAdminDbContext>());

        services.AddSingleton<IConnectionMultiplexer>(_ => Valkey(config).Value);

        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IAdminActionLog, AdminActionLog>();
        services.AddScoped<IActionRecorder, ActionRecorder>();
        services.AddSingleton<IAdminSessionStore, ValkeyAdminSessionStore>();
        services.AddScoped<AdminRoleChanges>();
        services.AddSingleton<IDownstreamCache, ValkeyDownstreamCache>();
        services.AddScoped<IDelegatedTokens, DelegatedTokens>();
        services.AddScoped<IAppTokens, AppTokens>();
        services.AddScoped<IDownstream, Downstream>();
        services.AddScoped<IBlueIdDirectory, BlueIdDirectory>();
        services.AddScoped<IBlueIdAdmin, BlueIdAdmin>();
        services.AddScoped<IBlueIdPartners, BlueIdPartners>();
        services.AddScoped<IUnitAccess, ValkeyUnitAccess>();
        services.AddScoped<BlueAdmin.Application.Features.OrgMessages.IMemberGroups, BlueAdmin.Infrastructure.Integrations.BlueId.MemberGroups>();
        services.AddScoped<BlueAdmin.Application.Features.Users.IPriorityAccounts, BlueAdmin.Application.Features.Users.PriorityAccounts>();
        services.AddScoped<BlueAdmin.Application.Features.Users.UserPages>();
        services.AddScoped<IProductAdmin, ProductAdmin>();
        services.AddScoped<IMailContacts, MailContacts>();
        services.AddScoped<IMailGroups, MailGroups>();
        services.AddScoped<IOfficeAddins, OfficeAddins>();
        services.AddSingleton<IManifestSource, Integrations.Web.ManifestSource>();
        services.AddHttpClient(Integrations.Web.ManifestSource.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(Integrations.Web.ManifestSource.CreateHandler);
        services.AddScoped<IMailMigration, MailMigration>();
        services.AddScoped<IDriveSites, DriveSites>();
        services.AddScoped<BlueAdmin.Application.Integrations.Billing.IBillingProvider, Integrations.Billing.BillingProvider>();
        services.AddSingleton<Operations.OperationQueue>();
        services.AddSingleton<IOperationQueue>(sp => sp.GetRequiredService<Operations.OperationQueue>());
        services.AddHostedService(sp => sp.GetRequiredService<Operations.OperationQueue>());
        services.TryAddSingleton<IEmailSender, Notifications.SmtpEmailSender>();
        services.AddScoped<IOrgMailer, Notifications.OrgMailer>();
        services.AddSingleton<IPushSender, Notifications.WebPushSender>();
        // No redirects: a push service answers itself, and the address was checked, not where it may point to.
        services.AddHttpClient(Notifications.WebPushSender.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
        services.AddSingleton<ITextResources, Notifications.TextResources>();
        services.AddSingleton<Notifications.AppSettings>();
        services.AddSingleton<BlueAdmin.Application.Features.Health.IAppSettings>(sp => sp.GetRequiredService<Notifications.AppSettings>());
        services.AddSingleton<BlueAdmin.Application.Features.Messages.IPublicUrl>(sp => sp.GetRequiredService<Notifications.AppSettings>());
        services.AddScoped<Jobs.HealthProbe>();
        services.AddScoped<Jobs.DigestJob>();
        services.AddScoped<Jobs.PushJob>();
        services.AddMemoryCache();
        services.AddScoped<BlueAdmin.Application.Features.Settings.IIdleTimeouts, Sessions.IdleTimeouts>();
        services.AddScoped<Jobs.BillingReminderJob>();
        services.AddScoped<Jobs.OwnerlessReminderJob>();

        services.AddHttpClient(Downstream.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => CreateHandler(options.BlueId.CaFile));
        return services;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<ConnectionMultiplexer>> Connections = new(StringComparer.Ordinal);

    /// <summary>One Valkey connection per process and address (sessions, cache, data protection keys, BlueID stores).</summary>
    public static Lazy<ConnectionMultiplexer> Valkey(IConfiguration config)
    {
        var cs = config["Valkey"] ?? throw new InvalidOperationException("BA_VALKEY is required.");
        return Connections.GetOrAdd(cs, c => new Lazy<ConnectionMultiplexer>(() => ConnectionMultiplexer.Connect(c)));
    }

    /// <summary>Handler trusting the system store plus, in dev, one extra root (BlueID docs/12 section 3 — never disables validation).</summary>
    public static HttpMessageHandler CreateHandler(string? caFile)
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (string.IsNullOrWhiteSpace(caFile)) return handler;
        var root = X509CertificateLoader.LoadCertificateFromFile(caFile);
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, cert, presented, errors) =>
            {
                if (errors == SslPolicyErrors.None) return true;
                if (cert is null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0) return false;
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(root);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                // Intermediates the server sent (Caddy's local CA signs through one); without them the chain cannot reach the root.
                if (presented is not null)
                {
                    foreach (var element in presented.ChainElements) chain.ChainPolicy.ExtraStore.Add(element.Certificate);
                }
                using var leaf = new X509Certificate2(cert);
                return chain.Build(leaf);
            },
        };
        return handler;
    }
}
