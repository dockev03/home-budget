namespace HomeBudget.Api.Domain.Accounts;

public enum AccountType
{
    Checking,
    Savings,
    Investment,
    Cash,
    Credit,

    /// <summary>Carte bancaire à débit différé (A10), rattachée à un compte courant qui en supporte le débit mensuel.</summary>
    DeferredCard,
}

public enum AccountVisibility
{
    Shared,
    Private,
}

public sealed class Account : AuditableEntity
{
    public required string Name { get; set; }

    public AccountType Type { get; set; }

    /// <summary>Solde du compte au début du jour <see cref="InitialDate"/>.</summary>
    public decimal InitialBalance { get; set; }

    public DateOnly InitialDate { get; set; }

    /// <summary>Propriétaire d'un compte privé, seul à le voir (R8, filtre global de AppDbContext).</summary>
    public Guid? OwnerId { get; set; }

    public AccountVisibility Visibility { get; set; } = AccountVisibility.Shared;

    /// <summary>
    /// Titulaire d'un compte partagé (K4) : le membre qui l'alimente, à qui sont attribuées les dépenses communes payées
    /// depuis ce compte. Sans titulaire, le compte est joint : les virements reçus des comptes d'un membre sont ses apports.
    /// </summary>
    public Guid? HolderId { get; set; }

    public string? Color { get; set; }

    public string? Icon { get; set; }

    public bool IncludeInForecast { get; set; }

    public bool IncludeInNetWorth { get; set; } = true;

    /// <summary>Compte d'épargne de précaution (J3) : par défaut, les comptes de type épargne.</summary>
    public bool IsEmergencyFund { get; set; }

    /// <summary>Seuil d'alerte de la prévision (F3).</summary>
    public decimal OverdraftThreshold { get; set; }

    public bool IsArchived { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Carte à débit différé (A10) : compte courant débité chaque mois de l'encours de la carte.</summary>
    public Guid? DebitAccountId { get; set; }

    /// <summary>Carte à débit différé (A10) : jour d'arrêté du relevé (1 à 31 ; 31 = dernier jour du mois).</summary>
    public int? CardCutoffDay { get; set; }

    /// <summary>Carte à débit différé (A10) : jour du débit sur le compte courant, le premier qui suit l'arrêté.</summary>
    public int? CardDebitDay { get; set; }

    /// <summary>Coordonnées bancaires (A11) : nom de la banque, affiché sous le nom du compte.</summary>
    public string? BankName { get; set; }

    /// <summary>Coordonnées bancaires (A11) : titulaire tel qu'inscrit sur le RIB.</summary>
    public string? BankHolderName { get; set; }

    /// <summary>Coordonnées bancaires (A11) : IBAN normalisé (majuscules, sans espace), clé vérifiée (ISO 13616).</summary>
    public string? Iban { get; set; }

    /// <summary>Coordonnées bancaires (A11) : BIC de la banque (8 ou 11 caractères).</summary>
    public string? Bic { get; set; }

    /// <summary>Coordonnées bancaires (A11) : adresse de l'agence, sur plusieurs lignes.</summary>
    public string? BankAddress { get; set; }

    /// <summary>Livret (A12) : solde minimum à conserver sur le compte, null sans minimum.</summary>
    public decimal? SavingsMinimumBalance { get; set; }

    /// <summary>
    /// Livret (A12) : plafond des versements, null sans plafond. Les intérêts capitalisés peuvent le dépasser, mais aucun
    /// versement n'est alors possible.
    /// </summary>
    public decimal? SavingsCeiling { get; set; }

    public DeferredCardCycle? CardCycle =>
        Type == AccountType.DeferredCard && CardCutoffDay is { } cutoff && CardDebitDay is { } debit ? new DeferredCardCycle(cutoff, debit) : null;
}
