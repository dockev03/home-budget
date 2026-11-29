using System.Net;
using System.Text;
using System.Text.Json;

using HomeBudget.Tests.Infrastructure;

namespace HomeBudget.Tests.Api;

/// <summary>B14, B15 : mode de paiement des opérations et suivi des chèques non encaissés.</summary>
public sealed class PaymentMethodTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);

    private static readonly DateOnly Opening = new(2025, 1, 1);

    private static HomeBudgetFactory Factory() => new() { Today = Today };

    private static object Transaction(
        Guid accountId, decimal amount, DateOnly date, string? paymentMethod, string? checkNumber = null, string? payeeName = null,
        bool isCleared = false) => new
        {
            accountId,
            date = TestScenario.Iso(date),
            payeeName,
            isCleared,
            paymentMethod,
            checkNumber,
            lines = new[] { new { categoryId = (Guid?)null, amount, memo = (string?)null } },
        };

    private static List<JsonElement> Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    private static Guid Id(JsonElement json) => json.GetProperty("id").GetGuid();

    [Fact]
    public async Task Payment_method_and_check_number_are_saved_validated_searched_and_traced()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);

        var check = await admin.CreateAsync("/api/transactions", Transaction(account, -45m, Today.AddDays(-3), "Check", " 0001234 ", "Jardinier"));
        check.GetProperty("paymentMethod").GetString().ShouldBe("Check");
        check.GetProperty("checkNumber").GetString().ShouldBe("0001234");
        var card = await admin.CreateAsync("/api/transactions", Transaction(account, -12m, Today, "Card"));
        // Les entrées aussi : un virement reçu.
        await admin.CreateAsync("/api/transactions", Transaction(account, 1500m, Today, "Transfer"));
        (await admin.CreateTransactionAsync(account, -5m)).GetProperty("paymentMethod").ValueKind.ShouldBe(JsonValueKind.Null);

        // Numéro hors chèque, non numérique ; mode inconnu.
        (await admin.PostAsync("/api/transactions", Transaction(account, -1m, Today, "Card", "12"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PostAsync("/api/transactions", Transaction(account, -1m, Today, "Check", "12A"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PostAsync("/api/transactions", Transaction(account, -1m, Today, "Bitcoin"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        Items(await admin.GetJsonAsync("/api/transactions?paymentMethod=Check")).ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(Id(check));
        Items(await admin.GetJsonAsync("/api/transactions?search=0001234")).ShouldHaveSingleItem();
        Items(await admin.GetJsonAsync("/api/transactions?paymentMethod=Card")).ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(Id(card));

        // Passer d'un chèque à un autre mode retire le numéro ; le changement est tracé (B13).
        var updated = await admin.PutAsync($"/api/transactions/{Id(check)}", Transaction(account, -45m, Today.AddDays(-3), "Cash", payeeName: "Jardinier"), check.Version());
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadJsonAsync(updated)).GetProperty("checkNumber").ValueKind.ShouldBe(JsonValueKind.Null);
        var history = await admin.GetJsonAsync($"/api/transactions/{Id(check)}/history");
        var fields = history.EnumerateArray().SelectMany(h => h.GetProperty("changes").EnumerateArray()).Select(c => c.GetProperty("field").GetString()).ToList();
        fields.ShouldContain("paymentMethod");
        fields.ShouldContain("checkNumber");

        // Export : mode en clair et numéro en fin de ligne.
        var csv = Encoding.UTF8.GetString(await (await admin.GetAsync($"/api/exports/transactions?format=csv&paymentMethod=Card"))
            .Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].ShouldEndWith(";Tags;Mode de paiement;N° de chèque");
        lines.Length.ShouldBe(2);
        lines[1].ShouldEndWith(";Carte bancaire;");
    }

    [Fact]
    public async Task Bulk_edit_sets_the_payment_method_and_skips_transfers()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var livret = await admin.CreateAccountAsync("Livret", type: "Savings", initialDate: Opening);
        var check = await admin.CreateAsync("/api/transactions", Transaction(account, -45m, Today, "Check", "77"));
        var plain = await admin.CreateTransactionAsync(account, -10m, date: Today);
        var transfer = await admin.CreateAsync("/api/transfers", new
        {
            fromAccountId = account,
            toAccountId = livret,
            date = TestScenario.Iso(Today),
            amount = 50m,
        });

        var result = await admin.CreateAsync("/api/transactions/bulk", new
        {
            ids = new[] { Id(check), Id(plain), transfer.GetProperty("fromTransactionId").GetGuid() },
            paymentMethod = new { paymentMethod = "Card" },
        });

        result.GetProperty("updated").GetInt32().ShouldBe(2);
        result.GetProperty("skipped").GetInt32().ShouldBe(1);
        var byCard = Items(await admin.GetJsonAsync("/api/transactions?paymentMethod=Card"));
        byCard.Count.ShouldBe(2);
        byCard.ShouldAllBe(t => t.GetProperty("checkNumber").ValueKind == JsonValueKind.Null);

        // null retire le mode.
        (await admin.CreateAsync("/api/transactions/bulk", new { ids = new[] { Id(plain) }, paymentMethod = new { paymentMethod = (string?)null } }))
            .GetProperty("updated").GetInt32().ShouldBe(1);
        Items(await admin.GetJsonAsync("/api/transactions?paymentMethod=Card")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Pending_checks_lists_uncleared_checks_with_totals_expiry_and_missing_numbers()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var other = await admin.CreateAccountAsync("Joint", initialDate: Opening);

        var old = await admin.CreateAsync("/api/transactions", Transaction(account, -30m, new DateOnly(2025, 11, 1), "Check", "0001230", "Club"));
        var recent = await admin.CreateAsync("/api/transactions", Transaction(account, -45m, Today.AddDays(-10), "Check", "0001233", "Jardinier"));
        await admin.CreateAsync("/api/transactions", Transaction(account, -20m, Today.AddDays(-40), "Check", "0001234", isCleared: true));
        await admin.CreateAsync("/api/transactions", Transaction(account, 80m, Today.AddDays(-2), "Check", "9988776", "Mamie"));
        await admin.CreateAsync("/api/transactions", Transaction(other, -15m, Today, "Check", "500"));
        await admin.CreateAsync("/api/transactions", Transaction(account, -12m, Today, "Card"));

        var pending = await admin.GetJsonAsync($"/api/checks/pending?accountId={account}");

        var items = pending.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("checkNumber").GetString()).ShouldBe(["0001230", "0001233", "9988776"]);
        items[0].GetProperty("payeeName").GetString().ShouldBe("Club");
        items[0].GetProperty("expiresOn").GetString().ShouldBe("2026-11-09");
        items[0].GetProperty("isExpired").GetBoolean().ShouldBeTrue();
        items[1].GetProperty("ageDays").GetInt32().ShouldBe(10);
        items[1].GetProperty("isExpired").GetBoolean().ShouldBeFalse();
        var total = pending.GetProperty("accounts").EnumerateArray().ShouldHaveSingleItem();
        total.GetProperty("count").GetInt32().ShouldBe(3);
        total.Decimal("issued").ShouldBe(-75m);
        total.Decimal("received").ShouldBe(80m);
        // Chèques émis 0001230, 0001233, 0001234 (encaissé compris) : 0001231 et 0001232 manquent.
        var gap = pending.GetProperty("gaps").EnumerateArray().ShouldHaveSingleItem();
        gap.GetProperty("missing").EnumerateArray().Select(m => m.GetString()).ShouldBe(["0001231", "0001232"]);

        (await admin.GetJsonAsync("/api/checks/pending")).GetProperty("items").GetArrayLength().ShouldBe(4);

        // Pointer le chèque vaut encaissement.
        (await admin.PostAsync($"/api/transactions/{Id(recent)}/clear", new { isCleared = true })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetJsonAsync($"/api/checks/pending?accountId={account}")).GetProperty("items").GetArrayLength().ShouldBe(2);
        Id(old).ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task Recurrence_payment_method_is_copied_to_generated_transactions_but_refused_on_transfers()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        var livret = await admin.CreateAccountAsync("Livret", type: "Savings", initialDate: Opening);
        object Recurrence(Guid? toAccountId, string? paymentMethod) => new
        {
            label = "Loyer",
            accountId = account,
            toAccountId,
            amount = toAccountId is null ? -800m : 100m,
            mode = "Automatic",
            startDate = TestScenario.Iso(Today),
            unit = "Month",
            interval = 1,
            end = "Never",
            isInstallment = false,
            paymentMethod,
        };

        var recurrence = await admin.CreateAsync("/api/recurrences", Recurrence(null, "DirectDebit"));
        recurrence.GetProperty("paymentMethod").GetString().ShouldBe("DirectDebit");
        (await admin.PostAsync("/api/recurrences", Recurrence(livret, "Transfer"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        Items(await admin.GetJsonAsync($"/api/transactions?accountId={account}")).ShouldHaveSingleItem()
            .GetProperty("paymentMethod").GetString().ShouldBe("DirectDebit");
    }

    [Fact]
    public async Task Importing_the_statement_clears_the_check_entered_by_hand_instead_of_duplicating_it()
    {
        await using var factory = Factory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant", initialDate: Opening);
        // Chèque n° 1234567 saisi le 20/10, encaissé le 12/11 d'après le relevé (numéro sans les zéros de tête en plus).
        var check = await admin.CreateAsync("/api/transactions", Transaction(account, -10.50m, new DateOnly(2026, 10, 20), "Check", "01234567", "Plombier"));
        var content = Convert.ToBase64String(Encoding.ASCII.GetBytes(Domain.StatementReaderTests.BanquePostaleOfx));
        var file = new { accountId = account, fileName = "releve.ofx", content, profileId = (Guid?)null };

        var preview = (await admin.CreateAsync("/api/imports/preview", file)).GetProperty("lines").EnumerateArray().ToList();
        preview.Select(l => l.GetProperty("paymentMethod").GetString()).ShouldBe(["Card", "DirectDebit", "Transfer", "Check"]);
        var cashed = preview[3];
        cashed.GetProperty("status").GetString().ShouldBe("CheckCashed");
        cashed.GetProperty("duplicateOfId").GetGuid().ShouldBe(Id(check));
        cashed.GetProperty("checkNumber").GetString().ShouldBe("1234567");

        var result = await admin.CreateAsync("/api/imports", new
        {
            accountId = account,
            fileName = "releve.ofx",
            content,
            lines = preview.Select(l => new { line = l.GetProperty("line").GetInt32(), acceptMatch = true }).ToArray(),
        });
        result.GetProperty("created").GetInt32().ShouldBe(4);
        result.GetProperty("matched").GetInt32().ShouldBe(1);

        var transactions = Items(await admin.GetJsonAsync($"/api/transactions?accountId={account}"));
        transactions.Count.ShouldBe(4);
        var cleared = transactions.Single(t => t.GetProperty("id").GetGuid() == Id(check));
        cleared.GetProperty("isCleared").GetBoolean().ShouldBeTrue();
        cleared.GetProperty("date").GetString().ShouldBe("2026-10-20");
        cleared.GetProperty("payeeName").GetString().ShouldBe("Plombier");
        transactions.Single(t => t.Decimal("amount") == -29.99m).GetProperty("paymentMethod").GetString().ShouldBe("Card");
        (await admin.GetJsonAsync("/api/checks/pending")).GetProperty("items").GetArrayLength().ShouldBe(0);

        // Réimporter le relevé : le chèque est désormais un doublon certain.
        (await admin.CreateAsync("/api/imports/preview", file)).GetProperty("lines")[3].GetProperty("status").GetString().ShouldBe("Duplicate");
    }
}
