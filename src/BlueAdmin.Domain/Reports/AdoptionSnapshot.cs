using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Reports;

/// <summary>The organization's adoption score on one day, so the page can show how it moved (docs/11 M-270). Totals only, nobody's activity.</summary>
public sealed class AdoptionSnapshot : Entity
{
    public DateOnly Day { get; set; }

    /// <summary>D7 or D30.</summary>
    public string Period { get; set; } = "";
    public double Score { get; set; }

    /// <summary>Category → percentage; only the measured ones.</summary>
    public Dictionary<string, double> Categories { get; set; } = [];
}
