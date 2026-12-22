using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BlueAdmin.Infrastructure.Notifications;

/// <summary>The cryptography of Web Push with .NET's own primitives: message encryption (RFC 8291, aes128gcm of RFC 8188) and the server's identity (RFC 8292).</summary>
public static class WebPushCrypto
{
    private const int PointLength = 65;
    private const int AuthLength = 16;
    private const int RecordSize = 4096;

    /// <summary>Order of the curve P-256.</summary>
    private static readonly BigInteger Order = new(Convert.FromHexString("FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551"), isUnsigned: true, isBigEndian: true);

    /// <summary>
    /// The server's push key, derived from BlueAdmin's client key (HKDF, its own label): nothing more to configure, store or back up, and the
    /// push key says nothing about the client key. Replacing the client key replaces it, and browsers subscribe again.
    /// </summary>
    public static ECDsa DeriveServerKey(string clientKeyPem)
    {
        var fields = PemEncoding.Find(clientKeyPem);
        var secret = Convert.FromBase64String(clientKeyPem[fields.Base64Data]);
        for (byte i = 0; ; i++)
        {
            var d = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: [.. "BlueAdmin web push server key"u8, i]);
            var n = new BigInteger(d, isUnsigned: true, isBigEndian: true);
            if (n.IsZero || n >= Order) continue;
            return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d });
        }
    }

    public static byte[] PublicPoint(ECParameters p) => [0x04, .. p.Q.X!, .. p.Q.Y!];

    public static bool AreKeysValid(string p256dh, string auth)
    {
        if (Decode(p256dh, PointLength) is not { } point || Decode(auth, AuthLength) is null) return false;
        try
        {
            using var key = ImportPoint(point);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) // Windows says the latter
        {
            return false; // not a point of the curve
        }
    }

    /// <summary>The request body for one browser: a new key pair and salt for every message.</summary>
    public static byte[] Encrypt(byte[] message, string p256dh, string auth)
    {
        using var sender = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(message, p256dh, auth, sender, RandomNumberGenerator.GetBytes(16));
    }

    public static byte[] Encrypt(byte[] message, string p256dh, string auth, ECDiffieHellman sender, byte[] salt)
    {
        var receiverPoint = Decode(p256dh, PointLength) ?? throw new CryptographicException("p256dh is not a P-256 point.");
        var authSecret = Decode(auth, AuthLength) ?? throw new CryptographicException("auth is not 16 bytes.");
        var senderPoint = PublicPoint(sender.ExportParameters(false));
        using var receiver = ImportPoint(receiverPoint);
        var shared = sender.DeriveRawSecretAgreement(receiver.PublicKey);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, authSecret, [.. "WebPush: info\0"u8, .. receiverPoint, .. senderPoint]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        byte[] plain = [.. message, 0x02]; // the delimiter of the last (only) record
        const int header = 16 + 4 + 1 + PointLength;
        const int tag = 16;
        if (plain.Length + tag > RecordSize - header) throw new CryptographicException("The message is too long for one push message.");
        var body = new byte[header + plain.Length + tag];
        salt.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16), RecordSize);
        body[20] = PointLength;
        senderPoint.CopyTo(body, 21);
        using var aes = new AesGcm(key, tag);
        aes.Encrypt(nonce, plain, body.AsSpan(header, plain.Length), body.AsSpan(header + plain.Length));
        return body;
    }

    /// <summary>The Authorization header for one push service: a token signed with the server key, for that service only, for 12 hours.</summary>
    public static string Authorization(ECDsa serverKey, string publicKey, Uri endpoint, string contact, DateTimeOffset now)
    {
        var header = Base64Url.EncodeToString("""{"typ":"JWT","alg":"ES256"}"""u8);
        var claims = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { aud = endpoint.GetLeftPart(UriPartial.Authority), exp = now.AddHours(12).ToUnixTimeSeconds(), sub = contact }));
        var signed = header + "." + claims;
        var signature = serverKey.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signed}.{Base64Url.EncodeToString(signature)}, k={publicKey}";
    }

    private static ECDiffieHellman ImportPoint(byte[] point) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = point[1..33], Y = point[33..] },
    });

    private static byte[]? Decode(string value, int length)
    {
        if (value.Length > 100 || !Base64Url.IsValid(value)) return null;
        var bytes = Base64Url.DecodeFromChars(value);
        return bytes.Length == length && (length != PointLength || bytes[0] == 0x04) ? bytes : null;
    }
}
