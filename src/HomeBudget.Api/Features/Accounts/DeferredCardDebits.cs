using System.Globalization;

using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Domain.Transactions;
using HomeBudget.Api.Infrastructure.Data;

using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Accounts;

using Account = HomeBudget.Api.Domain.Accounts.Account;

/// <summary>
/// Débit mensuel des cartes à débit différé (A10) : à la clôture d'un cycle, crée son relevé et le virement du compte
/// courant vers la carte, daté du jour de débit. Tant que ce virement n'est ni pointé, ni rapproché, ni modifié à la
/// main, son montant suit les opérations du cycle saisies en retard. Appelé chaque nuit par le traitement des
/// récurrences et après chaque enregistrement d'une carte.
/// </summary>
public sealed partial class DeferredCardDebits(AppDbContext db, TimeProvider clock, ILogger<DeferredCardDebits> logger)
{
    /// <summary>Traite toutes les cartes ; renvoie le nombre de relevés créés ou mis à jour.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var ids = await db.Accounts.AsNoTracking()
            .Where(a => a.Type == AccountType.DeferredCard && !a.IsArchived)
            .Select(a => a.Id)
            .ToListAsync(ct);
        var total = 0;
        foreach (var id in ids)
        {
            total += await RunAsync(id, ct);
        }
        return total;
    }

    /// <summary>Traite une carte. Un traitement concurrent du même cycle se heurte à l'index unique : rien n'est créé en double.</summary>
    public async Task<int> RunAsync(Guid cardId, CancellationToken ct = default)
    {
        db.ChangeTracker.Clear();
        var card = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == cardId, ct);
        if (card is not { IsArchived: false, CardCycle: { } cycle, DebitAccountId: { } debitAccountId })
        {
            return 0;
        }
        var debitAccount = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == debitAccountId, ct);
        // Un compte archivé ne reçoit plus d'opérations : les relevés attendent sa réactivation.
        if (debitAccount is null || debitAccount.IsArchived)
        {
            return 0;
        }

        var ledger = await CardLedger.LoadAsync(db, card, tracking: true, ct);
        var today = Balances.Today(clock);
        var changed = 0;
        var settled = new List<DeferredCardStatements.Settled>();
        foreach (var cycleEnd in DeferredCardStatements.ClosedCycles(cycle, card.InitialDate, today))
        {
            var due = DeferredCardStatements.AmountDue(card.InitialBalance, ledger.Movements, settled, cycleEnd);
            var statement = ledger.Statements.FirstOrDefault(s => s.CycleEnd == cycleEnd);
            if (statement is null)
            {
                statement = new CardStatement { AccountId = card.Id, CycleEnd = cycleEnd, DebitDate = cycle.DebitDate(cycleEnd), Amount = due };
                if (due != 0)
                {
                    statement.TransferId = CreateTransfer(card, debitAccount, statement);
                }
                db.CardStatements.Add(statement);
                changed++;
                settled.Add(new(cycleEnd, due));
                continue;
            }

            var (state, settledAmount) = ledger.StateOf(statement);
            if (state == StatementState.Automatic && due != statement.Amount)
            {
                Update(card, debitAccount, statement, ledger, due);
                settledAmount = due;
                changed++;
            }
            settled.Add(new(cycleEnd, settledAmount));
        }
        if (changed == 0)
        {
            return 0;
        }
        try
        {
            await db.SaveChangesAsync(ct);
            return changed;
        }
        catch (DbUpdateException ex)
        {
            LogConcurrentStatement(ex, card.Id);
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    /// <summary>Ajuste un relevé automatique au nouveau montant dû : virement modifié, créé ou supprimé.</summary>
    private void Update(Account card, Account debitAccount, CardStatement statement, CardLedger ledger, decimal due)
    {
        var legs = statement.TransferId is { } transferId ? ledger.Legs(transferId) : [];
        statement.Amount = due;
        if (due == 0)
        {
            db.Transactions.RemoveRange(legs);
            statement.TransferId = null;
        }
        else if (legs.Count == 0)
        {
            statement.TransferId = CreateTransfer(card, debitAccount, statement);
        }
        else
        {
            foreach (var leg in legs)
            {
                var amount = leg.AccountId == card.Id ? due : -due;
                db.TransactionLines.RemoveRange(leg.Lines.ToList());
                leg.SetLines([new TransactionLine { Amount = amount }]);
            }
        }
    }

    /// <summary>Crée le virement d'un relevé : sortie du compte courant, entrée sur la carte, à la date de débit.</summary>
    private Guid CreateTransfer(Account card, Account debitAccount, CardStatement statement)
    {
        var transferId = Guid.CreateVersion7();
        // L'opération ne peut précéder le solde initial d'un des deux comptes.
        var date = new[] { statement.DebitDate, card.InitialDate, debitAccount.InitialDate }.Max();
        var label = Label(card.Name, statement.CycleEnd);
        foreach (var (accountId, sign) in new[] { (debitAccount.Id, -1m), (card.Id, 1m) })
        {
            var leg = new Transaction { AccountId = accountId, Date = date, Label = label, TransferId = transferId };
            leg.SetLines([new TransactionLine { Amount = sign * statement.Amount }]);
            db.Transactions.Add(leg);
        }
        return transferId;
    }

    public static string Label(string cardName, DateOnly cycleEnd) =>
        string.Create(CultureInfo.InvariantCulture, $"Débit différé {cardName} (arrêté du {cycleEnd:dd/MM/yyyy})");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Relevés de la carte {CardId} déjà traités par ailleurs.")]
    private partial void LogConcurrentStatement(Exception exception, Guid cardId);
}

