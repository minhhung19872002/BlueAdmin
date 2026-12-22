using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Features.Home;
using BlueAdmin.Infrastructure.Notifications;
using FluentAssertions;

namespace BlueAdmin.UnitTests;

public sealed class WebPushCryptoTests
{
    [Fact]
    public void Encrypts_like_the_example_of_RFC_8291()
    {
        // RFC 8291 appendix A.
        const string receiver = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
        const string auth = "BTBZMqHH6r4Tts7J_aSIgg";
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Base64Url.DecodeFromChars("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw") });
        var body = WebPushCrypto.Encrypt(Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon"), receiver, auth, sender, Base64Url.DecodeFromChars("DGv6ra1nlYgDCS1FRnbzlw"));
        Base64Url.EncodeToString(body).Should().Be("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN");
    }

    [Fact]
    public void The_server_key_is_stable_and_signs_a_token_for_one_push_service()
    {
        using var client = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = client.ExportPkcs8PrivateKeyPem();
        using var key = WebPushCrypto.DeriveServerKey(pem);
        using var again = WebPushCrypto.DeriveServerKey(pem.ReplaceLineEndings("\r\n") + "\r\n");
        var pub = WebPushCrypto.PublicPoint(key.ExportParameters(false));
        WebPushCrypto.PublicPoint(again.ExportParameters(false)).Should().Equal(pub, "restarts and line endings do not matter");
        WebPushCrypto.PublicPoint(client.ExportParameters(false)).Should().NotEqual(pub);

        var now = DateTimeOffset.UtcNow;
        var header = WebPushCrypto.Authorization(key, "PUB", new Uri("https://fcm.googleapis.com/fcm/send/abc"), "https://admin.example", now);
        header.Should().StartWith("vapid t=").And.EndWith(", k=PUB");
        var parts = header["vapid t=".Length..header.IndexOf(',')].Split('.');
        key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation).Should().BeTrue();
        var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1])).RootElement;
        claims.GetProperty("aud").GetString().Should().Be("https://fcm.googleapis.com");
        claims.GetProperty("sub").GetString().Should().Be("https://admin.example");
        claims.GetProperty("exp").GetInt64().Should().BeLessThan(now.AddHours(24).ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://hk2p.notify.windows.com/w/?token=abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/abc", false)]
    [InlineData("https://fcm.googleapis.com@10.0.0.5/abc", false)]
    [InlineData("https://fcm.googleapis.com.example.org/abc", false)]
    [InlineData("https://evilpush.apple.com/abc", false)]
    [InlineData("https://postgres:5432/", false)]
    [InlineData("https://127.0.0.1/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_browsers_push_services_are_called(string? endpoint, bool allowed) => PushRules.IsPushService(endpoint).Should().Be(allowed);

    [Fact]
    public void Keys_that_are_not_on_the_curve_are_refused()
    {
        var auth = Base64Url.EncodeToString(new byte[16]);
        byte[] off = [0x04, .. Enumerable.Repeat((byte)1, 64)];
        WebPushCrypto.AreKeysValid(Base64Url.EncodeToString(off), auth).Should().BeFalse();
        WebPushCrypto.AreKeysValid("not base64!", auth).Should().BeFalse();
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var good = Base64Url.EncodeToString(WebPushCrypto.PublicPoint(k.ExportParameters(false)));
        WebPushCrypto.AreKeysValid(good, auth).Should().BeTrue();
        WebPushCrypto.AreKeysValid(good, "c2hvcnQ").Should().BeFalse();
    }
}
