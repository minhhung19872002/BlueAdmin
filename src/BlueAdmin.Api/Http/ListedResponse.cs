using BlueAdmin.Application.Features.Common;

namespace BlueAdmin.Api.Http;

/// <summary>A list keeps its plain JSON array for scripts; that there are more entries than it has is said in a header.</summary>
public static class ListedResponse
{
    public const string MoreHeader = "X-BA-More";

    public static IReadOnlyList<T> Items<T>(this HttpResponse response, Listed<T> list)
    {
        if (list.More) response.Headers[MoreHeader] = "true";
        return list.Items;
    }
}
