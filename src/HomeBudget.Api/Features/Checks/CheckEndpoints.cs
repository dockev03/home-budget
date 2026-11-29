using HomeBudget.Api.Domain.Transactions;
using HomeBudget.Api.Features.Accounts;
using HomeBudget.Api.Infrastructure.Data;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Checks;

/// <param name="AgeDays">Jours écoulés depuis l'émission (0 pour un chèque daté dans le futur).</param>
/// <param name="ExpiresOn">Fin de validité : un an et huit jours après l'émission.</param>
/// <param name="Version">Version de l'opération, pour la modifier depuis la liste.</param>
public sealed record PendingCheckDto(
    Guid TransactionId,
    Guid AccountId,
    DateOnly Date,
    string? CheckNumber,
    string? PayeeName,
    string? Label,
    decimal Amount,
    int AgeDays,
    DateOnly ExpiresOn,
    bool IsExpired,
    int Version);

/// <param name="Issued">Chèques émis non encaissés (négatif) : à retrancher du solde bancaire affiché par la banque.</param>
/// <param name="Received">Chèques reçus non crédités (positif).</param>
public sealed record PendingCheckTotalDto(Guid AccountId, int Count, decimal Issued, decimal Received);

/// <summary>Chèques manquants entre deux chèques émis d'un compte.</summary>
public sealed record CheckGapDto(Guid AccountId, string After, string Before, IReadOnlyList<string> Missing);

public sealed record PendingChecksDto(
    IReadOnlyList<PendingCheckDto> Items, IReadOnlyList<PendingCheckTotalDto> Accounts, IReadOnlyList<CheckGapDto> Gaps);

/// <summary>
/// Suivi des chèques (B15) : un chèque non encaissé est une opération en mode « chèque » non pointée. Le pointage
/// (manuel, par l'import ou le rapprochement) vaut encaissement.
/// </summary>
public static class CheckEndpoints
{
    /// <summary>Historique examiné pour repérer les chèques manquants.</summary>
    public const int GapHistoryMonths = 24;

    public static IEndpointRouteBuilder MapCheckEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/checks").WithTags("Checks");
        group.MapGet("/pending", PendingAsync)
            .WithSummary("Chèques émis ou reçus non encaissés (non pointés), du plus ancien au plus récent, avec les totaux par compte et les numéros manquants.");
        return app;
    }

    private static async Task<Ok<PendingChecksDto>> PendingAsync(Guid? accountId, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = Balances.Today(clock);
        var accounts = db.Accounts.AsNoTracking().Where(a => !a.IsArchived || a.Id == accountId).Select(a => a.Id);
        var checks = db.Transactions.AsNoTracking()
            .Where(t => t.PaymentMethod == PaymentMethod.Check && t.TransferId == null && accounts.Contains(t.AccountId));
        if (accountId is { } id)
        {
            checks = checks.Where(t => t.AccountId == id);
        }

        var pending = await checks.Where(t => !t.IsCleared)
            .OrderBy(t => t.Date).ThenBy(t => t.CheckNumber).ThenBy(t => t.Id)
            .ToListAsync(ct);
        var payeeIds = pending.Select(t => t.PayeeId).OfType<Guid>().Distinct().ToList();
        var payees = await db.Payees.AsNoTracking().Where(p => payeeIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var items = pending.ConvertAll(t =>
        {
            var expires = PaymentMethods.CheckExpiry(t.Date);
            return new PendingCheckDto(
                t.Id, t.AccountId, t.Date, t.CheckNumber, t.PayeeId is { } p ? payees.GetValueOrDefault(p) : null, t.Label, t.Amount,
                Math.Max(0, today.DayNumber - t.Date.DayNumber), expires, expires < today, t.Version);
        });
        var totals = pending.GroupBy(t => t.AccountId)
            .Select(g => new PendingCheckTotalDto(
                g.Key, g.Count(), g.Where(t => t.Amount < 0).Sum(t => t.Amount), g.Where(t => t.Amount > 0).Sum(t => t.Amount)))
            .OrderBy(t => t.AccountId)
            .ToList();

        // Seuls les chèques émis se suivent par numéro : ceux reçus viennent de chéquiers différents.
        var since = today.AddMonths(-GapHistoryMonths);
        var issued = await checks.Where(t => t.Amount < 0 && t.CheckNumber != null && t.Date >= since)
            .Select(t => new { t.AccountId, t.CheckNumber })
            .ToListAsync(ct);
        var gaps = issued.GroupBy(c => c.AccountId)
            .SelectMany(g => PaymentMethods.Gaps(g.Select(c => c.CheckNumber!)).Select(gap => new CheckGapDto(g.Key, gap.After, gap.Before, gap.Missing)))
            .ToList();
        return TypedResults.Ok(new PendingChecksDto(items, totals, gaps));
    }
}
