using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>
/// License auto-claim (A-048, BlueID 1.29, B-23): when a member first gets a token for a product and holds none of its licenses,
/// BlueID assigns the SKU of the rule — once per person, never to guests, only while a seat is free. BlueID keeps and applies the policy.
/// </summary>
public sealed record AutoClaimRule(string? Resource, string Sku);

public sealed record AutoClaimPolicy(bool Enabled, IReadOnlyList<AutoClaimRule> Rules);

public sealed record AutoClaimDto(SourceDto<AutoClaimPolicy> Policy, bool CanEdit);

public sealed record GetAutoClaim : IRequest<AutoClaimDto>;

public sealed record SaveAutoClaim(bool Enabled, IReadOnlyList<AutoClaimRule>? Rules) : IRequest<AutoClaimDto>;

public static class AutoClaimRules
{
    public const string Kind = "license-auto-claim";
    public const int MaxRules = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SourceResult<AutoClaimPolicy> Read(SourceResult<JsonElement> r) =>
        r.Map(e => e.Deserialize<AutoClaimPolicy>(Json) ?? new AutoClaimPolicy(false, []));
}

public sealed class GetAutoClaimHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetAutoClaim, AutoClaimDto>
{
    public async Task<AutoClaimDto> Handle(GetAutoClaim r, CancellationToken ct)
    {
        if (!blueIdAdmin.AdminApiEnabled) return new AutoClaimDto(SourceDto.Awaiting<AutoClaimPolicy>(Systems.BlueId, "B-02"), false);
        var policy = AutoClaimRules.Read(await blueIdAdmin.GetPolicyAsync(AutoClaimRules.Kind, ct));
        return new AutoClaimDto(SourceDto.From(Systems.BlueId, policy), admin.Has(Permission.AutoClaimWrite));
    }
}

public sealed class SaveAutoClaimHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<SaveAutoClaim, AutoClaimDto>
{
    public async Task<AutoClaimDto> Handle(SaveAutoClaim r, CancellationToken ct)
    {
        // One SKU per product, at most 50 rules (contract 1.29); BlueID checks the SKU and its resource again.
        var rules = (r.Rules ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Sku)).Select(x => x.Sku.Trim()).ToList();
        if (rules.Count > AutoClaimRules.MaxRules || rules.Distinct(StringComparer.Ordinal).Count() != rules.Count) throw AppException.Invalid("policy_value_invalid", "rules");
        var body = new Dictionary<string, JsonElement>
        {
            ["enabled"] = JsonSerializer.SerializeToElement(r.Enabled),
            // The resource is left out: BlueID derives it from the SKU (optional on PUT).
            ["rules"] = JsonSerializer.SerializeToElement(rules.Select(sku => new { sku })),
        };
        var saved = AutoClaimRules.Read(await blueIdAdmin.PutPolicyAsync(AutoClaimRules.Kind, body, ["enabled", "rules"], ct));
        saved.OrThrow();
        return new AutoClaimDto(SourceDto.From(Systems.BlueId, saved), admin.Has(Permission.AutoClaimWrite));
    }
}
