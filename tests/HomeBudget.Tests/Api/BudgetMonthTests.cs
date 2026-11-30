using System.Net;
using System.Text.Json;

using HomeBudget.Tests.Infrastructure;

namespace HomeBudget.Tests.Api;

/// <summary>Mois budgétaire (B16, R9) : une opération compte dans le budget d'un autre mois que celui de sa date.</summary>
public sealed class BudgetMonthTests
{
    private static readonly DateOnly Today = new(2026, 11, 29);

    private static readonly DateOnly Opening = new(2026, 1, 1);

    private static object Salary(Guid account, Guid category, DateOnly date, string? referenceMonth, decimal amount = 2500m) => new
    {
        accountId = account,
        date = TestScenario.Iso(date),
        payeeName = "Employeur",
        referenceMonth,
        lines = new[] { new { categoryId = category, amount, memo = (string?)null } },
    };

    private static object Recurrence(Guid account, Guid? category, DateOnly start, int budgetMonthOffset, Guid? toAccountId = null) => new
    {
        label = "Salaire",
        accountId = account,
        toAccountId,
        categoryId = category,
        amount = toAccountId is null ? 2500m : 100m,
        mode = "Automatic",
        startDate = TestScenario.Iso(start),
        unit = "Month",
        interval = 1,
        end = "Never",
        isInstallment = false,
        budgetMonthOffset,
    };

    private static JsonElement Line(JsonElement budget, Guid categoryId) =>
        budget.GetProperty("categories").EnumerateArray().First(c => c.GetProperty("categoryId").GetGuid() == categoryId);

    [Fact]
    public async Task Salary_paid_at_the_end_of_november_counts_in_the_december_budget()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");
        var groceries = await admin.CategoryIdAsync("Courses");

        var created = await admin.CreateAsync("/api/transactions", Salary(account, salary, new DateOnly(2026, 11, 28), "2026-12-01"));
        created.GetProperty("referenceMonth").GetString().ShouldBe("2026-12-01");
        await admin.CreateTransactionAsync(account, -100m, groceries, new DateOnly(2026, 11, 20), payeeName: "Primeur");

        // Budget : novembre sans le salaire, décembre avec.
        var november = await admin.GetJsonAsync("/api/budgets/2026-11");
        Line(november, salary).Decimal("actual").ShouldBe(0m);
        november.GetProperty("actual").Decimal("income").ShouldBe(0m);
        var december = await admin.GetJsonAsync("/api/budgets/2026-12");
        Line(december, salary).Decimal("actual").ShouldBe(2500m);
        december.GetProperty("actual").Decimal("income").ShouldBe(2500m);

        // Le solde du compte suit la date de l'opération.
        (await admin.GetJsonAsync($"/api/accounts/{account}")).Decimal("balance").ShouldBe(2400m);

        // Tableau de bord : historique sur 12 mois et chiffres clés de la période.
        var dashboard = await admin.GetJsonAsync("/api/dashboard/2026-12");
        var history = dashboard.GetProperty("history").EnumerateArray().ToList();
        history[^1].GetProperty("key").GetString().ShouldBe("2026-12");
        history[^1].Decimal("income").ShouldBe(2500m);
        history[^2].Decimal("income").ShouldBe(0m);
        history[^2].Decimal("expenses").ShouldBe(100m);

        // Rapport personnalisé par période : le salaire est en décembre.
        var report = await admin.GetJsonAsync("/api/reports/custom?from=2026-11-01&to=2026-12-31&groupBy=Period&kinds=Income");
        var rows = report.GetProperty("rows").EnumerateArray()
            .ToDictionary(r => r.GetProperty("label").GetString()!, r => r.Decimal("credit"));
        rows["2026-11"].ShouldBe(0m);
        rows["2026-12"].ShouldBe(2500m);

        // Recherche par dates : elle suit toujours la date de l'opération.
        (await admin.GetJsonAsync($"/api/transactions?accountId={account}&from=2026-11-01&to=2026-11-30"))
            .GetProperty("items").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task Envelope_to_assign_counts_income_in_its_budget_month()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");
        var settings = await admin.GetJsonAsync("/api/settings");
        (await admin.PutAsync("/api/settings", new
        {
            periodMode = "Calendar",
            periodStartDay = 1,
            budgetWarningPercent = 80,
            budgetAlertPercent = 100,
            envelopeMode = true,
        }, settings.Version())).EnsureSuccessStatusCode();

        await admin.CreateAsync("/api/transactions", Salary(account, salary, new DateOnly(2026, 11, 28), "2026-12-01"));

