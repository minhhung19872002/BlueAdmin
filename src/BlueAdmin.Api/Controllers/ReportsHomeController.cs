using System.Text;
using System.Text.RegularExpressions;
using BlueAdmin.Api.Auth;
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

    [HttpGet("search")]
    [RequirePermission(Permission.AdminCenter)]
    public Task<SearchDto> Search([FromQuery] string q, CancellationToken ct) => mediator.Send(new AdminSearch(q), ct);
}
