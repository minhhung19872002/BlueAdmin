namespace BlueAdmin.Domain.Common;

/// <summary>
/// Columns every BlueAdmin table carries (spec section 5). Tenant and user ids are BlueID opaque strings
/// (BlueID contract 1.21, section 1 rule 4): stored as text and compared whole.
/// </summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>BlueID <c>tid</c>; null = platform level (visible to every tenant or only to operators).</summary>
    public string? TenantId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Text in several languages: BCP 47 language tag → text. "en" is the fallback.</summary>
public sealed class LocalizedText : Dictionary<string, string>
{
    public LocalizedText() : base(StringComparer.OrdinalIgnoreCase) { }

    public LocalizedText(IDictionary<string, string> values) : base(values, StringComparer.OrdinalIgnoreCase) { }

    /// <summary>Text for <paramref name="locale"/> (exact, then language only, then English, then any).</summary>
    public string Resolve(string? locale)
    {
        if (!string.IsNullOrEmpty(locale))
        {
            if (TryGetValue(locale, out var exact)) return exact;
            var lang = locale.Split('-')[0];
            if (TryGetValue(lang, out var byLang)) return byLang;
        }
        if (TryGetValue("en", out var en)) return en;
        return Values.FirstOrDefault() ?? string.Empty;
    }
}
