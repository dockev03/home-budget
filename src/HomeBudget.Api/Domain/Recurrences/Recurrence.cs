namespace HomeBudget.Api.Domain.Recurrences;

public enum RecurrenceMode
{
    /// <summary>L'opération est créée, non pointée, le jour de l'échéance (E4).</summary>
    Automatic,

    /// <summary>L'échéance attend d'être confirmée, sautée ou reportée (E5).</summary>
    ToValidate,
}

/// <summary>
/// Opération ou virement récurrent (section E). Un virement récurrent a un <see cref="ToAccountId"/> :
/// son montant est alors positif, et seule une catégorie d'épargne est admise (R5).
/// </summary>
public sealed class Recurrence : AuditableEntity
{
    public required string Label { get; set; }

    public Guid AccountId { get; set; }

    /// <summary>Compte de destination d'un virement récurrent.</summary>
    public Guid? ToAccountId { get; set; }

    public Guid? PayeeId { get; set; }

    public Guid? CategoryId { get; set; }

    /// <summary>Montant signé (négatif pour une dépense) ; positif pour un virement.</summary>
    public decimal Amount { get; set; }

    public string? Notes { get; set; }

    public RecurrenceMode Mode { get; set; }

    public DateOnly StartDate { get; set; }

    public FrequencyUnit Unit { get; set; } = FrequencyUnit.Month;

    public int Interval { get; set; } = 1;

    public RecurrenceEnd End { get; set; }

    public DateOnly? EndDate { get; set; }

    public int? Count { get; set; }

    /// <summary>Paiement en N fois (E2) : libellé numéroté, et fin après <see cref="Count"/> échéances.</summary>
    public bool IsInstallment { get; set; }

    /// <summary>Écart de montant admis pour rapprocher une opération importée (E7), en euros ou en pourcentage.</summary>
    public decimal Tolerance { get; set; }

    public ToleranceUnit ToleranceUnit { get; set; }

    /// <summary>Abonnement (E10) : compté dans la vue « Abonnements ».</summary>
    public bool IsSubscription { get; set; }

    /// <summary>Report au jour ouvré d'une échéance qui tombe un week-end ou un jour férié (E9).</summary>
    public BusinessDayShift BusinessDayShift { get; set; }

    /// <summary>Mode de paiement des opérations générées (B14) ; jamais pour un virement récurrent.</summary>
    public Transactions.PaymentMethod? PaymentMethod { get; set; }

    /// <summary>Décalage maximal, en périodes, du mois budgétaire des opérations générées (R9).</summary>
    public const int MaxBudgetMonthOffset = 1;

    /// <summary>
    /// Mois budgétaire des opérations générées (R9), en périodes après celle de la date prévue : 1 pour « compter dans
    /// le mois suivant » (le salaire du 28 novembre compté en décembre), −1 pour le précédent, 0 par défaut. Toujours 0
    /// pour un virement récurrent.
    /// </summary>
    public int BudgetMonthOffset { get; set; }

    public AmountTolerance AmountTolerance => new(Tolerance, ToleranceUnit);

    /// <summary>Date à partir de laquelle les échéances produisent des opérations (création ou changement de règle).</summary>
    public DateOnly GenerateFrom { get; set; }

    public List<RecurrenceOccurrence> Occurrences { get; private set; } = [];

    /// <summary>
    /// Ventilation (E11) : au moins deux lignes dont la somme vaut <see cref="Amount"/> ; vide si la récurrence
    /// porte une seule catégorie (<see cref="CategoryId"/>). Jamais pour un virement récurrent.
    /// </summary>
    public List<RecurrenceLine> Lines { get; private set; } = [];

    public bool IsSplit => Lines.Count > 0;

    /// <summary>Remplace la ventilation ; une liste vide la retire.</summary>
    public void SetLines(IEnumerable<RecurrenceLine> lines)
    {
        Lines.Clear();
        var order = 0;
        foreach (var line in lines)
        {
            line.SortOrder = order++;
            Lines.Add(line);
        }
        if (Lines.Count > 0)
        {
            CategoryId = null;
        }
    }

