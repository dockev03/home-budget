using HomeBudget.Api.Domain.Attachments;
using HomeBudget.Api.Infrastructure;
using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Api.Infrastructure.Http;
using HomeBudget.Api.Infrastructure.Security;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace HomeBudget.Api.Features.Attachments;

/// <param name="TransactionId">Opération de la pièce jointe (B7) ; null pour un document de compte.</param>
/// <param name="AccountId">Compte du document (A11) ; null pour une pièce jointe d'opération.</param>
/// <param name="CreatedBy">Utilisateur qui a ajouté la pièce jointe.</param>
public sealed record AttachmentDto(
    Guid Id, Guid? TransactionId, string FileName, string ContentType, long Size, DateTimeOffset CreatedAt, Guid? CreatedBy, Guid? AccountId);

/// <summary>
/// Pièces jointes des opérations (B7) : photo d'un ticket, facture, fiche de paie attachée à l'opération de salaire ;
/// et documents des comptes (A11) : RIB, contrat, conditions tarifaires. Le fichier est envoyé tel quel dans le corps
/// de la requête (pas de formulaire multipart), son nom en paramètre. Les documents d'un compte peuvent contenir son
/// IBAN : ils ne sont jamais servis à un jeton d'accès (I5).
/// </summary>
public static class AttachmentEndpoints
{
    /// <summary>Marge de la requête au-delà de la taille du fichier.</summary>
    private const long RequestOverhead = 64 * 1024;

