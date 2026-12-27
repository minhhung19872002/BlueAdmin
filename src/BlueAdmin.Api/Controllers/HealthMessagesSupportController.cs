using BlueAdmin.Api.Http;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Features.Operator;
using BlueAdmin.Application.Features.Support;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Service health (spec 6.8).</summary>
[ApiController]
[Route("api/health")]
public sealed class HealthController(ISender mediator) : ControllerBase
{
    /// <summary>Directory sync status (A-069): SCIM clients, sync agents and federated identity providers at BlueID.</summary>
    [HttpGet("directory-sync")]
    [RequirePermission(Permission.DirectorySyncRead)]
    public Task<BlueAdmin.Application.Features.Health.DirectorySyncDto> DirectorySync(CancellationToken ct) =>
        mediator.Send(new BlueAdmin.Application.Features.Health.GetDirectorySync(), ct);

    /// <summary>Product feedback (A-103): what people sent from inside the products (contract 11.1).</summary>
    [HttpGet("feedback")]
    [RequirePermission(Permission.FeedbackRead)]
    public Task<ProductFeedbackDto> Feedback([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? kind,
        [FromQuery] string? service, [FromQuery] string? cursor, CancellationToken ct) =>
        mediator.Send(new GetProductFeedback(from, to, kind, service, cursor), ct);

    /// <summary>The products' "how likely are you to recommend" surveys (docs/11 M-290, contract 10.5).</summary>
    [HttpGet("feedback/nps")]
    [RequirePermission(Permission.FeedbackRead)]
    public Task<NpsDto> Nps([FromQuery] string period = "D30", [FromQuery] string? service = null, CancellationToken ct = default) => mediator.Send(new GetNps(period, service), ct);

    [HttpGet("feedback/export")]
    [RequirePermission(Permission.FeedbackRead)]
    public async Task<IActionResult> ExportFeedback([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? kind, [FromQuery] string? service, CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportProductFeedback(from, to, kind, service), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"feedback-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet]
    [RequirePermission(Permission.HealthRead)]
    public Task<HealthDto> Get(CancellationToken ct) => mediator.Send(new GetServiceHealth(), ct);

    [HttpGet("incidents/{id:guid}")]
    [RequirePermission(Permission.HealthRead)]
    public Task<IncidentDto> Incident(Guid id, CancellationToken ct) => mediator.Send(new GetIncident(id), ct);

    public sealed record WatchBody(bool Watch);

    /// <summary>Email me at every update of this incident (docs/11 M-280).</summary>
    [HttpPut("incidents/{id:guid}/watch")]
    [RequirePermission(Permission.HealthRead)]
    public Task<DigestPrefsDto> Watch(Guid id, [FromBody] WatchBody body, CancellationToken ct) => mediator.Send(new WatchIncident(id, body.Watch), ct);

    /// <summary>Network connectivity › Locations (docs/11 M-292).</summary>
    [HttpGet("network/locations")]
    [RequirePermission(Permission.HealthRead)]
    public Task<NetworkLocationsDto> Locations(CancellationToken ct) => mediator.Send(new GetNetworkLocations(), ct);

    /// <summary>Network connectivity › Overview and each office's own quality (docs/11 M-291, M-293).</summary>
    [HttpGet("network/quality")]
    [RequirePermission(Permission.HealthRead)]
    public Task<NetworkQualityDto> NetworkQuality([FromQuery] string period, CancellationToken ct) => mediator.Send(new GetNetworkQuality(period), ct);

    /// <summary>Connectivity test (docs/11 M-294): the browser times these three calls; nothing is kept.</summary>
    [HttpGet("network/test")]
    [RequirePermission(Permission.HealthRead)]
    public Task<NetworkTestDto> NetworkTest(CancellationToken ct) => mediator.Send(new GetNetworkTest(), ct);

    private const int TestBytes = 1_000_000;

    [HttpGet("network/test/download")]
    [RequirePermission(Permission.HealthRead)]
    public IActionResult NetworkTestDownload() => File(System.Security.Cryptography.RandomNumberGenerator.GetBytes(TestBytes), "application/octet-stream");

    [HttpPost("network/test/upload")]
    [RequirePermission(Permission.HealthRead)]
    [RequestSizeLimit(TestBytes + 10_000)]
    public IActionResult NetworkTestUpload(IFormFile file) => file.Length > TestBytes ? BadRequest(new { code = "file_too_large" }) : NoContent();

    public sealed record LocationsBody(IReadOnlyList<NetworkLocationInput> Locations);

    [HttpPut("network/locations")]
    [RequirePermission(Permission.SettingsWrite)]
    public Task<NetworkLocationsDto> SaveLocations([FromBody] LocationsBody body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new SaveNetworkLocations(body.Locations, ifMatch), ct);
}

/// <summary>Message center (spec 6.8).</summary>
[ApiController]
[Route("api/messages")]
public sealed class MessagesController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.MessagesRead)]
    public Task<PostListDto> List([FromQuery] string view = "inbox", [FromQuery] string? service = null, [FromQuery] string? category = null, [FromQuery] string? tag = null,
        [FromQuery] string? q = null, [FromQuery] int top = 50, [FromQuery] int skip = 0, [FromQuery] string? relevance = null, [FromQuery] string? timing = null,
        [FromQuery] string? sort = null, [FromQuery] bool descending = false, [FromQuery] bool withRelevance = false,
        [FromQuery] string? rollout = null, [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null, CancellationToken ct = default) =>
        mediator.Send(new ListPosts(view, service, category, tag, q, top, skip, relevance, timing, sort, descending, withRelevance, rollout, from, to), ct);

    [HttpGet("{id:guid}")]
    [RequirePermission(Permission.MessagesRead)]
    public Task<PostDto> Get(Guid id, CancellationToken ct) => mediator.Send(new GetPost(id), ct);

    public sealed record FeedbackBody(bool? Helpful, bool NotRelevant = false, string? Comment = null);

    /// <summary>"Was this helpful?" (docs/11 M-285).</summary>
    [HttpPut("{id:guid}/feedback")]
    [RequirePermission(Permission.MessagesRead)]
    public async Task<IActionResult> Feedback(Guid id, [FromBody] FeedbackBody body, CancellationToken ct)
    {
        await mediator.Send(new RatePost(id, body.Helpful, body.NotRelevant, body.Comment), ct);
        return NoContent();
    }

    [HttpPost("state")]
    [RequirePermission(Permission.MessagesRead)]
    public async Task<IActionResult> State([FromBody] UpdatePostStates body, CancellationToken ct)
    {
        await mediator.Send(body, ct);
        return NoContent();
    }

    public sealed record ShareBody(IReadOnlyList<string> Emails, string? Note, bool CopyToMe = false);

    [HttpPost("{id:guid}/share")]
    [RequirePermission(Permission.MessagesRead)]
    public async Task<IActionResult> Share(Guid id, [FromBody] ShareBody body, CancellationToken ct)
    {
        await mediator.Send(new SharePost(id, body.Emails, body.Note, body.CopyToMe), ct);
        return NoContent();
    }

    [HttpGet("prefs")]
    [RequirePermission(Permission.MessagesRead)]
    public Task<DigestPrefsDto> Prefs(CancellationToken ct) => mediator.Send(new GetDigestPrefs(), ct);

    [HttpPut("prefs")]
    [RequirePermission(Permission.MessagesRead)]
    public Task<DigestPrefsDto> SavePrefs([FromBody] SaveDigestPrefs body, CancellationToken ct) => mediator.Send(body, ct);
}

/// <summary>Support requests of the tenant (spec 6.10).</summary>
[ApiController]
[Route("api/support")]
public sealed class SupportController(ISender mediator) : ControllerBase
{
    [HttpGet("requests")]
    [RequirePermission(Permission.SupportRead)]
    public async Task<IReadOnlyList<SupportRequestDto>> List([FromQuery] string? status = null, [FromQuery] bool mine = false, [FromQuery] string? kind = null, CancellationToken ct = default) =>
        Response.Items(await mediator.Send(new ListSupportRequests(status, mine, kind), ct));

