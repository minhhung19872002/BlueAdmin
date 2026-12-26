using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BlueAdmin.IntegrationTests.Infrastructure;

/// <summary>
/// Test-only: a request with <see cref="Header"/> that passed every authorization filter is answered here, before its body is read and its
/// action runs. So a test can ask "is this caller let in?" of every endpoint, writes included, without doing anything.
/// </summary>
public sealed class StopBeforeTheAction : IResourceFilter, IOrderedFilter
{
    public const string Header = "X-Test-Stop-Before-Action";
    public const int Status = 299;

    public int Order => int.MinValue;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.HttpContext.Request.Headers.ContainsKey(Header)) context.Result = new StatusCodeResult(Status);
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
