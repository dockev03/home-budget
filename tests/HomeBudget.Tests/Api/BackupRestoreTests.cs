using System.Net;
using System.Text;
using System.Text.Json.Nodes;

using HomeBudget.Api.Features.Backups;
using HomeBudget.Api.Infrastructure.Backups;
using HomeBudget.Tests.Infrastructure;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBudget.Tests.Api;

public sealed class BackupRestoreTests
{
    private static async Task SeedAsync(ApiClient admin)
    {
        var checking = await admin.CreateAccountAsync("Courant", 1500m);
        var livret = await admin.CreateAccountAsync("Livret A", 200m, "Savings");
        var livretJson = await admin.GetJsonAsync($"/api/accounts/{livret}");
        (await admin.PutAsync($"/api/accounts/{livret}", new
        {
            name = "Livret A",
            type = "Savings",
            initialBalance = 200m,
            initialDate = livretJson.GetProperty("initialDate").GetString(),
            savingsMinimumBalance = 10m,
            savingsCeiling = 22950m,
        }, livretJson.Version())).EnsureSuccessStatusCode();
        var restaurants = await admin.CategoryIdAsync("Restaurants");
        var cinema = await admin.CreateCategoryAsync("Cinéma", "Variable", restaurants);
        var groceries = await admin.CategoryIdAsync("Courses");
        await admin.PutAsync($"/api/budgets/categories/{groceries}", new { mode = "Amount", value = 450m }, null);
        await admin.CreateAsync("/api/transactions", new
        {
            accountId = checking,
            date = TestScenario.Iso(TestScenario.Today.AddDays(-3)),
            payeeName = "Hyper U",
            label = "Courses et cinéma",
            notes = "Ventilée",
            lines = new object[]
            {
                new { categoryId = groceries, amount = -82.35m, memo = "Alimentation", tags = new[] { "Vacances", "Famille" } },
                new { categoryId = cinema, amount = -19.90m, memo = (string?)null, tags = new[] { "Vacances" } },
            },
        });
        await admin.CreateAsync("/api/transfers", new
        {
            fromAccountId = checking,
            toAccountId = livret,
            date = TestScenario.Iso(TestScenario.Today.AddDays(-2)),
            amount = 100m,
            label = "Épargne",
        });
        // Créée sans report pour que l'échéance du jour soit due quel que soit le jour d'exécution (un week-end
        // ou un férié, « Next » la repousserait au jour ouvré suivant), puis passée en « Next » : la modification
        // ne recalcule pas le passé, l'échéance déjà traitée est conservée.
        var box = new
        {
            label = "Box",
            accountId = checking,
            categoryId = await admin.CategoryIdAsync("Internet"),
            amount = -30m,
            mode = "ToValidate",
            startDate = TestScenario.Iso(TestScenario.Today),
            unit = "Month",
            interval = 1,
            end = "Never",
            isInstallment = false,
            isSubscription = true,
            businessDayShift = "None",
            paymentMethod = "DirectDebit",
            budgetMonthOffset = 1,
        };
        var recurrence = await admin.CreateAsync("/api/recurrences", box);
        (await admin.PutAsync($"/api/recurrences/{recurrence.GetProperty("id").GetGuid()}", box with { businessDayShift = "Next" }, recurrence.Version()))
            .EnsureSuccessStatusCode();
        // Récurrence ventilée (E11), à venir : aucune échéance ni opération.
        await admin.CreateAsync("/api/recurrences", new
        {
            label = "Mutuelle",
            accountId = checking,
            amount = -90m,
            mode = "ToValidate",
            startDate = TestScenario.Iso(TestScenario.Today.AddDays(10)),
            unit = "Month",
            interval = 1,
            end = "Never",
            isInstallment = false,
            lines = new[]
            {
                new { categoryId = groceries, amount = -60m, memo = (string?)"Adultes" },
                new { categoryId = cinema, amount = -30m, memo = (string?)null },
            },
        });
        var ofx = "<OFX><BANKTRANLIST><STMTTRN><DTPOSTED>" + TestScenario.Today.AddDays(-1).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)
            + "<TRNAMT>-12.34<FITID>F1<NAME>ACHAT CB BOULANGERIE</STMTTRN></BANKTRANLIST></OFX>";
        var content = Convert.ToBase64String(Encoding.ASCII.GetBytes(ofx));
        await admin.CreateAsync("/api/imports", new
        {
            accountId = checking,
            fileName = "releve.ofx",
            content,
            lines = new[] { new { line = 1, acceptMatch = true } },
        });
        // Correction de l'opération importée : une règle est apprise.
        var imported = (await admin.GetJsonAsync("/api/transactions?search=BOULANGERIE")).GetProperty("items")[0];
        await admin.PutAsync($"/api/transactions/{imported.GetProperty("id").GetGuid()}", new
        {
            accountId = checking,
            date = imported.GetProperty("date").GetString(),
            payeeName = "Boulangerie Paul",
            lines = new[] { new { categoryId = groceries, amount = -12.34m } },
            referenceMonth = TestScenario.Iso(TestScenario.Today.AddMonths(-1)),
            paymentMethod = "Check",
            checkNumber = "0001234",
        }, imported.Version());

