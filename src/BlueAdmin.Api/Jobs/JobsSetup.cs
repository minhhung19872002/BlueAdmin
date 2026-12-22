using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.Infrastructure.Options;
using Hangfire;
using Hangfire.PostgreSql;

namespace BlueAdmin.Api;

/// <summary>Background jobs (Hangfire on PostgreSQL, D11): health probes every minute, digests every 15 minutes.</summary>
public static class JobsSetup
{
    public static IServiceCollection AddBlueAdminJobs(this IServiceCollection services, IConfiguration config, BlueAdminOptions options)
    {
        if (!options.JobsEnabled) return services;
        var db = config.GetConnectionString("Db") ?? throw new InvalidOperationException("BA_CONNECTIONSTRINGS__DB is required.");
        services.AddHangfire(c => c
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(db), new PostgreSqlStorageOptions { SchemaName = "jobs", PrepareSchemaIfNecessary = true }));
        services.AddHangfireServer(o => o.WorkerCount = 2);
        return services;
    }

    /// <summary>Registers the recurring jobs; there is no Hangfire dashboard (operators see health in the app).</summary>
    public static IEndpointRouteBuilder MapBlueAdminJobs(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<BlueAdminOptions>>().Value;
        if (!options.JobsEnabled) return app;
        var jobs = app.ServiceProvider.GetRequiredService<IRecurringJobManager>();
        jobs.AddOrUpdate<HealthProbe>("health-probe", p => p.RunAsync(CancellationToken.None), Cron.Minutely());
        jobs.AddOrUpdate<DigestJob>("message-digests", d => d.RunAsync(CancellationToken.None), "*/15 * * * *");
        jobs.AddOrUpdate<PushJob>("push-notifications", p => p.RunAsync(CancellationToken.None), Cron.Minutely());
        jobs.AddOrUpdate<BillingReminderJob>("billing-reminders", j => j.RunAsync(CancellationToken.None), "0 1 * * *");
        jobs.AddOrUpdate<OwnerlessReminderJob>("ownerless-reminders", j => j.RunAsync(CancellationToken.None), "0 2 * * *");
        return app;
    }
}