    [HttpGet("requests/export")]
    [RequirePermission(Permission.SupportRead)]
    public async Task<IActionResult> Export([FromQuery] string? status = null, [FromQuery] bool mine = false, CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportSupportRequests(status, mine), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"support-requests-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpPost("requests")]
    [RequirePermission(Permission.SupportWrite)]
    public async Task<IActionResult> Create([FromBody] CreateSupportRequest body, CancellationToken ct)
    {
        var created = await mediator.Send(body, ct);
        return Created($"/api/support/requests/{created.Id}", created);
    }

    [HttpGet("requests/{id:guid}")]
    [RequirePermission(Permission.SupportRead)]
    public Task<SupportRequestDto> Get(Guid id, CancellationToken ct) => mediator.Send(new GetSupportRequest(id), ct);

    public sealed record MessageBody(string Body, string? Status);

    [HttpPost("requests/{id:guid}/messages")]
    [RequirePermission(Permission.SupportWrite)]
    public Task<SupportRequestDto> Reply(Guid id, [FromBody] MessageBody body, CancellationToken ct) => mediator.Send(new ReplySupportRequest(id, body.Body), ct);

    public sealed record NudgeBody(string Reason, string? Note, IReadOnlyList<Guid>? AttachmentIds = null);

    /// <summary>Nudge support on an open request (docs/11 M-188).</summary>
    [HttpPost("requests/{id:guid}/nudge")]
    [RequirePermission(Permission.SupportWrite)]
    public Task<SupportRequestDto> Nudge(Guid id, [FromBody] NudgeBody body, CancellationToken ct) => mediator.Send(new NudgeSupportRequest(id, body.Reason, body.Note, body.AttachmentIds), ct);

    [HttpPost("requests/{id:guid}/close")]
    [RequirePermission(Permission.SupportWrite)]
    public Task<SupportRequestDto> Close(Guid id, CancellationToken ct) => mediator.Send(new CloseSupportRequest(id), ct);

    [HttpPost("requests/{id:guid}/attachments")]
    [RequirePermission(Permission.SupportWrite)]
    [RequestSizeLimit(SupportRules.MaxAttachmentBytes + 64 * 1024)]
    public async Task<IActionResult> Attach(Guid id, IFormFile file, CancellationToken ct)
    {
        var dto = await mediator.Send(new AddSupportAttachment(id, file.FileName, file.ContentType, await Files.ReadAsync(file, ct)), ct);
        return Created($"/api/support/requests/{id}/attachments/{dto.Id}", dto);
    }

    [HttpGet("requests/{id:guid}/attachments/{attachmentId:guid}")]
    [RequirePermission(Permission.SupportRead)]
    public async Task<IActionResult> Download(Guid id, Guid attachmentId, CancellationToken ct) =>
        Files.Download(await mediator.Send(new GetSupportAttachment(id, attachmentId), ct));

    [HttpGet("suggestions")]
    [RequirePermission(Permission.SupportRead)]
    public Task<IReadOnlyList<PostDto>> Suggestions([FromQuery] string q, CancellationToken ct) => mediator.Send(new SuggestArticles(q), ct);
}

/// <summary>"Give feedback" about BlueAdmin (docs/11 M-018), from any page.</summary>
[ApiController]
[Route("api/feedback")]
public sealed class AdminFeedbackController(ISender mediator) : ControllerBase
{
    [HttpPost]
    [RequirePermission(Permission.SignedIn)]
    public async Task<IActionResult> Submit([FromBody] SubmitAdminFeedback body, CancellationToken ct)
    {
        await mediator.Send(body, ct);
        return NoContent();
    }
}

/// <summary>Platform operator area (spec 7): support desk, incidents, posts, overview.</summary>
[ApiController]
[Route("api/operator")]
public sealed class OperatorController(ISender mediator) : ControllerBase
{
    [HttpGet("overview")]
    [RequirePermission(Permission.Operator)]
    public Task<PlatformOverviewDto> Overview(CancellationToken ct) => mediator.Send(new GetPlatformOverview(), ct);

