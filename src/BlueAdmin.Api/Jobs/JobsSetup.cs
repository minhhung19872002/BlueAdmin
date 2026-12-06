using BlueAdmin.Infrastructure.Options;

namespace BlueAdmin.Api;

/// <summary>Background jobs (Hangfire, D11). Filled in Phase 6.</summary>
public static class JobsSetup
{
    public static IServiceCollection AddBlueAdminJobs(this IServiceCollection services, IConfiguration config, BlueAdminOptions options) => services;

    public static IEndpointRouteBuilder MapBlueAdminJobs(this IEndpointRouteBuilder app) => app;
}
