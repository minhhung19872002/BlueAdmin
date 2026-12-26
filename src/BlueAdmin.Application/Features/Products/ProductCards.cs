using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Products;

public static class ProductAccess
{
    /// <summary>The BlueAdmin permission that stands for "admin of this product" (spec 0.1); unknown products need global settings rights.</summary>
    public static Permission For(string product) => product switch
    {
        Systems.Mail => Permission.ProductMail,
        Systems.Chat => Permission.ProductChat,
        Systems.Drive => Permission.ProductDrive,
        Systems.Office => Permission.ProductOffice,
        _ => Permission.SettingsWrite,
    };

    public static ProductInfo Require(IProductAdmin products, string product) =>
        products.Find(product) ?? throw AppException.NotFound("product_not_found");

    /// <summary>Keys of the document's fields marked <c>sensitive</c> (contract 3.3).</summary>
    public static IReadOnlySet<string> SensitiveKeys(JsonElement doc, string arrayName = "fields")
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (doc.ValueKind == JsonValueKind.Object && doc.TryGetProperty(arrayName, out var fields) && fields.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fields.EnumerateArray())
            {
                if (f.TryGetProperty("sensitive", out var s) && s.ValueKind == JsonValueKind.True && f.TryGetProperty("key", out var k)) keys.Add(k.GetString()!);
            }
        }
        return keys;
    }

    public static string? Etag(JsonElement doc) =>
        doc.ValueKind == JsonValueKind.Object && doc.TryGetProperty("etag", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    /// <summary>A sensitive change needs a recent sign-in (contract 3.3 <c>sensitive</c>, spec 8, request B-08).</summary>
    public static void RequireRecentSignIn(ICurrentAdmin admin, IClock clock, Health.IAppSettings settings)
    {
        if (admin.AuthTime is not { } at || clock.UtcNow - at > TimeSpan.FromSeconds(settings.SensitiveMaxAgeSeconds)) throw new AppException(401, "reauth_required");
    }

    public static void ValidateValues(IReadOnlyDictionary<string, JsonElement>? values)
    {
        if (values is null || values.Count == 0) throw AppException.Invalid("no_changes", "values");
        if (values.Count > 100) throw AppException.Invalid("too_many_fields", "values");
        foreach (var k in values.Keys)
        {
            if (k.Length is 0 or > 64 || !char.IsAsciiLetter(k[0]) || k.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '.'))) throw AppException.Invalid("field_unknown", k);
        }
    }
}

public sealed record ProductCardDto(string Product, string Name, string? AdminCenterUrl, SourceDto<JsonElement> Card, bool CanEdit);

/// <summary>A product's card in the user panel (contract 5.1), drawn by field descriptors.</summary>
public sealed record GetUserCard(string UserId, string Product) : IRequest<ProductCardDto>;

public sealed class GetUserCardHandler(IProductAdmin products, IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<GetUserCard, ProductCardDto>
{
    public async Task<ProductCardDto> Handle(GetUserCard r, CancellationToken ct)
    {
        var p = ProductAccess.Require(products, r.Product);
        var card = await products.GetUserCardAsync(p.Key, r.UserId, ct);
        // The product may not know a guest, or someone it has not copied yet: only BlueID says the person is gone.
        if (card.State == SourceState.NotFound && (await directory.GetUserAsync(r.UserId, ct)).State == SourceState.NotFound) throw AppException.NotFound("user_not_found");
        return new ProductCardDto(p.Key, p.Name, p.AdminCenterUrl, SourceDto.From(p.Key, card, p.AdminCenterUrl),
            admin.Has(Permission.UsersWrite) || admin.Has(ProductAccess.For(p.Key)));
    }
}

public sealed record PatchUserCard(string UserId, string Product, string? Etag, IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<JsonElement>;

public sealed class PatchUserCardHandler(IProductAdmin products, IBlueIdDirectory directory, ICurrentAdmin admin, IClock clock, Health.IAppSettings settings) : IRequestHandler<PatchUserCard, JsonElement>
{
    public async Task<JsonElement> Handle(PatchUserCard r, CancellationToken ct)
    {
        var p = ProductAccess.Require(products, r.Product);
        if (!admin.Has(Permission.UsersWrite) && !admin.Has(ProductAccess.For(p.Key))) throw new AppException(403, "forbidden");
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(428, "if_match_required");
        ProductAccess.ValidateValues(r.Values);
        var current = (await products.GetUserCardAsync(p.Key, r.UserId, ct)).OrThrow();
        if (ProductAccess.SensitiveKeys(current).Overlaps(r.Values!.Keys)) ProductAccess.RequireRecentSignIn(admin, clock, settings);
        var user = await directory.GetUserAsync(r.UserId, ct);
        return (await products.PatchUserCardAsync(p.Key, r.UserId, r.Etag, r.Values!, user.Value?.DisplayName, ct)).OrThrow();
    }
}
