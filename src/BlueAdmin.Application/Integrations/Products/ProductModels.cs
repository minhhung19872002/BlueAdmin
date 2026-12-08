using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlueAdmin.Application.Integrations.Products;

// Admin contract 1.0 (docs/05-hop-dong-quan-tri.md). Field descriptors are passed to the UI as JSON (the UI draws by descriptor);
// BlueAdmin types only what its own logic reads.

public static class AdminContract
{
    public const int Major = 1;
    public const string Version = "1.0";
    public const string Header = "BlueAdmin-Contract";
}

public sealed record Metric(string Key, string? LabelKey, string? Label, double? Value, string? Unit, double? Limit);

public sealed record TargetRef(string Type, string Id);

public sealed record SummaryAction
{
    public required string Code { get; init; }
    public string Severity { get; init; } = "INFO";
    public string? TitleKey { get; init; }
    public string? Title { get; init; }
    public string? DescriptionKey { get; init; }
    public string? Description { get; init; }
    public int? Count { get; init; }
    public string? DeepLink { get; init; }
    public TargetRef? Target { get; init; }
}

public sealed record ProductSummary(string? Product, IReadOnlyList<Metric>? Metrics, IReadOnlyList<SummaryAction>? Actions, DateTimeOffset? GeneratedAt);

public sealed record HealthComponent(string Key, string? LabelKey, string? Label, string Status, string? MessageKey, string? Message, DateTimeOffset? CheckedAt);

public sealed record ProductHealth(string Status, IReadOnlyList<HealthComponent>? Components, DateTimeOffset? CheckedAt);

public sealed record ProvisioningState(string State, DateTimeOffset? Since, string? DetailKey, string? Detail);

public sealed record LinkItem(string Key, string? LabelKey, string? Label, string? Url, string? UrlTemplate);

public sealed record DnsCheck(string Status, IReadOnlyList<string>? Found, DateTimeOffset? CheckedAt);

public sealed record DnsRecord
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required string Name { get; init; }
    public required string Value { get; init; }
    public int? Priority { get; init; }
    public int? Weight { get; init; }
    public int? Port { get; init; }
    public int? Ttl { get; init; }
    public bool Required { get; init; } = true;
    public string? Match { get; init; }
    public string? PurposeKey { get; init; }
    public string? Purpose { get; init; }
    public DnsCheck? Check { get; init; }
}

public sealed record ReportColumn(string Key, string Type, string? LabelKey, string? Label, bool? Chart);

public sealed record ReportDefinition
{
    public required string Name { get; init; }
    public string? TitleKey { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string Kind { get; init; } = "DAILY";
    public IReadOnlyList<string> Periods { get; init; } = [];
    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];
}

public sealed record ReportData
{
    public required string Name { get; init; }
    public string? Period { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
    public DateTimeOffset? GeneratedAt { get; init; }
    public IReadOnlyList<ReportColumn> Columns { get; init; } = [];
    public IReadOnlyList<Dictionary<string, JsonElement>> Rows { get; init; } = [];
    public string? NextCursor { get; init; }
    public int? DataLatencyHours { get; init; }
}

public sealed record AuditActor(string Type, string? Id, string? DisplayName);

public sealed record AuditTarget(string? Type, string? Id, string? DisplayName);

/// <summary>Product feedback (contract 11.1): <see cref="User"/> only when the person allowed admins to contact them.</summary>
public sealed record ProductFeedbackItem(
    string Id, DateTimeOffset SubmittedAt, string Kind, int? Rating, string Text, string? Area, string? AreaLabel, string? Platform, string? AppVersion,
    bool ContactAllowed, ProductReportUser? User);

public sealed record ProductFeedbackPage(IReadOnlyList<ProductFeedbackItem> Items, string? NextCursor);

/// <summary>The <c>user</c> object of reports and feedback.</summary>
public sealed record ProductReportUser(string Id, string? DisplayName, string? UserPrincipalName);

public sealed record ProductAuditItem
{
    public required string Id { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public AuditActor? Actor { get; init; }
    public string Action { get; init; } = "";
    public string? ActionLabel { get; init; }
    public AuditTarget? Target { get; init; }
    public string Result { get; init; } = "SUCCESS";
    public string? Ip { get; init; }
    public Dictionary<string, string>? Details { get; init; }
}

public sealed record OffboardingStep
{
    public required string Id { get; init; }
    public string? TitleKey { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public bool DefaultSelected { get; init; }
    public bool Destructive { get; init; }
    public IReadOnlyList<string>? Requires { get; init; }
    public IReadOnlyList<string>? Conflicts { get; init; }
    public JsonElement? Parameters { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record OffboardingStepResult(string Id, string Status, string? MessageKey, string? Message);

public sealed record OperationInfo(string Id, string? Kind, string Status, int? Progress, IReadOnlyList<OffboardingStepResult>? Results);

public sealed record OffboardingResult(IReadOnlyList<OffboardingStepResult> Results, OperationInfo? Operation);

public sealed record OffboardingSelection(string Id, IReadOnlyDictionary<string, JsonElement>? Parameters);
