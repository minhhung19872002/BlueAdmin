using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BlueAdmin.IntegrationTests;

/// <summary>An incident scheduled for later is emailed when it becomes visible: once, and never one that was visible before.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ScheduledIncidentsTests(BlueAdminFixture fx)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static Dictionary<string, string> En(string text) => new() { ["en"] = text };

    private int Received(string box, string title) => fx.Emails.To(box).Count(m => m.Subject.Contains(title, StringComparison.Ordinal) || m.Body.Contains(title, StringComparison.Ordinal));

    private Task RunAsync() => fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));

    private static async Task<(Guid Id, string Title)> ScheduleAsync(AdminBrowser op)
    {
        var title = "Planned " + Tag();
        var r = await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
        {
            service = "MAIL", classification = "Advisory", status = "Investigating", affectedTenants = new[] { BlueAdminFixture.TenantA },
            title = En(title), impact = En("Slow."), publishAt = DateTimeOffset.UtcNow.AddHours(1),
        });
        r.IsSuccessStatusCode.Should().BeTrue(await r.Content.ReadAsStringAsync());
        return (JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid(), title);
    }

    /// <summary>The hour passes.</summary>
    private Task ComesDueAsync(Guid id, TimeSpan? ago = null) => fx.RunJobAsync<BlueAdminDbContext>(db =>
        db.Incidents.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.PublishAt, DateTimeOffset.UtcNow - (ago ?? TimeSpan.FromMinutes(1)))));

    private async Task WithReaderAsync(Func<AdminBrowser, string, Task> run)
    {
        var tag = Tag();
        using var a = await fx.SignInAsync(fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, $"planned-{tag}@acme.test", "Planned " + tag, "GLOBAL_ADMIN"));
        using var op = await fx.SignInAsync(fx.Operator);
        var box = $"planned-box-{tag}@acme.test";
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, extraEmails = new[] { box } })).StatusCode.Should().Be(HttpStatusCode.OK);
        try
        {
            await run(op, box);
        }
        finally
        {
            fx.Emails.Refuses = null;
            await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false });
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.Incidents.Where(i => i.PublishAt != null).ExecuteUpdateAsync(s => s.SetProperty(i => i.DeletedAt, DateTimeOffset.UtcNow)));
        }
    }

    [Fact]
    public Task It_is_emailed_once_when_it_becomes_visible() => WithReaderAsync(async (op, box) =>
    {
        var (id, title) = await ScheduleAsync(op);
        await RunAsync();
        Received(box, title).Should().Be(0, "nobody can see it yet");
        await ComesDueAsync(id);
        await Task.WhenAll(RunAsync(), RunAsync(), RunAsync(), RunAsync());
        await RunAsync();
        Received(box, title).Should().Be(1);
        fx.Emails.To(box).Single(m => m.Subject.Contains(title, StringComparison.Ordinal)).Body.Should().Contain("Service: BlueMail");
    });

    [Fact]
    public Task A_run_leaves_the_emails_to_another_one_that_is_sending_them() => WithReaderAsync(async (op, box) =>
    {
        var (id, title) = await ScheduleAsync(op);
        await ComesDueAsync(id);
        using (var other = fx.App.Services.CreateScope())
        {
            await using var turn = await other.ServiceProvider.GetRequiredService<IBlueAdminDb>().TryLockAsync("incident-emails", default);
            turn.Should().NotBeNull();
            await RunAsync();
            Received(box, title).Should().Be(0);
        }
        await RunAsync();
        Received(box, title).Should().Be(1, "the lock was given back");
    });

    [Fact]
    public Task An_email_that_did_not_go_is_tried_again_and_an_update_is_not_followed_by_a_second_one() => WithReaderAsync(async (op, box) =>
    {
        var (id, title) = await ScheduleAsync(op);
        await ComesDueAsync(id);
        fx.Emails.Refuses = title;
        await RunAsync();
        fx.Emails.Refuses = null;
        await RunAsync();
        await RunAsync();
        Received(box, title).Should().Be(1);

        var (updated, second) = await ScheduleAsync(op);
        async Task UpdateAsync() => (await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{updated}/updates", new { status = "Restoring", text = En("Nearly there.") })).IsSuccessStatusCode.Should().BeTrue();
        await UpdateAsync();
        Received(box, second).Should().Be(0, "an update before it is visible stays unseen too");
        await ComesDueAsync(updated);
        await UpdateAsync();
        await RunAsync();
        Received(box, second).Should().Be(1, "the update's email already told it");

        var (old, third) = await ScheduleAsync(op);
        await ComesDueAsync(old, TimeSpan.FromDays(3));
        await RunAsync();
        Received(box, third).Should().Be(0, "news of three days ago is given up");
    });

    [Fact]
    public async Task The_upgrade_marks_only_what_is_still_to_come()
    {
        var name = "upgrade_" + Tag();
        await using (var admin = new NpgsqlConnection(fx.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", admin);
            await create.ExecuteNonQueryAsync();
        }
        var options = new DbContextOptionsBuilder<BlueAdminDbContext>()
            .UseNpgsql(new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Database = name, Pooling = false }.ConnectionString, o => o.MigrationsHistoryTable(SchemaStatus.HistoryTable, "public"))
            .UseSnakeCaseNamingConvention().Options;
        await using var db = new BlueAdminDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("IncidentEmailRetries");
        async Task<Guid> InsertAsync(DateTimeOffset? publishAt)
        {
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlAsync($$"""
                INSERT INTO health.incidents (id, service, title, status, classification, origin, impact, start_at, updates, auto_detected, publish_at, created_at)
                VALUES ({{id}}, 'MAIL', '{}', 'Investigating', 'Incident', 'Platform', '{}', now(), '[]', false, {{publishAt}}, now())
                """);
            return id;
        }

        await InsertAsync(null);
        await InsertAsync(DateTimeOffset.UtcNow.AddHours(-1));
        var later = await InsertAsync(DateTimeOffset.UtcNow.AddHours(1));
        await migrator.MigrateAsync();
        (await db.Incidents.Where(i => i.NoticePending).Select(i => i.Id).ToListAsync()).Should().Equal(later);
    }
}