/// <summary>État du virement d'un relevé.</summary>
public enum StatementState
{
    /// <summary>Virement tel que généré (ou relevé nul) : son montant suit les opérations du cycle.</summary>
    Automatic,

    /// <summary>Virement pointé, rapproché, modifié ou supprimé à la main : il n'est plus touché.</summary>
    Locked,
}

/// <summary>Opérations et relevés d'une carte, pour calculer ses relevés et son cycle en cours.</summary>
public sealed class CardLedger
{
    private readonly Dictionary<Guid, List<Transaction>> _legs;

    private CardLedger(List<CardStatement> statements, List<DeferredCardStatements.Movement> movements, Dictionary<Guid, List<Transaction>> legs)
    {
        Statements = statements;
        Movements = movements;
        _legs = legs;
    }

    /// <summary>Relevés, du plus ancien au plus récent.</summary>
    public IReadOnlyList<CardStatement> Statements { get; }

    /// <summary>Mouvements de la carte hors virements de ses relevés.</summary>
    public IReadOnlyList<DeferredCardStatements.Movement> Movements { get; }

    public static async Task<CardLedger> LoadAsync(AppDbContext db, Account card, bool tracking, CancellationToken ct)
    {
        var statements = db.CardStatements.Where(s => s.AccountId == card.Id);
        var list = await (tracking ? statements : statements.AsNoTracking()).OrderBy(s => s.CycleEnd).ToListAsync(ct);
        var transferIds = list.Where(s => s.TransferId is not null).Select(s => s.TransferId!.Value).ToHashSet();

        var movements = await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == card.Id && (t.TransferId == null || !transferIds.Contains(t.TransferId.Value)))
            .Select(t => new DeferredCardStatements.Movement(t.Date, t.Amount))
            .ToListAsync(ct);

        var legsQuery = db.Transactions.Include(t => t.Lines).Where(t => t.TransferId != null && transferIds.Contains(t.TransferId.Value));
        var legs = await (tracking ? legsQuery : legsQuery.AsNoTracking()).ToListAsync(ct);
        return new CardLedger(list, movements, legs.GroupBy(t => t.TransferId!.Value).ToDictionary(g => g.Key, g => g.ToList()));
    }

    public List<Transaction> Legs(Guid transferId) => _legs.GetValueOrDefault(transferId) ?? [];

    /// <summary>
    /// État d'un relevé et montant que son virement a réellement réglé sur la carte. Un virement supprimé à la main
    /// est tenu pour réglé, pour ne pas débiter deux fois les mêmes achats.
    /// </summary>
    public (StatementState State, decimal Settled) StateOf(CardStatement statement)
    {
        if (statement.TransferId is not { } transferId)
        {
            return statement.Amount == 0 ? (StatementState.Automatic, 0m) : (StatementState.Locked, statement.Amount);
        }
        var legs = Legs(transferId);
        var cardLeg = legs.FirstOrDefault(l => l.AccountId == statement.AccountId);
        if (cardLeg is null || legs.Count != 2)
        {
            return (StatementState.Locked, cardLeg?.Amount ?? statement.Amount);
        }
        var locked = legs.Any(l => l.IsCleared || l.ReconciliationId is not null)
            || cardLeg.Amount != statement.Amount
            || legs.Any(l => l.AccountId != statement.AccountId && l.Amount != -statement.Amount);
        return (locked ? StatementState.Locked : StatementState.Automatic, cardLeg.Amount);
    }

    /// <summary>Montants réglés par les relevés existants, pour le calcul d'un cycle suivant.</summary>
    public List<DeferredCardStatements.Settled> SettledAmounts() =>
        [.. Statements.Select(s => new DeferredCardStatements.Settled(s.CycleEnd, StateOf(s).Settled))];
}
