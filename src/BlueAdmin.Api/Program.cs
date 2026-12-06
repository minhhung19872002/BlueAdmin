using BlueAdmin.Api;

var app = BlueAdminHost.Build(args);
await BlueAdminHost.MigrateAsync(app);
await app.RunAsync();

public partial class Program;
