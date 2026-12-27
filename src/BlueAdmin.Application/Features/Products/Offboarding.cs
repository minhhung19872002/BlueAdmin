using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Operations;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.Application.Features.Products;

/// <summary>A step BlueAdmin runs itself at BlueID (spec 6.2.7).</summary>
public sealed record DirectoryStep(string Id, bool DefaultSelected, Capability Capability, int? Count, IReadOnlyList<string>? Conflicts = null, bool Destructive = false);

public sealed record ProductOffboarding(string Product, string Name, string? AdminCenterUrl, SourceDto<IReadOnlyList<OffboardingStep>> Steps);

public sealed record OffboardingPlanDto(string UserId, string DisplayName, string UserPrincipalName, string? ManagerId, string? ManagerName,
    IReadOnlyList<DirectoryStep> Directory, IReadOnlyList<ProductOffboarding> Products);

public sealed record ProductStepsInput(string Product, IReadOnlyList<OffboardingSelection> Steps);

/// <summary><c>SharedMailboxOwner</c>: who owns the mailbox after <c>convertToShared</c>; empty keeps the manager (BlueID 8.6).</summary>
public sealed record OffboardingInput(IReadOnlyList<string>? Directory, IReadOnlyList<ProductStepsInput>? Products, string? SharedMailboxOwner = null);

/// <summary><c>Field</c>: the product's rejected parameter as "&lt;step&gt;.&lt;parameter&gt;", on the step it names.</summary>
public sealed record PreviewItem(string Key, string Status, string? Code, string? Request, string? Message, string? Field = null);

public static class Offboard
{
    public const string BlockSignIn = "blockSignIn";
    public const string RevokeSessions = "revokeSessions";
    public const string RemoveGroups = "removeGroups";
    public const string RemoveLicenses = "removeLicenses";
    public const string ConvertToShared = "convertToShared";

    /// <summary>Order of BlueID steps: products first (they still hold the license and data), sign-in last.</summary>
    public static readonly IReadOnlyList<string> DirectoryOrder = [RemoveGroups, ConvertToShared, RemoveLicenses, RevokeSessions, BlockSignIn];

    /// <summary>The conversion ends sign-in, sessions and licenses itself; a mailbox whose license goes first is locked (BlueMail D43).</summary>
    public static readonly IReadOnlyList<string> ConvertConflicts = [RemoveLicenses, RevokeSessions, BlockSignIn];

    public static Capability Capability(string id, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) => id switch
    {
        // Not a USER_ADMIN's at BlueID; blocking sign-in ends the sessions anyway.
        RevokeSessions when blueIdAdmin.AdminApiEnabled && !admin.Has(Permission.UsersResetPassword) => new(false, null),
        BlockSignIn or RevokeSessions or ConvertToShared => blueIdAdmin.AdminApiEnabled ? new(true, null) : new(false, "B-02"),
        _ => new(true, null),
    };

    public static void Validate(OffboardingInput input, IProductAdmin products, string userId, ICurrentAdmin admin)
    {
        if (userId == admin.Sub) throw AppException.Invalid("cannot_offboard_self", null);
        var dir = input.Directory ?? [];
        if (dir.Any(d => !DirectoryOrder.Contains(d))) throw AppException.Invalid("step_unknown", "directory");
        if (dir.Contains(RevokeSessions) && !admin.Has(Permission.UsersResetPassword)) throw AppException.Forbidden();
        if (dir.Contains(ConvertToShared) && dir.Any(ConvertConflicts.Contains)) throw AppException.Invalid("step_conflict", "directory");
        if (input.SharedMailboxOwner is { } owner && (!dir.Contains(ConvertToShared) || owner == userId)) throw AppException.Invalid("owner_invalid", "sharedMailboxOwner");
        var prods = input.Products ?? [];
        if (dir.Count == 0 && prods.All(p => p.Steps.Count == 0)) throw AppException.Invalid("no_steps", null);
        if (prods.Select(p => p.Product).Distinct(StringComparer.Ordinal).Count() != prods.Count) throw AppException.Invalid("duplicate_product", "products");
        foreach (var p in prods)
        {
            if (products.Find(p.Product) is null) throw AppException.Invalid("product_not_found", "products");
            if (p.Steps.Count > 50 || p.Steps.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != p.Steps.Count) throw AppException.Invalid("step_unknown", p.Product);
        }
    }

