using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Domain.Budgets;
using HomeBudget.Api.Domain.Categories;
using HomeBudget.Api.Domain.Imports;
using HomeBudget.Api.Domain.Payees;
using HomeBudget.Api.Domain.Recurrences;
using HomeBudget.Api.Domain.Reports;
using HomeBudget.Api.Domain.Savings;
using HomeBudget.Api.Domain.Scenarios;
using HomeBudget.Api.Domain.Settings;
using HomeBudget.Api.Domain.Split;
using HomeBudget.Api.Domain.Transactions;

namespace HomeBudget.Api.Features.Backups;

/// <summary>
/// Sauvegarde complète des données du foyer (H6), au format JSON versionné. Elle ne contient ni les comptes
/// utilisateurs, ni les mots de passe, ni les secrets de double authentification : seuls leurs identifiants
/// apparaissent, comme auteurs ou propriétaires.
/// </summary>
/// <remarks>Les listes sont nullables pour que la validation signale un fichier incomplet au lieu de l'accepter vide.</remarks>
public sealed record BackupDocument(
    string? Format,
    int FormatVersion,
    DateTimeOffset ExportedAt,
    BackupSettings? Settings,
    List<BackupAccount?>? Accounts,
    List<BackupCategory?>? Categories,
    List<BackupPayee?>? Payees,
    List<BackupBudget?>? Budgets,
    List<BackupTransaction?>? Transactions,
    List<BackupRecurrence?>? Recurrences,
    List<BackupOccurrence?>? Occurrences,
    List<BackupImportProfile?>? ImportProfiles = null,
    List<BackupImportBatch?>? ImportBatches = null,
    List<BackupTag?>? Tags = null,
    List<BackupLabelRule?>? LabelRules = null,
    List<BackupReconciliation?>? Reconciliations = null,
    List<BackupAdvance?>? Advances = null,
    List<BackupPeriodBudget?>? PeriodBudgets = null,
    List<BackupProvision?>? Provisions = null,
    List<BackupTransactionChange?>? TransactionChanges = null,
    List<BackupScenario?>? Scenarios = null,
    List<BackupScenarioEvent?>? ScenarioEvents = null,
    List<BackupValuation?>? Valuations = null,
    List<BackupSavingsGoal?>? SavingsGoals = null,
    List<BackupLoan?>? Loans = null,
    List<BackupMemberShare?>? MemberShares = null,
    List<BackupSavedReport?>? SavedReports = null,
    List<BackupAttachment?>? Attachments = null,
    List<BackupChildcareDeclaration?>? ChildcareDeclarations = null,
    List<BackupSavingsRate?>? SavingsRates = null,
    List<BackupCardStatement?>? CardStatements = null,
    List<BackupAccountLogo?>? AccountLogos = null)
{
    public const string FormatName = "home-budget-backup";

    public const int CurrentVersion = 21;

    /// <summary>Version 1 : sans profils ni historique d'import (étapes 1 à 4), toujours restaurable.</summary>
    public const int MinVersion = 1;

    /// <summary>Version 2 : profils et historique d'import (étape 5), sans tags ni règles apprises.</summary>
    public const int ImportsVersion = 2;

    /// <summary>Version 3 : tags des lignes et règles apprises (étape 6).</summary>
    public const int TagsVersion = 3;

    /// <summary>Version 4 : rapprochements, avances, liens de remboursement et abonnements (étape 7).</summary>
    public const int ReconciliationsVersion = 4;

    /// <summary>Version 5 : budgets par période, provisions, historique des opérations, report au jour ouvré (étape 9).</summary>
    public const int ProvisionsVersion = 5;

    /// <summary>Version 6 : scénarios « et si… » et stratégie de prévision (étape 10).</summary>
    public const int ScenariosVersion = 6;

    /// <summary>Version 7 : valorisations, objectifs d'épargne et épargne de précaution (étape 11).</summary>
    public const int SavingsVersion = 7;

    /// <summary>Version 8 : crédits, répartition des dépenses communes et rapports enregistrés (étape 12).</summary>
    public const int SplitVersion = 8;

    /// <summary>
    /// Version 9 : description des pièces jointes (étape 14). Les fichiers eux-mêmes sont dans une archive ZIP à part
    /// (<c>GET /api/backups/attachments</c>), nommés par leur empreinte.
    /// </summary>
    public const int AttachmentsVersion = 9;

    /// <summary>Version 10 : report du reste par catégorie (D6) et mode enveloppes (D7) (étape 15).</summary>
    public const int EnvelopesVersion = 10;

    /// <summary>
    /// Version 11 : rôle des catégories et organismes de santé (P1, P2, P4), montant attendu des échéances (étape 16).
    /// Avant, le rôle est déduit du nom des catégories par défaut et l'attendu reprend le montant de la récurrence.
    /// </summary>
    public const int FamilyVersion = 11;

    /// <summary>Version 12 : déclarations Pajemploi mensuelles des salariés de la garde (P2 bis).</summary>
    public const int DeclarationsVersion = 12;

    /// <summary>Version 13 : taux de rémunération des livrets, passés et programmés (A9).</summary>
    public const int SavingsRatesVersion = 13;

    /// <summary>Version 14 : cartes à débit différé, leur compte courant, leurs jours d'arrêté et de débit, et leurs relevés (A10).</summary>
    public const int DeferredCardsVersion = 14;

    /// <summary>Version 15 : mode de paiement des opérations et des récurrences, numéro des chèques (B14, B15).</summary>
    public const int PaymentMethodsVersion = 15;

    /// <summary>Version 16 : ventilation des récurrences sur plusieurs catégories (E11).</summary>
    public const int RecurrenceLinesVersion = 16;

    /// <summary>
    /// Version 17 : lien de remboursement par ligne (B11), pour ventiler un remboursement sur plusieurs dépenses.
    /// Avant, le lien de l'opération est reporté sur toutes ses lignes.
    /// </summary>
    public const int LineReimbursementsVersion = 17;

    /// <summary>
    /// Version 18 : coordonnées bancaires et logo des comptes, documents rattachés à un compte (A11). Les fichiers des
    /// documents sont dans l'archive des pièces jointes, comme ceux des opérations.
    /// </summary>
    public const int BankDetailsVersion = 18;

    /// <summary>Version 19 : solde minimum et plafond des livrets (A12).</summary>
    public const int SavingsLimitsVersion = 19;

    /// <summary>Version 20 : mois budgétaire des opérations générées par une récurrence (R9). Avant, 0.</summary>
    public const int BudgetMonthVersion = 20;

    /// <summary>
    /// Version 21 : contrat des crédits (A13) : prêteur, référence, objet, TAEG, frais de dossier, compte de prélèvement et
    /// récurrence des mensualités. Avant, vides.
    /// </summary>
    public const int LoanContractVersion = 21;
}

