using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBudget.Tests.Infrastructure;

namespace HomeBudget.Tests.Api;

/// <summary>Coordonnées bancaires, logo et documents des comptes (A11).</summary>
public sealed class BankDetailsApiTests
{
    private const string Iban = "FR7630006000011234567890189";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];
    private static readonly byte[] Pdf = "%PDF-1.7\nRIB"u8.ToArray();

    private static object Bank(string? iban = Iban, string? bic = "BNPAFRPP") => new
    {
        bankName = "Banque Exemple",
        holderName = "M. et Mme Martin",
        iban,
        bic,
        address = "  1 rue de la Paix \n\n 75002 Paris ",
    };

    private static Task<HttpResponseMessage> UploadDocumentAsync(ApiClient client, Guid account, byte[] content, string fileName)
    {
        var body = new ByteArrayContent(content);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return client.PostContentAsync($"/api/accounts/{account}/documents?fileName={Uri.EscapeDataString(fileName)}", body);
    }

    private static Task<HttpResponseMessage> PutLogoAsync(ApiClient client, Guid account, byte[] content) =>
        client.SendContentAsync(HttpMethod.Put, $"/api/accounts/{account}/logo", new ByteArrayContent(content));

    [Fact]
    public async Task Bank_details_are_validated_saved_and_masked_in_the_account_list()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");
        var version = (await admin.GetJsonAsync($"/api/accounts/{account}")).Version();

        (await admin.PutAsync($"/api/accounts/{account}/bank", Bank(), null)).StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
        var refused = await admin.PutAsync($"/api/accounts/{account}/bank", Bank("FR7630006000011234567890188", "DEUTDEFF"), version);
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ApiClient.ReadJsonAsync(refused)).GetProperty("errors");
        errors.GetProperty("iban")[0].GetString()!.ShouldContain("Clé");
        // Un IBAN valide d'un autre pays que le BIC est refusé.
        var mismatch = await admin.PutAsync($"/api/accounts/{account}/bank", Bank(bic: "DEUTDEFF"), version);
        (await ApiClient.ReadJsonAsync(mismatch)).GetProperty("errors").GetProperty("bic")[0].GetString()!.ShouldContain("pays");

        var saved = await admin.PutAsync($"/api/accounts/{account}/bank", Bank("fr76 3000 6000 0112 3456 7890 189", "bnpafrppxxx"), version);
        saved.StatusCode.ShouldBe(HttpStatusCode.OK);
        var details = await ApiClient.ReadJsonAsync(saved);
        details.GetProperty("iban").GetString().ShouldBe(Iban);
        details.GetProperty("formattedIban").GetString().ShouldBe("FR76 3000 6000 0112 3456 7890 189");
        details.GetProperty("bic").GetString().ShouldBe("BNPAFRPPXXX");
        details.GetProperty("address").GetString().ShouldBe("1 rue de la Paix\n75002 Paris");
        details.GetProperty("rib").GetProperty("bankCode").GetString().ShouldBe("30006");
        details.GetProperty("rib").GetProperty("key").GetString().ShouldBe("89");
        details.GetProperty("version").GetInt32().ShouldBe(version + 1);

        // La liste des comptes ne montre que la banque et les 4 derniers caractères.
        var listed = (await admin.GetJsonAsync("/api/accounts")).GetProperty("items")[0];
        listed.GetProperty("bankName").GetString().ShouldBe("Banque Exemple");
        listed.GetProperty("ibanLast4").GetString().ShouldBe("0189");
        listed.GetRawText().ShouldNotContain("30006000011234567890");

        // Tout effacer.
        var cleared = await admin.PutAsync($"/api/accounts/{account}/bank", new { }, version + 1);
        cleared.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadJsonAsync(cleared)).GetProperty("iban").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Logo_is_replaced_served_and_removed()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");

        (await admin.GetAsync($"/api/accounts/{account}/logo")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PutLogoAsync(admin, account, Pdf)).StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        (await PutLogoAsync(admin, account, new byte[(128 * 1024) + 1])).StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await PutLogoAsync(admin, account, Png)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var logo = await admin.GetAsync($"/api/accounts/{account}/logo");
        logo.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        (await logo.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBe(Png);
        var listed = await admin.GetJsonAsync($"/api/accounts/{account}");
        listed.GetProperty("logoUpdatedAt").ValueKind.ShouldBe(JsonValueKind.String);
        // Le logo ne change pas la version du compte : un formulaire ouvert reste enregistrable.
        listed.Version().ShouldBe(1);

        (await admin.DeleteAsync($"/api/accounts/{account}/logo", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetJsonAsync($"/api/accounts/{account}")).GetProperty("logoUpdatedAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Documents_are_attached_to_the_account_and_removed_with_it()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");

        var upload = await UploadDocumentAsync(admin, account, Pdf, "RIB.pdf");
        upload.StatusCode.ShouldBe(HttpStatusCode.Created);
        var document = await ApiClient.ReadJsonAsync(upload);
        document.GetProperty("accountId").GetGuid().ShouldBe(account);
        document.GetProperty("transactionId").ValueKind.ShouldBe(JsonValueKind.Null);
        var id = document.GetProperty("id").GetGuid();
        (await UploadDocumentAsync(admin, account, Png, "contrat.png")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await admin.GetJsonAsync($"/api/accounts/{account}/documents")).GetArrayLength().ShouldBe(2);

        var content = await admin.GetAsync($"/api/attachments/{id}/content");
        (await content.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBe(Pdf);
        (await UploadDocumentAsync(admin, Guid.NewGuid(), Pdf, "x.pdf")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Un compte sans opération se supprime avec ses documents et son logo.
        await PutLogoAsync(admin, account, Png);
        var version = (await admin.GetJsonAsync($"/api/accounts/{account}")).Version();
        (await admin.DeleteAsync($"/api/accounts/{account}", version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetAsync($"/api/attachments/{id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Private_account_bank_data_stays_with_its_owner_and_read_only_cannot_write()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var alice = await factory.CreateUserClientAsync("alice", "Member");
        var reader = await factory.CreateUserClientAsync("lecteur", "ReadOnly");
        var mine = (await alice.CreateAsync("/api/accounts", new
        {
            name = "Perso",
            type = "Checking",
            initialBalance = 0m,
            initialDate = TestScenario.Iso(TestScenario.Today.AddYears(-1)),
            isPrivate = true,
        })).GetProperty("id").GetGuid();
        (await alice.PutAsync($"/api/accounts/{mine}/bank", Bank(), 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PutLogoAsync(alice, mine, Png)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var document = (await ApiClient.ReadJsonAsync(await UploadDocumentAsync(alice, mine, Pdf, "RIB.pdf"))).GetProperty("id").GetGuid();

        // R8 : l'administrateur ne voit rien du compte privé.
        (await admin.GetAsync($"/api/accounts/{mine}/bank")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.GetAsync($"/api/accounts/{mine}/logo")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.GetAsync($"/api/accounts/{mine}/documents")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.GetAsync($"/api/attachments/{document}/content")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/accounts/{mine}/logo", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Lecture seule : consultation d'un compte partagé, mais aucune modification.
        var shared = await admin.CreateAccountAsync("Commun");
        (await admin.PutAsync($"/api/accounts/{shared}/bank", Bank(), 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await reader.GetAsync($"/api/accounts/{shared}/bank")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await reader.PutAsync($"/api/accounts/{shared}/bank", Bank(), 2)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await PutLogoAsync(reader, shared, Png)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await UploadDocumentAsync(reader, shared, Pdf, "RIB.pdf")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Api_tokens_never_get_the_iban_or_account_documents()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");
        (await admin.PutAsync($"/api/accounts/{account}/bank", Bank(), 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var document = (await ApiClient.ReadJsonAsync(await UploadDocumentAsync(admin, account, Pdf, "RIB.pdf"))).GetProperty("id").GetGuid();
        var token = (await admin.CreateAsync("/api/tokens", new { name = "Script", scope = "Write", expiresInDays = 30 })).GetProperty("token").GetString();

        using var api = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var ct = TestContext.Current.CancellationToken;
        foreach (var url in new[] { $"/api/accounts/{account}/bank", $"/api/accounts/{account}/documents", $"/API/Accounts/{account}/Bank/" })
        {
            (await api.GetAsync(new Uri(url, UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, url);
        }
        (await api.PutAsJsonAsync($"/api/accounts/{account}/bank", Bank(), ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await api.GetAsync(new Uri($"/api/attachments/{document}/content", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.DeleteAsync(new Uri($"/api/attachments/{document}", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // La liste des comptes reste accessible, IBAN masqué.
        var accounts = await (await api.GetAsync(new Uri("/api/accounts", UriKind.Relative), ct)).Content.ReadAsStringAsync(ct);
        accounts.ShouldContain("\"ibanLast4\":\"0189\"");
        accounts.ShouldNotContain(Iban);
    }

    [Fact]
    public async Task Backup_carries_bank_details_logos_and_account_documents()
    {
        await using var factory = new HomeBudgetFactory();
        var admin = await factory.CreateAdminClientAsync();
        var account = await admin.CreateAccountAsync("Courant");
        (await admin.PutAsync($"/api/accounts/{account}/bank", Bank(), 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PutLogoAsync(admin, account, Png)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await UploadDocumentAsync(admin, account, Pdf, "RIB.pdf")).StatusCode.ShouldBe(HttpStatusCode.Created);
        var backup = await (await admin.GetAsync("/api/backups/export")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        await using var other = new HomeBudgetFactory();
        var otherAdmin = await other.CreateAdminClientAsync();
        var restore = await otherAdmin.PostContentAsync("/api/backups/restore", new StringContent(backup, System.Text.Encoding.UTF8, "application/json"));
        restore.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await otherAdmin.GetJsonAsync($"/api/accounts/{account}/bank")).GetProperty("iban").GetString().ShouldBe(Iban);
        (await (await otherAdmin.GetAsync($"/api/accounts/{account}/logo")).Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken))
            .ShouldBe(Png);
        var documents = await otherAdmin.GetJsonAsync($"/api/accounts/{account}/documents");
        documents.GetArrayLength().ShouldBe(1);
        documents[0].GetProperty("fileName").GetString().ShouldBe("RIB.pdf");

        // Un IBAN altéré dans le fichier est refusé avant toute restauration.
        var tampered = backup.Replace(Iban, "FR7630006000011234567890188", StringComparison.Ordinal);
        (await otherAdmin.PostContentAsync("/api/backups/restore", new StringContent(tampered, System.Text.Encoding.UTF8, "application/json")))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
