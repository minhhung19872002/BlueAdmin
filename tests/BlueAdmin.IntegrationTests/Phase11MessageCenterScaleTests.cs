using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Messages;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>BUG-006: the message center read the newest 2000 posts of the whole platform before keeping those for the organization.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11MessageCenterScaleTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Posts_for_other_organizations_do_not_push_an_organizations_post_out_of_its_message_center()
    {
        var tag = "Scale " + Guid.NewGuid().ToString("N")[..8] + " ";
        var now = DateTimeOffset.UtcNow;
        var ours = new Post
        {
            Title = new LocalizedText { ["en"] = tag + "ours" }, Body = new LocalizedText { ["en"] = "Body" }, Category = PostCategory.StayInformed,
            PublishedAt = now.AddMinutes(-10), Audience = [BlueAdminFixture.TenantA], CreatedBy = "test",
        };
        // Newer than ours, and more of them than a page of the platform: all for another organization.
        var theirs = Enumerable.Range(0, 2001).Select(i => new Post
        {
            Title = new LocalizedText { ["en"] = tag + "theirs " + i }, Body = new LocalizedText { ["en"] = "Body" }, Category = PostCategory.StayInformed,
            PublishedAt = now.AddMinutes(-5).AddMilliseconds(i), Audience = [BlueAdminFixture.TenantB], CreatedBy = "test",
        }).ToList();
        using (var scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IBlueAdminDb>();
            db.Posts.Add(ours);
            db.Posts.AddRange(theirs);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            var list = await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(tag)}");
            list.GetProperty("total").GetInt32().Should().Be(1);
            list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()).Should().Equal(ours.Id.ToString());
            (await a.SendAsync(HttpMethod.Post, "/api/messages/state", new { ids = new[] { ours.Id }, archived = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            using var scope = fx.App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IBlueAdminDb>();
            var ids = theirs.Select(p => p.Id).Append(ours.Id).ToList();
            db.PostReads.RemoveRange(await db.PostReads.Where(r => ids.Contains(r.PostId)).ToListAsync());
            db.Posts.RemoveRange(await db.Posts.Where(p => ids.Contains(p.Id)).ToListAsync());
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
