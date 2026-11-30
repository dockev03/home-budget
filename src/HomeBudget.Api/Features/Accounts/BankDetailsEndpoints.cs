using System.ComponentModel.DataAnnotations;

using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Features.Attachments;
using HomeBudget.Api.Infrastructure;
using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Api.Infrastructure.Http;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Accounts;

using Account = HomeBudget.Api.Domain.Accounts.Account;

/// <summary>
/// Coordonnées bancaires et logo d'un compte (A11). L'IBAN complet n'est servi que par <c>/bank</c>, refusé aux jetons
/// d'accès (I5) ; la liste des comptes n'en montre que les quatre derniers caractères. Le logo, recadré et réduit par
/// le navigateur, est envoyé tel quel (JPEG, PNG ou WebP).
/// </summary>
public static class BankDetailsEndpoints
{
    /// <summary>Marge pour un envoi annoncé un peu plus long que le fichier.</summary>
    private const long RequestOverhead = 4 * 1024;

    public static IEndpointRouteBuilder MapBankDetailsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/accounts/{id:guid}").WithTags("Accounts");
        group.MapGet("/bank", GetAsync)
            .WithSummary("Coordonnées bancaires complètes d'un compte, avec le RIB déduit d'un IBAN français. Session de l'application seulement.");
        group.MapPut("/bank", PutAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces<BankDetailsDto>().ProducesValidationProblem().WithConcurrencyProblems()
            .WithSummary("Remplace les coordonnées bancaires (If-Match : version du compte). IBAN et BIC sont vérifiés.");

        group.MapGet("/logo", GetLogoAsync)
            .Produces(StatusCodes.Status200OK, contentType: FileSignature.Jpeg, additionalContentTypes: [FileSignature.Png, FileSignature.WebP])
            .Produces(StatusCodes.Status404NotFound)
            .WithSummary("Logo du compte. Le front ajoute v (date du logo) pour qu'un changement ne serve pas l'ancienne copie hors ligne.");
        group.MapPut("/logo", PutLogoAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .WithMetadata(new RequestSizeLimitAttribute(AccountLogo.MaxSize + RequestOverhead))
            .WithBinaryBody(FileSignature.Jpeg, FileSignature.Png, FileSignature.WebP, "application/octet-stream")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .WithSummary("Remplace le logo du compte, envoyé tel quel (JPEG, PNG ou WebP, 128 Kio au plus).");
        group.MapDelete("/logo", DeleteLogoAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status404NotFound)
            .WithSummary("Retire le logo : le compte reprend son icône.");
        return app;
    }

    public sealed record BankDetailsRequest(
        [property: StringLength(BankDetails.MaxBankNameLength)] string? BankName,
        [property: StringLength(BankDetails.MaxHolderNameLength)] string? HolderName,
        [property: StringLength(60)] string? Iban,
        [property: StringLength(20)] string? Bic,
        [property: StringLength(BankDetails.MaxAddressLength)] string? Address);

    /// <param name="Iban">IBAN normalisé (sans espace).</param>
    /// <param name="FormattedIban">IBAN groupé par quatre caractères, pour l'affichage.</param>
    /// <param name="Rib">RIB français (banque, guichet, compte, clé), si l'IBAN est français ou monégasque.</param>
    /// <param name="Version">Version du compte, pour la prochaine modification (If-Match).</param>
    public sealed record BankDetailsDto(
        Guid AccountId, string? BankName, string? HolderName, string? Iban, string? FormattedIban, string? Bic, string? Address,
        FrenchRib? Rib, int Version);

    private static async Task<Results<Ok<BankDetailsDto>, NotFound>> GetAsync(Guid id, AppDbContext db) =>
        await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id) is { } account
            ? TypedResults.Ok(ToDto(account))
            : TypedResults.NotFound();

