using System.Net;
using System.Text.Json;

using HomeBudget.Api.Features.Accounts;
using HomeBudget.Tests.Infrastructure;

using Microsoft.Extensions.DependencyInjection;

namespace HomeBudget.Tests.Api;

/// <summary>Cartes à débit différé (A10) : relevés, débit mensuel, solde disponible et prévision.</summary>
public sealed class DeferredCardApiTests
{
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static object Card(string name, Guid debitAccountId, int cutoff = 31, int debit = 5, string initialDate = "2026-01-01") => new
    {
        name,
        type = "DeferredCard",
        initialBalance = 0m,
        initialDate,
        debitAccountId,
        cardCutoffDay = cutoff,
        cardDebitDay = debit,
    };

    private static async Task SyncAsync(HomeBudgetFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DeferredCardDebits>().RunAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<List<JsonElement>> TransactionsAsync(ApiClient client, Guid accountId) =>
        [.. (await client.GetJsonAsync($"/api/transactions?accountId={accountId}")).GetProperty("items").EnumerateArray()];

    [Fact]
    public async Task Closed_cycles_are_debited_from_the_checking_account_which_shows_its_available_balance()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var checking = await admin.CreateAccountAsync("Compte joint", 2000m, initialDate: new DateOnly(2025, 12, 31));
        var created = await admin.CreateAsync("/api/accounts", Card("Visa Premier", checking));
        var card = created.GetProperty("id").GetGuid();
        // La carte entre dans la prévision avec son compte courant.
        created.GetProperty("includeInForecast").GetBoolean().ShouldBeTrue();

        var food = await admin.CategoryIdAsync("Courses");
        await admin.CreateTransactionAsync(card, -100m, food, D(1, 12));
        await admin.CreateTransactionAsync(card, -50m, food, D(2, 3));
        await admin.CreateTransactionAsync(card, 20m, food, D(2, 20));
        await admin.CreateTransactionAsync(card, -30m, food, D(3, 2));
        await admin.CreateTransactionAsync(card, -40m, food, D(3, 12));
        await SyncAsync(factory);

        var statements = await admin.GetJsonAsync($"/api/accounts/{card}/card-statements");
        var items = statements.GetProperty("items");
        items.GetArrayLength().ShouldBe(2);
        items[0].GetProperty("cycleStart").GetString().ShouldBe("2026-02-01");
        items[0].GetProperty("cycleEnd").GetString().ShouldBe("2026-02-28");
        items[0].GetProperty("debitDate").GetString().ShouldBe("2026-03-05");
        items[0].Decimal("amount").ShouldBe(30m);
        items[1].Decimal("amount").ShouldBe(100m);
        items[1].GetProperty("debitDate").GetString().ShouldBe("2026-02-05");
        var open = statements.GetProperty("openCycle");
        open.GetProperty("cycleEnd").GetString().ShouldBe("2026-03-31");
        open.GetProperty("debitDate").GetString().ShouldBe("2026-04-05");
        open.Decimal("amount").ShouldBe(70m);

        // Débits : virements neutres pour le budget (sans catégorie), datés du jour de débit.
        var debits = (await TransactionsAsync(admin, checking)).Where(t => t.GetProperty("transferId").ValueKind != JsonValueKind.Null).ToList();
        debits.Select(t => t.Decimal("amount")).Order().ShouldBe([-100m, -30m]);
        debits.Single(t => t.Decimal("amount") == -100m).GetProperty("date").GetString().ShouldBe("2026-02-05");
        debits[0].GetProperty("label").GetString()!.ShouldStartWith("Débit différé Visa Premier");

        // Solde réel du compte courant : 2 000 − 130 ; disponible : encore 30 € d'achats non débités au 10 mars.
        var account = await admin.GetJsonAsync($"/api/accounts/{checking}");
        account.Decimal("balance").ShouldBe(1870m);
        account.Decimal("deferredCardBalance").ShouldBe(-30m);
        account.Decimal("availableBalance").ShouldBe(1840m);
        var cardDto = await admin.GetJsonAsync($"/api/accounts/{card}");
        cardDto.Decimal("balance").ShouldBe(-30m);
        cardDto.GetProperty("nextDebitDate").GetString().ShouldBe("2026-04-05");
        cardDto.Decimal("nextDebitAmount").ShouldBe(70m);
        cardDto.GetProperty("availableBalance").ValueKind.ShouldBe(JsonValueKind.Null);

        // Prévision : la carte y entre, le solde actuel est le solde disponible.
        var forecast = await admin.GetJsonAsync("/api/forecast");
        forecast.Decimal("currentBalance").ShouldBe(1840m);

        // Budget : les achats comptent au mois de l'achat, le débit n'y compte pas.
        var list = await admin.GetJsonAsync("/api/accounts");
        list.GetProperty("items").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == checking).Decimal("availableBalance").ShouldBe(1840m);
        list.Decimal("netWorth").ShouldBe(1840m);
    }

    [Fact]
    public async Task Late_purchases_adjust_an_automatic_debit_but_never_a_cleared_one()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var checking = await admin.CreateAccountAsync("Compte courant", 1000m, initialDate: new DateOnly(2025, 12, 31));
        var card = (await admin.CreateAsync("/api/accounts", Card("CB différée", checking))).GetProperty("id").GetGuid();
        await admin.CreateTransactionAsync(card, -100m, date: D(1, 12));
        await admin.CreateTransactionAsync(card, -30m, date: D(2, 3));
        await SyncAsync(factory);

        // Le débit de février est pointé : il ne bouge plus.
        var february = (await TransactionsAsync(admin, checking)).Single(t => t.Decimal("amount") == -30m);
        (await admin.PostAsync($"/api/transactions/{february.GetProperty("id").GetGuid()}/clear", new { isCleared = true })).EnsureSuccessStatusCode();

        // Achats saisis en retard : janvier (débit automatique, ajusté) et février (débit pointé : passe au relevé suivant).
        await admin.CreateTransactionAsync(card, -5m, date: D(1, 20));
        await admin.CreateTransactionAsync(card, -15m, date: D(2, 10));
        await SyncAsync(factory);

        var statements = await admin.GetJsonAsync($"/api/accounts/{card}/card-statements");
        var items = statements.GetProperty("items");
        items[1].Decimal("amount").ShouldBe(105m);
        items[1].GetProperty("isLocked").GetBoolean().ShouldBeFalse();
        items[0].Decimal("amount").ShouldBe(30m);
        items[0].GetProperty("isLocked").GetBoolean().ShouldBeTrue();
        statements.GetProperty("openCycle").Decimal("amount").ShouldBe(15m);
        (await TransactionsAsync(admin, checking)).Select(t => t.Decimal("amount")).Order().ShouldBe([-105m, -30m]);

        // Une seconde passe ne change rien.
        await SyncAsync(factory);
        (await TransactionsAsync(admin, card)).Count.ShouldBe(6);
    }

    [Fact]
    public async Task Card_needs_a_checking_account_which_cannot_be_deleted_or_retyped_while_linked()
    {
        await using var factory = new HomeBudgetFactory { Today = Today };
        var admin = await factory.CreateAdminClientAsync();
        var checking = await admin.CreateAccountAsync("Courant", 0m);
        var savings = await admin.CreateAccountAsync("Livret", 0m, "Savings");

        var missing = await admin.PostAsync("/api/accounts", new { name = "Carte", type = "DeferredCard", initialBalance = 0m, initialDate = "2026-01-01" });
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ApiClient.ReadJsonAsync(missing)).GetProperty("errors");
        errors.TryGetProperty("debitAccountId", out _).ShouldBeTrue();
        errors.TryGetProperty("cardCutoffDay", out _).ShouldBeTrue();
        errors.TryGetProperty("cardDebitDay", out _).ShouldBeTrue();
        (await admin.PostAsync("/api/accounts", Card("Carte", savings))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PostAsync("/api/accounts", Card("Carte", checking, cutoff: 32))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        await admin.CreateAsync("/api/accounts", Card("Carte", checking, initialDate: "2026-03-01"));
        var account = await admin.GetJsonAsync($"/api/accounts/{checking}");
        (await admin.DeleteAsync($"/api/accounts/{checking}", account.Version())).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var retype = await admin.PutAsync($"/api/accounts/{checking}", new { name = "Courant", type = "Savings", initialBalance = 0m, initialDate = account.GetProperty("initialDate").GetString() }, account.Version());
        retype.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Un compte d'un autre type n'a pas de champs de carte, même envoyés.
        var other = await admin.CreateAsync("/api/accounts", new { name = "Espèces", type = "Cash", initialBalance = 0m, initialDate = "2026-01-01", debitAccountId = checking, cardCutoffDay = 10 });
        other.GetProperty("debitAccountId").ValueKind.ShouldBe(JsonValueKind.Null);
        other.GetProperty("cardCutoffDay").ValueKind.ShouldBe(JsonValueKind.Null);
        (await admin.GetAsync($"/api/accounts/{checking}/card-statements")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
