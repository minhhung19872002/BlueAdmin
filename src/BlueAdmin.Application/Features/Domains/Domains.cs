using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Domains;

public sealed record DomainCapabilities(Capability Add, Capability Verify, Capability ChooseServices, Capability SetDefault, Capability Remove);

/// <param name="Platform">Domains the platform gives out (contract 1.55, B-48); null when it gives none or BlueID is older.</param>
public sealed record DomainsDto(SourceDto<IReadOnlyList<AdminDomain>> Domains, DomainCapabilities Capabilities, PlatformDomainInfo? Platform);

/// <summary>A DNS record with the product that needs it (one merged table, spec 6.6).</summary>
public sealed record MergedDnsRecord(string Product, string ProductName, DnsRecord Record);

public sealed record ProductDnsSource(string Product, string Name, SourceDto<int> Records);

public sealed record DnsRecordsDto(string Domain, IReadOnlyList<string> Services, IReadOnlyList<MergedDnsRecord> Records, IReadOnlyList<ProductDnsSource> Sources,
    int Ok, int Missing, int Mismatch, int Unknown);

public static class DomainCaps
{
    /// <summary>Add, verify, services, default and removal through /admin/v1/domains (contract 1.23, B-03).</summary>
    public static DomainCapabilities For(ICurrentAdmin admin, bool adminApi)
    {
        var c = adminApi ? new Capability(admin.Has(Security.Permission.DomainsWrite), null) : new Capability(false, "B-02");
        return new(c, c, c, c, c);
    }

    public static readonly IReadOnlySet<string> Services = new HashSet<string>(StringComparer.Ordinal) { "email" };

    public static IReadOnlyList<string> CheckServices(IReadOnlyList<string>? services) =>
        (services ?? []).Distinct(StringComparer.Ordinal).All(Services.Contains) ? (services ?? []).Distinct(StringComparer.Ordinal).ToList() : throw AppException.Invalid("domain_service_unknown", "supportedServices");

    /// <summary>The domain by its name in BlueID's admin list (the id is needed to change it).</summary>
    public static async Task<AdminDomain> FindAsync(IBlueIdAdmin blueId, string name, CancellationToken ct)
    {
        var n = name.Trim().TrimEnd('.').ToLowerInvariant();
        return (await blueId.ListDomainsAsync(ct)).OrThrow().FirstOrDefault(d => d.Name == n || d.UnicodeName == n) ?? throw AppException.NotFound("domain_not_found");
    }
}

public sealed record ListDomains : IRequest<DomainsDto>;

public sealed class ListDomainsHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<ListDomains, DomainsDto>
{
    public async Task<DomainsDto> Handle(ListDomains request, CancellationToken ct)
    {
        // /admin/v1 has unverified domains and their TXT value; without it the directory's list is what there is.
        var list = blueIdAdmin.AdminApiEnabled
            ? await blueIdAdmin.ListDomainsAsync(ct)
            : (await directory.ListDomainsAsync(ct)).Map<IReadOnlyList<AdminDomain>>(p => p.Items.Select(d => new AdminDomain
            {
                Id = d.Name, Name = d.Name, UnicodeName = d.UnicodeName, Verified = d.Verified, VerifiedAt = d.VerifiedAt, IsDefault = d.IsDefault,
                Federated = d.Federated, SupportedServices = d.SupportedServices,
            }).ToList());
        var platform = blueIdAdmin.AdminApiEnabled ? (await blueIdAdmin.PlatformDomainsAsync(ct)).Value : null;
        return new(SourceDto.From(Systems.BlueId, list.Map<IReadOnlyList<AdminDomain>>(l => l.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.Ordinal).ToList())),
            DomainCaps.For(admin, blueIdAdmin.AdminApiEnabled), string.IsNullOrEmpty(platform?.Suffix) ? null : platform);
    }
}

/// <summary>Add a domain (spec 6.6): BlueID keeps it unverified until its TXT record is found.</summary>
public sealed record AddDomain(string Domain, IReadOnlyList<string>? Services, bool ConfirmMixedScript) : IRequest<AdminDomain>;