    public sealed record SlugBody(string Slug);

    [HttpPut("tenants/{id}/slug")]
    [RequirePermission(Permission.Operator)]
    public Task<PlatformTenantName> RenameTenant(string id, [FromBody] SlugBody body, CancellationToken ct) => mediator.Send(new RenameTenant(id, body.Slug), ct);

    /// <summary>"Give feedback" sent by admins about BlueAdmin (docs/11 M-018).</summary>
    [HttpGet("admin-feedback")]
    [RequirePermission(Permission.Operator)]
    public Task<AdminFeedbackListDto> AdminFeedback(CancellationToken ct) => mediator.Send(new ListAdminFeedback(), ct);

    /// <summary>App catalog reviews (B-30): what publishers want other organizations to see.</summary>
    [HttpGet("catalog-reviews")]
    [RequirePermission(Permission.Operator)]
    public Task<SourceDto<IReadOnlyList<CatalogReview>>> CatalogReviews([FromQuery] string? status, CancellationToken ct) => mediator.Send(new ListCatalogReviews(status), ct);

    public sealed record ReviewBody(string? Reason, string? Name);

    [HttpPost("catalog-reviews/{applicationId}/approve")]
    [RequirePermission(Permission.Operator)]
    public Task<CatalogReview> ApproveCatalogReview(string applicationId, [FromBody] ReviewBody body, CancellationToken ct) =>
        mediator.Send(new DecideCatalogReview(applicationId, true, null, body.Name), ct);

