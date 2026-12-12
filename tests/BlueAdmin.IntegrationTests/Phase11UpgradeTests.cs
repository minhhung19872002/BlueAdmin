using System.Text.Json;
using BlueAdmin.Api;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// Upgrade and rollback (docs/06 section 6, deploy/upgrade.sh): an older build refuses a database a newer build migrated, and the
/// read-only <c>migrations</c> report says what an upgrade will apply.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11UpgradeTests(BlueAdminFixture fx)
{
    private const string FromNewerBuild = "29991231000000_FromANewerBuild";

    [Fact]
    public async Task An_older_build_refuses_a_newer_schema_unless_told_and_reports_it()
    {
        var report = new StringWriter();
        (await BlueAdminHost.PrintMigrationsAsync(fx.App, report)).Should().Be(0);
        var before = JsonDocument.Parse(report.ToString()).RootElement;
        before.GetProperty("pending").GetArrayLength().Should().Be(0);
        before.GetProperty("unknown").GetArrayLength().Should().Be(0);
        before.GetProperty("known").EnumerateArray().Select(m => m.GetString()).Should()
            .Equal(before.GetProperty("applied").EnumerateArray().Select(m => m.GetString()));

        // A newer build applied a migration this build does not have (the rollback case: old image, database not restored).
        await HistoryAsync($"INSERT INTO public.__ef_migrations VALUES ('{FromNewerBuild}', '10.0.16')");
        try
        {
            var refused = async () => await BlueAdminHost.MigrateAsync(fx.App);
            (await refused.Should().ThrowAsync<SchemaNewerThanBuildException>()).Which.Unknown.Should().Equal(FromNewerBuild);

            report = new StringWriter();
            (await BlueAdminHost.PrintMigrationsAsync(fx.App, report)).Should().Be(3);
            JsonDocument.Parse(report.ToString()).RootElement.GetProperty("unknown").EnumerateArray().Select(m => m.GetString())
                .Should().Equal(FromNewerBuild);

            // The operator knows the newer migrations only added things: BA_ALLOWNEWERSCHEMA=true starts anyway.
            fx.App.Configuration["AllowNewerSchema"] = "true";
            await BlueAdminHost.MigrateAsync(fx.App);
        }
        finally
        {
            fx.App.Configuration["AllowNewerSchema"] = null;
            await HistoryAsync($"DELETE FROM public.__ef_migrations WHERE \"{await FirstColumnAsync()}\" = '{FromNewerBuild}'");
        }
        await BlueAdminHost.MigrateAsync(fx.App);
    }

    private async Task HistoryAsync(string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>The migration id column of the history table, whatever the naming convention made of it.</summary>
    private async Task<string> FirstColumnAsync()
    {
        await using var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = '__ef_migrations' ORDER BY ordinal_position LIMIT 1", conn);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }
}
