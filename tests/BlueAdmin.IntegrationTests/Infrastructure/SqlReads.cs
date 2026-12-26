using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BlueAdmin.IntegrationTests.Infrastructure;

/// <summary>What EF Core asked the database and how many rows it read back, so a test can say how much a page may read.</summary>
public sealed class SqlReads : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    /// <param name="Rows">Rows read; the last read, which finds no more, is not one (a query stopped at its first row counts none).</param>
    public sealed record Read(string Sql, int Rows);

    private readonly ConcurrentQueue<Read> _reads = new();
    private readonly ConcurrentBag<IDisposable> _subscriptions = [];

    public SqlReads() => _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));

    public IReadOnlyList<Read> Of(string table) => _reads.Where(r => r.Sql.Contains("FROM " + table, StringComparison.Ordinal)).ToList();

    public void Clear() => _reads.Clear();

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == Microsoft.EntityFrameworkCore.DbLoggerCategory.Name) _subscriptions.Add(value.Subscribe(this));
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Value is DataReaderDisposingEventData e) _reads.Enqueue(new Read(e.Command.CommandText, Math.Max(0, e.ReadCount - 1)));
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        foreach (var s in _subscriptions) s.Dispose();
    }
}