/// <summary>Traçabilité (K2) et version de concurrence, conservées à la restauration.</summary>
public sealed record BackupAudit(DateTimeOffset CreatedAt, Guid? CreatedBy, DateTimeOffset UpdatedAt, Guid? UpdatedBy, int Version);

public sealed record BackupSettings(
    Guid Id,
    PeriodMode PeriodMode,
    int PeriodStartDay,
    decimal SafetyThreshold,
    bool ForecastIncludesIncome,
    int BudgetWarningPercent,
    int BudgetAlertPercent,
    bool DefaultCategoriesCreated,
    BackupAudit? Audit,
    ForecastStrategy ForecastStrategy = ForecastStrategy.Budget,
    int ForecastAverageMonths = HouseholdSettings.DefaultForecastAverageMonths,
    int EmergencyFundAverageMonths = HouseholdSettings.DefaultForecastAverageMonths,
    SplitMode SplitMode = SplitMode.Equal,
    string? EnvelopeSince = null);

public sealed record BackupAccount(
    Guid Id,
    string? Name,
    AccountType Type,
    decimal InitialBalance,
    DateOnly InitialDate,
    Guid? OwnerId,
    AccountVisibility Visibility,
    string? Color,
    string? Icon,
    bool IncludeInForecast,
    bool IncludeInNetWorth,
    decimal OverdraftThreshold,
    bool IsArchived,
    int SortOrder,
    BackupAudit? Audit,
    bool? IsEmergencyFund = null,
    Guid? HolderId = null,
    Guid? DebitAccountId = null,
    int? CardCutoffDay = null,
    int? CardDebitDay = null,
    string? BankName = null,
    string? BankHolderName = null,
    string? Iban = null,
    string? Bic = null,
    string? BankAddress = null,
    decimal? SavingsMinimumBalance = null,
    decimal? SavingsCeiling = null);

/// <summary>Logo d'un compte (A11), image JPEG, PNG ou WebP encodée en base 64.</summary>
public sealed record BackupAccountLogo(Guid AccountId, string? ContentType, byte[]? Content, DateTimeOffset UpdatedAt);

/// <summary>Conditions d'un crédit (A8).</summary>
public sealed record BackupLoan(
    Guid Id,
    Guid AccountId,
    decimal Principal,
    decimal AnnualRate,
    int DurationMonths,
    DateOnly FirstPaymentDate,
    decimal MonthlyInsurance,
    BackupAudit? Audit,
    string? Lender = null,
    string? Reference = null,
    string? Purpose = null,
    decimal? EffectiveRate = null,
    decimal Fees = 0,
    Guid? PaymentAccountId = null,
    Guid? RecurrenceId = null);

