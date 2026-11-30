using System.Net;
using System.Text.Json;

using HomeBudget.Tests.Infrastructure;

namespace HomeBudget.Tests.Api;

/// <summary>Ventilation d'une récurrence sur plusieurs catégories (E11).</summary>
public sealed class RecurrenceSplitTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static readonly DateOnly Opening = new(2026, 1, 1);

    private static HomeBudgetFactory Factory() => new() { Today = Today };

    private static object Recurrence(
        Guid accountId, decimal amount, object[]? lines, string mode = "Automatic", Guid? categoryId = null,
        Guid? toAccountId = null, string label = "Mutuelle") => new
        {
            label,
            accountId,
            toAccountId,
            payeeName = (string?)null,
            categoryId,
            amount,
            notes = (string?)null,
            mode,
            startDate = TestScenario.Iso(Today),
            unit = "Month",
            interval = 1,
            end = "Never",
            endDate = (string?)null,
            count = (int?)null,
            isInstallment = false,
            lines,
        };

    private static object Line(Guid? categoryId, decimal amount, string? memo = null) => new { categoryId, amount, memo };

    private static async Task<List<JsonElement>> TransactionsAsync(ApiClient client, Guid accountId) =>
        [.. (await client.GetJsonAsync($"/api/transactions?accountId={accountId}")).GetProperty("items").EnumerateArray()];

    private static List<(Guid? CategoryId, decimal Amount)> Lines(JsonElement element) =>
        [.. element.GetProperty("lines").EnumerateArray().Select(l => (
            l.GetProperty("categoryId").ValueKind == JsonValueKind.Null ? (Guid?)null : l.GetProperty("categoryId").GetGuid(),
            l.Decimal("amount")))];

    [Fact]
    public async Task Split_recurrence_generates_a_split_transaction()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var internet = await admin.CategoryIdAsync("Internet");
        var groceries = await admin.CategoryIdAsync("Courses");

        var created = await admin.CreateAsync("/api/recurrences",
            Recurrence(account, -100m, [Line(internet, -70m, "Box"), Line(groceries, -30m)]));

        created.GetProperty("categoryId").ValueKind.ShouldBe(JsonValueKind.Null);
        Lines(created).ShouldBe([(internet, -70m), (groceries, -30m)]);
        created.GetProperty("lines")[0].GetProperty("memo").GetString().ShouldBe("Box");
        var transaction = (await TransactionsAsync(admin, account)).ShouldHaveSingleItem();
        transaction.Decimal("amount").ShouldBe(-100m);
        Lines(transaction).ShouldBe([(internet, -70m), (groceries, -30m)]);
    }

    [Fact]
    public async Task Adjusted_confirmation_distributes_the_gap_pro_rata()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var internet = await admin.CategoryIdAsync("Internet");
        var groceries = await admin.CategoryIdAsync("Courses");
        await admin.CreateAsync("/api/recurrences",
            Recurrence(account, -90m, [Line(internet, -60m), Line(groceries, -30m)], mode: "ToValidate"));

        var pending = (await admin.GetJsonAsync("/api/recurrences/pending")).EnumerateArray().ShouldHaveSingleItem();
        Lines(pending).ShouldBe([(internet, -60m), (groceries, -30m)]);

        // 100 € au lieu de 90 € : 2/3 et 1/3, l'arrondi au centime allant à la dernière ligne.
        (await admin.PostAsync($"/api/recurrences/occurrences/{pending.GetProperty("id").GetGuid()}/confirm", new { amount = -100m }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var transaction = (await TransactionsAsync(admin, account)).ShouldHaveSingleItem();
        transaction.Decimal("amount").ShouldBe(-100m);
        Lines(transaction).ShouldBe([(internet, -66.67m), (groceries, -33.33m)]);
    }

    [Fact]
    public async Task Invalid_splits_are_rejected()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var savings = await admin.CreateAccountAsync("Livret", initialDate: Opening);
        var internet = await admin.CategoryIdAsync("Internet");
        var groceries = await admin.CategoryIdAsync("Courses");

        async Task<JsonElement> ErrorsAsync(object request)
        {
            var response = await admin.PostAsync("/api/recurrences", request);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            return (await ApiClient.ReadJsonAsync(response)).GetProperty("errors");
        }

        (await ErrorsAsync(Recurrence(account, -100m, [Line(internet, -70m), Line(groceries, -20m)])))
            .TryGetProperty("lines", out _).ShouldBeTrue();
        (await ErrorsAsync(Recurrence(account, -100m, [Line(internet, -100m)])))
            .TryGetProperty("lines", out _).ShouldBeTrue();
        (await ErrorsAsync(Recurrence(account, -100m, [Line(internet, -100m), Line(groceries, 0m)])))
            .TryGetProperty("lines[1].amount", out _).ShouldBeTrue();
        (await ErrorsAsync(Recurrence(account, -100m, [Line(internet, -70m), Line(Guid.NewGuid(), -30m)])))
            .TryGetProperty("lines[1].categoryId", out _).ShouldBeTrue();
        (await ErrorsAsync(Recurrence(account, -100m, [Line(internet, -70m), Line(groceries, -30m)], categoryId: internet)))
            .TryGetProperty("categoryId", out _).ShouldBeTrue();
        (await ErrorsAsync(Recurrence(account, 100m, [Line(null, 70m), Line(null, 30m)], toAccountId: savings)))
            .TryGetProperty("lines", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Split_can_be_changed_or_removed_and_feeds_auto_budgets()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var internet = await admin.CategoryIdAsync("Internet");
        var groceries = await admin.CategoryIdAsync("Courses");
        var created = await admin.CreateAsync("/api/recurrences",
            Recurrence(account, -100m, [Line(internet, -70m), Line(groceries, -30m)], mode: "ToValidate"));
        var id = created.GetProperty("id").GetGuid();

        // Seule la ventilation change : la version avance quand même.
        var response = await admin.PutAsync($"/api/recurrences/{id}",
            Recurrence(account, -100m, [Line(internet, -60m), Line(groceries, -40m)], mode: "ToValidate"), created.Version());
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = await ApiClient.ReadJsonAsync(response);
        updated.Version().ShouldBeGreaterThan(created.Version());
        Lines(updated).ShouldBe([(internet, -60m), (groceries, -40m)]);

        // Une catégorie utilisée par une ligne de ventilation ne peut pas être supprimée.
        (await admin.DeleteAsync($"/api/categories/{groceries}", 1)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Budget Auto (D2) : chaque ligne compte pour sa catégorie.
        await admin.PutAsync($"/api/budgets/categories/{internet}", new { mode = "Auto", value = 0m }, null);
        await admin.PutAsync($"/api/budgets/categories/{groceries}", new { mode = "Auto", value = 0m }, null);
        var budget = await admin.GetJsonAsync("/api/budgets/2026-03");
        JsonElement BudgetLine(Guid categoryId) =>
            budget.GetProperty("categories").EnumerateArray().First(l => l.GetProperty("categoryId").GetGuid() == categoryId);
        BudgetLine(internet).Decimal("budgeted").ShouldBe(60m);
        BudgetLine(groceries).Decimal("budgeted").ShouldBe(40m);

        // Sans ventilation, la récurrence reprend une seule catégorie.
        response = await admin.PutAsync($"/api/recurrences/{id}",
            Recurrence(account, -100m, null, mode: "ToValidate", categoryId: internet), updated.Version());
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var single = await ApiClient.ReadJsonAsync(response);
        single.GetProperty("categoryId").GetGuid().ShouldBe(internet);
        single.GetProperty("lines").GetArrayLength().ShouldBe(0);
    }
}