public sealed class AddDomainHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<AddDomain, AdminDomain>
{
    public async Task<AdminDomain> Handle(AddDomain r, CancellationToken ct)
    {
        var name = (r.Domain ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (name.Length is < 3 or > 253 || !name.Contains('.', StringComparison.Ordinal) || name.Any(c => char.IsWhiteSpace(c) || c is '/' or '@' or ':'))
            throw AppException.Invalid("domain_invalid", "domain");
        return (await blueIdAdmin.AddDomainAsync(name, DomainCaps.CheckServices(r.Services ?? ["email"]), r.ConfirmMixedScript, ct)).OrThrow();
    }
}

/// <summary>Another domain from the platform, ready at once (docs/11 M-195, contract 1.55).</summary>
public sealed record AddPlatformDomain(string Name) : IRequest<AdminDomain>;

public sealed class AddPlatformDomainHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<AddPlatformDomain, AdminDomain>
{
    public async Task<AdminDomain> Handle(AddPlatformDomain r, CancellationToken ct)
    {
        var name = (r.Name ?? "").Trim().ToLowerInvariant();
        if (name.Length is 0 or > 63 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw AppException.Invalid("slug_invalid", "name");
        return (await blueIdAdmin.AddPlatformDomainAsync(name, ct)).OrThrow();
    }
}

/// <summary>A change to one domain: verify now, set its services, make it the default, or remove it.</summary>
public sealed record ChangeDomain(string Domain, string Change, IReadOnlyList<string>? Services, bool UseFallback = false) : IRequest<AdminDomain?>;

public sealed class ChangeDomainHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<ChangeDomain, AdminDomain?>
{
    public async Task<AdminDomain?> Handle(ChangeDomain r, CancellationToken ct)
    {
        var d = await DomainCaps.FindAsync(blueIdAdmin, r.Domain, ct);
        switch (r.Change)
        {
            case "verify":
                if (d.Verified) return d;
                var verified = (await blueIdAdmin.VerifyDomainAsync(d, ct)).OrThrow();
                return verified.Verified ? verified : throw new AppException(422, "domain_txt_not_found");
            case "services":
                return (await blueIdAdmin.SetDomainServicesAsync(d, DomainCaps.CheckServices(r.Services), ct)).OrThrow();
            case "default":
                if (!d.Verified) throw new AppException(422, "domain_not_verified");
                (await blueIdAdmin.SetDefaultDomainAsync(d, ct)).OrThrow();
                return d with { IsDefault = true };
            case "fallback":
                if (!d.IsPlatform) throw new AppException(422, "domain_not_platform");
                (await blueIdAdmin.SetFallbackDomainAsync(d, ct)).OrThrow();
                return d with { IsFallback = true };
            case "remove":
                if (d.IsFallback) throw new AppException(409, "domain_is_fallback");
                // The default goes only when the admin agreed that the fallback domain takes its place.
                if (d.IsDefault && !r.UseFallback) throw new AppException(422, "domain_is_default");
                var usage = (await blueIdAdmin.DomainUsageAsync(d, ct)).OrThrow();
                if (usage.Users > 0 || usage.Addresses > 0) throw new AppException(409, "domain_in_use");
                (await blueIdAdmin.RemoveDomainAsync(d, d.IsDefault, ct)).OrThrow();
                return null;
            default:
                throw AppException.Invalid("change_unknown", "change");
        }
    }
}

public sealed record GetDomainUsage(string Domain) : IRequest<DomainUsage>;

public sealed class GetDomainUsageHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetDomainUsage, DomainUsage>
{
    public async Task<DomainUsage> Handle(GetDomainUsage r, CancellationToken ct) =>
        (await blueIdAdmin.DomainUsageAsync(await DomainCaps.FindAsync(blueIdAdmin, r.Domain, ct), ct)).OrThrow();
}

/// <summary>Records of every product for one domain in one table; <c>check</c> asks each product to look up DNS now (contract 7).</summary>
public sealed record GetDnsRecords(string Domain, bool Check) : IRequest<DnsRecordsDto>;

public sealed class GetDnsRecordsHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products) : IRequestHandler<GetDnsRecords, DnsRecordsDto>
{
    public async Task<DnsRecordsDto> Handle(GetDnsRecords r, CancellationToken ct)
    {
        var name = r.Domain.Trim().ToLowerInvariant();
        AdminDomain domain;
        if (blueIdAdmin.AdminApiEnabled)
        {
            domain = await DomainCaps.FindAsync(blueIdAdmin, name, ct);
        }
        else
        {
            var d = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(x => x.Name == name) ?? throw AppException.NotFound("domain_not_found");
            domain = new AdminDomain { Id = d.Name, Name = d.Name, Verified = d.Verified, IsDefault = d.IsDefault, SupportedServices = d.SupportedServices };
        }
        var results = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await products.GetDomainRecordsAsync(p.Key, domain.Name, r.Check, ct))));
        var merged = results.Where(x => x.Result.IsOk)
            .SelectMany(x => x.Result.Value!.Select(rec => new MergedDnsRecord(x.Product.Key, x.Product.Name, rec)))
            .OrderBy(x => x.Record.Type, StringComparer.Ordinal).ThenBy(x => x.Record.Name, StringComparer.Ordinal).ToList();
        // Until BlueID finds its TXT record the domain is not the tenant's: that record comes first (contract 1.23, B-03).
        if (!domain.Verified && !string.IsNullOrEmpty(domain.VerificationRecord))
            merged.Insert(0, new MergedDnsRecord(Systems.BlueId, "BlueID", new DnsRecord
            {
                Id = "verify", Type = "TXT", Name = domain.Name, Value = domain.VerificationRecord, Ttl = 3600, Required = true, PurposeKey = "domains.purpose.verify",
            }));
        var sources = results.Select(x => new ProductDnsSource(x.Product.Key, x.Product.Name,
            SourceDto.From(x.Product.Key, x.Result.Map(v => v.Count), x.Product.AdminCenterUrl))).ToList();
        int Count(string s) => merged.Count(m => m.Record.Check?.Status == s);
        return new DnsRecordsDto(domain.Name, domain.SupportedServices ?? [], merged, sources, Count("OK"), Count("MISSING"), Count("MISMATCH"), Count("UNKNOWN"));
    }
}