    /// <summary>Directly assigned license (BlueID contract 8.3: <c>assignedVia</c> holds "direct" or group ids); group licenses go with the group.</summary>
    public static bool IsDirect(LicenseAssignment l) => l.AssignedVia is not { Count: > 0 } || l.AssignedVia.Contains("direct");

    public static string ItemStatus(string productStatus) => productStatus switch
    {
        "SUCCEEDED" => "Succeeded",
        "SKIPPED" => "Skipped",
        "RUNNING" => "Pending",
        _ => "Failed",
    };
}

public sealed record GetOffboardingPlan(string UserId) : IRequest<OffboardingPlanDto>;

public sealed class GetOffboardingPlanHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<GetOffboardingPlan, OffboardingPlanDto>
{
    public async Task<OffboardingPlanDto> Handle(GetOffboardingPlan r, CancellationToken ct)
    {
        var user = await directory.GetUserAsync(r.UserId, ct);
        if (user.State == SourceState.NotFound) throw AppException.NotFound("user_not_found");
        var u = user.OrThrow();
        var groups = directory.MemberOfAsync(r.UserId, ct);
        var licenses = directory.UserLicensesAsync(r.UserId, ct);
        var manager = directory.GetManagerAsync(r.UserId, ct);
        var steps = Task.WhenAll(products.OpenTo(admin).Select(async p => new ProductOffboarding(p.Key, p.Name, p.AdminCenterUrl,
            SourceDto.From(p.Key, await products.GetOffboardingStepsAsync(p.Key, r.UserId, ct), p.AdminCenterUrl))));
        await Task.WhenAll(groups, licenses, manager, steps);
        var dir = new List<DirectoryStep>
        {
            new(Offboard.RemoveGroups, true, Offboard.Capability(Offboard.RemoveGroups, blueIdAdmin, admin), groups.Result.Value?.Items.Count(g => g.Membership != "DYNAMIC")),
            new(Offboard.ConvertToShared, false, Offboard.Capability(Offboard.ConvertToShared, blueIdAdmin, admin), null, Offboard.ConvertConflicts, true),
            new(Offboard.RemoveLicenses, true, Offboard.Capability(Offboard.RemoveLicenses, blueIdAdmin, admin), licenses.Result.Value?.Items.Count(Offboard.IsDirect)),
            new(Offboard.RevokeSessions, true, Offboard.Capability(Offboard.RevokeSessions, blueIdAdmin, admin), null),
            new(Offboard.BlockSignIn, true, Offboard.Capability(Offboard.BlockSignIn, blueIdAdmin, admin), null),
        };
        return new OffboardingPlanDto(u.Id, u.DisplayName, u.UserPrincipalName, manager.Result.Value?.Id, manager.Result.Value?.DisplayName, dir, steps.Result);
    }
}

/// <summary>Dry run of every selected step (contract 6.2 <c>dryRun</c>): nothing changes.</summary>
public sealed record PreviewOffboarding(string UserId, OffboardingInput Input) : IRequest<IReadOnlyList<PreviewItem>>;

