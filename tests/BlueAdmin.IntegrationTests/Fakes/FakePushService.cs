using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Infrastructure.Notifications;
using Microsoft.Extensions.Http;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>The browsers' push services (FCM and others) for tests: nothing leaves the machine; keeps what BlueAdmin posted.</summary>
public sealed class FakePushService : HttpMessageHandler, IHttpMessageHandlerBuilderFilter
{
    public sealed record Delivery(string Endpoint, string Authorization, string Encoding, string Ttl, byte[] Body);

    public ConcurrentQueue<Delivery> Deliveries { get; } = new();

    /// <summary>Endpoints whose browser is gone (410).</summary>
    public ConcurrentDictionary<string, bool> Gone { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var endpoint = request.RequestUri!.ToString();
        if (Gone.ContainsKey(endpoint)) return new HttpResponseMessage(HttpStatusCode.Gone);
        Deliveries.Enqueue(new Delivery(endpoint, string.Join(",", request.Headers.GetValues("Authorization")), string.Join(",", request.Content!.Headers.ContentEncoding),
            request.Headers.GetValues("TTL").Single(), await request.Content.ReadAsByteArrayAsync(cancellationToken)));
        return new HttpResponseMessage(HttpStatusCode.Created);
    }

    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (builder.Name == WebPushSender.HttpClientName) builder.PrimaryHandler = this;
    };
}

/// <summary>A browser's side of one push subscription: its keys, and reading what arrives (RFC 8291).</summary>
public sealed class FakePushBrowser : IDisposable
{
    private readonly ECDiffieHellman _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _auth = RandomNumberGenerator.GetBytes(16);

    public string Endpoint { get; } = "https://fcm.googleapis.com/fcm/send/" + Guid.NewGuid().ToString("N");
    private byte[] Point => WebPushCrypto.PublicPoint(_key.ExportParameters(false));
    public object Subscription => new { endpoint = Endpoint, p256dh = Base64Url.EncodeToString(Point), auth = Base64Url.EncodeToString(_auth) };

    public List<JsonElement> Received(FakePushService service) => service.Deliveries.Where(d => d.Endpoint == Endpoint).Select(d => Decrypt(d.Body)).ToList();

    private JsonElement Decrypt(byte[] body)
    {
        var sender = body[21..86];
        using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = sender[1..33], Y = sender[33..] } });
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, _key.DeriveRawSecretAgreement(other.PublicKey), 32, _auth, [.. Encoding.ASCII.GetBytes("WebPush: info\0"), .. Point, .. sender]);
        using var aes = new AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, body[..16], Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0")), 16);
        var plain = new byte[body.Length - 86 - 16];
        aes.Decrypt(HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, body[..16], Encoding.ASCII.GetBytes("Content-Encoding: nonce\0")), body.AsSpan(86, plain.Length), body.AsSpan(body.Length - 16), plain);
        return JsonDocument.Parse(plain.AsMemory(0, plain.Length - 1)).RootElement.Clone();
    }

    public void Dispose() => _key.Dispose();
}
