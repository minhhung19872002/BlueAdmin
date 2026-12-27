using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace BlueAdmin.IntegrationTests.E2E;

/// <summary>Waits for a page to settle and, when it does not, says what it was still waiting for: a bare timeout does not tell a slow machine from a stuck page.</summary>
internal static class PageWaits
{
    private static readonly ConditionalWeakTable<IPage, ConcurrentDictionary<IRequest, DateTimeOffset>> Pending = [];

    public static void Watch(IPage page)
    {
        var open = Pending.GetOrCreateValue(page);
        page.Request += (s, r) => open[r] = DateTimeOffset.UtcNow;
        page.RequestFinished += (s, r) => open.TryRemove(r, out _);
        page.RequestFailed += (s, r) => open.TryRemove(r, out _);
    }

    /// <summary>
    /// The address after a click. It is read again and again: <c>WaitForURLAsync</c> waits for the navigation itself and misses one the
    /// app made (no page load) between its first look and its listening, which failed now and then on a busy machine.
    /// </summary>
    public static Task UrlAsync(IPage page, Regex url) => Assertions.Expect(page).ToHaveURLAsync(url, new() { Timeout = 20_000 });

    public static Task UrlAsync(IPage page, string url) => Assertions.Expect(page).ToHaveURLAsync(url, new() { Timeout = 20_000 });

    public static async Task HeadingAsync(IPage page, string path, string serverLog) =>
        await ExplainAsync(page, path + ": no heading", serverLog, () => page.GetByRole(AriaRole.Heading, new() { Level = 1 }).First.WaitForAsync(new() { Timeout = 20_000 }));

    /// <summary>
    /// Playwright's "network idle", or what <see cref="Watch"/> saw: now and then Playwright never tells of it although every request has
    /// ended, and the wait ran out on a page that was ready.
    /// </summary>
    public static async Task IdleAsync(IPage page, string path, string serverLog = "") =>
        await ExplainAsync(page, path + ": requests did not end", serverLog, async () =>
        {
            using var stop = new CancellationTokenSource();
            var idle = page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            var first = await Task.WhenAny(idle, QuietAsync(page, stop.Token));
            await stop.CancelAsync();
            // The one left behind ends by itself later; its timeout is nobody's.
            _ = idle.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            await first;
        });

    /// <summary>Ends when the page is loaded and no request was open for a second; never for a page that is not watched.</summary>
    private static async Task QuietAsync(IPage page, CancellationToken ct)
    {
        try
        {
            var since = DateTimeOffset.UtcNow;
            while (DateTimeOffset.UtcNow - since < TimeSpan.FromSeconds(1))
            {
                await Task.Delay(100, ct);
                if (!Pending.TryGetValue(page, out var open) || !open.IsEmpty || await page.EvaluateAsync<string>("document.readyState") != "complete") since = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception e) when (e is PlaywrightException or OperationCanceledException)
        {
            // The page went elsewhere or the other wait ended first: that one decides.
            await Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private static async Task ExplainAsync(IPage page, string what, string serverLog, Func<Task> wait)
    {
        try
        {
            await wait();
        }
        catch (TimeoutException e)
        {
            var now = DateTimeOffset.UtcNow;
            var open = Pending.TryGetValue(page, out var p) ? string.Join("; ", p.Select(r => $"{r.Key.Method} {r.Key.Url} ({(now - r.Value).TotalSeconds:0} s)")) : "not watched";
            string state;
            try
            {
                state = await page.EvaluateAsync<string>("document.readyState + ' | ' + location.href + ' | ' + (document.body?.innerText ?? '').slice(0, 300)").WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception x) when (x is TimeoutException or PlaywrightException)
            {
                state = "the page does not answer: " + x.Message;
            }

            throw new TimeoutException($"{what} at {now:HH:mm:ss}; open requests: [{open}]; page: {state}; server log: {serverLog}", e);
        }
    }
}