        // Compte rapproché, remboursement lié à une dépense et à une avance.
        var joint = await admin.CreateAccountAsync("Joint", 100m);
        var expense = await admin.CreateTransactionAsync(joint, -40m, groceries, TestScenario.Today.AddDays(-5));
        var refund = await admin.CreateTransactionAsync(joint, 15m, groceries, TestScenario.Today.AddDays(-1));
        var advance = await admin.CreateAsync("/api/advances", new { label = "Note de frais", expectedAmount = 15m, date = TestScenario.Iso(TestScenario.Today.AddDays(-5)), isClosed = false });
        await admin.PutAsync($"/api/transactions/{refund.GetProperty("id").GetGuid()}/links", new { reimbursesId = expense.GetProperty("id").GetGuid(), advanceId = advance.GetProperty("id").GetGuid() }, null);
        await admin.CreateAsync($"/api/transactions/{expense.GetProperty("id").GetGuid()}/clear", new { isCleared = true });
        await admin.CreateAsync($"/api/transactions/{refund.GetProperty("id").GetGuid()}/clear", new { isCleared = true });
        await admin.CreateAsync($"/api/accounts/{joint}/reconciliations", new { date = TestScenario.Iso(TestScenario.Today), statementBalance = 75m });

        // Budget propre à une période et provision (étape 9).
        (await admin.PutAsync($"/api/budgets/2026-12/categories/{groceries}", new { mode = "Amount", value = 600m }, null)).EnsureSuccessStatusCode();
        await admin.CreateAsync("/api/provisions", new
        {
            label = "Taxe foncière",
            categoryId = await admin.CategoryIdAsync("Courses"),
            amount = 1200m,
            dueDate = TestScenario.Iso(TestScenario.Today.AddMonths(6)),
            isAnnual = true,
        });

        // Scénario « et si… » et stratégie de prévision (étape 10).
        var scenario = await admin.CreateAsync("/api/scenarios", new { name = "Nouvelle voiture", isActive = true });
        await admin.CreateAsync($"/api/scenarios/{scenario.GetProperty("id").GetGuid()}/events", new
        {
            label = "Crédit auto",
            accountId = checking,
            categoryId = (Guid?)null,
            amount = -250m,
            date = TestScenario.Iso(TestScenario.Today.AddMonths(1)),
            frequency = "Monthly",
            endDate = TestScenario.Iso(TestScenario.Today.AddYears(4)),
        });
        var settingsVersion = (await admin.GetJsonAsync("/api/settings")).Version();
        (await admin.PutAsync("/api/settings", new
        {
            periodMode = "Calendar",
            periodStartDay = 1,
            budgetWarningPercent = 80,
            budgetAlertPercent = 100,
            forecastStrategy = "Average",
            forecastAverageMonths = 3,
            emergencyFundAverageMonths = 4,
            envelopeMode = true,
        }, settingsVersion)).EnsureSuccessStatusCode();

        // Valorisation, objectifs d'épargne et épargne de précaution (étape 11).
        var pea = await admin.CreateAccountAsync("PEA", 5000m, "Investment");
        await admin.CreateAsync($"/api/accounts/{pea}/valuations", new { date = TestScenario.Iso(TestScenario.Today.AddDays(-1)), value = 5321.45m, note = "Relevé" });
        await admin.CreateAsync("/api/savings-goals", new { name = "Vacances", targetAmount = 2000m, targetDate = TestScenario.Iso(TestScenario.Today.AddMonths(8)), accountId = livret });
        var epargne = await admin.CreateCategoryAsync("Épargne enfant", "Savings");
        // Taux du livret, passé et programmé (A9).
        await admin.CreateAsync($"/api/accounts/{livret}/savings-rates", new { effectiveFrom = "2025-08-01", annualRate = 1.5m });
        await admin.CreateAsync($"/api/accounts/{livret}/savings-rates", new { effectiveFrom = "2027-02-01", annualRate = 1.6125m });
        await admin.CreateAsync("/api/savings-goals", new { name = "Études", targetAmount = 10000m, categoryId = epargne, startDate = "2026-01-01" });
        // Carte à débit différé et ses relevés (A10) : un achat il y a deux mois, déjà débité.
        var card = (await admin.CreateAsync("/api/accounts", new
        {
            name = "Visa différée",
            type = "DeferredCard",
            initialBalance = 0m,
            initialDate = TestScenario.Iso(TestScenario.Today.AddMonths(-3)),
            debitAccountId = checking,
            cardCutoffDay = 31,
            cardDebitDay = 5,
        })).GetProperty("id").GetGuid();
        await admin.CreateTransactionAsync(card, -42.5m, date: TestScenario.Today.AddMonths(-2));
        // Réenregistrer la carte traite ses cycles clôturés, comme le traitement de nuit.
        var cardVersion = (await admin.GetJsonAsync($"/api/accounts/{card}")).Version();
        (await admin.PutAsync($"/api/accounts/{card}", new
        {
            name = "Visa différée",
            type = "DeferredCard",
            initialBalance = 0m,
            initialDate = TestScenario.Iso(TestScenario.Today.AddMonths(-3)),
            debitAccountId = checking,
            cardCutoffDay = 31,
            cardDebitDay = 5,
        }, cardVersion)).EnsureSuccessStatusCode();

