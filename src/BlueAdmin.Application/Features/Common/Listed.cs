namespace BlueAdmin.Application.Features.Common;

/// <summary>The first entries of a list, and whether there are more than it shows: a list that was cut says so.</summary>
public sealed record Listed<T>(IReadOnlyList<T> Items, bool More);

public static class Listed
{
    /// <summary>At most <paramref name="max"/> of the entries; the caller reads one more than that.</summary>
    public static Listed<T> From<T>(IEnumerable<T> entries, int max)
    {
        var read = entries.Take(max + 1).ToList();
        return read.Count > max ? new(read.Take(max).ToList(), true) : new(read, false);
    }
}
