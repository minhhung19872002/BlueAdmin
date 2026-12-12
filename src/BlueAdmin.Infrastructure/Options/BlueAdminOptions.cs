namespace BlueAdmin.Infrastructure.Options;

/// <summary>BlueID settings of BlueAdmin (environment <c>BA_BLUEID__*</c>).</summary>
public sealed class BlueIdSettings
{
    /// <summary>Issuer exactly as in discovery, with the trailing slash (contract 2).</summary>
    public string Issuer { get; set; } = "";

    /// <summary>BlueAdmin's client (request B-01).</summary>
    public string ClientId { get; set; } = "blueadmin";

    /// <summary>BlueAdmin's own resource identifier (request B-01) — audience of the events BlueID pushes to BlueAdmin.</summary>
    public string Resource { get; set; } = "";

    public string? KeyFile { get; set; }
    public string? KeyPem { get; set; }
    public string? KeyId { get; set; }

    /// <summary>Delegated scopes asked at sign-in for <c>{issuer}/directory</c> (contract 3.3).</summary>
    public string DirectoryScopes { get; set; } = "directory.read directory.readwrite";

    /// <summary>Delegated scope that opens /admin/v1 for the signed-in admin (BlueID contract 1.23, 3.5 and 8.7; request B-02).
    /// <c>admin.read</c> limits BlueAdmin to reads; empty turns the BlueID admin API off.</summary>
    public string? AdminScope { get; set; } = "admin.readwrite";

    /// <summary>BlueAdmin's public command-line client (BlueID contract 1.31, 3.5 "Script gọi BlueAdmin", request B-26): /api accepts a
    /// BlueID access token for BlueAdmin's resource only from this client, with scope <see cref="CliScope"/>. Empty = scripts are off.</summary>
    public string? CliClientId { get; set; } = "blueadmin-cli";

    /// <summary>The scope of BlueAdmin's resource a script's token must carry (contract 3.1).</summary>
    public string CliScope { get; set; } = "admin.center";

    /// <summary>Extra CA certificate (PEM) trusted for BlueID and products in dev (BlueID docs/12 section 3).</summary>
    public string? CaFile { get; set; }

    /// <summary>Re-authentication window for sensitive actions (spec 8; <c>max_age</c>).</summary>
    public int SensitiveMaxAgeSeconds { get; set; } = 600;

    /// <summary>BlueID's tenant admin portal (https), listed in "Specialist admin centers" (spec 6.11). Empty = not listed.</summary>
    public string? AdminUrl { get; set; }

    /// <summary>Only tests turn this off (fake BlueID over http on loopback).</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    public string DirectoryResource => Issuer.TrimEnd('/') + "/directory";
}

/// <summary>One product (environment <c>BA_PRODUCTS__0__KEY</c>…, admin contract 2.1).</summary>
public sealed class ProductSettings
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Resource { get; set; } = "";
    public string? BaseUrl { get; set; }
    public string? AdminCenterUrl { get; set; }

    /// <summary>Delegated admin scope on the product's resource (request B-04).</summary>
    public string Scope { get; set; } = "";

    /// <summary>License SKUs of the product at BlueID (e.g. <c>mail.standard</c>).</summary>
    public List<string> Skus { get; set; } = [];
}

public sealed class BillingSettings
{
    public string? BaseUrl { get; set; }
    public string Resource { get; set; } = "";
    public string Scope { get; set; } = "billing.admin";

    /// <summary>The provider's name as shown to admins (e.g. on "Manage payment methods").</summary>
    public string? PortalName { get; set; }
}

public sealed class DownstreamSettings
{
    public int ReadTimeoutMs { get; set; } = 3000;
    public int WriteTimeoutMs { get; set; } = 10000;
    public int DefaultCacheSeconds { get; set; } = 30;
}

public sealed class BlueAdminOptions
{
    public BlueIdSettings BlueId { get; set; } = new();
    public List<ProductSettings> Products { get; set; } = [];
    public DownstreamSettings Downstream { get; set; } = new();

    /// <summary>The billing gateway (D17, docs/07): a BlueID resource like a product. Empty BaseUrl = not set up.</summary>
    public BillingSettings Billing { get; set; } = new();

    /// <summary>Public URL of BlueAdmin (links in emails).</summary>
    public string PublicUrl { get; set; } = "https://localhost:5301";

    /// <summary>SMTP for digests and incident emails: host:port (no auth in dev, Mailpit).</summary>
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 25;
    public string MailFrom { get; set; } = "admin-center@blue.test";

    /// <summary>Probe interval of service health (seconds, D11).</summary>
    public int ProbeIntervalSeconds { get; set; } = 60;

    /// <summary>Consecutive failed (or, to close, successful) probes before an incident opens (or closes) automatically.</summary>
    public int AutoIncidentAfter { get; set; } = 3;

    /// <summary>BlueID's platform administration page, linked from the operator overview (spec 7).</summary>
    public string? PlatformAdminUrl { get; set; }

    /// <summary>Runs the Hangfire server (probes, digests). Tests turn it off and call the jobs directly.</summary>
    public bool JobsEnabled { get; set; } = true;

    /// <summary>
    /// Start even though the database holds migrations this build does not know (an older image on a newer schema, docs/06 section 6).
    /// Off by default: the operator restores the pre-upgrade backup instead, unless they know the newer migrations only added things.
    /// </summary>
    public bool AllowNewerSchema { get; set; }
}