/// <summary>Relevé d'un cycle clôturé d'une carte à débit différé (A10), avec le virement qui le débite.</summary>
public sealed record BackupCardStatement(Guid Id, Guid AccountId, DateOnly CycleEnd, DateOnly DebitDate, decimal Amount, Guid? TransferId);

/// <summary>Taux de rémunération d'un livret à partir d'une date (A9).</summary>
public sealed record BackupSavingsRate(Guid Id, Guid AccountId, DateOnly EffectiveFrom, decimal AnnualRate, BackupAudit? Audit);

/// <summary>Part fixe d'un membre (K4) ; ignorée à la restauration si l'utilisateur n'existe pas sur l'instance.</summary>
public sealed record BackupMemberShare(Guid Id, Guid UserId, decimal Percent, BackupAudit? Audit, bool ExcludeFromSplit = false);

/// <summary>Rapport personnalisé enregistré (G8).</summary>
public sealed record BackupSavedReport(
    Guid Id,
    string? Name,
    ReportGroupBy GroupBy,
    ReportRange Range,
    DateOnly? From,
    DateOnly? To,
    List<Guid>? AccountIds,
    List<Guid>? CategoryIds,
    List<Guid>? PayeeIds,
    List<Guid>? TagIds,
    List<Domain.Categories.CategoryKind>? Kinds,
    bool IncludeTransfers,
    BackupAudit? Audit);

/// <summary>Déclaration Pajemploi d'un mois pour un salarié de la garde (P2 bis).</summary>
public sealed record BackupChildcareDeclaration(
    Guid Id,
    int Year,
    int Month,
    Guid PayeeId,
    int ActivityDays,
    decimal NormalHours,
    decimal ExtraHours,
    decimal OvertimeHours,
    decimal PaidLeaveDays,
    decimal? NetHourlyRate,
    decimal NetSalary,
    decimal MaintenanceAllowance,
    decimal MealAllowance,
    decimal MileageAllowance,
    decimal Advance,
    int LongCareDays,
    bool DisabledChildCare,
    bool IsContractEnd,
    DateOnly? ContractEndDate,
    decimal PrecariousnessAllowance,
    decimal PaidLeaveCompensation,
    decimal NoticeCompensation,
    decimal TerminationAllowance,
    decimal Contributions,
    decimal CoveredContributions,
    decimal CmgEntitlement,
    BackupAudit? Audit);

/// <summary>Valorisation d'un compte d'investissement (A7).</summary>
public sealed record BackupValuation(Guid Id, Guid AccountId, DateOnly Date, decimal Value, string? Note, BackupAudit? Audit);

/// <summary>Objectif d'épargne (J1).</summary>
public sealed record BackupSavingsGoal(
    Guid Id,
    string? Name,
    decimal TargetAmount,
    DateOnly? TargetDate,
    Guid? AccountId,
    Guid? CategoryId,
    DateOnly StartDate,
    string? Color,
    string? Icon,
    bool IsArchived,
    BackupAudit? Audit);

public sealed record BackupCategory(
    Guid Id, Guid? ParentId, string? Name, CategoryKind Kind, string? Color, string? Icon, int SortOrder, bool IsArchived, BackupAudit? Audit,
    bool ExcludeFromSplit = false,
    string? CarryOverSince = null,
    FamilyRole FamilyRole = FamilyRole.None);

public sealed record BackupPayee(Guid Id, string? Name, BackupAudit? Audit, Reimburser Reimburser = Reimburser.None);

public sealed record BackupBudget(Guid Id, Guid CategoryId, BudgetMode Mode, decimal Value, BackupAudit? Audit);

public sealed record BackupPeriodBudget(Guid Id, Guid CategoryId, string? PeriodKey, BudgetMode Mode, decimal Value, BackupAudit? Audit);

public sealed record BackupProvision(
    Guid Id, string? Label, Guid CategoryId, decimal Amount, DateOnly DueDate, bool IsAnnual, DateOnly StartDate, BackupAudit? Audit);

/// <summary>Modification d'une opération (B13). Le nom de l'auteur n'est pas sauvegardé : seul son identifiant.</summary>
/// <param name="Changes">Champs modifiés, au format JSON de l'historique (B13).</param>
public sealed record BackupTransactionChange(Guid Id, Guid TransactionId, DateTimeOffset At, Guid? UserId, string? Changes);

