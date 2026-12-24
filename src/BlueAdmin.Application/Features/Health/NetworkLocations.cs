using System.Globalization;
using System.Net;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Health;

/// <summary>
/// Network connectivity › Locations (docs/11 M-292): the organization's offices with their address ranges, kept in BlueAdmin. Connection
/// quality per office is in <see cref="GetNetworkQuality"/>.
/// </summary>
public static class NetworkLocationRules
{
    public const int MaxLocations = 500;
    public const int MaxRanges = 100;
    public const int MaxName = 100;
    public const int MaxPlace = 100;

    /// <summary>The office with the narrowest egress range that holds this address.</summary>
    public static NetworkLocation? OfficeOf(string? address, IEnumerable<NetworkLocation> offices)
    {
        if (!IPAddress.TryParse(address, out var ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return offices
            .SelectMany(o => o.EgressRanges.Select(r => (Office: o, Net: IPNetwork.TryParse(r, out var n) ? n : (IPNetwork?)null)))
            .Where(x => x.Net is { } n && n.BaseAddress.AddressFamily == ip.AddressFamily && n.Contains(ip))
            .OrderByDescending(x => x.Net!.Value.PrefixLength)
            .Select(x => x.Office)
            .FirstOrDefault();
    }

    /// <summary>
    /// The office a product's network (/24 or /48, contract 10.4) belongs to: the narrowest egress range that holds all of it, else the only
    /// office with a range inside it. Null when no office, or several, use it.
    /// </summary>
    public static NetworkLocation? OfficeOfNetwork(string? network, IEnumerable<NetworkLocation> offices)
    {
        if (!IPNetwork.TryParse(network, out var net)) return null;
        var ranges = offices
            .SelectMany(o => o.EgressRanges.Select(r => (Office: o, Net: IPNetwork.TryParse(r, out var n) ? n : (IPNetwork?)null)))
            .Where(x => x.Net is { } n && n.BaseAddress.AddressFamily == net.BaseAddress.AddressFamily)
            .Select(x => (x.Office, Net: x.Net!.Value))
            .ToList();
        var holders = ranges.Where(x => x.Net.PrefixLength <= net.PrefixLength && x.Net.Contains(net.BaseAddress)).ToList();
        if (holders.Count > 0) return holders.MaxBy(x => x.Net.PrefixLength).Office;
        var inside = ranges.Where(x => net.Contains(x.Net.BaseAddress)).Select(x => x.Office).DistinctBy(o => o.Id).Take(2).ToList();
        return inside.Count == 1 ? inside[0] : null;
    }

    /// <summary>Canonical CIDR ("10.1.0.0/16"), or null when the text is not one. A bare address counts as a single-host range.</summary>
    public static string? Cidr(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (!t.Contains('/', StringComparison.Ordinal))
        {
            if (!IPAddress.TryParse(t, out var ip)) return null;
            t = $"{ip}/{(ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128)}";
        }
        return IPNetwork.TryParse(t, out var net) ? net.ToString() : null;
    }
}

public sealed record NetworkLocationInput(Guid? Id, string Name, string? City, string? Country, IReadOnlyList<string>? Subnets, IReadOnlyList<string>? EgressRanges);

public sealed record NetworkLocationsDto(IReadOnlyList<NetworkLocation> Locations, bool CanEdit);

public sealed record GetNetworkLocations : IRequest<NetworkLocationsDto>;

public sealed class GetNetworkLocationsHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetNetworkLocations, NetworkLocationsDto>
{
    public async Task<NetworkLocationsDto> Handle(GetNetworkLocations request, CancellationToken ct)
    {
        var list = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.NetworkLocations).FirstOrDefaultAsync(ct) ?? [];
        return new NetworkLocationsDto(list.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList(), admin.Has(Permission.SettingsWrite));
    }
}

/// <summary>The address this admin's browser reaches BlueAdmin from, and the office whose egress addresses hold it (docs/11 M-294).</summary>
public sealed record NetworkTestDto(string? Address, string? Office);

public sealed record GetNetworkTest : IRequest<NetworkTestDto>;

public sealed class GetNetworkTestHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetNetworkTest, NetworkTestDto>
{
    public async Task<NetworkTestDto> Handle(GetNetworkTest request, CancellationToken ct)
    {
        var list = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.NetworkLocations).FirstOrDefaultAsync(ct) ?? [];
        return new NetworkTestDto(admin.Ip, NetworkLocationRules.OfficeOf(admin.Ip, list)?.Name);
    }
}

/// <summary>Saves the whole list (add, edit, delete and CSV import all send it); one audit row with what changed.</summary>
public sealed record SaveNetworkLocations(IReadOnlyList<NetworkLocationInput> Locations) : IRequest<NetworkLocationsDto>;

public sealed class SaveNetworkLocationsHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator)
    : IRequestHandler<SaveNetworkLocations, NetworkLocationsDto>
{
    public async Task<NetworkLocationsDto> Handle(SaveNetworkLocations r, CancellationToken ct)
    {
        if (r.Locations.Count > NetworkLocationRules.MaxLocations) throw AppException.Invalid("too_many_locations", "locations");
        var next = new List<NetworkLocation>();
        foreach (var (l, i) in r.Locations.Select((l, i) => (l, i)))
        {
            var name = l.Name?.Trim() ?? "";
            if (name.Length is 0 or > NetworkLocationRules.MaxName) throw AppException.Invalid("location_name_invalid", $"locations[{i}].name");
            if (next.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) throw AppException.Invalid("location_name_taken", $"locations[{i}].name");
            next.Add(new NetworkLocation
            {
                Id = l.Id ?? Guid.NewGuid(),
                Name = name,
                City = Place(l.City, i, "city"),
                Country = Place(l.Country, i, "country"),
                Subnets = Ranges(l.Subnets, i, "subnets"),
                EgressRanges = Ranges(l.EgressRanges, i, "egressRanges"),
            });
        }
        var taken = next.SelectMany(l => l.Subnets.Select(s => (s, l.Name))).GroupBy(x => x.s, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (taken is not null) throw AppException.Invalid("subnet_in_two_locations", "subnets");

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        var before = prefs.NetworkLocations.Select(l => l.Id).ToHashSet();
        var after = next.Select(l => l.Id).ToHashSet();
        prefs.NetworkLocations = next;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("network.locations.update", "org", admin.TenantId, null, true,
            details: new Dictionary<string, string>
            {
                ["count"] = next.Count.ToString(CultureInfo.InvariantCulture),
                ["added"] = after.Count(id => !before.Contains(id)).ToString(CultureInfo.InvariantCulture),
                ["removed"] = before.Count(id => !after.Contains(id)).ToString(CultureInfo.InvariantCulture),
            }, ct: ct);
        return await mediator.Send(new GetNetworkLocations(), ct);
    }

    private static string? Place(string? v, int i, string field)
    {
        var t = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        return t is { Length: > NetworkLocationRules.MaxPlace } ? throw AppException.Invalid("too_long", $"locations[{i}].{field}") : t;
    }

    private static List<string> Ranges(IReadOnlyList<string>? v, int i, string field)
    {
        var list = new List<string>();
        foreach (var s in v ?? [])
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var cidr = NetworkLocationRules.Cidr(s) ?? throw AppException.Invalid("subnet_invalid", $"locations[{i}].{field}");
            if (!list.Contains(cidr, StringComparer.OrdinalIgnoreCase)) list.Add(cidr);
        }
        return list.Count > NetworkLocationRules.MaxRanges ? throw AppException.Invalid("too_many_subnets", $"locations[{i}].{field}") : list;
    }
}
