using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Partners;

/// <summary>
/// Partner relationships as in Settings › Partner relationships of the Microsoft 365 admin center (docs/11 M-206 to M-208): the partners that
/// manage this organization with the roles it accepted, and the organizations this one manages. Kept by BlueID (contract 1.87, B-58).
/// </summary>
/// <param name="Mine">Customers the admin may enter: they are one of the people named for it.</param>
public sealed record PartnersDto(SourceDto<IReadOnlyList<PartnerRelationship>> Partners, SourceDto<IReadOnlyList<CustomerRelationship>> Customers,
    SourceDto<IReadOnlyList<CustomerInvitation>> Invitations, SourceDto<IReadOnlyList<string>> DelegableRoles, IReadOnlyList<string> Mine, bool CanEdit);

public sealed record GetPartners : IRequest<PartnersDto>;

public sealed class GetPartnersHandler(IBlueIdPartners partners, ICurrentAdmin admin) : IRequestHandler<GetPartners, PartnersDto>
{
    public async Task<PartnersDto> Handle(GetPartners r, CancellationToken ct)
    {
        var incoming = partners.ListPartnersAsync(ct);
        var customers = partners.ListCustomersAsync(ct);
        var invitations = partners.ListInvitationsAsync(ct);
        var roles = partners.DelegableRolesAsync(ct);
        await Task.WhenAll(incoming, customers, invitations, roles);
        var mine = (customers.Result.Value ?? []).Where(c => c.Status == "ACTIVE" && c.People.Any(p => p.UserId == admin.Sub)).Select(c => c.Id).ToList();
        return new(SourceDto.From(Systems.BlueId, incoming.Result), SourceDto.From(Systems.BlueId, customers.Result), SourceDto.From(Systems.BlueId, invitations.Result),
            SourceDto.From(Systems.BlueId, roles.Result), mine, admin.Has(Permission.RolesWrite) && admin.Partner is null);
    }
}

public static class PartnerRules
{
    public const int MaxDays = 730;
    public const int MaxPeople = 100;

    public static string Code(string? code) =>
        string.IsNullOrWhiteSpace(code) ? throw AppException.Invalid("field_required", "code")
        : code.Trim().Length > 200 ? throw AppException.Invalid("partner_invitation_not_found", "code") : code.Trim();

    public static IReadOnlyList<string> Roles(IReadOnlyList<string>? roles) =>
        roles?.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } list ? list : throw AppException.Invalid("field_required", "roles");

    /// <summary>These hand over or take back power over an organization: a recent sign-in, never from a partner's own session.</summary>
    public static void Sensitive(ICurrentAdmin admin, IClock clock, IAppSettings settings)
    {
        if (admin.Partner is not null) throw AppException.Forbidden();
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
    }
}

public sealed record LookAtInvitation(string? Code) : IRequest<PartnerInvitation>;

public sealed class LookAtInvitationHandler(IBlueIdPartners partners) : IRequestHandler<LookAtInvitation, PartnerInvitation>
{
    public async Task<PartnerInvitation> Handle(LookAtInvitation r, CancellationToken ct) => (await partners.LookAsync(PartnerRules.Code(r.Code), ct)).OrThrow();
}

public sealed record AcceptPartner(string? Code, IReadOnlyList<string>? Roles, string? PartnerName) : IRequest<PartnerRelationship>;

public sealed class AcceptPartnerHandler(IBlueIdPartners partners, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<AcceptPartner, PartnerRelationship>
{
    public async Task<PartnerRelationship> Handle(AcceptPartner r, CancellationToken ct)
    {
        var code = PartnerRules.Code(r.Code);
        var roles = PartnerRules.Roles(r.Roles);
        PartnerRules.Sensitive(admin, clock, settings);
        return (await partners.AcceptAsync(code, roles, r.PartnerName, ct)).OrThrow();
    }
}

public sealed record DeclinePartner(string? Code, string? PartnerName) : IRequest<Unit>;

public sealed class DeclinePartnerHandler(IBlueIdPartners partners) : IRequestHandler<DeclinePartner, Unit>
{
    public async Task<Unit> Handle(DeclinePartner r, CancellationToken ct)
    {
        (await partners.DeclineAsync(PartnerRules.Code(r.Code), r.PartnerName, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record RemovePartnerRole(string Id, string Role) : IRequest<PartnerRelationship>;

public sealed class RemovePartnerRoleHandler(IBlueIdPartners partners) : IRequestHandler<RemovePartnerRole, PartnerRelationship>
{
    public async Task<PartnerRelationship> Handle(RemovePartnerRole r, CancellationToken ct) => (await partners.RemoveRoleAsync(r.Id, r.Role, ct)).OrThrow();
}

public sealed record EndPartner(string Id) : IRequest<PartnerRelationship>;

public sealed class EndPartnerHandler(IBlueIdPartners partners) : IRequestHandler<EndPartner, PartnerRelationship>
{
    public async Task<PartnerRelationship> Handle(EndPartner r, CancellationToken ct) => (await partners.EndPartnerAsync(r.Id, ct)).OrThrow();
}

/// <summary>A new invitation; its code is in the answer once and kept nowhere here.</summary>
public sealed record InviteCustomer(string? Name, IReadOnlyList<string>? Roles, int Days) : IRequest<CreatedCustomerInvitation>;

public sealed class InviteCustomerHandler(IBlueIdPartners partners, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<InviteCustomer, CreatedCustomerInvitation>
{
    public async Task<CreatedCustomerInvitation> Handle(InviteCustomer r, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length is 0 or > 128) throw AppException.Invalid("partner_name_invalid", "name");
        var roles = PartnerRules.Roles(r.Roles);
        if (r.Days is < 1 or > PartnerRules.MaxDays) throw AppException.Invalid("field_invalid", "days");
        PartnerRules.Sensitive(admin, clock, settings);
        return (await partners.InviteAsync(name, roles, r.Days, ct)).OrThrow();
    }
}

public sealed record WithdrawInvitation(string Id) : IRequest<Unit>;

public sealed class WithdrawInvitationHandler(IBlueIdPartners partners) : IRequestHandler<WithdrawInvitation, Unit>
{
    public async Task<Unit> Handle(WithdrawInvitation r, CancellationToken ct)
    {
        (await partners.WithdrawAsync(r.Id, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record SetCustomerPeople(string Id, IReadOnlyList<PartnerPersonRoles>? People) : IRequest<CustomerRelationship>;

public sealed class SetCustomerPeopleHandler(IBlueIdPartners partners, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<SetCustomerPeople, CustomerRelationship>
{
    public async Task<CustomerRelationship> Handle(SetCustomerPeople r, CancellationToken ct)
    {
        var people = r.People ?? throw AppException.Invalid("field_required", "people");
        if (people.Count > PartnerRules.MaxPeople || people.Any(p => string.IsNullOrWhiteSpace(p.UserId) || p.Roles is null or { Count: 0 }) || people.DistinctBy(p => p.UserId).Count() != people.Count)
            throw AppException.Invalid("partner_people_invalid", "people");
        PartnerRules.Sensitive(admin, clock, settings);
        return (await partners.SetPeopleAsync(r.Id, people, ct)).OrThrow();
    }
}

public sealed record EndCustomer(string Id) : IRequest<CustomerRelationship>;

public sealed class EndCustomerHandler(IBlueIdPartners partners) : IRequestHandler<EndCustomer, CustomerRelationship>
{
    public async Task<CustomerRelationship> Handle(EndCustomer r, CancellationToken ct) => (await partners.EndCustomerAsync(r.Id, ct)).OrThrow();
}
