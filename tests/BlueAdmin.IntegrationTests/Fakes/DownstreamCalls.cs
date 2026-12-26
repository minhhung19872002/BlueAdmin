using System.Collections.Concurrent;
using Microsoft.Extensions.Http;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>What BlueAdmin asked other systems for: one entry per HTTP call it made, so a test can say how many a page may cost.</summary>
public sealed class DownstreamCalls : IHttpMessageHandlerBuilderFilter
{
    public sealed record Call(string Method, string Url, long Bytes)
    {
        public string Path => new Uri(Url).AbsolutePath;
    }

    private readonly ConcurrentQueue<Call> _calls = new();

    /// <summary>The calls made while <paramref name="run"/> runs.</summary>
    public async Task<IReadOnlyList<Call>> DuringAsync(Func<Task> run)
    {
        var before = _calls.Count;
        await run();
        return _calls.Skip(before).ToList();
    }

    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (builder.Name == BlueAdmin.Infrastructure.Integrations.Downstream.Downstream.HttpClientName) builder.AdditionalHandlers.Add(new Recorder(_calls));
    };

    private sealed class Recorder(ConcurrentQueue<Call> calls) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            calls.Enqueue(new Call(request.Method.Method, request.RequestUri!.AbsoluteUri, response.Content.Headers.ContentLength ?? 0));
            return response;
        }
    }
}
