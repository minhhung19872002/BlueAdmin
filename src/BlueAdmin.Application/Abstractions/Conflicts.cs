using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MediatR;

namespace BlueAdmin.Application.Abstractions;

/// <summary>
/// If-Match for BlueAdmin's own data, as in Microsoft Graph: a page sends the version it showed, and saving over another one is refused with
/// 412 <c>etag_mismatch</c>. A caller that sends none overwrites.
/// </summary>
public static class Versions
{
    public static string Of<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)))[..32];

    public static void Check(string? ifMatch, string current)
    {
        if (!string.IsNullOrEmpty(ifMatch) && ifMatch != "*" && ifMatch.Trim('"') != current) throw new AppException(412, "etag_mismatch");
    }

    /// <summary>The version of a row is when it was last saved; PostgreSQL keeps microseconds.</summary>
    public static void Check(string? ifMatch, DateTimeOffset? changedAt)
    {
        if (string.IsNullOrEmpty(ifMatch) || ifMatch == "*") return;
        if (!DateTimeOffset.TryParse(ifMatch.Trim('"'), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var shown) || shown.UtcTicks / 10 != changedAt?.UtcTicks / 10)
            throw new AppException(412, "etag_mismatch");
    }
}

/// <summary>
/// A request that reads rows, changes them and saves once before anything others can see (audit, email, calls to another system): when someone
/// else saved the same row in between, it is run again on what is there now.
/// </summary>
public interface IRetryOnConflict;

public sealed class RetryOnConflict<TRequest, TResponse>(IBlueAdminDb db) : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private const int Tries = 10;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is not IRetryOnConflict) return await next(cancellationToken);
        for (var tries = 1; ; tries++)
        {
            try
            {
                return await next(cancellationToken);
            }
            catch (Exception ex) when (tries < Tries && db.IsConflict(ex))
            {
                db.Forget();
                await Task.Delay(RandomNumberGenerator.GetInt32(5, 25 * tries), cancellationToken);
            }
        }
    }
}