        // Crédit, répartition des dépenses communes et rapport enregistré (étape 12).
        var loanAccount = await admin.CreateAccountAsync("Prêt auto", -12000m, "Credit");
        var savedLoan = await ApiClient.ReadJsonAsync(await admin.PutAsync($"/api/accounts/{loanAccount}/loan", new
        {
            principal = 12000m,
            annualRate = 3.875m,
            durationMonths = 48,
            firstPaymentDate = "2026-01-05",
            monthlyInsurance = 6.5m,
            lender = "Organisme",
            effectiveRate = 4.1m,
            fees = 150m,
            paymentAccountId = checking,
        }, null));
        // Contrat et récurrence des mensualités (A13).
        (await admin.PostAsync($"/api/accounts/{loanAccount}/loan/recurrence", new { }, savedLoan.Version())).EnsureSuccessStatusCode();
        var me = (await admin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetGuid();
        var courant = await admin.GetJsonAsync($"/api/accounts/{checking}");
        (await admin.PutAsync($"/api/accounts/{checking}", new
        {
            name = "Courant",
            type = "Checking",
            initialBalance = 1500m,
            initialDate = courant.GetProperty("initialDate").GetString(),
            holderId = me,
        }, courant.Version())).EnsureSuccessStatusCode();
        var cinemaJson = (await admin.GetJsonAsync("/api/categories")).EnumerateArray().First(c => c.GetProperty("id").GetGuid() == cinema);
        (await admin.PutAsync($"/api/categories/{cinema}", new
        {
            name = "Cinéma",
            kind = "Variable",
            parentId = restaurants,
            excludeFromSplit = true,
        }, cinemaJson.Version())).EnsureSuccessStatusCode();
        var splitVersion = (await admin.GetJsonAsync("/api/split/settings")).Version();
        (await admin.PutAsync("/api/split/settings", new { mode = "FixedShares", shares = new[] { new { userId = me, percent = 100m } } }, splitVersion))
            .EnsureSuccessStatusCode();
        await admin.CreateAsync("/api/reports/saved", new
        {
            name = "Sorties",
            groupBy = "Payee",
            range = "Last3Periods",
            categoryIds = new[] { restaurants },
            kinds = new[] { "Variable" },
        });

        // Report du reste (étape 15).
        (await admin.PutAsync($"/api/budgets/categories/{await admin.CategoryIdAsync("Courses")}/carry-over", new { enabled = true }, null))
            .EnsureSuccessStatusCode();

        // Organisme de santé (étape 16).
        var payee = (await admin.GetJsonAsync("/api/payees?search=hyper")).EnumerateArray().First().GetProperty("id").GetGuid();
        (await admin.PutAsync($"/api/payees/{payee}/reimburser", new { reimburser = "PrimaryInsurance" }, null))
            .EnsureSuccessStatusCode();

        // Déclaration Pajemploi (P2 bis).
        await admin.CreateAsync("/api/family/childcare/declarations", FamilyTests.Declaration(2026, 11, payee));
    }

    private static async Task<string> ExportAsync(ApiClient client)
    {
        var response = await client.GetAsync("/api/backups/export");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.FileNameStar.ShouldStartWith("home-budget-sauvegarde-");
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> RestoreAsync(ApiClient client, string json) =>
        client.PostContentAsync("/api/backups/restore", new StringContent(json, Encoding.UTF8, "application/json"));

    /// <summary>Contenu comparable d'une sauvegarde : sans la date d'export.</summary>
    private static string Comparable(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node.Remove("exportedAt");
        return node.ToJsonString();
    }

    private static string[] Snapshots(HomeBudgetFactory factory)
    {
        var folder = Path.Combine(factory.DataPath, "backups");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, $"{BackupEndpoints.SnapshotLabel}-*.db") : [];
    }