public sealed class PreviewOffboardingHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin)
    : IRequestHandler<PreviewOffboarding, IReadOnlyList<PreviewItem>>
{
    public async Task<IReadOnlyList<PreviewItem>> Handle(PreviewOffboarding r, CancellationToken ct)
    {
        Offboard.Validate(r.Input, products, r.UserId, admin);
        var user = (await directory.GetUserAsync(r.UserId, ct)).OrThrow();
        var items = new List<PreviewItem>();
        var runs = await Task.WhenAll((r.Input.Products ?? []).Where(p => p.Steps.Count > 0).Select(async p =>
            (p, await products.RunOffboardingAsync(p.Product, r.UserId, p.Steps, true, Guid.NewGuid(), user.DisplayName, ct))));
        foreach (var (p, res) in runs)
        {
            if (!res.IsOk)
            {
                items.AddRange(p.Steps.Select(s =>
                {
                    var own = res.Errors.FirstOrDefault(e => e.Field?.StartsWith(s.Id + ".", StringComparison.Ordinal) == true);
                    return new PreviewItem(p.Product + ":" + s.Id, "WOULD_FAIL", own?.Code ?? res.ErrorCode ?? res.State.ToString(), null, null, own?.Field);
                }));
                continue;
            }
            items.AddRange(res.Value!.Results.Select(x => new PreviewItem(p.Product + ":" + x.Id, x.Status, x.MessageKey, null, x.Message)));
        }
        foreach (var id in Offboard.DirectoryOrder.Where(d => (r.Input.Directory ?? []).Contains(d)))
        {
            var cap = Offboard.Capability(id, blueIdAdmin, admin);
            var refusal = cap.Available && id == Offboard.ConvertToShared ? await ConvertRefusalAsync(user, ct) : null;
            items.Add(!cap.Available
                ? new PreviewItem("ID:" + id, "WOULD_FAIL", "awaiting_blueid", cap.AwaitingRequest, null)
                : refusal is not null
                    ? new PreviewItem("ID:" + id, "WOULD_FAIL", refusal, null, null)
                    : new PreviewItem("ID:" + id, "WOULD_SUCCEED", null, null, null));
        }
        return items;
    }

    /// <summary>What BlueID would refuse (contract 1.24, 8.6) that the directory already shows: not a member, or still someone's manager or owner.</summary>
    private async Task<string?> ConvertRefusalAsync(DirectoryUser user, CancellationToken ct)
    {
        if (user.AccountType != "MEMBER") return "user_not_convertible";
        var reports = await directory.DirectReportsAsync(user.Id, ct);
        return reports.Value is { Items.Count: > 0 } ? "user_has_direct_reports" : null;
    }
}

/// <summary>Runs the plan in the background (spec 6.2.7) and reports each step; product calls carry a requestId so a retry never runs twice.</summary>
public sealed record RunOffboarding(string UserId, OffboardingInput Input) : IRequest<OperationDto>;

