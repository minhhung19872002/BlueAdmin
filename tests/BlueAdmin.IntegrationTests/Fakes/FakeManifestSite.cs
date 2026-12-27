using System.Collections.Concurrent;
using System.Net;
using BlueAdmin.Infrastructure.Integrations.Web;
using Microsoft.Extensions.Http;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>Publishers' web sites with add-in manifests: nothing leaves the machine.</summary>
public sealed class FakeManifestSite : HttpMessageHandler, IHttpMessageHandlerBuilderFilter
{
    public ConcurrentDictionary<string, string> Files { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(Files.TryGetValue(request.RequestUri!.ToString(), out var text)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));

    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (builder.Name == ManifestSource.HttpClientName) builder.PrimaryHandler = this;
    };
}
