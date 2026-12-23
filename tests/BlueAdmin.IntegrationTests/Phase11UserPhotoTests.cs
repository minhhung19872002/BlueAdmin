using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>A person's picture in the user panel (docs/11 M-075).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11UserPhotoTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task A_photo_is_shown_and_removed_and_only_pictures_are_passed_on()
    {
        var tag = "photo" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", tag);
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        (await b.GetAsync($"/api/users/{person.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        person.Photo = (BlueAdminFixture.Png, "image/png");
        var user = (await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id)).GetProperty("user");
        user.GetProperty("photo").GetProperty("etag").GetString().Should().NotBeNullOrEmpty();
        var photo = await b.GetAsync($"/api/users/{person.Id}/photo");
        photo.StatusCode.Should().Be(HttpStatusCode.OK);
        photo.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await photo.Content.ReadAsByteArrayAsync()).Should().Equal(BlueAdminFixture.Png);
        photo.Headers.CacheControl!.Private.Should().BeTrue();

        // An SVG served from BlueAdmin's own address could run script.
        person.Photo = ("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), "image/svg+xml");
        (await b.GetAsync($"/api/users/{person.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.Photo.Should().BeNull();
        (await fx.AuditCountAsync("user.photo.remove", person.Id)).Should().Be(1);
    }

    [Fact]
    public async Task A_photo_is_set_in_every_size_and_an_incomplete_request_never_removes_it()
    {
        var tag = "photo" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", tag);
        var path = $"/api/users/{person.Id}/photo";
        var good = new Dictionary<string, string?> { ["48"] = Square(48), ["96"] = Square(96), ["240"] = Square(240) };
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        (await b.SendAsync(HttpMethod.Put, path, new { sizes = good })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.PhotoSizes.Keys.Should().BeEquivalentTo("48", "96", "240");
        (await fx.AuditCountAsync("user.photo.set", person.Id)).Should().Be(1);

        async Task RefusedAsync(object body, string code)
        {
            var answer = await b.SendAsync(HttpMethod.Put, path, body);
            answer.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await answer.Content.ReadAsStringAsync()).Should().Contain(code);
            person.Photo.Should().NotBeNull("a refused request leaves the picture as it was");
        }
        // BlueID reads missing sizes as "remove the picture".
        await RefusedAsync(new { }, "photo_sizes_required");
        await RefusedAsync(new { sizes = new Dictionary<string, string?> { ["96"] = Square(96) } }, "photo_sizes_required");
        await RefusedAsync(new { sizes = new Dictionary<string, string?>(good) { ["96"] = "data:image/png;base64," + Square(96) } }, "photo_invalid");
        await RefusedAsync(new { sizes = new Dictionary<string, string?>(good) { ["96"] = Convert.ToBase64String("<svg/>"u8) } }, "photo_invalid");
        await RefusedAsync(new { sizes = new Dictionary<string, string?>(good) { ["96"] = Square(96, 262_145) } }, "photo_invalid");
        // Only BlueID looks at the pixels; its answer reaches the admin.
        await RefusedAsync(new { sizes = new Dictionary<string, string?>(good) { ["96"] = Square(95) } }, "photo_invalid");

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Put, path, new { sizes = good })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>The start of a PNG of that many pixels: enough for a check of type and size.</summary>
    private static string Square(int side, int length = 64)
    {
        var png = new byte[length];
        BlueAdminFixture.Png.AsSpan(0, 24).CopyTo(png);
        png[18] = png[22] = (byte)(side >> 8);
        png[19] = png[23] = (byte)side;
        return Convert.ToBase64String(png);
    }
}
