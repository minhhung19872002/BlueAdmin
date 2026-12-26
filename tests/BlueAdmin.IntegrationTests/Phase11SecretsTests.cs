using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>A server of its own that logs more than production does (Debug, not Information).</summary>
public sealed class TalkativeFixture : BlueAdminFixture
{
    protected override string LogLevel => "Debug";
}

/// <summary>Not beside other servers: Serilog has one logger a process, the last server's, so their lines would go to each other's file.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TalkativeCollection : ICollectionFixture<TalkativeFixture>
{
    public const string Name = "Talkative server";
}

/// <summary>
/// Passwords, client secrets, keys and tokens that pass through BlueAdmin stay out of its database (the audit log and the background
/// operations with it) and out of its log, whether the call works, is refused, or the other system is broken or away.
/// </summary>
[Collection(TalkativeCollection.Name)]
public sealed class Phase11SecretsTests(TalkativeFixture fx)
{
    private readonly List<string> _secrets = [];
    private int _n;

    /// <summary>A secret nobody else would write; long and plain, so it is found in any encoding of text.</summary>
    private string Secret(string kind)
    {
        var s = $"Zq{kind}{++_n}x{Guid.NewGuid():N}";
        _secrets.Add(s);
        return s;
    }

    [Fact]
    public async Task Secrets_are_in_no_audit_row_no_table_and_no_log()
    {
        var data = fx.BlueId.Data;
        data.Tenants[BlueAdminFixture.TenantA].Seats["mail.standard"] = 100;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        async Task<JsonElement> CallAsync(HttpMethod method, string url, object body, HttpStatusCode? expected = null, string? ifMatch = null)
        {
            var r = await b.SendAsync(method, url, body, ifMatch);
            var text = await r.Content.ReadAsStringAsync();
            if (expected is { } e) r.StatusCode.Should().Be(e, url + " " + text);
            else ((int)r.StatusCode).Should().BeGreaterThanOrEqualTo(400, url + " " + text);
            return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        }

        // First passwords: typed, made by BlueID, refused because the name is taken.
        object NewUser(string name, object? password) => new { userNameLocalPart = name, domain = "acme.test", displayName = name, password };
        var typed = Secret("Create");
        await CallAsync(HttpMethod.Post, "/api/users", NewUser("secret-a", new { mode = "manual", value = typed, forceChange = true }), HttpStatusCode.Created);
        data.ByUpn("secret-a@acme.test").AdminSetPassword.Should().Be(typed, "the secret did travel");
        var made = await CallAsync(HttpMethod.Post, "/api/users", NewUser("secret-b", new { mode = "auto", forceChange = true }), HttpStatusCode.Created);
        _secrets.Add(made.GetProperty("password").GetString()!);
        await CallAsync(HttpMethod.Post, "/api/users", NewUser("secret-a", new { mode = "manual", value = Secret("Taken"), forceChange = true }));

        // Resets: typed, made, several at once, of nobody.
        var person = data.ByUpn("secret-a@acme.test");
        var reset = $"/api/users/{person.Id}/reset-password";
        await CallAsync(HttpMethod.Post, reset, new { password = Secret("Reset"), mustChange = true }, HttpStatusCode.OK);
        _secrets.Add((await CallAsync(HttpMethod.Post, reset, new { mustChange = true }, HttpStatusCode.OK)).GetProperty("password").GetString()!);
        var several = await CallAsync(HttpMethod.Post, "/api/users/reset-passwords", new { userIds = new[] { person.Id, data.ByUpn("secret-b@acme.test").Id } }, HttpStatusCode.OK);
        _secrets.AddRange(several.EnumerateArray().Select(x => x.GetProperty("password").GetString()!));
        await CallAsync(HttpMethod.Post, "/api/users/nobody/reset-password", new { password = Secret("Nobody"), mustChange = true });

        // An import runs in the background and keeps its rows; the second time both people exist.
        var rows = Enumerable.Range(0, 2).Select(i => new
        {
            row = i + 2, userPrincipalName = $"secret-import{i}@acme.test", displayName = "Import " + i, licenses = Array.Empty<string>(), password = Secret("Import"),
        }).ToArray();
        var started = await CallAsync(HttpMethod.Post, "/api/users/import", new { rows }, HttpStatusCode.Accepted);
        await WaitAsync(b, started.GetProperty("id").GetString()!);
        data.ByUpn("secret-import1@acme.test").AdminSetPassword.Should().Be(rows[1].password);
        var again = await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows });
        if (again.StatusCode == HttpStatusCode.Accepted) await WaitAsync(b, JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!);

        // Keys of the migration source.
        object M365(string name) => new { kind = "M365", name, directoryId = Guid.NewGuid(), clientId = Guid.NewGuid(), secret = Secret("Client") };
        var connection = await CallAsync(HttpMethod.Post, "/api/migration/connections", M365("one"), HttpStatusCode.OK);
        await CallAsync(HttpMethod.Post, "/api/migration/connections", M365("one"));
        await CallAsync(HttpMethod.Patch, "/api/migration/connections/" + connection.GetProperty("id").GetString(), new { secret = Secret("Client") }, HttpStatusCode.OK, connection.GetProperty("etag").GetString());
        var key = JsonSerializer.Serialize(new { type = "service_account", client_email = "a@b.example", private_key_id = Secret("KeyId"), private_key = Secret("Key") });
        await CallAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "GOOGLE", name = "two", serviceAccountKey = key }, HttpStatusCode.OK);
        await CallAsync(HttpMethod.Post, "/api/migration/connections", new { kind = "GOOGLE", name = "three", serviceAccountKey = "not json " + Secret("Broken") });

        // The token BlueID provisions an app with.
        var app = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "SAML", Name = "Secret app", EntityId = "urn:secret", AcsUrl = "https://app.example/acs" };
        fx.BlueId.EnterpriseApps[app.Id] = app;
        var token = Secret("Scim");
        await CallAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "https://app.example/scim", token, enabled = true, name = app.Name }, HttpStatusCode.NoContent);
        app.ProvisioningToken.Should().Be(token);
        await CallAsync(HttpMethod.Put, "/api/apps/unknown/provisioning", new { targetUrl = "https://app.example/scim", token = Secret("Scim"), enabled = true });

        // The other system is broken, then not there: what is logged about the failure names no secret either.
        foreach (var mode in new[] { FakeProductMode.Broken, FakeProductMode.NotImplemented })
        {
            fx.Mail.Mode = mode;
            try
            {
                await CallAsync(HttpMethod.Post, "/api/migration/connections", M365("mode" + mode));
            }
            finally
            {
                fx.Mail.Mode = FakeProductMode.Normal;
            }
        }
        fx.BlueId.Down = true;
        try
        {
            await CallAsync(HttpMethod.Post, reset, new { password = Secret("Down"), mustChange = true });
            await CallAsync(HttpMethod.Post, "/api/users", NewUser("secret-c", new { mode = "manual", value = Secret("Down"), forceChange = true }));
            await CallAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "https://app.example/scim2", token = Secret("Down"), enabled = true });
        }
        finally
        {
            fx.BlueId.Down = false;
        }

        // A body that cannot be read is refused without repeating it.
        var unreadable = await b.SendRawAsync(HttpMethod.Post, reset, new StringContent($"{{\"password\":\"{Secret("Unreadable")}\",\"mustChange\":\"maybe\"}}", System.Text.Encoding.UTF8, "application/json"));
        unreadable.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var secrets = _secrets.ToList();
        (await unreadable.Content.ReadAsStringAsync()).Should().NotContain(secrets[^1]);

        // The link that opens a support session works once: it is the operator's alone.
        using (var op = await fx.SignInAsync(fx.Operator))
        {
            var request = await b.SendAsync(HttpMethod.Post, "/api/support/requests", new { title = "Help", description = "Help", service = "MAIL", severity = "C", contact = new { name = "A", email = "a@acme.test" } });
            var id = JsonDocument.Parse(await request.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString();
            var session = await op.SendAsync(HttpMethod.Post, $"/api/operator/support/{id}/support-session", new { userId = fx.HelpdeskAdmin.Id, reason = "Look", minutes = 30 });
            var url = JsonDocument.Parse(await session.Content.ReadAsStringAsync()).RootElement.GetProperty("url").GetString()!;
            secrets.Add(url[(url.LastIndexOf('=') + 1)..]);
        }

        secrets.Should().HaveCountGreaterThan(20).And.OnlyContain(s => s.Length >= 12);
        var log = await LogAsync();
        log.Should().Contain("/admin/v1/users", "the server logs its calls here, whole").And.Contain("[DBG]");
        secrets.Where(s => log.Contains(s, StringComparison.Ordinal)).Should().BeEmpty("the log keeps no secret");

        await using var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        var tables = new List<string>();
        await using (var cmd = new Npgsql.NpgsqlCommand("SELECT quote_ident(table_schema) || '.' || quote_ident(table_name) FROM information_schema.tables WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        tables.Should().Contain("audit.admin_actions").And.Contain("ops.operations");
        var kept = new List<string>();
        foreach (var table in tables)
        {
            await using var cmd = new Npgsql.NpgsqlCommand($"SELECT coalesce(string_agg(t::text, E'\\n'), '') FROM {table} t", conn);
            var text = (string)(await cmd.ExecuteScalarAsync())!;
            if (table == "audit.admin_actions")
                foreach (var action in new[] { "user.create", "user.password.reset", "migration.connection.create", "migration.connection.update" })
                    text.Should().Contain(action, "the writes themselves are recorded");
            kept.AddRange(secrets.Where(s => text.Contains(s, StringComparison.Ordinal)).Select(s => table + ": " + s));
        }
        kept.Should().BeEmpty("the database keeps no secret");
    }

    private static async Task WaitAsync(AdminBrowser b, string id)
    {
        for (var i = 0; i < 200; i++)
        {
            var o = await b.GetJsonAsync<JsonElement>("/api/operations/" + id);
            if (o.GetProperty("state").GetString() is not ("Queued" or "Running")) return;
            await Task.Delay(50);
        }
        throw new TimeoutException("operation " + id);
    }

    private async Task<string> LogAsync()
    {
        await using var file = new FileStream(fx.ServerLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(file);
        return await reader.ReadToEndAsync();
    }
}
