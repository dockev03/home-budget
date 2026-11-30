using System.Text.Json;

using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Tests.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBudget.Tests.Api;

public sealed class DatabaseMigrationTests
{
    /// <summary>Migration qui précède le lien de remboursement par ligne.</summary>
    private const string BeforeLineReimbursements = "20261130134841_RecurrenceLines";

    /// <summary>Migration ancienne vers laquelle revenir pour avoir des migrations en attente.</summary>
    private const string OlderMigration = "20261129103944_DeferredCards";

    private static Guid Id(JsonElement json) => json.GetProperty("id").GetGuid();

    private static async Task MigrateToAsync(HomeBudgetFactory factory, string? target)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(target, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Existing_reimbursement_links_are_copied_onto_every_line()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");
        var expense = await admin.CreateTransactionAsync(account, -50m, payeeName: "Docteur");
        var refund = await admin.CreateAsync("/api/transactions", new
        {
            accountId = account,
            date = TestScenario.Iso(TestScenario.Today),
            payeeName = "CPAM",
            lines = new[] { 20m, 15m }.Select(a => new { categoryId = (Guid?)null, amount = a, memo = (string?)null }).ToArray(),
        });
        var other = await admin.CreateTransactionAsync(account, 12m, payeeName: "Remboursement libre");
        await admin.PutAsync($"/api/transactions/{Id(refund)}/links", new { reimbursesId = Id(expense), advanceId = (Guid?)null }, null);

        // Retour à la version précédente (lien sur l'opération seule), puis nouvelle montée de version.
        await MigrateToAsync(factory, BeforeLineReimbursements);
        await MigrateToAsync(factory, null);

        var lines = (await admin.GetJsonAsync($"/api/transactions/{Id(refund)}")).GetProperty("lines").EnumerateArray().ToList();
        lines.Count.ShouldBe(2);
        lines.ShouldAllBe(l => l.GetProperty("reimbursesId").GetGuid() == Id(expense));
        (await admin.GetJsonAsync($"/api/transactions/{Id(expense)}")).Decimal("reimbursedAmount").ShouldBe(35m);
        (await admin.GetJsonAsync($"/api/transactions/{Id(other)}")).GetProperty("lines")[0]
            .GetProperty("reimbursesId").ValueKind.ShouldBe(JsonValueKind.Null);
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
