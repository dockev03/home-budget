using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Infrastructure.Data;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Accounts;

using Account = HomeBudget.Api.Domain.Accounts.Account;

/// <summary>Relevés et cycle en cours d'une carte à débit différé (A10).</summary>
public static class CardStatementEndpoints
{
    public static IEndpointRouteBuilder MapCardStatementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/accounts/{id:guid}/card-statements", ListAsync)
            .WithTags("Accounts")
            .WithSummary("Cycle en cours et relevés d'une carte à débit différé, du plus récent au plus ancien.");
        return app;
    }

    /// <param name="Amount">Montant débité (ou à débiter) du compte courant ; négatif si les remboursements l'emportent.</param>
    /// <param name="IsLocked">Virement pointé, rapproché ou modifié à la main : son montant ne suit plus les opérations du cycle.</param>
    public sealed record CardStatementDto(
        Guid Id, DateOnly CycleStart, DateOnly CycleEnd, DateOnly DebitDate, decimal Amount, Guid? TransferId, bool IsLocked);

    /// <summary>Cycle pas encore clôturé : achats saisis jusqu'ici, y compris ceux datés plus tard dans le cycle.</summary>
    public sealed record CardCycleDto(DateOnly CycleStart, DateOnly CycleEnd, DateOnly DebitDate, decimal Amount);

    public sealed record CardStatementList(Guid AccountId, Guid DebitAccountId, CardCycleDto OpenCycle, IReadOnlyList<CardStatementDto> Items);

    private static async Task<Results<Ok<CardStatementList>, NotFound, ValidationProblem>> ListAsync(
        Guid id, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var card = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (card is null)
        {
            return TypedResults.NotFound();
        }
        if (card is not { CardCycle: { } cycle, DebitAccountId: { } debitAccountId })
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["id"] = ["Ce compte n'est pas une carte à débit différé."],
            });
        }
        var ledger = await CardLedger.LoadAsync(db, card, tracking: false, ct);
        var open = OpenCycle(card, cycle, ledger, Balances.Today(clock));
        var items = ledger.Statements
            .OrderByDescending(s => s.CycleEnd)
            .Select(s => new CardStatementDto(
                s.Id, cycle.CycleStart(s.CycleEnd), s.CycleEnd, s.DebitDate, s.Amount, s.TransferId,
                ledger.StateOf(s).State == StatementState.Locked))
            .ToList();
        return TypedResults.Ok(new CardStatementList(card.Id, debitAccountId, open, items));
    }

    /// <summary>Premier cycle sans relevé (au plus tôt celui d'aujourd'hui) et ce qu'il débitera à ce jour.</summary>
    private static CardCycleDto OpenCycle(Account card, DeferredCardCycle cycle, CardLedger ledger, DateOnly today)
    {
        var end = cycle.CycleEnd(card.InitialDate > today ? card.InitialDate : today);
        if (ledger.Statements.Count > 0 && ledger.Statements[^1].CycleEnd >= end)
        {
            end = cycle.NextCycleEnd(ledger.Statements[^1].CycleEnd);
        }
        var amount = DeferredCardStatements.AmountDue(card.InitialBalance, ledger.Movements, ledger.SettledAmounts(), end);
        return new CardCycleDto(cycle.CycleStart(end), end, cycle.DebitDate(end), amount);
    }

    /// <summary>Prochain débit d'une carte : celui d'un relevé à venir, sinon celui du cycle en cours.</summary>
    public readonly record struct NextDebit(DateOnly Date, decimal Amount);

    /// <summary>Prochain débit de chaque carte à débit différé de la liste.</summary>
    public static async Task<IReadOnlyDictionary<Guid, NextDebit>> NextDebitsAsync(
        AppDbContext db, TimeProvider clock, IEnumerable<Account> accounts, CancellationToken ct = default)
    {
        var today = Balances.Today(clock);
        var result = new Dictionary<Guid, NextDebit>();
        foreach (var card in accounts.Where(a => a.CardCycle is not null))
        {
            var ledger = await CardLedger.LoadAsync(db, card, tracking: false, ct);
            var upcoming = ledger.Statements.Where(s => s.DebitDate > today && s.Amount != 0).MinBy(s => s.DebitDate);
            if (upcoming is not null)
            {
                result[card.Id] = new NextDebit(upcoming.DebitDate, upcoming.Amount);
                continue;
            }
            var open = OpenCycle(card, card.CardCycle!.Value, ledger, today);
            result[card.Id] = new NextDebit(open.DebitDate, open.Amount);
        }
        return result;
    }
}
