using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Tests.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBudget.Tests.Api;

public sealed class DatabaseMigrationTests
{
    /// <summary>Migration ancienne vers laquelle revenir pour avoir des migrations en attente.</summary>
    private const string OlderMigration = "20261129103944_DeferredCards";

    private static async Task MigrateToAsync(HomeBudgetFactory factory, string? target)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(target, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_existing_database_is_copied_before_pending_migrations_are_applied()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");
        await admin.CreateTransactionAsync(account, -42m, payeeName: "Boulangerie Copie");
        var backups = Path.Combine(factory.DataPath, "backups");
        string[] Snapshots() => Directory.Exists(backups)
            ? Directory.GetFiles(backups, $"{DatabaseInitializer.PreMigrationLabel}-*.db")
            : [];

        // Base créée au démarrage : rien à copier.
        Snapshots().ShouldBeEmpty();
        // Base à jour : rien à copier non plus.
        await DatabaseInitializer.InitializeAsync(factory.Services, TestContext.Current.CancellationToken);
        Snapshots().ShouldBeEmpty();

        await MigrateToAsync(factory, OlderMigration);
        await DatabaseInitializer.InitializeAsync(factory.Services, TestContext.Current.CancellationToken);

        var snapshot = Snapshots().ShouldHaveSingleItem();
        await using (var copy = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={snapshot};Pooling=False"))
        {
            await copy.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = copy.CreateCommand();
            command.CommandText = """SELECT COUNT(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" LIKE '%PaymentMethods'""";
            ((long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(0);
        }
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }
}