        (await admin.GetJsonAsync("/api/budgets/2026-11")).GetProperty("envelope").Decimal("income").ShouldBe(0m);
        (await admin.GetJsonAsync("/api/budgets/2026-12")).GetProperty("envelope").Decimal("income").ShouldBe(2500m);
    }

    [Fact]
    public async Task Remaining_to_live_sets_aside_income_received_for_a_later_month()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", 1000m, initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");

        await admin.CreateAsync("/api/transactions", Salary(account, salary, new DateOnly(2026, 11, 28), "2026-12-01"));
        // Prime datée de demain, elle aussi pour décembre : ni attendue en novembre, ni mise de côté avant d'être reçue.
        await admin.CreateAsync("/api/transactions", Salary(account, salary, new DateOnly(2026, 11, 30), "2026-12-01", 300m));

        var forecast = await admin.GetJsonAsync("/api/forecast");
        forecast.Decimal("currentBalance").ShouldBe(3500m);
        forecast.Decimal("endBalance").ShouldBe(3800m);
        var rav = forecast.GetProperty("remainingToLive");
        rav.Decimal("reserved").ShouldBe(2500m);
        rav.Decimal("income").ShouldBe(0m);
        rav.Decimal("total").ShouldBe(1000m);
    }

    [Fact]
    public async Task Recurrence_counted_in_the_next_month_feeds_its_budget()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");

        // Une récurrence ne génère jamais le passé : elle commence aujourd'hui, le 29 novembre.
        var recurrence = await admin.CreateAsync("/api/recurrences", Recurrence(account, salary, Today, 1));
        recurrence.GetProperty("budgetMonthOffset").GetInt32().ShouldBe(1);

        // L'échéance du 29 novembre est générée pour le budget de décembre.
        var generated = (await admin.GetJsonAsync($"/api/transactions?accountId={account}")).GetProperty("items")
            .EnumerateArray().ShouldHaveSingleItem();
        generated.GetProperty("date").GetString().ShouldBe("2026-11-29");
        generated.GetProperty("referenceMonth").GetString().ShouldBe("2026-12-01");

        // Réalisé : le salaire généré compte en décembre, pas en novembre.
        var november = await admin.GetJsonAsync("/api/budgets/2026-11");
        Line(november, salary).Decimal("actual").ShouldBe(0m);
        var december = await admin.GetJsonAsync("/api/budgets/2026-12");
        Line(december, salary).Decimal("actual").ShouldBe(2500m);

        // Reste à vivre de novembre : le salaire reçu est mis de côté pour décembre.
        (await admin.GetJsonAsync("/api/forecast")).GetProperty("remainingToLive").Decimal("reserved").ShouldBe(2500m);
    }

    [Fact]
    public async Task Auto_budget_takes_the_occurrence_of_the_previous_month()
    {
        await using var factory = new HomeBudgetFactory { Today = new DateOnly(2026, 10, 1) };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");
        (await admin.PutAsync($"/api/budgets/categories/{salary}", new { mode = "Auto", value = 0m }, null)).EnsureSuccessStatusCode();

        await admin.CreateAsync("/api/recurrences", Recurrence(account, salary, new DateOnly(2026, 10, 28), 1));

        static decimal Budgeted(JsonElement budget, Guid id) => Line(budget, id).Decimal("budgeted");
        Budgeted(await admin.GetJsonAsync("/api/budgets/2026-10"), salary).ShouldBe(0m);
        Budgeted(await admin.GetJsonAsync("/api/budgets/2026-11"), salary).ShouldBe(2500m);
        Budgeted(await admin.GetJsonAsync("/api/budgets/2026-12"), salary).ShouldBe(2500m);
    }

    [Fact]
    public async Task Invalid_budget_months_are_rejected()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var livret = await admin.CreateAccountAsync("Livret A", type: "Savings", initialDate: Opening);
        var salary = await admin.CategoryIdAsync("Salaire Kévin");

        async Task<IEnumerable<string>> ErrorsAsync(string url, object body)
        {
            var response = await admin.PostAsync(url, body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            return (await ApiClient.ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(p => p.Name);
        }

        (await ErrorsAsync("/api/recurrences", Recurrence(account, salary, Today.AddDays(5), 2))).ShouldContain("budgetMonthOffset");
        (await ErrorsAsync("/api/recurrences", Recurrence(account, null, Today.AddDays(5), 1, toAccountId: livret)))
            .ShouldContain("budgetMonthOffset");
        (await ErrorsAsync("/api/transactions", Salary(account, salary, Today, "2028-01-01"))).ShouldContain("referenceMonth");

        // Le mois de la date n'est pas conservé.
        var same = await admin.CreateAsync("/api/transactions", Salary(account, salary, Today, "2026-11-01"));
        same.GetProperty("referenceMonth").ValueKind.ShouldBe(JsonValueKind.Null);
    }
}
