using System.Net;
using System.Text.Json;

using HomeBudget.Tests.Infrastructure;

namespace HomeBudget.Tests.Api;

/// <summary>Solde minimum et plafond des livrets, place restante avant le plafond (A12).</summary>
public sealed class SavingsLimitsApiTests
{
    private static readonly DateOnly Opening = TestScenario.Today.AddYears(-1);

    private static object Livret(decimal? minimum, decimal? ceiling, string type = "Savings") => new
    {
        name = "Livret A",
        type,
        initialBalance = 20_000m,
        initialDate = TestScenario.Iso(Opening),
        savingsMinimumBalance = minimum,
        savingsCeiling = ceiling,
    };

    private static async Task<JsonElement> ErrorsAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        return (await ApiClient.ReadJsonAsync(response)).GetProperty("errors");
    }

    [Fact]
    public async Task Ceiling_gives_the_room_left_on_the_actual_balance()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var livret = await admin.CreateAsync("/api/accounts", Livret(10m, 22_950m));
        livret.Decimal("savingsMinimumBalance").ShouldBe(10m);
        livret.Decimal("savingsCeiling").ShouldBe(22_950m);
        livret.Decimal("ceilingRemaining").ShouldBe(2_950m);
        var id = livret.GetProperty("id").GetGuid();

        // Un versement futur ne réduit pas la place restante : seul le solde réel du jour compte.
        await admin.CreateTransactionAsync(id, 1_000m, date: TestScenario.Today.AddDays(10));
        (await admin.GetJsonAsync($"/api/accounts/{id}")).Decimal("ceilingRemaining").ShouldBe(2_950m);

        // Les intérêts capitalisés peuvent dépasser le plafond : il ne reste alors aucune place, jamais un reste négatif.
        await admin.CreateTransactionAsync(id, 3_000m, date: TestScenario.Today.AddDays(-1));
        var full = (await admin.GetJsonAsync("/api/accounts")).GetProperty("items").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == id);
        full.Decimal("balance").ShouldBe(23_000m);
        full.Decimal("ceilingRemaining").ShouldBe(0m);
    }

    [Fact]
    public async Task Without_ceiling_nothing_is_computed_and_a_type_change_drops_the_limits()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var livret = await admin.CreateAsync("/api/accounts", Livret(15m, null));
        livret.Decimal("savingsMinimumBalance").ShouldBe(15m);
        livret.GetProperty("ceilingRemaining").ValueKind.ShouldBe(JsonValueKind.Null);

        var id = livret.GetProperty("id").GetGuid();
        var changed = await ApiClient.ReadJsonAsync(await admin.PutAsync($"/api/accounts/{id}", Livret(null, null, "Checking"), livret.Version()));
        changed.GetProperty("savingsMinimumBalance").ValueKind.ShouldBe(JsonValueKind.Null);
        changed.GetProperty("savingsCeiling").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Invalid_limits_are_rejected()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();

        (await ErrorsAsync(await admin.PostAsync("/api/accounts", Livret(null, 22_950m, "Checking"))))
            .TryGetProperty("savingsCeiling", out _).ShouldBeTrue();
        (await ErrorsAsync(await admin.PostAsync("/api/accounts", Livret(100m, 50m))))
            .TryGetProperty("savingsMinimumBalance", out _).ShouldBeTrue();
        (await ErrorsAsync(await admin.PostAsync("/api/accounts", Livret(null, 0m))))
            .TryGetProperty("savingsCeiling", out _).ShouldBeTrue();
        (await ErrorsAsync(await admin.PostAsync("/api/accounts", Livret(null, 100.555m))))
            .TryGetProperty("savingsCeiling", out _).ShouldBeTrue();
        (await admin.PostAsync("/api/accounts", Livret(-1m, null))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