/// <summary>Pièce jointe d'une opération (B7) : description seule, le fichier est dans l'archive des pièces jointes.</summary>
/// <summary>Pièce jointe d'une opération (B7) ou, à partir de la v18, document d'un compte (A11) : l'un ou l'autre.</summary>
public sealed record BackupAttachment(
    Guid Id, Guid? TransactionId, string? FileName, string? ContentType, long Size, string? Sha256, BackupAudit? Audit, Guid? AccountId = null);

/// <summary>Scénario « et si… » (F5).</summary>
public sealed record BackupScenario(Guid Id, string? Name, bool IsActive, BackupAudit? Audit);

/// <summary>Événement fictif d'un scénario (F5).</summary>
public sealed record BackupScenarioEvent(
    Guid Id,
    Guid ScenarioId,
    string? Label,
    Guid AccountId,
    Guid? CategoryId,
    decimal Amount,
    DateOnly Date,
    ScenarioEventFrequency Frequency,
    DateOnly? EndDate,
    BackupAudit? Audit);

public sealed record BackupTransactionLine(Guid Id, Guid? CategoryId, decimal Amount, string? Memo, List<Guid>? TagIds = null, Guid? ReimbursesId = null);

public sealed record BackupTag(Guid Id, string? Name, BackupAudit? Audit);

public sealed record BackupLabelRule(Guid Id, string? Key, Guid? PayeeId, Guid? CategoryId, BackupAudit? Audit);

public sealed record BackupReconciliation(Guid Id, Guid AccountId, DateOnly Date, decimal StatementBalance, BackupAudit? Audit);

public sealed record BackupAdvance(Guid Id, string? Label, decimal ExpectedAmount, DateOnly Date, string? Notes, bool IsClosed, BackupAudit? Audit);

public sealed record BackupTransaction(
    Guid Id,
    Guid AccountId,
    DateOnly Date,
    Guid? PayeeId,
    string? Label,
    string? Notes,
    bool IsCleared,
    Guid? TransferId,
    List<BackupTransactionLine?>? Lines,
    BackupAudit? Audit,
    string? RawLabel = null,
    Guid? ImportBatchId = null,
    string? ImportHash = null,
    Guid? ReconciliationId = null,
    Guid? ReimbursesId = null,
    Guid? AdvanceId = null,
    DateOnly? ReferenceMonth = null,
    PaymentMethod? PaymentMethod = null,
    string? CheckNumber = null);

public sealed record BackupRecurrence(
    Guid Id,
    string? Label,
    Guid AccountId,
    Guid? ToAccountId,
    Guid? PayeeId,
    Guid? CategoryId,
    decimal Amount,
    string? Notes,
    RecurrenceMode Mode,
    DateOnly StartDate,
    FrequencyUnit Unit,
    int Interval,
    RecurrenceEnd End,
    DateOnly? EndDate,
    int? Count,
    bool IsInstallment,
    DateOnly GenerateFrom,
    BackupAudit? Audit,
    decimal Tolerance = 0,
    ToleranceUnit ToleranceUnit = ToleranceUnit.Amount,
    bool IsSubscription = false,
    BusinessDayShift BusinessDayShift = BusinessDayShift.None,
    PaymentMethod? PaymentMethod = null,
    List<BackupRecurrenceLine?>? Lines = null,
    int BudgetMonthOffset = 0);

/// <summary>Ligne de ventilation d'une récurrence (E11), absente avant la version 16.</summary>
public sealed record BackupRecurrenceLine(Guid Id, Guid? CategoryId, decimal Amount, string? Memo);

public sealed record BackupOccurrence(
    Guid Id,
    Guid RecurrenceId,
    int Index,
    DateOnly ScheduledDate,
    DateOnly DueDate,
    OccurrenceStatus Status,
    Guid? TransactionId,
    BackupAudit? Audit,
    decimal? ExpectedAmount = null);

public sealed record BackupImportProfile(
    Guid Id,
    string? Name,
    char Delimiter,
    string? DateFormat,
    char DecimalSeparator,
    int DateColumn,
    int LabelColumn,
    int? AmountColumn,
    int? DebitColumn,
    int? CreditColumn,
    BackupAudit? Audit);

public sealed record BackupImportBatch(
    Guid Id, Guid AccountId, string? FileName, ImportFormat Format, int Created, int Matched, int Duplicates, BackupAudit? Audit);

/// <summary>Nombre d'éléments restaurés, et nom de l'instantané fait juste avant.</summary>
/// <param name="MissingAttachmentFiles">Pièces jointes dont le fichier manque : importer ensuite l'archive des pièces jointes.</param>
public sealed record RestoreResultDto(
    int Accounts, int Categories, int Payees, int Budgets, int Transactions, int Recurrences, int Occurrences, string Snapshot,
    int Attachments = 0, int MissingAttachmentFiles = 0);
