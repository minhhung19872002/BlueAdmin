using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Domains;

public sealed record DomainCapabilities(Capability Add, Capability Verify, Capability ChooseServices, Capability SetDefault, Capability Remove);

public sealed record DomainsDto(SourceDto<IReadOnlyList<DirectoryDomain>> Domains, DomainCapabilities Capabilities);

/// <summary>A DNS record with the product that needs it (one merged table, spec 6.6).</summary>
public sealed record MergedDnsRecord(string Product, string ProductName, DnsRecord Record);

public sealed record ProductDnsSource(string Product, string Name, SourceDto<int> Records);

public sealed record DnsRecordsDto(string Domain, IReadOnlyList<string> Services, IReadOnlyList<MergedDnsRecord> Records, IReadOnlyList<ProductDnsSource> Sources,
    int Ok, int Missing, int Mismatch, int Unknown);

public static class DomainCaps
{
    /// <summary>Add, verify, services, default and removal are /admin/v1 operations not in contract 1.21 (request B-03, "Tên miền").</summary>
    public static readonly DomainCapabilities Pending = new(new(false, "B-03"), new(false, "B-03"), new(false, "B-03"), new(false, "B-03"), new(false, "B-03"));
}

public sealed record ListDomains : IRequest<DomainsDto>;

public sealed class ListDomainsHandler(IBlueIdDirectory directory) : IRequestHandler<ListDomains, DomainsDto>
{
    public async Task<DomainsDto> Handle(ListDomains request, CancellationToken ct) =>
        new(SourceDto.From(Systems.BlueId, (await directory.ListDomainsAsync(ct)).Map<IReadOnlyList<DirectoryDomain>>(p => p.Items)), DomainCaps.Pending);
}

/// <summary>Records of every product for one domain in one table; <c>check</c> asks each product to look up DNS now (contract 7).</summary>
public sealed record GetDnsRecords(string Domain, bool Check) : IRequest<DnsRecordsDto>;

public sealed class GetDnsRecordsHandler(IBlueIdDirectory directory, IProductAdmin products) : IRequestHandler<GetDnsRecords, DnsRecordsDto>
{
    public async Task<DnsRecordsDto> Handle(GetDnsRecords r, CancellationToken ct)
    {
        var name = r.Domain.Trim().ToLowerInvariant();
        var domain = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(d => d.Name == name) ?? throw AppException.NotFound("domain_not_found");
        var results = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await products.GetDomainRecordsAsync(p.Key, domain.Name, r.Check, ct))));
        var merged = results.Where(x => x.Result.IsOk)
            .SelectMany(x => x.Result.Value!.Select(rec => new MergedDnsRecord(x.Product.Key, x.Product.Name, rec)))
            .OrderBy(x => x.Record.Type, StringComparer.Ordinal).ThenBy(x => x.Record.Name, StringComparer.Ordinal).ToList();
        var sources = results.Select(x => new ProductDnsSource(x.Product.Key, x.Product.Name,
            SourceDto.From(x.Product.Key, x.Result.Map(v => v.Count), x.Product.AdminCenterUrl))).ToList();
        int Count(string s) => merged.Count(m => m.Record.Check?.Status == s);
        return new DnsRecordsDto(domain.Name, domain.SupportedServices ?? [], merged, sources, Count("OK"), Count("MISSING"), Count("MISMATCH"), Count("UNKNOWN"));
    }
}

// ---------- setup guide (spec 6.6) ----------

public sealed record SetupStep(string Key, string State, string? Request, string? Url, string? Detail);

public sealed record SetupGuideDto(IReadOnlyList<SetupStep> Steps, int Done, int Total);

public sealed record GetSetupGuide : IRequest<SetupGuideDto>;

/// <summary>Steps computed live from the sources (no stored checklist): own domain, DNS of each product, users, mail migration.</summary>
public sealed class GetSetupGuideHandler(IBlueIdDirectory directory, IProductAdmin products, ISender mediator) : IRequestHandler<GetSetupGuide, SetupGuideDto>
{
    public async Task<SetupGuideDto> Handle(GetSetupGuide request, CancellationToken ct)
    {
        var steps = new List<SetupStep>();
        var domains = await directory.ListDomainsAsync(ct);
        var custom = domains.Value?.Items.FirstOrDefault(d => d.Verified && d.IsDefault) ?? domains.Value?.Items.FirstOrDefault(d => d.Verified);
        steps.Add(domains.IsOk
            ? new SetupStep("domain", custom is null ? "Todo" : "Done", custom is null ? "B-03" : null, "/setup/domains", custom?.Name)
            : new SetupStep("domain", domains.State.ToString(), domains.Reason, null, null));

        if (custom is not null)
        {
            var dns = await mediator.Send(new GetDnsRecords(custom.Name, true), ct);
            var required = dns.Records.Where(x => x.Record.Required).ToList();
            var allOk = required.Count > 0 && required.All(x => x.Record.Check?.Status == "OK");
            steps.Add(new SetupStep("dns", allOk ? "Done" : "Todo", null, "/setup/domains/" + custom.Name, required.Count(x => x.Record.Check?.Status != "OK").ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
        return new SetupGuideDto(steps, steps.Count(s => s.State == "Done"), steps.Count);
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
                "TXT" => "\"" + r.Value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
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
}