public sealed class RunOffboardingHandler(IBlueAdminDb db, ICurrentAdmin admin, IOperationQueue queue, ICurrentSessionId session,
    IBlueIdDirectory directory, IProductAdmin products, ISender mediator) : IRequestHandler<RunOffboarding, OperationDto>
{
    public async Task<OperationDto> Handle(RunOffboarding r, CancellationToken ct)
    {
        Offboard.Validate(r.Input, products, r.UserId, admin);
        var user = (await directory.GetUserAsync(r.UserId, ct)).OrThrow();
        var selected = (r.Input.Products ?? []).Where(p => p.Steps.Count > 0).ToList();
        var requestIds = selected.ToDictionary(p => p.Product, _ => Guid.NewGuid(), StringComparer.Ordinal);
        var items = selected.SelectMany(p => p.Steps.Select(s => new OperationItem { Key = p.Product + ":" + s.Id, Label = user.DisplayName }))
            .Concat(Offboard.DirectoryOrder.Where(d => (r.Input.Directory ?? []).Contains(d)).Select(d => new OperationItem { Key = "ID:" + d, Label = user.DisplayName }))
            .ToList();
        var parameters = new Dictionary<string, string> { ["userId"] = user.Id, ["userName"] = user.DisplayName };
        if (r.Input.SharedMailboxOwner is { } owner) parameters["sharedMailboxOwner"] = owner;
        foreach (var (k, v) in requestIds) parameters["requestId:" + k] = v.ToString("D");

        var productResults = new Dictionary<string, IReadOnlyDictionary<string, OffboardingStepResult>>(StringComparer.Ordinal);
        var (op, _) = await OperationRunner.StartAsync(db, admin, queue, session, OperationKinds.Offboarding, items, parameters, async (sp, operation, item, token) =>
        {
            var system = item.Key[..item.Key.IndexOf(':', StringComparison.Ordinal)];
            var step = item.Key[(system.Length + 1)..];
            if (system == "ID")
            {
                await RunDirectoryStepAsync(sp, user, step, r.Input.SharedMailboxOwner, token);
                item.State = "Succeeded";
                return;
            }
            if (!productResults.TryGetValue(system, out var results))
            {
                try
                {
                    results = await RunProductAsync(sp.GetRequiredService<IProductAdmin>(), system, user, selected.First(p => p.Product == system).Steps, requestIds[system], token);
                }
                catch (AppException ex) when (ex.Code != "awaiting_blueid")
                {
                    // The product refused the whole request; a parameter error names its step as "<step>.<parameter>".
                    item.State = "Failed";
                    item.Code = ex.Code;
                    item.Field = ex.Field is { } f && f.StartsWith(step + ".", StringComparison.Ordinal) ? f : null;
                    return;
                }
                productResults[system] = results;
            }
            if (!results.TryGetValue(step, out var res))
            {
                item.State = "Failed";
                item.Code = "step_result_missing";
                return;
            }
            item.State = Offboard.ItemStatus(res.Status);
            if (item.State == "Failed") item.Code = res.MessageKey ?? "step_failed";
            else if (item.State == "Skipped") item.Code = res.MessageKey;
            if (item.State is "Failed" or "Skipped") item.Message = res.Message;
        }, ct, guard: user.Id);
        return await mediator.Send(new GetOperation(op.Id), ct);
    }

    private static async Task<IReadOnlyDictionary<string, OffboardingStepResult>> RunProductAsync(IProductAdmin products, string product, DirectoryUser user,
        IReadOnlyList<OffboardingSelection> steps, Guid requestId, CancellationToken ct)
    {
        var run = (await products.RunOffboardingAsync(product, user.Id, steps, false, requestId, user.DisplayName, ct)).OrThrow();
        var results = run.Results.ToDictionary(x => x.Id, StringComparer.Ordinal);
        if (run.Operation is { } pending)
        {
            // Long step (contract 8): follow the product's operation until it ends, at most 15 minutes.
            var until = DateTimeOffset.UtcNow.AddMinutes(15);
            var info = pending;
            while (info.Status == "RUNNING" && DateTimeOffset.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                info = (await products.GetOperationAsync(product, pending.Id, ct)).OrThrow();
            }
            foreach (var x in info.Results ?? []) results[x.Id] = x.Status == "RUNNING" ? x with { Status = "FAILED", MessageKey = "operation_timeout" } : x;
        }
        return results;
    }

    private static async Task RunDirectoryStepAsync(IServiceProvider sp, DirectoryUser user, string step, string? owner, CancellationToken ct)
    {
        var directory = sp.GetRequiredService<IBlueIdDirectory>();
        switch (step)
        {
            case Offboard.RemoveGroups:
                foreach (var g in (await directory.MemberOfAsync(user.Id, ct)).OrThrow().Items.Where(g => g.Membership != "DYNAMIC"))
                {
                    (await directory.RemoveGroupMemberAsync(g.Id, user.Id, g.DisplayName, ct)).OrThrow();
                }
                break;
            case Offboard.RemoveLicenses:
                foreach (var l in (await directory.UserLicensesAsync(user.Id, ct)).OrThrow().Items.Where(Offboard.IsDirect))
                {
                    (await directory.RemoveLicenseAsync(user.Id, l.Sku, user.DisplayName, ct)).OrThrow();
                }
                break;
            case Offboard.RevokeSessions:
                (await sp.GetRequiredService<IBlueIdAdmin>().RevokeSessionsAsync(user.Id, user.DisplayName, ct)).OrThrow();
                break;
            case Offboard.ConvertToShared:
                (await sp.GetRequiredService<IBlueIdAdmin>().ConvertToSharedMailboxAsync(user.Id, owner, user.DisplayName, ct)).OrThrow();
                break;
            case Offboard.BlockSignIn:
                (await sp.GetRequiredService<IBlueIdAdmin>().DisableUserAsync(user.Id, user.DisplayName, ct)).OrThrow();
                break;
            default:
                throw AppException.Invalid("step_unknown", "directory");
        }
    }
}
