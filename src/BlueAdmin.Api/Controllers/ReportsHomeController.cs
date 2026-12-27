using System.Text;
using System.Text.RegularExpressions;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Audit;
using BlueAdmin.Application.Features.Home;
using BlueAdmin.Application.Features.Reports;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Usage reports merged from the products (spec 6.9, contract 10).</summary>
[ApiController]
[Route("api/reports")]
public sealed partial class ReportsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.ReportsRead)]
    public Task<ReportCatalogDto> Catalog(CancellationToken ct) => mediator.Send(new GetReportCatalog(), ct);

    [HttpGet("active-users")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<ActiveUsersDto> ActiveUsers([FromQuery] string period = "D30", CancellationToken ct = default) => mediator.Send(new GetActiveUsers(period), ct);

    /// <summary>Everyone, with the days they were active in each product (docs/11 M-251).</summary>
    [HttpGet("active-users/details")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<ActiveUserDetailsDto> ActiveUserDetails([FromQuery] string period = "D30", CancellationToken ct = default) => mediator.Send(new GetActiveUserDetails(period), ct);

    [HttpGet("active-users/details.csv")]
    [RequirePermission(Permission.ReportsRead)]
    public async Task<IActionResult> ActiveUserDetailsCsv([FromQuery] string period = "D30", CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportActiveUserDetails(period), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"active-users-{period}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>Activity of the collaboration groups in every product (docs/11 M-260).</summary>
    [HttpGet("group-activity")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<GroupActivityDto> GroupActivity([FromQuery] string period = "D30", CancellationToken ct = default) => mediator.Send(new GetGroupActivity(period), ct);

    [HttpGet("group-activity.csv")]
    [RequirePermission(Permission.ReportsRead)]
    public async Task<IActionResult> GroupActivityCsv([FromQuery] string period = "D30", CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportGroupActivity(period), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"group-activity-{period}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("adoption")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<AdoptionDto> Adoption([FromQuery] string period = "D30", [FromQuery] string? groupId = null, CancellationToken ct = default) =>
        mediator.Send(new GetAdoption(period, string.IsNullOrWhiteSpace(groupId) ? null : groupId), ct);

    [HttpGet("adoption/history")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<IReadOnlyList<AdoptionDay>> AdoptionHistory([FromQuery] string period = "D30", CancellationToken ct = default) => mediator.Send(new GetAdoptionHistory(period), ct);

    /// <summary>One category of the score by product, frequency and department, office or country (docs/11 M-271).</summary>
    [HttpGet("adoption/{category}")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<AdoptionCategoryDto> AdoptionCategory(string category, [FromQuery] string period = "D30", CancellationToken ct = default) => mediator.Send(new GetAdoptionCategory(category, period), ct);

    [HttpGet("monthly-active-users")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<IReadOnlyList<MonthlyActiveUsers>> MonthlyActiveUsers(CancellationToken ct) => mediator.Send(new GetMonthlyActiveUsers(), ct);

    [HttpGet("{product}/{name}")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<ReportDto> Get(string product, string name, [FromQuery] string period = "D30", [FromQuery] string? cursor = null, CancellationToken ct = default) =>
        mediator.Send(new GetReport(product, name, period, cursor), ct);

    [HttpGet("{product}/{name}.csv")]
    [RequirePermission(Permission.ReportsRead)]
    public async Task<IActionResult> Csv(string product, string name, [FromQuery] string period = "D30", CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportReport(product, name, period), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"{SafeName().Replace(product + "-" + name, "_")}-{period}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [GeneratedRegex("[^A-Za-z0-9_-]")]
    private static partial Regex SafeName();
}

/// <summary>Home data (spec 6.1) and admin search.</summary>
[ApiController]
[Route("api")]
public sealed class HomeController(ISender mediator) : ControllerBase
{
    [HttpGet("home")]
    [RequirePermission(Permission.AdminCenter)]
    public Task<HomeSummaryDto> Home(CancellationToken ct) => mediator.Send(new GetHomeSummary(), ct);

    [HttpGet("admin-centers")]
    [RequirePermission(Permission.AdminCenter)]
    public Task<IReadOnlyList<AdminCenterDto>> AdminCenters(CancellationToken ct) => mediator.Send(new ListAdminCenters(), ct);

    [HttpGet("search")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public Task<SearchDto> Search([FromQuery] string q, CancellationToken ct) => mediator.Send(new AdminSearch(q), ct);

    [HttpGet("notifications")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public Task<NotificationsDto> Notifications(CancellationToken ct) => mediator.Send(new GetNotifications(), ct);

    [HttpGet("notifications/push")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public Task<PushStateDto> PushState(CancellationToken ct) => mediator.Send(new GetPushState(), ct);

    [HttpPost("notifications/push")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public Task<PushStateDto> EnablePush([FromBody] EnablePush body, CancellationToken ct) => mediator.Send(body, ct);

    /// <summary>The endpoint is an address of its own, so it travels in the body.</summary>
    [HttpPost("notifications/push/remove")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public async Task<IActionResult> DisablePush([FromBody] DisablePush body, CancellationToken ct)
    {
        await mediator.Send(body, ct);
        return NoContent();
    }
}

/// <summary>Unified audit log search (spec 6.9): BlueAdmin, products (contract 11), BlueID (B-13).</summary>
[ApiController]
[Route("api/audit/search")]
public sealed class AuditSearchController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.AuditRead)]
    public Task<AuditSearchDto> Search([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? actor, [FromQuery] string? action,
        [FromQuery] string? services, [FromQuery] string? q, [FromQuery] int top = 100, [FromQuery] string? cursor = null, CancellationToken ct = default) =>
        mediator.Send(Query(from, to, actor, action, services, q, top, cursor), ct);

    [HttpGet("export.csv")]
    [RequirePermission(Permission.AuditRead)]
    public async Task<IActionResult> Export([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? actor, [FromQuery] string? action,
        [FromQuery] string? services, [FromQuery] string? q, CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportAudit(Query(from, to, actor, action, services, q, 500, null)), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"audit-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    private static SearchAudit Query(DateTimeOffset? from, DateTimeOffset? to, string? actor, string? action, string? services, string? q, int top, string? cursor) =>
        new(from, to, string.IsNullOrWhiteSpace(actor) ? null : actor.Trim(), string.IsNullOrWhiteSpace(action) ? null : action.Trim(),
            (services ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), string.IsNullOrWhiteSpace(q) ? null : q.Trim(), top, cursor);
}
