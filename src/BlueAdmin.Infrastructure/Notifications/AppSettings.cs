using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Infrastructure.Notifications;

public sealed class AppSettings(IOptions<BlueAdminOptions> options) : IAppSettings, IPublicUrl
{
    public int ProbeIntervalSeconds => options.Value.ProbeIntervalSeconds;
    public int AutoIncidentAfter => Math.Max(1, options.Value.AutoIncidentAfter);
    public int SensitiveMaxAgeSeconds => options.Value.BlueId.SensitiveMaxAgeSeconds;
    public string? PlatformAdminUrl => options.Value.PlatformAdminUrl;
    public string? BlueIdAdminUrl => options.Value.BlueId.AdminUrl;
    public string SignInUrl => options.Value.BlueId.Issuer;
    public string Value => options.Value.PublicUrl;
}