// ---------- setup guide (spec 6.6) ----------

/// <param name="Group">Where the page lists it: <c>start</c>, <c>security</c> or <c>organization</c>.</param>
public sealed record SetupStep(string Key, string State, string? Request, string? Url, string? Detail, string Group = "start");

public sealed record SetupGuideDto(IReadOnlyList<SetupStep> Steps, int Done, int Total);

public sealed record GetSetupGuide : IRequest<SetupGuideDto>;

/// <summary>Steps computed live from the sources (no stored checklist): own domain, DNS of each product, users, mail migration, how people
/// sign in, and what the organization shows of itself (docs/11 M-245).</summary>
public sealed class GetSetupGuideHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ISender mediator) : IRequestHandler<GetSetupGuide, SetupGuideDto>
{
    public async Task<SetupGuideDto> Handle(GetSetupGuide request, CancellationToken ct)
    {
        var steps = new List<SetupStep>();
        var domains = await directory.ListDomainsAsync(ct);
        var custom = domains.Value?.Items.FirstOrDefault(d => d.Verified && d.IsDefault) ?? domains.Value?.Items.FirstOrDefault(d => d.Verified);
        steps.Add(domains.IsOk
            ? new SetupStep("domain", custom is null ? "Todo" : "Done", null, "/setup/domains", custom?.Name)
            : new SetupStep("domain", domains.State.ToString(), domains.Reason, null, null));

        if (custom is not null)
        {
            var dns = await mediator.Send(new GetDnsRecords(custom.Name, true), ct);
            var required = dns.Records.Where(x => x.Record.Required).ToList();
            var allOk = required.Count > 0 && required.All(x => x.Record.Check?.Status == "OK");
            // A product that did not answer may need records of its own: not done until it says so.
            var silent = dns.Sources.Any(s => s.Records.State == nameof(SourceState.Unavailable));
            steps.Add(new SetupStep("dns", !allOk ? "Todo" : silent ? nameof(SourceState.Unavailable) : "Done", null, "/setup/domains/" + custom.Name, required.Count(x => x.Record.Check?.Status != "OK").ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        else
        {
            steps.Add(new SetupStep("dns", "Blocked", null, "/setup/domains", null));
        }

        var users = await directory.ListUsersAsync(new UserQuery { Filter = "accountType eq \"MEMBER\"", Top = 2, Count = true }, ct);
        steps.Add(users.IsOk
            ? new SetupStep("users", (users.Value!.Count ?? users.Value.Items.Count) > 1 ? "Done" : "Todo", null, "/users", null)
            : new SetupStep("users", users.State.ToString(), users.Reason, "/users", null));

        var mail = products.Products.FirstOrDefault(p => p.Key == Systems.Mail);
        if (mail is not null)
        {
            var links = await products.GetLinksAsync(mail.Key, ct);
            var import = links.Value?.FirstOrDefault(l => l.Key == "import")?.Url;
            steps.Add(new SetupStep("migrateMail", links.IsOk ? (import is null ? "NotOffered" : "Optional") : links.State.ToString(), null, import ?? mail.AdminCenterUrl, mail.Name));
        }
        await AddBlueIdStepsAsync(steps, ct);
        return new SetupGuideDto(steps, steps.Count(s => s.State == "Done"), steps.Count);
    }

    /// <summary>What BlueID's admin API tells (contract 1.23): the policies, who the global administrators are, the look and the contact.</summary>
    private async Task AddBlueIdStepsAsync(List<SetupStep> steps, CancellationToken ct)
    {
        const string security = "security", organization = "organization";
        var api = blueIdAdmin.AdminApiEnabled;
        SetupStep Step<T>(string key, string url, string group, SourceResult<T>? source, Func<T, bool> done, Func<T, string?>? detail = null) => source switch
        {
            null => new SetupStep(key, "AwaitingBlueId", "B-02", url, null, group),
            { IsOk: true } => new SetupStep(key, done(source.Value!) ? "Done" : "Todo", null, url, detail?.Invoke(source.Value!), group),
            _ => new SetupStep(key, source.State.ToString(), source.Reason, url, null, group),
        };
        static bool On(System.Text.Json.JsonElement policy, string field) => policy.TryGetProperty(field, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
        static int GlobalAdmins(IReadOnlyList<AdminRoleAssignment> all) => all.Where(a => a.Role == Security.AdminRoles.GlobalAdmin && a.OrgUnitId is null && a.UserId is not null).Select(a => a.UserId ?? a.UserPrincipalName).Distinct().Count();

        var mfa = api ? blueIdAdmin.GetPolicyAsync("mfa", ct) : null;
        var reset = api ? blueIdAdmin.GetPolicyAsync("self-service-reset", ct) : null;
        var admins = api ? blueIdAdmin.ListAdminRoleAssignmentsAsync(ct) : null;
        var branding = api ? blueIdAdmin.GetBrandingAsync(ct) : null;
        var tenant = api ? blueIdAdmin.GetTenantSettingsAsync(ct) : null;
        steps.Add(Step("mfa", "/settings/security?setting=defaultMfa", security, mfa is null ? null : await mfa, p => On(p, "required")));
        steps.Add(Step("selfServiceReset", "/settings/security?setting=selfServiceReset", security, reset is null ? null : await reset, p => On(p, "enabled")));
        // One person who loses the phone or leaves must not lock the organization out.
        steps.Add(Step("secondAdmin", "/roles", security, admins is null ? null : await admins, a => GlobalAdmins(a) >= 2,
            a => GlobalAdmins(a).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        steps.Add(Step("branding", "/settings/profile?setting=branding", organization, branding is null ? null : await branding, b => b.HasLogo));
        steps.Add(Step("contact", "/settings/profile?setting=organization", organization, tenant is null ? null : await tenant, s => !string.IsNullOrWhiteSpace(s.Profile?.TechnicalContactEmail)));
    }
}

/// <summary>Records as BIND zone lines, for admins who paste them at their DNS host.</summary>
public static class ZoneText
{
    public static string Build(DnsRecordsDto dns)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("; ").Append(dns.Domain).Append('\n');
        foreach (var m in dns.Records)
        {
            var r = m.Record;
            var ttl = (r.Ttl ?? 3600).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var value = r.Type switch
            {
                "TXT" => Txt(r.Value),
                "MX" => $"{r.Priority ?? 0} {r.Value}.",
                "SRV" => $"{r.Priority ?? 0} {r.Weight ?? 0} {r.Port ?? 0} {r.Value}.",
                "CNAME" => r.Value + ".",
                _ => r.Value,
            };
            sb.Append("; ").Append(m.ProductName).Append(r.Required ? "" : " (optional)").Append('\n');
            sb.Append(r.Name).Append(". ").Append(ttl).Append(" IN ").Append(r.Type).Append(' ').Append(value).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>One string of a TXT record holds 255 characters (RFC 1035 3.3): a longer value, such as a DKIM key, is written as several.</summary>
    private static string Txt(string value) =>
        value.Length == 0 ? "\"\"" : string.Join(' ', value.Chunk(255).Select(part =>
            "\"" + new string(part).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\""));
}
