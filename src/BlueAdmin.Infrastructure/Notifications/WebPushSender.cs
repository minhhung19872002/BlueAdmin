using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Home;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>
/// Web Push straight to the browsers' push services (docs/00 D20). They carry ciphertext only the browser can read. Like SMTP, this is delivery to
/// a person and not a call to a data owner, so it does not go through IDownstream.
/// </summary>
public sealed class WebPushSender : IPushSender, IDisposable
{
    public const string HttpClientName = "webpush";
    private const string TimeToLiveSeconds = "86400";

    private readonly IHttpClientFactory _http;
    private readonly IClock _clock;
    private readonly ILogger<WebPushSender> _log;
    private readonly ECDsa _key;
    private readonly string _contact;

    public WebPushSender(IHttpClientFactory http, IOptions<BlueAdminOptions> options, IClock clock, ILogger<WebPushSender> log)
    {
        _http = http;
        _clock = clock;
        _log = log;
        _key = WebPushCrypto.DeriveServerKey(options.Value.BlueId.KeyPem ?? throw new InvalidOperationException("BlueAdmin's client key is required."));
        _contact = options.Value.PublicUrl;
        PublicKey = Base64Url.EncodeToString(WebPushCrypto.PublicPoint(_key.ExportParameters(false)));
    }

    public string PublicKey { get; }

    public bool AreKeysValid(string p256dh, string auth) => WebPushCrypto.AreKeysValid(p256dh, auth);

    public async Task<PushOutcome> SendAsync(string endpoint, string p256dh, string auth, byte[] message, CancellationToken ct)
    {
        if (!PushRules.IsPushService(endpoint)) return PushOutcome.Gone;
        var uri = new Uri(endpoint);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(WebPushCrypto.Encrypt(message, p256dh, auth)) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            request.Content.Headers.ContentEncoding.Add("aes128gcm");
            request.Headers.TryAddWithoutValidation("Authorization", WebPushCrypto.Authorization(_key, PublicKey, uri, _contact, _clock.UtcNow));
            request.Headers.TryAddWithoutValidation("TTL", TimeToLiveSeconds);
            using var client = _http.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode) return PushOutcome.Sent;
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return PushOutcome.Gone;
            _log.LogWarning("Push service {Host} answered {Status}", uri.Host, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or CryptographicException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            _log.LogWarning(ex, "Push service {Host} could not be used", uri.Host);
        }
        return PushOutcome.Failed;
    }

    public void Dispose() => _key.Dispose();
}
