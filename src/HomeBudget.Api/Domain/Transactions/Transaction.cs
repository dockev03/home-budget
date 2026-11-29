using HomeBudget.Api.Domain.Tags;

namespace HomeBudget.Api.Domain.Transactions;

/// <summary>
/// Opération : un en-tête et une ou plusieurs lignes (DM3). La ventilation (B5) est un ensemble
/// de lignes ; un virement (A4) est un couple d'opérations partageant le même <see cref="TransferId"/>.
/// </summary>
public sealed class Transaction : AuditableEntity
{
    public Guid AccountId { get; set; }

    public DateOnly Date { get; set; }

    public Guid? PayeeId { get; set; }

    public string? Label { get; set; }

    public string? Notes { get; set; }

    /// <summary>Somme des lignes, dénormalisée pour filtrer et totaliser en SQL.</summary>
    public decimal Amount { get; private set; }

    public bool IsCleared { get; set; }

    public Guid? TransferId { get; set; }

    /// <summary>Libellé brut du relevé bancaire, pour une opération importée.</summary>
    public string? RawLabel { get; set; }

    /// <summary>Import qui a créé l'opération ou l'a rapprochée d'une échéance.</summary>
    public Guid? ImportBatchId { get; set; }

    /// <summary>Empreinte de l'opération du relevé (FITID ou condensé), unique par compte : écarte les doublons (H3).</summary>
    public string? ImportHash { get; set; }

    /// <summary>Rapprochement bancaire qui verrouille l'opération (A5, R7).</summary>
    public Guid? ReconciliationId { get; set; }

    /// <summary>Dépense que ce revenu rembourse (B11) : la dépense affiche son coût net.</summary>
    public Guid? ReimbursesId { get; set; }

    /// <summary>Avance à recevoir que ce revenu solde en tout ou partie (B12).</summary>
    public Guid? AdvanceId { get; set; }

    /// <summary>
    /// Mois auquel l'opération se rapporte (1er du mois), s'il diffère de celui de sa date : le salaire de la garde
    /// de novembre payé le 1er décembre, par exemple. Sert au récapitulatif des frais de garde (P2) ; null = mois de la date.
    /// </summary>
    public DateOnly? ReferenceMonth { get; set; }

    /// <summary>Mode de paiement (B14) ; null s'il n'est pas renseigné. Jamais posé sur un virement entre comptes.</summary>
    public PaymentMethod? PaymentMethod { get; set; }

    /// <summary>Numéro du chèque (B15), chiffres seuls ; seulement pour le mode <see cref="Transactions.PaymentMethod.Check"/>.</summary>
    public string? CheckNumber { get; set; }

    public bool IsReconciled => ReconciliationId is not null;

    public List<TransactionLine> Lines { get; private set; } = [];

    public void SetLines(IEnumerable<TransactionLine> lines)
    {
        Lines.Clear();
        var order = 0;
        foreach (var line in lines)
        {
            line.TransactionId = Id;
            line.SortOrder = order++;
            Lines.Add(line);
        }
        Amount = Lines.Sum(l => l.Amount);
    }
}

public sealed class TransactionLine : Entity
{
    public Guid TransactionId { get; set; }

    public Guid? CategoryId { get; set; }

    public decimal Amount { get; set; }

    public string? Memo { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Tags libres de la ligne (C4).</summary>
    public List<Tag> Tags { get; set; } = [];
}