    /// <summary>
    /// Lignes d'une échéance d'un montant donné : la ventilation, ajustée au prorata si le montant diffère du montant
    /// prévu (confirmation ajustée, rapprochement d'un import), l'arrondi au centime allant à la dernière ligne.
    /// Sans ventilation, une seule ligne portant <see cref="CategoryId"/>.
    /// </summary>
    public IReadOnlyList<RecurrenceAllocation> Allocate(decimal amount)
    {
        if (!IsSplit)
        {
            return [new RecurrenceAllocation(CategoryId, amount, null)];
        }
        var lines = Lines.OrderBy(l => l.SortOrder).ToList();
        var shares = Proration.Distribute([.. lines.Select(l => l.Amount)], Amount, amount);
        return [.. lines.Select((l, i) => new RecurrenceAllocation(l.CategoryId, shares[i], l.Memo))];
    }

    public RecurrenceRule Rule => new(StartDate, Unit, Interval, End, EndDate, Count, BusinessDayShift);

    public IReadOnlyCollection<OccurrenceState> States =>
        [.. Occurrences.Select(o => new OccurrenceState(o.ScheduledDate, o.Status, o.DueDate))];
}

/// <summary>Ligne de ventilation d'une récurrence (E11), comme une ligne d'opération (B5).</summary>
public sealed class RecurrenceLine : Entity
{
    public Guid RecurrenceId { get; set; }

    public Guid? CategoryId { get; set; }

    /// <summary>Montant signé, du même signe que celui de la récurrence.</summary>
    public decimal Amount { get; set; }

    public string? Memo { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>Répartition au prorata (E11), au centime, l'arrondi allant à la dernière part.</summary>
public static class Proration
{
    /// <summary>Répartit <paramref name="newTotal"/> selon les parts <paramref name="amounts"/>, dont la somme vaut <paramref name="total"/>.</summary>
    public static decimal[] Distribute(IReadOnlyList<decimal> amounts, decimal total, decimal newTotal)
    {
        if (newTotal == total || total == 0 || amounts.Count == 0)
        {
            return [.. amounts];
        }
        var result = new decimal[amounts.Count];
        var allocated = 0m;
        for (var i = 0; i < amounts.Count; i++)
        {
            result[i] = i == amounts.Count - 1
                ? newTotal - allocated
                : Math.Round(amounts[i] * newTotal / total, 2, MidpointRounding.AwayFromZero);
            allocated += result[i];
        }
        return result;
    }
}

/// <summary>Part d'une échéance revenant à une catégorie.</summary>
public readonly record struct RecurrenceAllocation(Guid? CategoryId, decimal Amount, string? Memo);

/// <summary>
/// Échéance traitée d'une récurrence. L'unicité (récurrence, date prévue) garantit qu'une échéance n'est
/// jamais générée deux fois, même si l'opération créée est ensuite supprimée (R6).
/// </summary>
public sealed class RecurrenceOccurrence : AuditableEntity
{
    public Guid RecurrenceId { get; set; }

    /// <summary>Rang de l'échéance (0 pour la première).</summary>
    public int Index { get; set; }

    public DateOnly ScheduledDate { get; set; }

    /// <summary>Date d'effet : la date prévue, ou celle du report.</summary>
    public DateOnly DueDate { get; set; }

    public OccurrenceStatus Status { get; set; }

    /// <summary>
    /// Montant de la récurrence au moment où l'échéance a été traitée : l'attendu reste juste si la récurrence change
    /// ensuite (P1). Null pour une échéance antérieure à l'étape 16 dont la récurrence a disparu.
    /// </summary>
    public decimal? ExpectedAmount { get; set; }

    /// <summary>Opération créée (la sortie, pour un virement) ; null si elle a été supprimée depuis.</summary>
    public Guid? TransactionId { get; set; }
}
