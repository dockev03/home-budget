namespace HomeBudget.Api.Domain.Accounts;

/// <summary>
/// Calendrier d'une carte à débit différé (A10) : les achats d'un cycle, de l'arrêté précédent (exclu) à l'arrêté
/// (inclus), sont débités en une fois du compte courant le premier jour de débit qui suit l'arrêté.
/// </summary>
/// <param name="CutoffDay">Jour d'arrêté, de 1 à 31 ; ramené au dernier jour d'un mois plus court (31 = fin de mois).</param>
/// <param name="DebitDay">Jour du débit, de 1 à 31, ramené de même ; toujours après l'arrêté, au plus tard le mois suivant.</param>
public readonly record struct DeferredCardCycle(int CutoffDay, int DebitDay)
{
    public const int MinDay = 1;

    public const int MaxDay = 31;

    /// <summary>Arrêté du cycle qui contient <paramref name="date"/> : le premier jour d'arrêté à partir de cette date.</summary>
    public DateOnly CycleEnd(DateOnly date)
    {
        var cutoff = InMonth(date.Year, date.Month, CutoffDay);
        if (cutoff >= date)
        {
            return cutoff;
        }
        var next = date.AddMonths(1);
        return InMonth(next.Year, next.Month, CutoffDay);
    }

    /// <summary>Premier jour du cycle qui se termine à l'arrêté <paramref name="cycleEnd"/>.</summary>
    public DateOnly CycleStart(DateOnly cycleEnd)
    {
        var previous = cycleEnd.AddMonths(-1);
        return InMonth(previous.Year, previous.Month, CutoffDay).AddDays(1);
    }

    /// <summary>Arrêté du cycle suivant.</summary>
    public DateOnly NextCycleEnd(DateOnly cycleEnd) => CycleEnd(cycleEnd.AddDays(1));

    /// <summary>Date du débit d'un cycle : le premier jour de débit strictement après l'arrêté.</summary>
    public DateOnly DebitDate(DateOnly cycleEnd)
    {
        var sameMonth = InMonth(cycleEnd.Year, cycleEnd.Month, DebitDay);
        if (sameMonth > cycleEnd)
        {
            return sameMonth;
        }
        var next = cycleEnd.AddMonths(1);
        return InMonth(next.Year, next.Month, DebitDay);
    }

    private static DateOnly InMonth(int year, int month, int day) =>
        new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
}

/// <summary>
/// Relevé d'un cycle clôturé d'une carte à débit différé (A10) : le montant débité du compte courant à la date de
/// débit, porté par un virement de ce compte vers la carte. Un relevé n'est créé qu'une fois par cycle ; tant que son
/// virement n'est ni pointé, ni rapproché, ni modifié à la main, son montant suit les opérations du cycle.
/// </summary>
public sealed class CardStatement : Entity
{
    /// <summary>Compte de la carte.</summary>
    public Guid AccountId { get; set; }

    public DateOnly CycleEnd { get; set; }

    public DateOnly DebitDate { get; set; }

    /// <summary>Montant débité du compte courant (positif) ; négatif si les remboursements l'emportent, 0 sans opération.</summary>
    public decimal Amount { get; set; }

    /// <summary>Virement compte courant → carte ; null pour un relevé nul.</summary>
    public Guid? TransferId { get; set; }
}

/// <summary>Calcul des relevés d'une carte à débit différé (A10), sans accès à la base.</summary>
public static class DeferredCardStatements
{
    /// <summary>Mouvement de la carte, hors virements de ses relevés.</summary>
    public readonly record struct Movement(DateOnly Date, decimal Amount);

    /// <summary>Relevé déjà enregistré : <paramref name="Settled"/> est ce que son virement a réellement porté sur la carte.</summary>
    public readonly record struct Settled(DateOnly CycleEnd, decimal Amount);

    /// <summary>
    /// Arrêtés des cycles clôturés au jour <paramref name="today"/> (arrêté avant aujourd'hui), du cycle qui contient
    /// la date d'ouverture de la carte au plus récent.
    /// </summary>
    public static IEnumerable<DateOnly> ClosedCycles(DeferredCardCycle cycle, DateOnly openedOn, DateOnly today)
    {
        for (var end = cycle.CycleEnd(openedOn); end < today; end = cycle.NextCycleEnd(end))
        {
            yield return end;
        }
    }

    /// <summary>
    /// Montant à débiter pour le cycle qui s'arrête à <paramref name="cycleEnd"/> : tout ce qui reste dû sur la carte à
    /// l'arrêté (solde initial, achats et remboursements jusqu'à l'arrêté), moins ce qu'ont déjà réglé les relevés
    /// précédents. Une opération saisie en retard dans un cycle déjà réglé passe ainsi au relevé suivant.
    /// </summary>
    public static decimal AmountDue(
        decimal initialBalance, IEnumerable<Movement> movements, IEnumerable<Settled> previous, DateOnly cycleEnd) =>
        -(initialBalance + movements.Where(m => m.Date <= cycleEnd).Sum(m => m.Amount)
            + previous.Where(p => p.CycleEnd < cycleEnd).Sum(p => p.Amount));
}
