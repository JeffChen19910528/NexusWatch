using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;

namespace NexusWatch.Server.Hosting;

public static class DatabaseStartup
{
    /// <summary>
    /// Applies migrations and creates the first administrator when configured. Command line: "migrate" applies
    /// migrations and exits; "create-admin &lt;email&gt;" creates the first administrator.
    /// </summary>
    /// <returns>True when a command was run and the server should exit instead of serving requests.</returns>
    public static async Task<bool> InitializeDatabaseAsync(this WebApplication app, string[] args)
    {
        var command = args.FirstOrDefault(a => a is "migrate" or "create-admin");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NexusDbContext>();
        if (command is not null || app.Configuration.GetValue("Database:AutoMigrate", true))
        {
            await db.Database.MigrateAsync();
            await Seeder.SeedAsync(scope.ServiceProvider);
        }
        await BootstrapAdministratorAsync(app, scope.ServiceProvider, command, args);
        return command is not null;
    }

    private static async Task BootstrapAdministratorAsync(WebApplication app, IServiceProvider services, string? command, string[] args)
    {
        var creating = command == "create-admin";
        var email = creating ? args.SkipWhile(a => a != "create-admin").Skip(1).FirstOrDefault() : app.Configuration["Bootstrap:AdminEmail"];
        var password = app.Configuration["Bootstrap:AdminPassword"];
        if (creating && string.IsNullOrEmpty(password))
        {
            Console.Write("Password (min 12 characters, upper, lower and digit): ");
            password = ReadSecret();
        }
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password)) return;

        var created = await Seeder.BootstrapAdminAsync(services, email, password, app.Logger);
        if (creating && !created) app.Logger.LogWarning("Users already exist; no administrator was created.");
    }

    /// <summary>Reads a password without echoing it. Falls back to a plain read when input is piped.</summary>
    private static string ReadSecret()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var value = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
    }
}
