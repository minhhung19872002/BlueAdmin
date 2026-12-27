using System.Net;
using System.Text.Json;
using BlueAdmin.Domain.Audit;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Domain.Support;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// Every CSV the server gives: a cell that a spreadsheet would run (it starts with = + - @, a tab or a carriage return) comes out as
/// text. The texts are planted in whatever people, products or BlueID can fill. A new CSV endpoint fails here until it has a line.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11CsvSafetyTests(BlueAdminFixture fx)
{
    private static readonly char[] Starts = ['=', '+', '-', '@', '\t', '\r'];

    [Fact]
    public async Task No_csv_has_a_cell_a_spreadsheet_would_run()
    {
        var tag = "csv" + Guid.NewGuid().ToString("N")[..8];
        var tenant = "tenant-" + tag;
        var data = fx.BlueId.Data;
        var now = DateTimeOffset.UtcNow;
        string[] Bad(string what) => Starts.Select((c, i) => what == "p" ? $"{c}p{i}@{tag}.test" : $"{c}{what} {tag}").ToArray();
        data.AddTenant(tenant, "Csv", tag + ".test");
        var admin = data.AddUser(tenant, $"admin@{tag}.test", "Csv Admin", "GLOBAL_ADMIN");
        var operation = new Operation { TenantId = tenant, CreatedAt = now, Kind = "users.block", StartedBy = admin.Id, State = OperationState.Failed };
        var rows = new List<object> { operation };
        var feedback = new List<(string, DateTimeOffset, string, int?, string, bool, string?)>();
        var batch = new FakeProduct.FakeMigrationBatch { TenantId = tenant, Name = tag, People = [new FakeProduct.FakeMigrationPerson { Source = "a@b.example", Target = admin.Upn, Status = "DONE", JobId = tag }] };
        fx.Mail.MigrationBatches[batch.Id] = batch;
        var errorsBefore = fx.Mail.MigrationErrorsCsv;
        fx.Mail.MigrationErrorsCsv = "folder,subject,error\r\n" + string.Concat(Bad("subject").Select(s => $"Inbox,\"{s}\",message_too_large\r\n"));
        for (var i = 0; i < Starts.Length; i++)
        {
            string Text(string what) => Bad(what)[i];
            var u = data.AddUser(tenant, Text("p"), Text("name"));
            (u.JobTitle, u.Department, u.Office) = (Text("title"), Text("department"), Text("office"));
            u.AdminRoles.Add("REPORTS_READER");
            fx.Mail.Mailboxes.Add(u.Id);
            var gone = data.AddUser(tenant, $"gone{i}@{tag}.test", Text("gone"));
            gone.DeletedAt = now.AddDays(-1);
            data.AddGroup(tenant, Text("group")).Description = Text("description");
            data.AddGroup(tenant, Text("team"), "COLLABORATION");
            var contact = new FakeProduct.FakeContact { TenantId = tenant };
            foreach (var field in new[] { "displayName", "company", "jobTitle", "givenName", "familyName", "phone" }) contact.Fields[field] = JsonSerializer.SerializeToElement(Text(field));
            contact.Fields["email"] = JsonSerializer.SerializeToElement($"{Starts[i]}c{i}@partner.example");
            fx.Mail.Contacts[contact.Id] = contact;
            feedback.Add(($"{tag}{i}", now.AddHours(-i - 1), "IDEA", 3, Text("feedback"), true, u.Id));
            data.Tenants[tenant].Seats[Text("sku")] = 3;
            fx.Billing.Invoices[$"{tag}{i}"] = new FakeBillingGateway.FakeInvoice($"{tag}{i}", tenant, Text("invoice"), now.AddDays(-1), "OPEN", -1100);
            data.AddAudit(tenant, now.AddMinutes(-i - 1), Text("action"), u, Text("entity"), Text("entityid"));
            operation.Items.Add(new OperationItem { Key = u.Id, Label = Text("label"), State = "Failed", Code = Text("code"), Field = Text("field") });
            rows.Add(new SupportRequest
            {
                TenantId = tenant, CreatedBy = admin.Id, CreatedAt = now, Number = $"BA-{tag}{i}", Title = Text("request"), Description = "x", Service = "MAIL",
                Contact = new SupportContact { Name = Text("contact"), Email = $"{Starts[i]}s@{tag}.test" },
            });
            rows.Add(new OrgMessage
            {
                TenantId = tenant, CreatedBy = admin.Id, CreatedAt = now, AuthorName = Text("author"), Title = new LocalizedText(new Dictionary<string, string> { ["en"] = Text("message") }),
                Groups = [new OrgMessageGroup("g", Text("target"))], StartAt = now, EndAt = now.AddDays(1),
            });
            // The log is written by what admins did: names they typed end up in it.
            rows.Add(new AdminAction
            {
                TenantId = tenant, CreatedAt = now.AddSeconds(-i), ActorSub = admin.Id, ActorName = Text("actor"), Action = "group.create", TargetType = "group", Target = Text("targetid"), TargetName = Text("targetname"),
                Result = ActionResult.Success, Chain = AdminAction.ChainOf(tenant), Seq = i + 1, Hash = $"{tag}{i}", Details = new Dictionary<string, string> { [Text("detail")] = "x" },
            });
        }
        fx.Mail.Feedback[tenant] = feedback;
        rows.Add(new Domain.Prefs.OrgPrefs { TenantId = tenant, CreatedAt = now, ReportPrivacy = new Domain.Prefs.ReportPrivacy { ConcealNames = false } });
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.AddRange(rows);
            await db.SaveChangesAsync();
        });
        try
        {
            // Endpoint → where to call it → which planted texts must be in the file (none: nothing in it comes from anybody).
            (string Endpoint, string Url, string[] Texts)[] files =
            [
                ("/api/users/export", "/api/users/export", ["name", "title", "department", "office"]),
                ("/api/users/deleted/export", "/api/users/deleted/export", ["gone"]),
                ("/api/users/import/template", "/api/users/import/template", []),
                ("/api/groups/export", "/api/groups/export", ["group", "description"]),
                ("/api/contacts/export", "/api/contacts/export", ["displayName", "company", "jobTitle", "givenName", "familyName", "phone"]),
                ("/api/contacts/import/template", "/api/contacts/import/template", []),
                ("/api/roles/export", "/api/roles/export", []),
                ("/api/support/requests/export", "/api/support/requests/export", ["request", "contact"]),
                ("/api/health/feedback/export", "/api/health/feedback/export", ["feedback"]),
                ("/api/reports/messages/export", "/api/reports/messages/export", ["message", "target", "author"]),
                ("/api/reports/{product}/{name}.csv", "/api/reports/MAIL/usage.csv?period=D30", ["p"]),
                ("/api/reports/active-users/details.csv", "/api/reports/active-users/details.csv?period=D30", ["name"]),
                ("/api/reports/group-activity.csv", "/api/reports/group-activity.csv?period=D30", ["team"]),
                ("/api/billing/licenses/export", "/api/billing/licenses/export", ["sku"]),
                ("/api/billing/invoices/export", "/api/billing/invoices/export", ["invoice"]),
                ("/api/audit/search/export.csv", "/api/audit/search/export.csv", ["action", "entity", "entityid", "actor", "targetid", "targetname"]),
                ("/api/operations/{id:guid}/results.csv", $"/api/operations/{operation.Id}/results.csv", ["label", "code", "field"]),
                ("/api/migration/batches/{id}/jobs/{jobId}/errors.csv", $"/api/migration/batches/{batch.Id}/jobs/{tag}/errors.csv", ["subject"]),
            ];
            fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
                .Where(p => p.EndsWith("/export", StringComparison.Ordinal) || p.EndsWith(".csv", StringComparison.Ordinal) || p.EndsWith("/template", StringComparison.Ordinal))
                .Should().BeEquivalentTo(files.Select(f => f.Endpoint), "a new CSV is checked here");

            using var b = await fx.SignInAsync(admin);
            var wrong = new List<string>();
            foreach (var (endpoint, url, texts) in files)
            {
                var r = await b.GetAsync(url);
                r.StatusCode.Should().Be(HttpStatusCode.OK, url + " " + await r.Content.ReadAsStringAsync());
                r.Content.Headers.ContentType!.MediaType.Should().Be("text/csv", url);
                var cells = Cells(await r.Content.ReadAsStringAsync());
                wrong.AddRange(cells.Where(c => c.Length > 0 && Starts.Contains(c[0])).Select(c => $"{endpoint}: {JsonSerializer.Serialize(c)}"));
                // Really there, as text: otherwise nothing was tried.
                wrong.AddRange(texts.SelectMany(Bad).Where(t => !cells.Contains("'" + t)).Select(t => $"{endpoint}: missing {JsonSerializer.Serialize(t)}"));
            }
            string.Join('\n', wrong).Should().BeEmpty();
        }
        finally
        {
            fx.Mail.MigrationErrorsCsv = errorsBefore;
            fx.Mail.MigrationBatches.TryRemove(batch.Id, out _);
            fx.Mail.Feedback.TryRemove(tenant, out _);
            foreach (var x in data.Users.Values.Where(x => x.TenantId == tenant).ToList()) data.Users.TryRemove(x.Id, out _);
            foreach (var x in data.Groups.Values.Where(x => x.TenantId == tenant).ToList()) data.Groups.TryRemove(x.Id, out _);
            foreach (var x in fx.Mail.Contacts.Values.Where(x => x.TenantId == tenant).ToList()) fx.Mail.Contacts.TryRemove(x.Id, out _);
            foreach (var x in fx.Billing.Invoices.Values.Where(x => x.TenantId == tenant).ToList()) fx.Billing.Invoices.TryRemove(x.Id, out _);
            data.Tenants.TryRemove(tenant, out _);
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                await db.SupportRequests.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.OrgMessages.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
            });
        }
    }

    /// <summary>The cells as a spreadsheet reads them (RFC 4180), written apart from the app's own reader.</summary>
    private static List<string> Cells(string csv)
    {
        var cells = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = csv.StartsWith('\uFEFF') ? 1 : 0; i < csv.Length; i++)
        {
            var c = csv[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < csv.Length && csv[i + 1] == '"') cell.Append(csv[++i]);
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == ',' || c == '\n')
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else if (c != '\r' || i + 1 >= csv.Length || csv[i + 1] != '\n') cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }
}
