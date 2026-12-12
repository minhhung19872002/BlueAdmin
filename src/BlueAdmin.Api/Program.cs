using BlueAdmin.Api;

if (args is ["migrations", ..])
{
    // Read-only report for deploy/upgrade.sh (docs/06 section 6): no migration, no server.
    await using var report = BlueAdminHost.Build(args[1..]);
    return await BlueAdminHost.PrintMigrationsAsync(report, Console.Out);
}

var app = BlueAdminHost.Build(args);
await BlueAdminHost.MigrateAsync(app);
await app.RunAsync();
return 0;

public partial class Program;