    private static async Task<IResult> PutAsync(Guid id, BankDetailsRequest request, HttpRequest http, AppDbContext db)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id);
        if (account is null)
        {
            return TypedResults.NotFound();
        }
        if (Concurrency.Check(http, account) is { } precondition)
        {
            return precondition;
        }
        var errors = new Dictionary<string, string[]>();
        var iban = Clean(request.Iban) is { } rawIban ? BankDetails.Normalize(rawIban) : null;
        if (iban is not null && BankDetails.IbanError(iban) is { } ibanError)
        {
            errors["iban"] = [ibanError];
        }
        var bic = Clean(request.Bic) is { } rawBic ? BankDetails.Normalize(rawBic) : null;
        if (bic is not null && BankDetails.BicError(bic) is { } bicError)
        {
            errors["bic"] = [bicError];
        }
        else if (bic is not null && iban is { Length: >= 2 } && !errors.ContainsKey("iban") && !SameCountry(iban, bic))
        {
            errors["bic"] = ["Le pays du BIC ne correspond pas à celui de l'IBAN."];
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }
        account.BankName = Clean(request.BankName);
        account.BankHolderName = Clean(request.HolderName);
        account.Iban = iban;
        account.Bic = bic;
        account.BankAddress = CleanAddress(request.Address);
        return await db.TrySaveAsync() ? TypedResults.Ok(ToDto(account)) : Concurrency.Conflict();
    }

    /// <summary>
    /// Le pays du BIC (5e et 6e caractères) suit celui de l'IBAN. Les territoires français (Monaco excepté) ont un
    /// IBAN FR et un BIC de leur propre code pays (GP, MQ, RE…) : on les accepte avec un IBAN FR.
    /// </summary>
    private static bool SameCountry(string iban, string bic)
    {
        string[] frenchTerritories = ["FR", "GP", "MQ", "GF", "RE", "YT", "PM", "BL", "MF", "NC", "PF", "WF"];
        var ibanCountry = iban[..2];
        var bicCountry = bic[4..6];
        return ibanCountry == bicCountry || (ibanCountry == "FR" && frenchTerritories.Contains(bicCountry));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Adresse sur plusieurs lignes : lignes rognées, lignes vides retirées, sauts de ligne normalisés.</summary>
    private static string? CleanAddress(string? value)
    {
        var lines = (value ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static BankDetailsDto ToDto(Account a) =>
        new(a.Id, a.BankName, a.BankHolderName, a.Iban, a.Iban is null ? null : BankDetails.Format(a.Iban), a.Bic, a.BankAddress,
            BankDetails.RibOf(a.Iban), a.Version);

    private static async Task<IResult> GetLogoAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var logo = await db.AccountLogos.AsNoTracking().FirstOrDefaultAsync(l => l.AccountId == id, ct);
        return logo is null ? TypedResults.NotFound() : TypedResults.File(logo.Content, logo.ContentType);
    }

    private static async Task<IResult> PutLogoAsync(Guid id, HttpRequest request, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == id, ct))
        {
            return TypedResults.NotFound();
        }
        var content = await ReadBoundedAsync(request.Body, AccountLogo.MaxSize, ct);
        if (content is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Logo trop volumineux.",
                detail: $"Taille maximale : {AccountLogo.MaxSize / 1024} Kio.");
        }
        if (content.Length == 0)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Le fichier est vide."] });
        }
        var type = FileSignature.Detect(content.AsSpan(0, Math.Min(content.Length, FileSignature.HeaderLength)));
        if (type is not (FileSignature.Jpeg or FileSignature.Png or FileSignature.WebP))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Type de fichier non accepté.",
                detail: "Formats acceptés : JPEG, PNG et WebP.");
        }

        var logo = await db.AccountLogos.FirstOrDefaultAsync(l => l.AccountId == id, ct);
        if (logo is null)
        {
            logo = new AccountLogo { AccountId = id };
            db.AccountLogos.Add(logo);
        }
        logo.Content = content;
        logo.ContentType = type;
        logo.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> DeleteLogoAsync(Guid id, AppDbContext db, CancellationToken ct) =>
        await db.AccountLogos.Where(l => l.AccountId == id).ExecuteDeleteAsync(ct) > 0 ? TypedResults.NoContent() : TypedResults.NotFound();

    /// <summary>Lit tout le corps, ou renvoie null s'il dépasse <paramref name="maxSize"/> octets.</summary>
    private static async Task<byte[]?> ReadBoundedAsync(Stream body, int maxSize, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxSize)
            {
                return null;
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
