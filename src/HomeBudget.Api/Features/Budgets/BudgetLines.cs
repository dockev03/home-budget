using HomeBudget.Api.Domain.Periods;
using HomeBudget.Api.Infrastructure.Data;

using Microsoft.EntityFrameworkCore;

namespace HomeBudget.Api.Features.Budgets;

/// <summary>Ligne d'opération vue par le budget : avec sa date budgétaire (R9).</summary>
internal sealed class BudgetLine
{
    public Guid LineId { get; init; }

    public Guid TransactionId { get; init; }

    public Guid? CategoryId { get; init; }

    public decimal Amount { get; init; }

    public Guid AccountId { get; init; }

    public Guid? PayeeId { get; init; }

    public bool IsTransfer { get; init; }

    /// <summary>Date de l'opération (relevé).</summary>
    public DateOnly Date { get; init; }

    /// <summary>
    /// Date budgétaire (R9) : la date de l'opération, ou le 1er jour de la période de son mois budgétaire.
    /// C'est elle qui place l'opération dans une période pour le budget, le réalisé et les rapports.
    /// </summary>
    public DateOnly BudgetDate { get; init; }
}

internal static class BudgetLineQueries
{
    /// <summary>
    /// Lignes d'opérations avec leur date budgétaire (R9), calculée en SQL comme <see cref="PeriodCalculator.BudgetDate"/>.
    /// </summary>
    public static IQueryable<BudgetLine> BudgetLines(this AppDbContext db, PeriodCalculator calculator)
    {
        var (months, days) = (calculator.AnchorMonths, calculator.AnchorDays);
        return db.TransactionLines.AsNoTracking()
            .Join(db.Transactions, l => l.TransactionId, t => t.Id, (l, t) => new BudgetLine
            {
                LineId = l.Id,
                TransactionId = t.Id,
                CategoryId = l.CategoryId,
                Amount = l.Amount,
                AccountId = t.AccountId,
                PayeeId = t.PayeeId,
                IsTransfer = t.TransferId != null,
                Date = t.Date,
                BudgetDate = t.ReferenceMonth == null ? t.Date : t.ReferenceMonth.Value.AddMonths(months).AddDays(days),
            });
    }
}