    [HttpPost("catalog-reviews/{applicationId}/reject")]
    [RequirePermission(Permission.Operator)]
    public Task<CatalogReview> RejectCatalogReview(string applicationId, [FromBody] ReviewBody body, CancellationToken ct) =>
        mediator.Send(new DecideCatalogReview(applicationId, false, body.Reason, body.Name), ct);

    [HttpGet("support")]
    [RequirePermission(Permission.Operator)]
    public async Task<IReadOnlyList<SupportRequestDto>> Desk([FromQuery] string? status = null, [FromQuery] string? severity = null, [FromQuery] string? assigned = null,
        [FromQuery] bool overdue = false, [FromQuery] string? kind = null, [FromQuery] string? q = null, [FromQuery] bool nudged = false,
        [FromQuery] bool escalated = false, CancellationToken ct = default) =>
        Response.Items(await mediator.Send(new DeskQuery(status, severity, assigned, overdue, kind, q, nudged, escalated), ct));

    [HttpGet("support/{id:guid}")]
    [RequirePermission(Permission.Operator)]
    public Task<SupportRequestDto> DeskGet(Guid id, CancellationToken ct) => mediator.Send(new GetSupportRequest(id, true), ct);

    public sealed record DeskUpdateBody(bool? AssignToMe, bool? Unassign, string? Status, string? Severity, string? Nudge, Application.Features.Operator.EscalationInput? Escalation = null);

    [HttpPatch("support/{id:guid}")]
    [RequirePermission(Permission.Operator)]
    public Task<SupportRequestDto> DeskUpdate(Guid id, [FromBody] DeskUpdateBody body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateDeskRequest(id, body.AssignToMe, body.Unassign, body.Status, body.Severity, body.Nudge, ifMatch, body.Escalation), ct);

    [HttpPost("support/{id:guid}/messages")]
    [RequirePermission(Permission.Operator)]
    public Task<SupportRequestDto> DeskReply(Guid id, [FromBody] SupportController.MessageBody body, CancellationToken ct) =>
        mediator.Send(new ReplySupportRequest(id, body.Body, true, body.Status), ct);

    [HttpPost("support/{id:guid}/attachments")]
    [RequirePermission(Permission.Operator)]
    [RequestSizeLimit(SupportRules.MaxAttachmentBytes + 64 * 1024)]
    public async Task<IActionResult> DeskAttach(Guid id, IFormFile file, CancellationToken ct)
    {
        var dto = await mediator.Send(new AddSupportAttachment(id, file.FileName, file.ContentType, await Files.ReadAsync(file, ct), true), ct);
        return Created($"/api/operator/support/{id}/attachments/{dto.Id}", dto);
    }

