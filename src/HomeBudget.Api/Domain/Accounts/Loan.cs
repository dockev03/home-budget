namespace HomeBudget.Api.Domain.Accounts;

/// <summary>
/// Conditions d'un crédit (A8), rattachées à un compte de type crédit : capital emprunté, taux annuel, durée et
/// assurance. Le tableau d'amortissement et le capital restant dû en découlent (<see cref="LoanSchedule"/>). Sa
/// visibilité suit celle du compte (R8). Le contrat (A13) ajoute le prêteur, la référence, l'objet, le TAEG et les frais,
/// le compte courant de prélèvement et la récurrence qui porte les mensualités.
/// </summary>
public sealed class Loan : AuditableEntity
{
    /// <summary>Nombre maximal de mensualités (50 ans).</summary>
    public const int MaxDurationMonths = 600;

    /// <summary>Décimales du taux annuel, en pourcentage (3,8750 %).</summary>
    public const int RateDecimals = 4;

    public const int LenderMaxLength = 100;

    public const int ReferenceMaxLength = 60;

    public const int PurposeMaxLength = 200;

    public Guid AccountId { get; set; }

    /// <summary>Capital emprunté, en positif.</summary>
    public decimal Principal { get; set; }

    /// <summary>Taux nominal annuel, en pourcentage (3,85 pour 3,85 %).</summary>
    public decimal AnnualRate { get; set; }

    public int DurationMonths { get; set; }

    /// <summary>Date de la première mensualité ; les suivantes tombent le même jour des mois suivants.</summary>
    public DateOnly FirstPaymentDate { get; set; }

    /// <summary>Assurance emprunteur, montant fixe ajouté à chaque mensualité.</summary>
    public decimal MonthlyInsurance { get; set; }

    /// <summary>Organisme prêteur (A13).</summary>
    public string? Lender { get; set; }

    /// <summary>Référence ou numéro du contrat (A13).</summary>
    public string? Reference { get; set; }

    /// <summary>Objet du crédit (A13) : ce qu'il finance.</summary>
    public string? Purpose { get; set; }

    /// <summary>TAEG indiqué au contrat (A13), en pourcentage ; affiché tel quel, jamais recalculé.</summary>
    public decimal? EffectiveRate { get; set; }

    /// <summary>Frais de dossier (A13), comptés dans le coût total du crédit.</summary>
    public decimal Fees { get; set; }

    /// <summary>Compte courant sur lequel les mensualités sont prélevées (A13) ; facultatif.</summary>
    public Guid? PaymentAccountId { get; set; }

    /// <summary>Récurrence qui porte les mensualités (A13), en général un virement du compte de prélèvement vers ce compte.</summary>
    public Guid? RecurrenceId { get; set; }
}