    [Fact]
    public async Task Export_then_restore_brings_back_exactly_the_exported_data()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        // Pièce jointe (B7) : sa description fait partie de la sauvegarde, le fichier de l'archive à part.
        var withFile = (await admin.GetJsonAsync("/api/transactions")).GetProperty("items")[0].GetProperty("id").GetGuid();
        (await admin.PostContentAsync($"/api/transactions/{withFile}/attachments?fileName=fiche.pdf",
            new ByteArrayContent("%PDF-1.7 fiche"u8.ToArray()))).StatusCode.ShouldBe(HttpStatusCode.Created);
        var backup = await ExportAsync(admin);

        var document = JsonNode.Parse(backup)!;
        document["format"]!.GetValue<string>().ShouldBe("home-budget-backup");
        document["formatVersion"]!.GetValue<int>().ShouldBe(21);
        var limits = document["accounts"]!.AsArray().Single(a => a!["savingsCeiling"] is not null)!;
        limits["savingsCeiling"]!.GetValue<decimal>().ShouldBe(22950m);
        limits["savingsMinimumBalance"]!.GetValue<decimal>().ShouldBe(10m);
        document["cardStatements"]!.AsArray().Count(s => s!["amount"]!.GetValue<decimal>() == 42.5m).ShouldBe(1);
        document["accounts"]!.AsArray().Count(a => a!["debitAccountId"] is not null && a["cardDebitDay"]!.GetValue<int>() == 5).ShouldBe(1);
        document["savingsRates"]!.AsArray().Select(r => r!["annualRate"]!.GetValue<decimal>()).Order().ShouldBe([1.5m, 1.6125m]);
        document["settings"]!["envelopeSince"]!.GetValue<string>().ShouldNotBeNull();
        document["categories"]!.AsArray().Count(c => c!["carryOverSince"] is not null).ShouldBe(1);
        document["categories"]!.AsArray().Count(c => c!["familyRole"]!.GetValue<string>() != "None").ShouldBe(4);
        document["payees"]!.AsArray().Single(p => p!["name"]!.GetValue<string>() == "Hyper U")!["reimburser"]!.GetValue<string>().ShouldBe("PrimaryInsurance");
        document["occurrences"]!.AsArray().ShouldAllBe(o => o!["expectedAmount"] != null);
        document["attachments"]!.AsArray().ShouldHaveSingleItem()!["fileName"]!.GetValue<string>().ShouldBe("fiche.pdf");
        var loan = document["loans"]!.AsArray().ShouldHaveSingleItem()!;
        loan["annualRate"]!.GetValue<decimal>().ShouldBe(3.875m);
        loan["monthlyInsurance"]!.GetValue<decimal>().ShouldBe(6.5m);
        loan["lender"]!.GetValue<string>().ShouldBe("Organisme");
        loan["effectiveRate"]!.GetValue<decimal>().ShouldBe(4.1m);
        loan["fees"]!.GetValue<decimal>().ShouldBe(150m);
        loan["paymentAccountId"].ShouldNotBeNull();
        loan["recurrenceId"].ShouldNotBeNull();
        var memberShare = document["memberShares"]!.AsArray().ShouldHaveSingleItem()!;
        memberShare["percent"]!.GetValue<decimal>().ShouldBe(100m);
        memberShare["excludeFromSplit"]!.GetValue<bool>().ShouldBeFalse();
        document["settings"]!["splitMode"]!.GetValue<string>().ShouldBe("FixedShares");
        document["accounts"]!.AsArray().Count(a => a!["holderId"] is not null).ShouldBe(1);
        document["categories"]!.AsArray().Count(c => c!["excludeFromSplit"]!.GetValue<bool>()).ShouldBe(1);
        var report = document["savedReports"]!.AsArray().ShouldHaveSingleItem()!;
        report["kinds"]!.AsArray().ShouldHaveSingleItem()!.GetValue<string>().ShouldBe("Variable");
        var declaration = document["childcareDeclarations"]!.AsArray().ShouldHaveSingleItem()!;
        declaration["netSalary"]!.GetValue<decimal>().ShouldBe(638.25m);
        declaration["normalHours"]!.GetValue<decimal>().ShouldBe(142m);
        report["range"]!.GetValue<string>().ShouldBe("Last3Periods");
        document["valuations"]!.AsArray().ShouldHaveSingleItem()!["value"]!.GetValue<decimal>().ShouldBe(5321.45m);
        document["savingsGoals"]!.AsArray().Count.ShouldBe(2);
        document["settings"]!["emergencyFundAverageMonths"]!.GetValue<int>().ShouldBe(4);
        document["accounts"]!.AsArray().Count(a => a!["isEmergencyFund"]!.GetValue<bool>()).ShouldBe(1);
        document["scenarios"]!.AsArray().ShouldHaveSingleItem()!["name"]!.GetValue<string>().ShouldBe("Nouvelle voiture");
        document["scenarioEvents"]!.AsArray().ShouldHaveSingleItem()!["frequency"]!.GetValue<string>().ShouldBe("Monthly");
        document["settings"]!["forecastStrategy"]!.GetValue<string>().ShouldBe("Average");
        document["settings"]!["forecastAverageMonths"]!.GetValue<int>().ShouldBe(3);
        document["periodBudgets"]!.AsArray().ShouldHaveSingleItem()!["periodKey"]!.GetValue<string>().ShouldBe("2026-12");
        document["provisions"]!.AsArray().ShouldHaveSingleItem()!["isAnnual"]!.GetValue<bool>().ShouldBeTrue();
        document["recurrences"]![0]!["businessDayShift"]!.GetValue<string>().ShouldBe("Next");
        // Correction de l'opération importée, liens, pointages et rapprochement : autant de modifications tracées.
        document["transactionChanges"]!.AsArray().Count.ShouldBeGreaterThanOrEqualTo(4);
        document["transactions"]!.AsArray().Count.ShouldBe(9);
        document["reconciliations"]!.AsArray().Count.ShouldBe(1);
        document["advances"]!.AsArray().Count.ShouldBe(1);
        document["transactions"]!.AsArray().Count(t => t!["reconciliationId"] is not null).ShouldBe(2);
        document["transactions"]!.AsArray().Count(t => t!["referenceMonth"] is not null).ShouldBe(1);
        document["transactions"]!.AsArray().Count(t => t!["checkNumber"]?.GetValue<string>() == "0001234" && t["paymentMethod"]!.GetValue<string>() == "Check").ShouldBe(1);
        document["recurrences"]![0]!["paymentMethod"]!.GetValue<string>().ShouldBe("DirectDebit");
        document["recurrences"]![0]!["budgetMonthOffset"]!.GetValue<int>().ShouldBe(1);
        document["recurrences"]![0]!["isSubscription"]!.GetValue<bool>().ShouldBeTrue();
        var split = document["recurrences"]![1]!["lines"]!.AsArray();
        split.Select(l => l!["amount"]!.GetValue<decimal>()).ShouldBe([-60m, -30m]);
        split[0]!["memo"]!.GetValue<string>().ShouldBe("Adultes");
        document["tags"]!.AsArray().Count.ShouldBe(2);
        document["labelRules"]!.AsArray().ShouldHaveSingleItem()!["key"]!.GetValue<string>().ShouldBe("BOULANGERIE");
        document["importBatches"]!.AsArray().Count.ShouldBe(1);
        document["importProfiles"]!.AsArray().Count.ShouldBe(1);
        document["occurrences"]!.AsArray().Count.ShouldBeGreaterThan(0);
        // Ni comptes utilisateurs, ni mots de passe, ni secrets de double authentification.
        backup.ShouldNotContain("passwordHash", Case.Insensitive);
        backup.ShouldNotContain("securityStamp", Case.Insensitive);
        backup.ShouldNotContain(TestData.AdminUserName + "\"");

