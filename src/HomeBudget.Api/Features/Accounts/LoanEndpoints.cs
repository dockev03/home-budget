using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Domain.Recurrences;
using HomeBudget.Api.Features.Recurrences;
using HomeBudget.Api.Features.Transactions;
using HomeBudget.Api.Infrastructure;
using HomeBudget.Api.Infrastructure.Data;
using HomeBudget.Api.Infrastructure.Http;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Accounts;

using Account = HomeBudget.Api.Domain.Accounts.Account;

/// <summary>
/// Crédits (A8, A13) : conditions d'un compte de type crédit (capital, taux, durée, assurance) et de son contrat
/// (prêteur, référence, objet, TAEG, frais, compte de prélèvement), tableau d'amortissement, capital restant dû,
/// vue d'ensemble des prêts et récurrence des mensualités. Elles suivent la visibilité de leur compte (R8).
/// </summary>
public static class LoanEndpoints
{
    private const decimal MaxAmount = 999_999_999m;

    public static IEndpointRouteBuilder MapLoanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/accounts/{accountId:guid}/loan").WithTags("Accounts");

        group.MapGet("/", GetAsync)
            .Produces<LoanDto>().ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Conditions du crédit, synthèse et tableau d'amortissement (404 si le compte n'en a pas).");
        group.MapPut("/", SaveAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces<LoanDto>().ProducesValidationProblem().WithConcurrencyProblems()
            .WithSummary("Saisit ou modifie les conditions du crédit d'un compte de type crédit (If-Match requis pour une modification).");
        group.MapDelete("/", DeleteAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces(StatusCodes.Status204NoContent).WithConcurrencyProblems()
            .WithSummary("Supprime les conditions du crédit (If-Match requis).");
        group.MapPost("/recurrence", CreateRecurrenceAsync).RequireAuthorization(AuthorizationPolicies.Write)
            .Produces<LoanDto>().ProducesValidationProblem().WithConcurrencyProblems()
            .WithSummary(
                "Crée la récurrence des mensualités restantes : virement mensuel du compte de prélèvement vers le compte de crédit, "
                + "rattaché au crédit (If-Match requis).");

        app.MapGet("/api/loans", ListAsync).WithTags("Accounts")
            .Produces<LoanList>()
            .WithSummary("Vue d'ensemble des prêts (A13) : synthèse de chaque crédit saisi et totaux des prêts en cours.");

        return app;
    }

    /// <param name="Principal">Capital emprunté.</param>
    /// <param name="AnnualRate">Taux nominal annuel en pourcentage (4 décimales au plus).</param>
    /// <param name="DurationMonths">Nombre de mensualités (1 à 600).</param>
    /// <param name="FirstPaymentDate">Date de la première mensualité.</param>
    /// <param name="MonthlyInsurance">Assurance emprunteur par mensualité (0 par défaut).</param>
    /// <param name="Lender">Organisme prêteur.</param>
    /// <param name="Reference">Référence ou numéro du contrat.</param>
    /// <param name="Purpose">Objet du crédit.</param>
    /// <param name="EffectiveRate">TAEG indiqué au contrat, en pourcentage (4 décimales au plus).</param>
    /// <param name="Fees">Frais de dossier (0 par défaut).</param>
    /// <param name="PaymentAccountId">Compte courant de prélèvement des mensualités.</param>
    /// <param name="RecurrenceId">Récurrence existante qui porte les mensualités.</param>
    public sealed record LoanRequest(
        decimal Principal,
        decimal AnnualRate,
        int DurationMonths,
        DateOnly FirstPaymentDate,
        decimal MonthlyInsurance = 0,
        string? Lender = null,
        string? Reference = null,
        string? Purpose = null,
        decimal? EffectiveRate = null,
        decimal Fees = 0,
        Guid? PaymentAccountId = null,
        Guid? RecurrenceId = null);

    /// <param name="Payment">Mensualité hors assurance.</param>
    /// <param name="Remaining">Capital restant dû après la mensualité.</param>
    public sealed record LoanInstallmentDto(
        int Number, DateOnly Date, decimal Payment, decimal Interest, decimal Principal, decimal Insurance, decimal Remaining);

    /// <param name="Payment">Mensualité hors assurance.</param>
    /// <param name="PaymentWithInsurance">Mensualité assurance comprise.</param>
    /// <param name="TotalCost">Coût total du crédit : intérêts + assurance + frais de dossier.</param>
    /// <param name="RemainingPrincipal">Capital restant dû aujourd'hui.</param>
    /// <param name="PaidCount">Mensualités échues à ce jour.</param>
    /// <param name="NextPaymentDate">Date de la prochaine mensualité, null si le crédit est remboursé.</param>
    /// <param name="NextPaymentAmount">Montant de la prochaine mensualité, assurance comprise.</param>
    /// <param name="RemainingCost">Intérêts et assurance des mensualités qui restent à payer.</param>
    /// <param name="PaymentAccountName">Nom du compte de prélèvement, null s'il n'est pas visible.</param>
    /// <param name="RecurrenceLabel">Libellé de la récurrence des mensualités, null si aucune n'est rattachée.</param>
    /// <param name="RecurrenceIssues">Écarts entre la récurrence rattachée et le crédit ; vide s'ils concordent.</param>
    public sealed record LoanDto(
        Guid AccountId,
        decimal Principal,
        decimal AnnualRate,
        int DurationMonths,
        DateOnly FirstPaymentDate,
        decimal MonthlyInsurance,
        decimal Payment,
        decimal PaymentWithInsurance,
        decimal TotalInterest,
        decimal TotalInsurance,
        decimal TotalCost,
        DateOnly EndDate,
        decimal RemainingPrincipal,
        int PaidCount,
        List<LoanInstallmentDto> Schedule,
        int Version,
        string? Lender,
        string? Reference,
        string? Purpose,
        decimal? EffectiveRate,
        decimal Fees,
        DateOnly? NextPaymentDate,
        decimal? NextPaymentAmount,
        decimal RemainingCost,
        Guid? PaymentAccountId,
        string? PaymentAccountName,
        Guid? RecurrenceId,
        string? RecurrenceLabel,
        List<string> RecurrenceIssues);

    /// <summary>Synthèse d'un prêt pour la vue d'ensemble (A13), sans le tableau d'amortissement.</summary>
    public sealed record LoanOverviewDto(
        Guid AccountId,
        string AccountName,
        string? AccountColor,
        string? AccountIcon,
        bool IsArchived,
        string? Lender,
        string? Purpose,
        decimal Principal,
        decimal AnnualRate,
        decimal? EffectiveRate,
        decimal MonthlyInsurance,
        decimal PaymentWithInsurance,
        int DurationMonths,
        int PaidCount,
        DateOnly EndDate,
        DateOnly? NextPaymentDate,
        decimal? NextPaymentAmount,
        decimal RemainingPrincipal,
        decimal TotalInterest,
        decimal TotalInsurance,
        decimal Fees,
        decimal TotalCost,
        decimal RemainingCost,
        Guid? PaymentAccountId,
        string? PaymentAccountName,
        Guid? RecurrenceId,
        string? RecurrenceLabel,
        List<string> RecurrenceIssues);

    /// <param name="RemainingPrincipal">Capital restant dû de tous les prêts.</param>
    /// <param name="MonthlyPayments">Mensualités, assurance comprise, des prêts en cours.</param>
    /// <param name="RemainingCost">Intérêts et assurance qui restent à payer sur tous les prêts.</param>
    public sealed record LoanList(List<LoanOverviewDto> Items, decimal RemainingPrincipal, decimal MonthlyPayments, decimal RemainingCost);

    /// <summary>Capital restant dû aujourd'hui, par compte de crédit qui a des conditions saisies.</summary>
    public static async Task<Dictionary<Guid, decimal>> RemainingPrincipalsAsync(
        AppDbContext db, TimeProvider clock, IEnumerable<Guid> accountIds, CancellationToken ct = default)
    {
        var ids = accountIds.ToList();
        var today = Balances.Today(clock);
        var loans = await db.Loans.AsNoTracking().Where(l => ids.Contains(l.AccountId)).ToListAsync(ct);
        return loans.ToDictionary(l => l.AccountId, l => LoanSchedule.For(l).RemainingAt(today));
    }

    private static async Task<Ok<LoanList>> ListAsync(AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking().ToListAsync(ct);
        var context = await LoadContextAsync(db, loans, ct);
        var today = Balances.Today(clock);
        var items = new List<LoanOverviewDto>();
        foreach (var loan in loans)
        {
            if (!context.Accounts.TryGetValue(loan.AccountId, out var account))
            {
                continue;
            }
            var s = Summarize(loan, context, today);
            items.Add(new LoanOverviewDto(
                loan.AccountId, account.Name, account.Color, account.Icon, account.IsArchived, loan.Lender, loan.Purpose,
                loan.Principal, loan.AnnualRate, loan.EffectiveRate, loan.MonthlyInsurance, s.Schedule.Payment + loan.MonthlyInsurance,
                loan.DurationMonths, s.PaidCount, s.Schedule.EndDate, s.Next?.Date, s.NextAmount, s.RemainingPrincipal,
                s.Schedule.TotalInterest, s.Schedule.TotalInsurance, loan.Fees, s.TotalCost, s.RemainingCost,
                loan.PaymentAccountId, s.PaymentAccountName, s.RecurrenceId, s.RecurrenceLabel, s.Issues));
        }
        // Les prêts en cours d'abord, par prochaine échéance ; puis les prêts remboursés, du plus récent au plus ancien.
        items = [.. items
            .OrderBy(i => i.NextPaymentDate is null)
            .ThenBy(i => i.NextPaymentDate ?? DateOnly.MaxValue)
            .ThenByDescending(i => i.EndDate)
            .ThenBy(i => i.AccountName, StringComparer.CurrentCultureIgnoreCase)];
        var inProgress = items.Where(i => i.NextPaymentDate is not null).ToList();
        return TypedResults.Ok(new LoanList(
            items, items.Sum(i => i.RemainingPrincipal), inProgress.Sum(i => i.PaymentWithInsurance), items.Sum(i => i.RemainingCost)));
    }

    private static async Task<IResult> GetAsync(Guid accountId, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.AccountId == accountId, ct);
        return loan is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, loan, clock, ct));
    }

    private static async Task<IResult> SaveAsync(
        Guid accountId, LoanRequest request, HttpRequest http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct);
        if (account is null)
        {
            return TypedResults.NotFound();
        }
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.AccountId == accountId, ct);
        if (loan is not null && Concurrency.Check(http, loan) is { } precondition)
        {
            return precondition;
        }
        if (await ValidateAsync(request, account, loan, db, ct) is { } problem)
        {
            return problem;
        }
        if (loan is null)
        {
            loan = new Loan { AccountId = accountId };
            db.Loans.Add(loan);
        }
        loan.Principal = request.Principal;
        loan.AnnualRate = request.AnnualRate;
        loan.DurationMonths = request.DurationMonths;
        loan.FirstPaymentDate = request.FirstPaymentDate;
        loan.MonthlyInsurance = request.MonthlyInsurance;
        loan.Lender = Clean(request.Lender);
        loan.Reference = Clean(request.Reference);
        loan.Purpose = Clean(request.Purpose);
        loan.EffectiveRate = request.EffectiveRate;
        loan.Fees = request.Fees;
        loan.PaymentAccountId = request.PaymentAccountId;
        loan.RecurrenceId = request.RecurrenceId;
        return await db.TrySaveAsync(ct) ? TypedResults.Ok(await ToDtoAsync(db, loan, clock, ct)) : Concurrency.Conflict();
    }

    private static async Task<IResult> DeleteAsync(Guid accountId, HttpRequest http, AppDbContext db, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.AccountId == accountId, ct);
        if (loan is null)
        {
            return TypedResults.NotFound();
        }
        if (Concurrency.Check(http, loan) is { } precondition)
        {
            return precondition;
        }
        db.Loans.Remove(loan);
        return await db.TrySaveAsync(ct) ? TypedResults.NoContent() : Concurrency.Conflict();
    }

    /// <summary>
    /// Récurrence des mensualités (A13) : virement mensuel du compte de prélèvement vers le compte de crédit, du montant
    /// de la mensualité assurance comprise, calé sur le tableau d'amortissement (départ à la première mensualité, autant
    /// d'échéances que de mensualités, libellé numéroté « 3/24 »). Seules les mensualités à venir produisent des opérations ;
    /// la tolérance couvre l'écart de la dernière mensualité, qui solde le capital.
    /// </summary>
    private static async Task<IResult> CreateRecurrenceAsync(
        Guid accountId, HttpRequest http, AppDbContext db, TimeProvider clock, RecurrenceGenerator generator, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.AccountId == accountId, ct);
        if (loan is null)
        {
            return TypedResults.NotFound();
        }
        if (Concurrency.Check(http, loan) is { } precondition)
        {
            return precondition;
        }
        var account = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == accountId, ct);
        var today = Balances.Today(clock);
        var schedule = LoanSchedule.For(loan);
        var next = schedule.NextAfter(today);
        var errors = new Dictionary<string, string[]>();
        if (loan.RecurrenceId is { } linked && await db.Recurrences.IgnoreQueryFilters().AnyAsync(r => r.Id == linked, ct))
        {
            errors["recurrenceId"] = ["Une récurrence est déjà rattachée à ce crédit."];
        }
        if (next is null)
        {
            errors["recurrenceId"] = ["Ce crédit est remboursé : il ne reste aucune mensualité."];
        }
        if (loan.PaymentAccountId is not { } paymentAccountId)
        {
            errors["paymentAccountId"] = ["Choisissez d'abord le compte de prélèvement des mensualités."];
        }
        else if (next is { } first)
        {
            await TransactionValidation.CheckAccountAsync(db, paymentAccountId, first.Date, null, "paymentAccountId", errors);
            await TransactionValidation.CheckAccountAsync(db, accountId, first.Date, null, "accountId", errors);
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var lastGap = Math.Abs(schedule.Installments[^1].Payment - schedule.Payment);
        var recurrence = new Recurrence
        {
            Label = $"Mensualité {account.Name}",
            AccountId = loan.PaymentAccountId!.Value,
            ToAccountId = accountId,
            Amount = schedule.Payment + loan.MonthlyInsurance,
            Mode = RecurrenceMode.Automatic,
            StartDate = loan.FirstPaymentDate,
            Unit = FrequencyUnit.Month,
            Interval = 1,
            End = RecurrenceEnd.AfterCount,
            Count = loan.DurationMonths,
            IsInstallment = true,
            Tolerance = lastGap,
            ToleranceUnit = ToleranceUnit.Amount,
            // Les mensualités échues sont déjà payées (A8) : la récurrence ne génère que les suivantes.
            GenerateFrom = next!.Value.Date,
        };
        db.Recurrences.Add(recurrence);
        loan.RecurrenceId = recurrence.Id;
        if (!await db.TrySaveAsync(ct))
        {
            return Concurrency.Conflict();
        }
        await generator.RunAsync(recurrence.Id, ct);
        return TypedResults.Ok(await ToDtoAsync(db, loan, clock, ct));
    }

    private static async Task<IResult?> ValidateAsync(LoanRequest request, Account account, Loan? existing, AppDbContext db, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (account.Type != AccountType.Credit)
        {
            errors["accountId"] = ["Seuls les comptes de crédit ont des conditions de crédit."];
        }
        if (request.Principal <= 0 || request.Principal > MaxAmount || !TransactionValidation.HasCents(request.Principal))
        {
            errors["principal"] = ["Le capital est positif, avec 2 décimales au plus."];
        }
        if (!IsRate(request.AnnualRate))
        {
            errors["annualRate"] = [$"Le taux va de 0 à 100 %, avec {Loan.RateDecimals} décimales au plus."];
        }
        if (request.EffectiveRate is { } effectiveRate && !IsRate(effectiveRate))
        {
            errors["effectiveRate"] = [$"Le TAEG va de 0 à 100 %, avec {Loan.RateDecimals} décimales au plus."];
        }
        if (request.DurationMonths is < 1 or > Loan.MaxDurationMonths)
        {
            errors["durationMonths"] = [$"La durée va de 1 à {Loan.MaxDurationMonths} mois."];
        }
        if (request.MonthlyInsurance < 0 || request.MonthlyInsurance > MaxAmount || !TransactionValidation.HasCents(request.MonthlyInsurance))
        {
            errors["monthlyInsurance"] = ["L'assurance est positive ou nulle, avec 2 décimales au plus."];
        }
        if (request.Fees < 0 || request.Fees > MaxAmount || !TransactionValidation.HasCents(request.Fees))
        {
            errors["fees"] = ["Les frais sont positifs ou nuls, avec 2 décimales au plus."];
        }
        if (request.FirstPaymentDate < TransactionValidation.MinDate
            || request.FirstPaymentDate.AddMonths(Math.Clamp(request.DurationMonths, 1, Loan.MaxDurationMonths)) > TransactionValidation.MaxDate)
        {
            errors["firstPaymentDate"] = ["Date de première mensualité hors limites."];
        }
        CheckLength(request.Lender, Loan.LenderMaxLength, "lender", "Le prêteur", errors);
        CheckLength(request.Reference, Loan.ReferenceMaxLength, "reference", "La référence", errors);
        CheckLength(request.Purpose, Loan.PurposeMaxLength, "purpose", "L'objet", errors);
        if (request.PaymentAccountId is { } paymentAccountId && paymentAccountId != existing?.PaymentAccountId
            && (paymentAccountId == account.Id
                || !await db.Accounts.AnyAsync(a => a.Id == paymentAccountId && a.Type == AccountType.Checking, ct)))
        {
            errors["paymentAccountId"] = ["Le compte de prélèvement doit être un compte courant."];
        }
        if (request.RecurrenceId is { } recurrenceId && recurrenceId != existing?.RecurrenceId
            && !await db.Recurrences.AnyAsync(r => r.Id == recurrenceId, ct))
        {
            errors["recurrenceId"] = ["Récurrence introuvable."];
        }
        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors);
    }

    private static bool IsRate(decimal rate) => rate is >= 0 and <= 100 && decimal.Round(rate, Loan.RateDecimals) == rate;

    private static void CheckLength(string? value, int max, string field, string label, Dictionary<string, string[]> errors)
    {
        if (Clean(value) is { Length: var length } && length > max)
        {
            errors[field] = [$"{label} compte {max} caractères au plus."];
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Comptes et récurrences visibles dont la synthèse des prêts a besoin.</summary>
    private sealed record LoanContext(IReadOnlyDictionary<Guid, Account> Accounts, IReadOnlyDictionary<Guid, Recurrence> Recurrences);

    private static async Task<LoanContext> LoadContextAsync(AppDbContext db, IReadOnlyCollection<Loan> loans, CancellationToken ct)
    {
        var accountIds = loans.Select(l => l.AccountId).Concat(loans.Select(l => l.PaymentAccountId).OfType<Guid>()).Distinct().ToList();
        var recurrenceIds = loans.Select(l => l.RecurrenceId).OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var recurrences = await db.Recurrences.AsNoTracking().Include(r => r.Occurrences)
            .Where(r => recurrenceIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        return new LoanContext(accounts, recurrences);
    }

    private sealed record LoanSummary(
        LoanSchedule Schedule,
        int PaidCount,
        decimal RemainingPrincipal,
        LoanInstallment? Next,
        decimal? NextAmount,
        decimal TotalCost,
        decimal RemainingCost,
        string? PaymentAccountName,
        Guid? RecurrenceId,
        string? RecurrenceLabel,
        List<string> Issues);

    private static LoanSummary Summarize(Loan loan, LoanContext context, DateOnly today)
    {
        var schedule = LoanSchedule.For(loan);
        var next = schedule.NextAfter(today);
        var paymentAccount = loan.PaymentAccountId is { } paymentId ? context.Accounts.GetValueOrDefault(paymentId) : null;
        // Une récurrence invisible (R8) ou supprimée n'est pas montrée.
        var recurrence = loan.RecurrenceId is { } recurrenceId ? context.Recurrences.GetValueOrDefault(recurrenceId) : null;
        var issues = recurrence is null ? [] : LoanRecurrenceCheck.Issues(loan, schedule, recurrence, today).ToList();
        return new LoanSummary(
            schedule,
            schedule.PaidCountAt(today),
            schedule.RemainingAt(today),
            next,
            next is { } n ? n.Payment + n.Insurance : null,
            schedule.TotalInterest + schedule.TotalInsurance + loan.Fees,
            schedule.RemainingCostAfter(today),
            paymentAccount?.Name,
            recurrence?.Id,
            recurrence?.Label,
            issues);
    }

    private static async Task<LoanDto> ToDtoAsync(AppDbContext db, Loan loan, TimeProvider clock, CancellationToken ct)
    {
        var s = Summarize(loan, await LoadContextAsync(db, [loan], ct), Balances.Today(clock));
        return new LoanDto(
            loan.AccountId, loan.Principal, loan.AnnualRate, loan.DurationMonths, loan.FirstPaymentDate, loan.MonthlyInsurance,
            s.Schedule.Payment, s.Schedule.Payment + loan.MonthlyInsurance, s.Schedule.TotalInterest, s.Schedule.TotalInsurance,
            s.TotalCost, s.Schedule.EndDate, s.RemainingPrincipal, s.PaidCount,
            [.. s.Schedule.Installments.Select(i => new LoanInstallmentDto(i.Number, i.Date, i.Payment, i.Interest, i.Principal, i.Insurance, i.Remaining))],
            loan.Version,
            loan.Lender, loan.Reference, loan.Purpose, loan.EffectiveRate, loan.Fees,
            s.Next?.Date, s.NextAmount, s.RemainingCost,
            loan.PaymentAccountId, s.PaymentAccountName, s.RecurrenceId, s.RecurrenceLabel, s.Issues);
    }
}
