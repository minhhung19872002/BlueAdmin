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
}
