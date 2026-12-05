using System.Globalization;

using HomeBudget.Api.Domain.Recurrences;

namespace HomeBudget.Api.Domain.Accounts;

/// <summary>
/// Concordance d'un crédit et de la récurrence qui porte ses mensualités (A13), fonction pure : la récurrence doit
/// verser sur le compte de crédit depuis le compte de prélèvement, du montant de la mensualité assurance comprise
/// (à sa tolérance près, qui couvre la dernière mensualité arrondie), autant de fois qu'il reste de mensualités.
/// </summary>
public static class LoanRecurrenceCheck
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Écarts constatés, en clair ; vide si la récurrence correspond au crédit.</summary>
    public static IReadOnlyList<string> Issues(Loan loan, LoanSchedule schedule, Recurrence recurrence, DateOnly today)
    {
        var issues = new List<string>();
        if (recurrence.ToAccountId != loan.AccountId)
        {
            issues.Add("La récurrence n'est pas un virement vers ce compte de crédit.");
        }
        if (loan.PaymentAccountId is { } paymentAccountId && recurrence.AccountId != paymentAccountId)
        {
            issues.Add("La récurrence part d'un autre compte que le compte de prélèvement.");
        }
        var payment = schedule.Payment + loan.MonthlyInsurance;
        if (Math.Abs(recurrence.Amount) != payment)
        {
            issues.Add(string.Create(
                French, $"Montant de la récurrence ({Math.Abs(recurrence.Amount):N2} €) différent de la mensualité ({payment:N2} €)."));
        }
        var remainingInstallments = schedule.Installments.Count(i => i.Date > today);
        // Au-delà d'un an après la dernière mensualité, une récurrence sans fin compte forcément trop d'échéances.
        var until = schedule.EndDate.AddYears(1);
        var remainingOccurrences = RecurrenceSchedule.Remaining(recurrence.Rule, recurrence.GenerateFrom, recurrence.States, until)
            .Count(o => o.Date > today);
        if (remainingOccurrences != remainingInstallments)
        {
            issues.Add(recurrence.End == RecurrenceEnd.Never
                ? "La récurrence n'a pas de fin : elle continuera après la dernière mensualité."
                : $"La récurrence prévoit encore {remainingOccurrences} échéance(s), il reste {remainingInstallments} mensualité(s).");
        }
        return issues;
    }
}