    public static IEndpointRouteBuilder MapAttachmentEndpoints(this IEndpointRouteBuilder app)
    {
        var transactions = app.MapGroup("/api/transactions/{transactionId:guid}/attachments").WithTags("Attachments");
        transactions.MapGet("/", ListAsync)
            .WithSummary("Pièces jointes d'une opération, de la plus ancienne à la plus récente.");
        transactions.MapPost("/", UploadAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .WithMetadata(new RequestSizeLimitAttribute(Attachment.MaxSize + RequestOverhead))
            .WithBinaryBody(FileSignature.Jpeg, FileSignature.Png, FileSignature.WebP, FileSignature.Heic, FileSignature.Pdf, "application/octet-stream")
            .Produces<AttachmentDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .WithSummary("Joint un fichier (JPEG, PNG, WebP, HEIC ou PDF, 10 Mio au plus) envoyé tel quel dans le corps de la requête.");

        var accounts = app.MapGroup("/api/accounts/{accountId:guid}/documents").WithTags("Attachments");
        accounts.MapGet("/", ListAccountAsync)
            .WithSummary("Documents d'un compte (RIB, contrat…), du plus ancien au plus récent. Session de l'application seulement.");
        accounts.MapPost("/", UploadAccountAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .WithMetadata(new RequestSizeLimitAttribute(Attachment.MaxSize + RequestOverhead))
            .WithBinaryBody(FileSignature.Jpeg, FileSignature.Png, FileSignature.WebP, FileSignature.Heic, FileSignature.Pdf, "application/octet-stream")
            .Produces<AttachmentDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .WithSummary("Ajoute un document au compte (JPEG, PNG, WebP, HEIC ou PDF, 10 Mio au plus), envoyé tel quel dans le corps de la requête.");

        var group = app.MapGroup("/api/attachments").WithTags("Attachments");
        group.MapGet("/{id:guid}", GetAsync)
            .WithSummary("Description d'une pièce jointe.");
        group.MapGet("/{id:guid}/content", ContentAsync)
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Contenu du fichier. Les images s'affichent dans le navigateur, sauf avec download=true ; le PDF et le HEIC se téléchargent.");
        group.MapDelete("/{id:guid}", DeleteAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Retire une pièce jointe de son opération ou de son compte. Le fichier est effacé quand plus rien ne l'utilise.");
        return app;
    }

    private static async Task<Results<Ok<List<AttachmentDto>>, NotFound>> ListAsync(Guid transactionId, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Transactions.AnyAsync(t => t.Id == transactionId, ct))
        {
            return TypedResults.NotFound();
        }
        var items = await db.Attachments.AsNoTracking()
            .Where(a => a.TransactionId == transactionId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        return TypedResults.Ok(items.ConvertAll(ToDto));
    }

    private static async Task<Results<Ok<List<AttachmentDto>>, NotFound>> ListAccountAsync(Guid accountId, AppDbContext db, CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId, ct))
        {
            return TypedResults.NotFound();
        }
        var items = await db.Attachments.AsNoTracking()
            .Where(a => a.AccountId == accountId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        return TypedResults.Ok(items.ConvertAll(ToDto));
    }

    private static async Task<IResult> UploadAsync(
        Guid transactionId, string? fileName, HttpRequest request, AppDbContext db, AttachmentStore store, CancellationToken ct)
    {
        if (!await db.Transactions.AnyAsync(t => t.Id == transactionId, ct))
        {
            return TypedResults.NotFound();
        }
        if (await db.Attachments.CountAsync(a => a.TransactionId == transactionId, ct) >= Attachment.MaxPerTransaction)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["file"] = [$"Une opération a au plus {Attachment.MaxPerTransaction} pièces jointes."],
            });
        }
        return await SaveAsync(new Attachment { TransactionId = transactionId, FileName = string.Empty, ContentType = string.Empty, Sha256 = string.Empty },
            fileName, request, db, store, ct);
    }

    private static async Task<IResult> UploadAccountAsync(
        Guid accountId, string? fileName, HttpRequest request, AppDbContext db, AttachmentStore store, CancellationToken ct)
    {
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId, ct))
        {
            return TypedResults.NotFound();
        }
        if (await db.Attachments.CountAsync(a => a.AccountId == accountId, ct) >= Attachment.MaxPerAccount)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["file"] = [$"Un compte a au plus {Attachment.MaxPerAccount} documents."],
            });
        }
        return await SaveAsync(new Attachment { AccountId = accountId, FileName = string.Empty, ContentType = string.Empty, Sha256 = string.Empty },
            fileName, request, db, store, ct);
    }

    /// <summary>Enregistre le fichier du corps de la requête et la pièce jointe déjà rattachée à son opération ou à son compte.</summary>
    private static async Task<IResult> SaveAsync(
        Attachment attachment, string? fileName, HttpRequest request, AppDbContext db, AttachmentStore store, CancellationToken ct)
    {
        var (file, error) = await store.SaveAsync(request.Body, ct);
        switch (error)
        {
            case StoreError.Empty:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Le fichier est vide."] });
            case StoreError.TooLarge:
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status413PayloadTooLarge,
                    title: "Fichier trop volumineux.",
                    detail: $"Taille maximale : {Attachment.MaxSize / (1024 * 1024)} Mio.");
            case StoreError.Unsupported:
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status415UnsupportedMediaType,
                    title: "Type de fichier non accepté.",
                    detail: "Formats acceptés : JPEG, PNG, WebP, HEIC et PDF.");
        }

        attachment.FileName = AttachmentStore.CleanFileName(fileName, file!.ContentType);
        attachment.ContentType = file.ContentType;
        attachment.Size = file.Size;
        attachment.Sha256 = file.Sha256;
        db.Attachments.Add(attachment);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/attachments/{attachment.Id}", ToDto(attachment));
    }

    private static async Task<Results<Ok<AttachmentDto>, NotFound>> GetAsync(Guid id, HttpContext http, AppDbContext db, CancellationToken ct) =>
        await FindAsync(id, http, db, ct) is { } attachment
            ? TypedResults.Ok(ToDto(attachment))
            : TypedResults.NotFound();

    /// <summary>Pièce jointe visible ; un document de compte reste caché à un jeton d'accès, car il peut porter l'IBAN.</summary>
    private static async Task<Attachment?> FindAsync(Guid id, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var attachment = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        return attachment is { AccountId: not null } && http.IsTokenRequest() ? null : attachment;
    }

    private static async Task<IResult> ContentAsync(
        Guid id, bool? download, HttpContext http, AppDbContext db, AttachmentStore store, CancellationToken ct)
    {
        var attachment = await FindAsync(id, http, db, ct);
        if (attachment is null || !store.Exists(attachment.Sha256))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Fichier introuvable.");
        }
        var inline = download != true && FileSignature.IsInline(attachment.ContentType);
        var disposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
        disposition.SetHttpFileName(attachment.FileName);
        http.Response.Headers.ContentDisposition = disposition.ToString();
        return TypedResults.Stream(store.OpenRead(attachment.Sha256), attachment.ContentType);
    }

    private static async Task<IResult> DeleteAsync(Guid id, HttpContext http, AppDbContext db, AttachmentStore store, CancellationToken ct)
    {
        var attachment = await db.Attachments.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (attachment is null || (attachment.AccountId is not null && http.IsTokenRequest()))
        {
            return TypedResults.NotFound();
        }
        db.Attachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        await store.DeleteIfUnusedAsync(db, attachment.Sha256, ct);
        return TypedResults.NoContent();
    }

    private static AttachmentDto ToDto(Attachment a) =>
        new(a.Id, a.TransactionId, a.FileName, a.ContentType, a.Size, a.CreatedAt, a.CreatedBy, a.AccountId);
}
