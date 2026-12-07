using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Data migration into BlueMail from Microsoft 365 / Google Workspace (BlueMail P-MAIL-13, admin center Setup › Migrations).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11MigrationTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Connections_and_batches_go_to_BlueMail_and_secrets_never_come_back_or_into_audit()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = "mig" + Guid.NewGuid().ToString("N")[..6];
        var secret = "s3cr3t-" + Guid.NewGuid().ToString("N");

        // BlueAdmin refuses what is plainly wrong before calling BlueMail.
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "M365", name = tag, directoryId = Guid.NewGuid() })))
            .GetProperty("field").GetString().Should().Be("clientId");
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "GOOGLE", name = tag, serviceAccountKey = "not json" })))
            .GetProperty("field").GetString().Should().Be("serviceAccountKey");
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "M365", name = tag, password = "x" })))
            .GetProperty("code").GetString().Should().Be("field_unknown");

        var created = await b.SendAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "M365", name = tag, directoryId = Guid.NewGuid(), clientId = Guid.NewGuid(), secret });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var text = await created.Content.ReadAsStringAsync();
        text.Should().NotContain(secret);
        var c = JsonDocument.Parse(text).RootElement;
        var id = c.GetProperty("id").GetString()!;
        c.GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        fx.Mail.MigrationConnections[id].Secret.Should().Be(secret);
        var taken = await b.SendAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "M365", name = tag, directoryId = Guid.NewGuid(), clientId = Guid.NewGuid(), secret });
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(taken)).GetProperty("code").GetString().Should().Be("migration_connection_name_taken");

        var overview = await b.GetJsonAsync<JsonElement>("/api/migration");
        overview.GetProperty("connections").GetProperty("value").GetProperty("items").EnumerateArray().Should().Contain(x => x.GetProperty("id").GetString() == id);

        (await b.SendAsync(HttpMethod.Patch, $"/api/migration/connections/{id}", new { name = tag + "b" })).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        var renamed = await b.SendAsync(HttpMethod.Patch, $"/api/migration/connections/{id}", new { name = tag + "b" }, ifMatch: c.GetProperty("etag").GetString());
        renamed.StatusCode.Should().Be(HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync());

        var check = await Json(await b.SendAsync(HttpMethod.Post, $"/api/migration/connections/{id}/check", new { testAddress = "someone@source.example" }));
        check.GetProperty("check").GetProperty("signInError").GetString().Should().Be("migration_app_refused");

        // A batch: targets are BlueMail addresses; BlueMail's field errors come back as they are.
        var badTarget = await b.SendAsync(HttpMethod.Post, "/api/migration/batches", new { connectionId = id, name = tag, workloads = new[] { "MAIL" }, users = new[] { new { source = "a@source.example", target = "nobody@acme.test" } } });
        (await Json(badTarget)).GetProperty("code").GetString().Should().Be("migration_target_not_found");
        (await b.SendAsync(HttpMethod.Post, "/api/migration/batches", new { connectionId = id, name = tag, workloads = new[] { "FILES" }, users = new[] { new { source = "a@source.example", target = fx.GlobalAdmin.Upn } } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/migration/batches", new { connectionId = id, name = tag, workloads = new[] { "MAIL" }, users = new[] { new { source = "a@source.example", target = fx.GlobalAdmin.Upn } }, mailSince = "last week" })))
            .GetProperty("field").GetString().Should().Be("mailSince");
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var batch = await b.SendAsync(HttpMethod.Post, "/api/migration/batches", new { connectionId = id, name = tag, workloads = new[] { "MAIL", "RULES" }, users = new[] { new { source = "a@source.example", target = fx.GlobalAdmin.Upn } }, start = false, mailSince = since });
        batch.StatusCode.Should().Be(HttpStatusCode.OK, await batch.Content.ReadAsStringAsync());
        var batchId = (await Json(batch)).GetProperty("batch").GetProperty("id").GetString()!;
        fx.Mail.MigrationBatches[batchId].MailSince.Should().BeCloseTo(since, TimeSpan.FromSeconds(1));
        var run = await Json(await b.SendAsync(HttpMethod.Post, $"/api/migration/batches/{batchId}/run", new { }));
        run.GetProperty("started").GetInt32().Should().Be(1);
        var detail = await b.GetJsonAsync<JsonElement>($"/api/migration/batches/{batchId}");
        var person = detail.GetProperty("users").EnumerateArray().Single();
        person.GetProperty("status").GetString().Should().Be("DONE");
        person.GetProperty("report").GetProperty("unmapped")[0].GetProperty("reason").GetString().Should().Be("forward_not_verified");
        var csv = await b.GetAsync($"/api/migration/batches/{batchId}/jobs/{person.GetProperty("jobId").GetString()}/errors.csv");
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");

        // The connection is in use; once its secret is forgotten nothing can run.
        (await Json(await b.SendAsync(HttpMethod.Delete, $"/api/migration/connections/{id}"))).GetProperty("code").GetString().Should().Be("migration_connection_in_use");
        (await Json(await b.SendAsync(HttpMethod.Delete, $"/api/migration/connections/{id}/secret"))).GetProperty("hasSecret").GetBoolean().Should().BeFalse();
        var again = await b.SendAsync(HttpMethod.Post, $"/api/migration/batches/{batchId}/run", new { });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(again)).GetProperty("code").GetString().Should().Be("migration_secret_missing");

        // P-MAIL-14: a batch is deleted (not while running); then the connection can go too.
        (await b.SendAsync(HttpMethod.Delete, $"/api/migration/batches/{batchId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.GetAsync($"/api/migration/batches/{batchId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Delete, $"/api/migration/connections/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.Mail.MigrationConnections.Should().NotContainKey(id);
        (await fx.AuditCountAsync("migration.batch.delete", batchId)).Should().Be(1);

        // Only mail admins and global admins.
        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
            (await helpdesk.GetAsync("/api/migration")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var audit = await fx.AuditRowsAsync("migration.connection.create", tag);
        audit.Should().Contain("secret").And.NotContain(secret, "the audit names the fields, never a value");
        (await fx.AuditCountAsync("migration.connection.update", id)).Should().Be(1);
        (await fx.AuditCountAsync("migration.connection.check", id)).Should().Be(1);
        (await fx.AuditCountAsync("migration.batch.create", tag)).Should().Be(2, "BlueMail refused one and one was made; BlueAdmin refused the third before calling, so nothing was written");
        (await fx.AuditCountAsync("migration.batch.run", batchId)).Should().Be(2);
        (await fx.AuditCountAsync("migration.connection.secret_delete", id)).Should().Be(1);
    }
}