        // Changements faits après la sauvegarde : ils doivent disparaître.
        await admin.CreateAccountAsync("Compte ajouté ensuite", 42m);
        var version = (await admin.GetJsonAsync("/api/settings")).Version();
        await admin.PutAsync("/api/settings", new { periodMode = "FixedDay", periodStartDay = 25, budgetWarningPercent = 70, budgetAlertPercent = 100 }, version);

        var response = await RestoreAsync(admin, backup);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await ApiClient.ReadJsonAsync(response);
        result.GetProperty("accounts").GetInt32().ShouldBe(6);
        result.GetProperty("transactions").GetInt32().ShouldBe(9);
        result.GetProperty("attachments").GetInt32().ShouldBe(1);
        result.GetProperty("missingAttachmentFiles").GetInt32().ShouldBe(0);
        Comparable(await ExportAsync(admin)).ShouldBe(Comparable(backup));
        (await admin.GetJsonAsync("/api/settings")).GetProperty("periodMode").GetString().ShouldBe("Calendar");

        // Instantané pris juste avant, avec les données d'alors, et hors rotation des sauvegardes quotidiennes.
        var snapshot = Snapshots(factory).ShouldHaveSingleItem();
        Path.GetFileName(snapshot).ShouldBe(result.GetProperty("snapshot").GetString());
        await using (var connection = new SqliteConnection($"Data Source={snapshot};Mode=ReadOnly;Pooling=False"))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Accounts WHERE Name = 'Compte ajouté ensuite'";
            (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)).ShouldBe(1L);
        }
        factory.Services.GetRequiredService<BackupService>().List().ShouldBeEmpty();
    }

    [Fact]
    public async Task Version_1_backup_without_imports_is_still_restored_and_keeps_the_import_profiles()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 1;
        node.Remove("valuations");
        node.Remove("savingsGoals");
        node.Remove("scenarios");
        node.Remove("scenarioEvents");
        node.Remove("importProfiles");
        node.Remove("importBatches");
        node.Remove("tags");
        node.Remove("labelRules");
        node.Remove("reconciliations");
        node.Remove("advances");
        foreach (var t in node["transactions"]!.AsArray())
        {
            t!.AsObject().Remove("rawLabel");
            t.AsObject().Remove("importBatchId");
            t.AsObject().Remove("importHash");
            t.AsObject().Remove("reconciliationId");
            t.AsObject().Remove("reimbursesId");
            t.AsObject().Remove("advanceId");
            foreach (var line in t["lines"]!.AsArray())
            {
                line!.AsObject().Remove("tagIds");
            }
        }
        foreach (var r in node["recurrences"]!.AsArray())
        {
            r!.AsObject().Remove("tolerance");
            r.AsObject().Remove("toleranceUnit");
            r.AsObject().Remove("isSubscription");
            r.AsObject().Remove("budgetMonthOffset");
        }

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = JsonNode.Parse(await ExportAsync(admin))!;
        restored["importBatches"]!.AsArray().ShouldBeEmpty();
        restored["importProfiles"]!.AsArray().Count.ShouldBe(1);
        restored["tags"]!.AsArray().ShouldBeEmpty();
        restored["labelRules"]!.AsArray().ShouldBeEmpty();
        restored["reconciliations"]!.AsArray().ShouldBeEmpty();
        restored["advances"]!.AsArray().ShouldBeEmpty();
        restored["recurrences"]![0]!["toleranceUnit"]!.GetValue<string>().ShouldBe("Amount");
        // Avant la version 20, le mois budgétaire d'une récurrence est celui de l'échéance.
        restored["recurrences"]![0]!["budgetMonthOffset"]!.GetValue<int>().ShouldBe(0);
    }

    [Fact]
    public async Task Version_16_backup_link_of_the_transaction_is_carried_onto_its_lines()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 16;
        var linked = node["transactions"]!.AsArray().Single(t => t!["reimbursesId"] is not null)!;
        var expenseId = linked["reimbursesId"]!.GetValue<Guid>();
        foreach (var line in linked["lines"]!.AsArray())
        {
            line!.AsObject().Remove("reimbursesId");
        }

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = await admin.GetJsonAsync($"/api/transactions/{linked["id"]!.GetValue<Guid>()}");
        restored.GetProperty("lines").EnumerateArray().ShouldAllBe(l => l.GetProperty("reimbursesId").GetGuid() == expenseId);
        (await admin.GetJsonAsync($"/api/transactions/{expenseId}")).Decimal("reimbursedAmount").ShouldBe(15m);
    }

    [Fact]
    public async Task Version_5_backup_without_scenarios_is_restored_with_the_budget_strategy()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 5;
        node.Remove("valuations");
        node.Remove("savingsGoals");
        node.Remove("scenarios");
        node.Remove("scenarioEvents");
        node["settings"]!.AsObject().Remove("forecastStrategy");
        node["settings"]!.AsObject().Remove("forecastAverageMonths");

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = JsonNode.Parse(await ExportAsync(admin))!;
        restored["scenarios"]!.AsArray().ShouldBeEmpty();
        restored["scenarioEvents"]!.AsArray().ShouldBeEmpty();
        var settings = await admin.GetJsonAsync("/api/settings");
        settings.GetProperty("forecastStrategy").GetString().ShouldBe("Budget");
        settings.GetProperty("forecastAverageMonths").GetInt32().ShouldBe(6);

        // Une sauvegarde v6 doit contenir les scénarios.
        node["formatVersion"] = 6;
        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadJsonAsync(response)).GetProperty("errors").GetProperty("file")[0].GetString()!.ShouldContain("scénarios");
    }

    [Fact]
    public async Task Version_6_backup_without_savings_is_restored_with_emergency_fund_following_the_account_type()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 6;
        node.Remove("valuations");
        node.Remove("savingsGoals");
        node["settings"]!.AsObject().Remove("emergencyFundAverageMonths");
        foreach (var a in node["accounts"]!.AsArray())
        {
            a!.AsObject().Remove("isEmergencyFund");
        }

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = JsonNode.Parse(await ExportAsync(admin))!;
        restored["valuations"]!.AsArray().ShouldBeEmpty();
        restored["savingsGoals"]!.AsArray().ShouldBeEmpty();
        restored["accounts"]!.AsArray().Where(a => a!["isEmergencyFund"]!.GetValue<bool>())
            .ShouldHaveSingleItem()!["type"]!.GetValue<string>().ShouldBe("Savings");
        (await admin.GetJsonAsync("/api/settings")).GetProperty("emergencyFundAverageMonths").GetInt32().ShouldBe(6);

        // Une sauvegarde v7 doit contenir les valorisations et les objectifs.
        node["formatVersion"] = 7;
        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadJsonAsync(response)).GetProperty("errors").GetProperty("file")[0].GetString()!.ShouldContain("objectifs");
    }

    [Fact]
    public async Task Version_7_backup_without_loans_nor_split_is_restored_with_equal_shares()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 7;
        node.Remove("loans");
        node.Remove("memberShares");
        node.Remove("savedReports");
        node["settings"]!.AsObject().Remove("splitMode");
        foreach (var a in node["accounts"]!.AsArray())
        {
            a!.AsObject().Remove("holderId");
        }
        foreach (var c in node["categories"]!.AsArray())
        {
            c!.AsObject().Remove("excludeFromSplit");
        }

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = JsonNode.Parse(await ExportAsync(admin))!;
        restored["loans"]!.AsArray().ShouldBeEmpty();
        restored["memberShares"]!.AsArray().ShouldBeEmpty();
        restored["savedReports"]!.AsArray().ShouldBeEmpty();
        restored["accounts"]!.AsArray().ShouldAllBe(a => a!["holderId"] == null);
        restored["categories"]!.AsArray().ShouldAllBe(c => !c!["excludeFromSplit"]!.GetValue<bool>());
        (await admin.GetJsonAsync("/api/split/settings")).GetProperty("mode").GetString().ShouldBe("Equal");

        // Une sauvegarde v8 doit contenir les crédits, les parts et les rapports.
        node["formatVersion"] = 8;
        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadJsonAsync(response)).GetProperty("errors").GetProperty("file")[0].GetString()!.ShouldContain("crédits");
    }

    [Fact]
    public async Task Version_10_backup_gets_default_family_roles_and_expected_amounts()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node["formatVersion"] = 10;
        foreach (var c in node["categories"]!.AsArray())
        {
            c!.AsObject().Remove("familyRole");
        }
        foreach (var p in node["payees"]!.AsArray())
        {
            p!.AsObject().Remove("reimburser");
        }
        foreach (var o in node["occurrences"]!.AsArray())
        {
            o!.AsObject().Remove("expectedAmount");
        }

        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);

        var restored = JsonNode.Parse(await ExportAsync(admin))!;
        restored["categories"]!.AsArray().Where(c => c!["familyRole"]!.GetValue<string>() != "None")
            .Select(c => c!["name"]!.GetValue<string>()).Order().ShouldBe(["Allocation CAF", "CMG", "Nounou Maël", "Santé"]);
        restored["payees"]!.AsArray().ShouldAllBe(p => p!["reimburser"]!.GetValue<string>() == "None");
        var amounts = restored["recurrences"]!.AsArray().ToDictionary(r => r!["id"]!.GetValue<Guid>(), r => r!["amount"]!.GetValue<decimal>());
        var occurrences = restored["occurrences"]!.AsArray();
        occurrences.ShouldNotBeEmpty();
        occurrences.ShouldAllBe(o => o!["expectedAmount"]!.GetValue<decimal>() == amounts[o!["recurrenceId"]!.GetValue<Guid>()]);
    }

    [Fact]
    public async Task Version_11_backup_restores_without_childcare_declarations_and_version_12_requires_them()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        node.Remove("childcareDeclarations");

        // Version 12 : la liste est attendue.
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Version 11 : elle n'existait pas ; les déclarations de l'instance sont remplacées par aucune.
        node["formatVersion"] = 11;
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await ExportAsync(admin))!["childcareDeclarations"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Version_12_backup_restores_without_savings_rates_and_version_13_checks_them()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        var rates = node["savingsRates"]!.AsArray();
        var copy = rates[0]!.DeepClone().AsObject();
        copy["id"] = Guid.NewGuid().ToString();
        copy["annualRate"] = 1.23456m;
        rates.Add(copy);

        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("deux taux du même compte commencent le même jour");
        body.ShouldContain("taux invalide");

        // Version 13 : la liste est attendue ; version 12 : elle n'existait pas, les taux de l'instance sont remplacés par aucun.
        node.Remove("savingsRates");
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        node["formatVersion"] = 12;
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await ExportAsync(admin))!["savingsRates"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Version_13_backup_restores_without_card_statements_and_version_14_checks_them()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        var statements = node["cardStatements"]!.AsArray();
        var copy = statements[0]!.DeepClone().AsObject();
        copy["id"] = Guid.NewGuid().ToString();
        statements.Add(copy);
        var card = node["accounts"]!.AsArray().First(a => a!["type"]!.GetValue<string>() == "DeferredCard")!;
        card["cardCutoffDay"] = 40;

        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("deux relevés de la même carte ont le même arrêté");
        body.ShouldContain("jours d'arrêté et de débit invalides");

        // Version 14 : la liste est attendue ; version 13 : elle n'existait pas, les relevés de l'instance sont remplacés par aucun.
        statements.RemoveAt(statements.Count - 1);
        card["cardCutoffDay"] = 31;
        node.Remove("cardStatements");
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        node["formatVersion"] = 13;
        (await RestoreAsync(admin, node.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await ExportAsync(admin))!["cardStatements"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Backup_with_a_duplicate_or_invalid_childcare_declaration_is_rejected()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var node = JsonNode.Parse(await ExportAsync(admin))!.AsObject();
        var declarations = node["childcareDeclarations"]!.AsArray();
        var copy = declarations[0]!.DeepClone().AsObject();
        copy["id"] = Guid.NewGuid().ToString();
        copy["mealAllowance"] = -1m;
        declarations.Add(copy);

        var response = await RestoreAsync(admin, node.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldContain("deux déclarations du même salarié pour le même mois");
        body.ShouldContain("heure ou montant invalide");
    }

    [Fact]
    public async Task Restore_on_another_instance_keeps_its_users_and_clears_unknown_user_references()
    {
        string backup;
        await using (var source = new HomeBudgetFactory())
        {
            var admin = await source.CreateAdminClientAsync();
            await SeedAsync(admin);
            var node = JsonNode.Parse(await ExportAsync(admin))!;
            node["accounts"]![0]!["ownerId"] = Guid.NewGuid().ToString();
            backup = node.ToJsonString();
        }

        await using var target = new HomeBudgetFactory();
        var targetAdmin = await target.CreateAdminClientAsync();
        var me = await targetAdmin.GetJsonAsync("/api/auth/me");

        (await RestoreAsync(targetAdmin, backup)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await targetAdmin.GetJsonAsync("/api/auth/me")).GetProperty("id").GetGuid().ShouldBe(me.GetProperty("id").GetGuid());
        var restored = JsonNode.Parse(await ExportAsync(targetAdmin))!;
        restored["accounts"]!.AsArray().ShouldAllBe(a => a!["ownerId"] == null);
        // Titulaire et part de l'administrateur de la source : inconnus ici, vidés ou ignorés.
        restored["accounts"]!.AsArray().ShouldAllBe(a => a!["holderId"] == null);
        restored["memberShares"]!.AsArray().ShouldBeEmpty();
        restored["transactions"]!.AsArray().ShouldAllBe(t => t!["audit"]!["createdBy"] == null && t["audit"]!["updatedBy"] == null);
        (await targetAdmin.GetJsonAsync("/api/accounts")).GetProperty("items").GetArrayLength().ShouldBe(6);
    }

    [Fact]
    public async Task Invalid_file_is_rejected_without_touching_the_data()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        await SeedAsync(admin);
        var backup = await ExportAsync(admin);
        await admin.CreateAccountAsync("Compte ajouté ensuite", 0m);

        // Référence vers un compte absent du fichier.
        var broken = JsonNode.Parse(backup)!;
        broken["transactions"]![0]!["accountId"] = Guid.NewGuid().ToString();
        var response = await RestoreAsync(admin, broken.ToJsonString());
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ApiClient.ReadJsonAsync(response);
        problem.GetProperty("errors").GetProperty("file")[0].GetString()!.ShouldContain("compte introuvable");

        // JSON illisible, autre format, version inconnue, fichier incomplet.
        (await RestoreAsync(admin, "{ \"format\": ")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await RestoreAsync(admin, "{\"format\":\"autre\"}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var future = JsonNode.Parse(backup)!;
        future["formatVersion"] = 99;
        (await RestoreAsync(admin, future.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var partial = JsonNode.Parse(backup)!.AsObject();
        partial.Remove("transactions");
        (await RestoreAsync(admin, partial.ToJsonString())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Rien n'a changé, et aucun instantané n'a été pris.
        (await admin.GetJsonAsync("/api/accounts")).GetProperty("items").GetArrayLength().ShouldBe(7);
        Snapshots(factory).ShouldBeEmpty();
    }

    [Fact]
    public async Task Too_large_file_is_rejected()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var content = new ByteArrayContent(new byte[BackupEndpoints.MaxRestoreBytes + 1]);
        content.Headers.ContentType = new("application/json");

        (await admin.PostContentAsync("/api/backups/restore", content)).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task Backup_and_restore_are_reserved_to_administrators()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var backup = await ExportAsync(admin);
        var member = await factory.CreateUserClientAsync("membre", "Member");

        (await member.GetAsync("/api/backups/export")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await RestoreAsync(member, backup)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await factory.CreateApiClient().GetAsync("/api/backups/export")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
