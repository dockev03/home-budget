using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Domain.Audit;
using HomeBudget.Api.Domain.Users;
using HomeBudget.Api.Infrastructure;
using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Api.Infrastructure.Http;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Accounts;

using Account = HomeBudget.Api.Domain.Accounts.Account;

/// <summary>
/// Comptes du foyer (A1, A2, A3, A6), épargne de précaution (J3), titulaire pour la répartition (K4) et cartes à débit
/// différé (A10).
/// </summary>
public static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/accounts").WithTags("Accounts");

        group.MapGet("/", ListAsync)
            .WithSummary("Comptes avec leur solde, et patrimoine net.");
        group.MapGet("/{id:guid}", GetAsync)
            .WithSummary("Un compte avec son solde.");
        group.MapPost("/", CreateAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .WithSummary("Crée un compte.");
        group.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces<AccountDto>().ProducesValidationProblem().WithConcurrencyProblems()
            .WithSummary("Modifie un compte (If-Match requis). L'archivage passe par isArchived.");
        group.MapDelete("/{id:guid}", DeleteAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces(StatusCodes.Status204NoContent).WithConcurrencyProblems()
            .WithSummary("Supprime un compte sans opération (If-Match requis) ; sinon, l'archiver.");

        return app;
    }

    public sealed record AccountRequest(
        [property: Required, StringLength(100, MinimumLength = 1)] string Name,
        AccountType Type,
        [property: Range(-999_999_999, 999_999_999)] decimal InitialBalance,
        DateOnly InitialDate,
        [property: StringLength(16)] string? Color,
        [property: StringLength(40)] string? Icon,
        bool? IncludeInForecast,
        bool? IncludeInNetWorth,
        [property: Range(-999_999_999, 999_999_999)] decimal? OverdraftThreshold,
        bool? IsArchived,
        int? SortOrder,
        bool? IsPrivate = null,
        bool? IsEmergencyFund = null,
        Guid? HolderId = null,
        Guid? DebitAccountId = null,
        [property: Range(DeferredCardCycle.MinDay, DeferredCardCycle.MaxDay)] int? CardCutoffDay = null,
        [property: Range(DeferredCardCycle.MinDay, DeferredCardCycle.MaxDay)] int? CardDebitDay = null,
        [property: Range(0, 999_999_999)] decimal? SavingsMinimumBalance = null,
        [property: Range(0, 999_999_999)] decimal? SavingsCeiling = null);

    /// <param name="HolderId">Titulaire d'un compte partagé (K4) ; null pour un compte joint ou privé.</param>
    /// <param name="RemainingPrincipal">Capital restant dû aujourd'hui d'un compte de crédit dont les conditions sont saisies (A8).</param>
    /// <param name="SavingsRate">Taux du jour d'un compte d'épargne qui a au moins un taux saisi (A9).</param>
    /// <param name="InterestEarned">Intérêts acquis depuis le 1er janvier par ce compte d'épargne, à titre indicatif (A9).</param>
    /// <param name="DebitAccountId">Carte à débit différé (A10) : compte courant débité chaque mois.</param>
    /// <param name="CardCutoffDay">Carte à débit différé : jour d'arrêté (31 = fin de mois).</param>
    /// <param name="CardDebitDay">Carte à débit différé : jour du débit, le premier qui suit l'arrêté.</param>
    /// <param name="NextDebitDate">Carte à débit différé : date du prochain débit sur le compte courant.</param>
    /// <param name="NextDebitAmount">Carte à débit différé : montant du prochain débit, à ce jour.</param>
    /// <param name="DeferredCardBalance">
    /// Compte courant auquel des cartes à débit différé sont rattachées : leur encours à ce jour (négatif), pas encore débité.
    /// </param>
    /// <param name="AvailableBalance">Même compte : solde réel diminué de l'encours de ses cartes (solde disponible).</param>
    /// <param name="BankName">Nom de la banque (A11).</param>
    /// <param name="IbanLast4">Quatre derniers caractères de l'IBAN (A11) ; l'IBAN complet est servi par /bank.</param>
    /// <param name="LogoUpdatedAt">Date du logo du compte (A11), null sans logo : ajoutée à son adresse (v).</param>
    /// <param name="SavingsMinimumBalance">Livret (A12) : solde minimum à conserver.</param>
    /// <param name="SavingsCeiling">Livret (A12) : plafond des versements, hors intérêts.</param>
    /// <param name="CeilingRemaining">
    /// Livret avec plafond (A12) : versements encore possibles aujourd'hui, plafond moins solde réel, jamais négatif.
    /// </param>
    public sealed record AccountDto(
        Guid Id,
        string Name,
        AccountType Type,
        decimal InitialBalance,
        DateOnly InitialDate,
        string? Color,
        string? Icon,
        bool IncludeInForecast,
        bool IncludeInNetWorth,
        decimal OverdraftThreshold,
        bool IsArchived,
        int SortOrder,
        decimal Balance,
        decimal FutureBalance,
        int Version,
        bool IsPrivate,
        Guid? OwnerId,
        bool IsEmergencyFund,
        Guid? HolderId,
        decimal? RemainingPrincipal,
        decimal? SavingsRate,
        decimal? InterestEarned,
        Guid? DebitAccountId,
        int? CardCutoffDay,
        int? CardDebitDay,
        DateOnly? NextDebitDate,
        decimal? NextDebitAmount,
        decimal? DeferredCardBalance,
        decimal? AvailableBalance,
        string? BankName,
        string? IbanLast4,
        DateTimeOffset? LogoUpdatedAt,
        decimal? SavingsMinimumBalance,
        decimal? SavingsCeiling,
        decimal? CeilingRemaining);

    public sealed record AccountList(IReadOnlyList<AccountDto> Items, decimal NetWorth);

    private static async Task<Ok<AccountList>> ListAsync(AppDbContext db, TimeProvider clock, bool? includeArchived)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => includeArchived == true || !a.IsArchived)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .ToListAsync();
        var balances = await Balances.ComputeAsync(db, clock, accounts);
        var loans = await LoanEndpoints.RemainingPrincipalsAsync(db, clock, accounts.Select(a => a.Id));
        var savings = await SavingsInterestEndpoints.SummariesAsync(db, clock, accounts);
        var cards = await CardsAsync(db, clock, accounts);
        var logos = await LogosAsync(db, accounts.Select(a => a.Id));
        var items = accounts.Select(a => ToDto(a, balances, loans, savings, cards, logos)).ToList();
        var netWorth = items.Where(a => a.IncludeInNetWorth && !a.IsArchived).Sum(a => a.Balance);
        return TypedResults.Ok(new AccountList(items, netWorth));
    }

    private static async Task<Results<Ok<AccountDto>, NotFound>> GetAsync(Guid id, AppDbContext db, TimeProvider clock)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (account is null)
        {
            return TypedResults.NotFound();
        }
        return TypedResults.Ok(await ToDtoAsync(account, db, clock));
    }

    private static async Task<Results<Created<AccountDto>, ValidationProblem>> CreateAsync(
        AccountRequest request, AppDbContext db, TimeProvider clock, DeferredCardDebits debits)
    {
        if (await ValidateAsync(request, db, null) is { } problem)
        {
            return problem;
        }
        var account = new Account { Name = request.Name.Trim() };
        Apply(account, request);
        // Une carte à débit différé entre dans la prévision avec son compte courant : la prévision porte alors sur le
        // solde disponible (A10).
        account.IncludeInForecast = request.IncludeInForecast ?? request.Type is AccountType.Checking or AccountType.DeferredCard;
        account.IsEmergencyFund = request.IsEmergencyFund ?? request.Type == AccountType.Savings;
        account.SortOrder = request.SortOrder ?? (await db.Accounts.MaxAsync(a => (int?)a.SortOrder) ?? -1) + 1;
        if (request.IsPrivate == true)
        {
            account.Visibility = AccountVisibility.Private;
            account.OwnerId = db.ViewerId;
        }
        ApplyHolder(account, request);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        await debits.RunAsync(account.Id);
        return TypedResults.Created($"/api/accounts/{account.Id}", await ToDtoAsync(account, db, clock));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, AccountRequest request, HttpRequest http, AppDbContext db, TimeProvider clock, ClaimsPrincipal principal, AuditTrail audit,
        DeferredCardDebits debits)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id);
        if (account is null)
        {
            return TypedResults.NotFound();
        }
        if (Concurrency.Check(http, account) is { } precondition)
        {
            return precondition;
        }
        if (await ValidateAsync(request, db, account) is { } problem)
        {
            return problem;
        }
        var isPrivate = account.Visibility == AccountVisibility.Private;
        if (request.IsPrivate is { } wanted && wanted != isPrivate)
        {
            // Rendre un compte partagé privé le retire aux autres membres : réservé à son auteur et aux administrateurs.
            if (wanted && account.CreatedBy != db.ViewerId && !principal.IsInRole(Roles.Admin))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["isPrivate"] = ["Seul l'auteur du compte ou un administrateur peut le rendre privé."],
                });
            }
            account.Visibility = wanted ? AccountVisibility.Private : AccountVisibility.Shared;
            account.OwnerId = wanted ? db.ViewerId : null;
            audit.Add(AuditAction.AccountVisibilityChanged, "Account", account.Id, wanted ? "Compte rendu privé." : "Compte partagé.");
        }
        account.Name = request.Name.Trim();
        Apply(account, request);
        account.IncludeInForecast = request.IncludeInForecast ?? account.IncludeInForecast;
        account.IsEmergencyFund = request.IsEmergencyFund ?? account.IsEmergencyFund;
        account.SortOrder = request.SortOrder ?? account.SortOrder;
        ApplyHolder(account, request);
        if (!await db.TrySaveAsync())
        {
            return Concurrency.Conflict();
        }
        await debits.RunAsync(account.Id);
        return TypedResults.Ok(await ToDtoAsync(account, db, clock));
    }

    private static async Task<IResult> DeleteAsync(Guid id, HttpRequest http, AppDbContext db)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id);
        if (account is null)
        {
            return TypedResults.NotFound();
        }
        if (Concurrency.Check(http, account) is { } precondition)
        {
            return precondition;
        }
        if (await db.Transactions.AnyAsync(t => t.AccountId == id))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Ce compte contient des opérations.",
                detail: "Archivez-le plutôt : il sera masqué et son historique conservé.");
        }
        if (await db.Recurrences.IgnoreQueryFilters().AnyAsync(r => r.AccountId == id || r.ToAccountId == id))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Ce compte a des récurrences.",
                detail: "Supprimez d'abord ses récurrences, ou archivez le compte.");
        }
        if (await db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.DebitAccountId == id))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Des cartes à débit différé sont rattachées à ce compte.",
                detail: "Rattachez-les d'abord à un autre compte, ou archivez le compte.");
        }
        if (await db.SavingsGoals.IgnoreQueryFilters().AnyAsync(g => g.AccountId == id))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Ce compte est rattaché à un objectif d'épargne.",
                detail: "Supprimez d'abord l'objectif, ou archivez le compte.");
        }
        db.Accounts.Remove(account);
        return await db.TrySaveAsync() ? TypedResults.NoContent() : Concurrency.Conflict();
    }

    private static void Apply(Account account, AccountRequest request)
    {
        account.Type = request.Type;
        account.InitialBalance = request.InitialBalance;
        account.InitialDate = request.InitialDate;
        account.Color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim();
        account.Icon = string.IsNullOrWhiteSpace(request.Icon) ? null : request.Icon.Trim();
        account.IncludeInNetWorth = request.IncludeInNetWorth ?? account.IncludeInNetWorth;
        account.OverdraftThreshold = request.OverdraftThreshold ?? account.OverdraftThreshold;
        account.IsArchived = request.IsArchived ?? account.IsArchived;
        var isCard = request.Type == AccountType.DeferredCard;
        account.DebitAccountId = isCard ? request.DebitAccountId : null;
        account.CardCutoffDay = isCard ? request.CardCutoffDay : null;
        account.CardDebitDay = isCard ? request.CardDebitDay : null;
        var isSavings = request.Type == AccountType.Savings;
        account.SavingsMinimumBalance = isSavings ? request.SavingsMinimumBalance : null;
        account.SavingsCeiling = isSavings ? request.SavingsCeiling : null;
    }

    /// <summary>Un compte privé n'a pas de titulaire : il est déjà à son propriétaire, et hors de la répartition (K4, R8).</summary>
    private static void ApplyHolder(Account account, AccountRequest request) =>
        account.HolderId = account.Visibility == AccountVisibility.Private ? null : request.HolderId;

    private static async Task<ValidationProblem?> ValidateAsync(AccountRequest request, AppDbContext db, Account? existing)
    {
        var errors = new Dictionary<string, string[]>();
        if (decimal.Round(request.InitialBalance, 2) != request.InitialBalance)
        {
            errors["initialBalance"] = ["Le montant a au plus 2 décimales."];
        }
        var name = request.Name.Trim();
        var names = await db.Accounts.Where(a => existing == null || a.Id != existing.Id).Select(a => a.Name).ToListAsync();
        if (names.Any(n => string.Equals(n, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            errors["name"] = ["Un compte porte déjà ce nom."];
        }
        if (existing is not null && existing.Type == AccountType.Investment && request.Type != AccountType.Investment
            && await db.AccountValuations.AnyAsync(v => v.AccountId == existing.Id))
        {
            errors["type"] = ["Ce compte a des valorisations : supprimez-les avant de changer son type."];
        }
        if (existing is not null && existing.Type == AccountType.Credit && request.Type != AccountType.Credit
            && await db.Loans.AnyAsync(l => l.AccountId == existing.Id))
        {
            errors["type"] = ["Ce compte a des conditions de crédit : supprimez-les avant de changer son type."];
        }
        if (existing is not null && existing.Type == AccountType.Savings && request.Type != AccountType.Savings
            && await db.SavingsRates.AnyAsync(r => r.AccountId == existing.Id))
        {
            errors["type"] = ["Ce compte a des taux de rémunération : supprimez-les avant de changer son type."];
        }
        if (request.Type == AccountType.DeferredCard)
        {
            await ValidateCardAsync(request, db, existing, errors);
        }
        if (existing is not null && existing.Type == AccountType.DeferredCard && request.Type != AccountType.DeferredCard
            && await db.CardStatements.AnyAsync(s => s.AccountId == existing.Id))
        {
            errors["type"] = ["Cette carte a des relevés : supprimez leurs débits ou archivez-la plutôt que de changer son type."];
        }
        if (existing is not null && existing.Type == AccountType.Checking && request.Type != AccountType.Checking
            && await db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.DebitAccountId == existing.Id))
        {
            errors["type"] = ["Des cartes à débit différé sont rattachées à ce compte courant."];
        }
        ValidateSavingsLimits(request, errors);
        if (request.HolderId is { } holderId && holderId != existing?.HolderId && !await db.Users.AnyAsync(u => u.Id == holderId && u.IsActive))
        {
            errors["holderId"] = ["Titulaire inconnu ou désactivé."];
        }
        if (existing is not null && request.InitialDate > existing.InitialDate
            && await db.Transactions.AnyAsync(t => t.AccountId == existing.Id && t.Date < request.InitialDate))
        {
            errors["initialDate"] = ["Des opérations sont antérieures à cette date."];
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }

    /// <summary>Livret (A12) : minimum et plafond réservés à l'épargne, en centimes, minimum au plus égal au plafond.</summary>
    private static void ValidateSavingsLimits(AccountRequest request, Dictionary<string, string[]> errors)
    {
        if (request.Type != AccountType.Savings)
        {
            if (request.SavingsMinimumBalance is not null || request.SavingsCeiling is not null)
            {
                errors["savingsCeiling"] = ["Seul un compte d'épargne a un solde minimum et un plafond."];
            }
            return;
        }
        if (request.SavingsMinimumBalance is { } minimum && decimal.Round(minimum, 2) != minimum)
        {
            errors["savingsMinimumBalance"] = ["Le montant a au plus 2 décimales."];
        }
        if (request.SavingsCeiling is { } ceiling)
        {
            if (decimal.Round(ceiling, 2) != ceiling)
            {
                errors["savingsCeiling"] = ["Le montant a au plus 2 décimales."];
            }
            else if (ceiling == 0)
            {
                errors["savingsCeiling"] = ["Le plafond doit être positif ; laissez-le vide s'il n'y en a pas."];
            }
            else if (request.SavingsMinimumBalance is { } min && min > ceiling)
            {
                errors["savingsMinimumBalance"] = ["Le solde minimum dépasse le plafond."];
            }
        }
    }

    /// <summary>Carte à débit différé (A10) : compte courant de type courant, visible, distinct, et jours valides.</summary>
    private static async Task ValidateCardAsync(AccountRequest request, AppDbContext db, Account? existing, Dictionary<string, string[]> errors)
    {
        if (request.DebitAccountId is not { } debitAccountId)
        {
            errors["debitAccountId"] = ["Choisissez le compte courant débité chaque mois."];
        }
        else if (debitAccountId == existing?.Id
            || !await db.Accounts.AnyAsync(a => a.Id == debitAccountId && a.Type == AccountType.Checking))
        {
            errors["debitAccountId"] = ["Le compte débité doit être un compte courant."];
        }
        if (request.CardCutoffDay is null)
        {
            errors["cardCutoffDay"] = ["Indiquez le jour d'arrêté du relevé de la carte."];
        }
        if (request.CardDebitDay is null)
        {
            errors["cardDebitDay"] = ["Indiquez le jour du débit sur le compte courant."];
        }
    }

    /// <summary>Prochain débit des cartes, et encours des cartes de chaque compte courant (A10).</summary>
    private sealed record CardSummaries(
        IReadOnlyDictionary<Guid, CardStatementEndpoints.NextDebit> NextDebits, IReadOnlyDictionary<Guid, decimal> PendingByDebitAccount);

    private static async Task<CardSummaries> CardsAsync(AppDbContext db, TimeProvider clock, IReadOnlyCollection<Account> accounts)
    {
        var ids = accounts.Select(a => a.Id).ToList();
        var cards = await db.Accounts.AsNoTracking()
            .Where(a => a.Type == AccountType.DeferredCard && a.DebitAccountId != null && ids.Contains(a.DebitAccountId.Value))
            .ToListAsync();
        var balances = await Balances.ComputeAsync(db, clock, cards);
        var pending = cards.GroupBy(c => c.DebitAccountId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(c => balances.GetValueOrDefault(c.Id).Current));
        return new CardSummaries(await CardStatementEndpoints.NextDebitsAsync(db, clock, accounts), pending);
    }

    private static async Task<AccountDto> ToDtoAsync(Account account, AppDbContext db, TimeProvider clock) =>
        ToDto(
            account,
            await Balances.ComputeAsync(db, clock, [account]),
            await LoanEndpoints.RemainingPrincipalsAsync(db, clock, [account.Id]),
            await SavingsInterestEndpoints.SummariesAsync(db, clock, [account]),
            await CardsAsync(db, clock, [account]),
            await LogosAsync(db, [account.Id]));

    /// <summary>Date du logo de chaque compte qui en a un (A11), sans charger les images.</summary>
    private static async Task<Dictionary<Guid, DateTimeOffset>> LogosAsync(AppDbContext db, IEnumerable<Guid> accountIds)
    {
        var ids = accountIds.ToList();
        return await db.AccountLogos.AsNoTracking()
            .Where(l => ids.Contains(l.AccountId))
            .Select(l => new { l.AccountId, l.UpdatedAt })
            .ToDictionaryAsync(l => l.AccountId, l => l.UpdatedAt);
    }

    private static AccountDto ToDto(
        Account a,
        IReadOnlyDictionary<Guid, Balances.AccountBalance> balances,
        IReadOnlyDictionary<Guid, decimal> loans,
        IReadOnlyDictionary<Guid, (decimal Rate, decimal Earned)> savings,
        CardSummaries cards,
        IReadOnlyDictionary<Guid, DateTimeOffset> logos)
    {
        var balance = balances.GetValueOrDefault(a.Id);
        var hasSavings = savings.TryGetValue(a.Id, out var saving);
        var hasNextDebit = cards.NextDebits.TryGetValue(a.Id, out var nextDebit);
        var hasCards = cards.PendingByDebitAccount.TryGetValue(a.Id, out var pending);
        return new AccountDto(
            a.Id, a.Name, a.Type, a.InitialBalance, a.InitialDate, a.Color, a.Icon, a.IncludeInForecast,
            a.IncludeInNetWorth, a.OverdraftThreshold, a.IsArchived, a.SortOrder,
            balance.Current, balance.Future, a.Version,
            a.Visibility == AccountVisibility.Private, a.OwnerId, a.IsEmergencyFund, a.HolderId,
            loans.TryGetValue(a.Id, out var remaining) ? remaining : null,
            hasSavings ? saving.Rate : null,
            hasSavings ? saving.Earned : null,
            a.DebitAccountId,
            a.CardCutoffDay,
            a.CardDebitDay,
            hasNextDebit ? nextDebit.Date : null,
            hasNextDebit ? nextDebit.Amount : null,
            hasCards ? pending : null,
            hasCards ? balance.Current + pending : null,
            a.BankName,
            BankDetails.Last4(a.Iban),
            logos.TryGetValue(a.Id, out var logo) ? logo : null,
            a.SavingsMinimumBalance,
            a.SavingsCeiling,
            a.SavingsCeiling is { } ceiling ? Math.Max(0, ceiling - balance.Current) : null);
    }
}