    [HttpGet("support/{id:guid}/attachments/{attachmentId:guid}")]
    [RequirePermission(Permission.Operator)]
    public async Task<IActionResult> DeskDownload(Guid id, Guid attachmentId, CancellationToken ct) =>
        Files.Download(await mediator.Send(new GetSupportAttachment(id, attachmentId, true), ct));

    public sealed record SessionBody(string UserId, string Reason, int Minutes);

    [HttpPost("support/{id:guid}/support-session")]
    [RequirePermission(Permission.Operator)]
    public Task<BlueAdmin.Application.Integrations.BlueId.SupportSessionStart> Session(Guid id, [FromBody] SessionBody body, CancellationToken ct) =>
        mediator.Send(new OpenSupportSession(id, body.UserId, body.Reason, body.Minutes), ct);

    [HttpGet("support/{id:guid}/session-requests")]
    [RequirePermission(Permission.Operator)]
    public Task<BlueAdmin.Application.Features.Common.SourceDto<IReadOnlyList<BlueAdmin.Application.Integrations.BlueId.SupportAccessRequest>>> SessionRequests(Guid id, CancellationToken ct) =>
        mediator.Send(new ListSupportSessionRequests(id), ct);

    [HttpPost("support/{id:guid}/session-requests/{sessionRequestId}/start")]
    [RequirePermission(Permission.Operator)]
    public Task<BlueAdmin.Application.Integrations.BlueId.SupportSessionStart> StartSession(Guid id, string sessionRequestId, CancellationToken ct) =>
        mediator.Send(new StartSupportSession(id, sessionRequestId), ct);

    [HttpGet("incidents")]
    [RequirePermission(Permission.Operator)]
    public Task<HealthDto> Incidents(CancellationToken ct) => mediator.Send(new ListIncidentsForOperator(), ct);

    [HttpGet("incidents/{id:guid}")]
    [RequirePermission(Permission.Operator)]
    public Task<IncidentDto> Incident(Guid id, CancellationToken ct) => mediator.Send(new GetIncidentForOperator(id), ct);

    [HttpPost("incidents")]
    [RequirePermission(Permission.Operator)]
    public Task<IncidentDto> CreateIncident([FromBody] IncidentInput body, CancellationToken ct) => mediator.Send(new CreateIncident(body), ct);

    public sealed record UpdateBody(string Status, Dictionary<string, string> Text);

    [HttpPost("incidents/{id:guid}/updates")]
    [RequirePermission(Permission.Operator)]
    public Task<IncidentDto> AddUpdate(Guid id, [FromBody] UpdateBody body, CancellationToken ct) => mediator.Send(new AddIncidentUpdate(id, body.Status, body.Text), ct);

    [HttpGet("posts")]
    [RequirePermission(Permission.Operator)]
    public async Task<IReadOnlyList<OperatorPostDto>> Posts(CancellationToken ct) => Response.Items(await mediator.Send(new ListOperatorPosts(), ct));

    [HttpPost("posts")]
    [RequirePermission(Permission.Operator)]
    public Task<OperatorPostDto> CreatePost([FromBody] PostInput body, CancellationToken ct) => mediator.Send(new SavePost(null, body), ct);

    [HttpPut("posts/{id:guid}")]
    [RequirePermission(Permission.Operator)]
    public Task<OperatorPostDto> UpdatePost(Guid id, [FromBody] PostInput body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) => mediator.Send(new SavePost(id, body, ifMatch), ct);

    [HttpDelete("posts/{id:guid}")]
    [RequirePermission(Permission.Operator)]
    public async Task<IActionResult> DeletePost(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeletePost(id), ct);
        return NoContent();
    }
}

internal static class Files
{
    public static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length > SupportRules.MaxAttachmentBytes) throw BlueAdmin.Application.Abstractions.AppException.Invalid("file_size_invalid", "file");
        using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    /// <summary>Always a download (never rendered inline) with the stored type; nosniff comes from the security headers.</summary>
    public static FileContentResult Download(AttachmentFile f) => new(f.Content, f.ContentType) { FileDownloadName = f.FileName };
}
