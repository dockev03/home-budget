using HomeBudget.Api.Domain.Accounts;
using HomeBudget.Api.Domain.Recurrences;

namespace HomeBudget.Tests.Domain;

/// <summary>Suivi d'un prêt (A13) : prochaine mensualité, coût restant et concordance avec la récurrence des mensualités.</summary>
public sealed class LoanContractTests
{
    private static readonly Guid CreditAccount = Guid.NewGuid();
    private static readonly Guid PaymentAccount = Guid.NewGuid();

    // Crédit gratuit de 1 454 € en 24 mensualités, payables le 7 : 23 de 60,58 €, la dernière de 60,66 €.
    private static Loan FreeLoan() => new()
    {
        AccountId = CreditAccount,
        Principal = 1454m,
        AnnualRate = 0m,
        DurationMonths = 24,
        FirstPaymentDate = new DateOnly(2027, 1, 7),
        PaymentAccountId = PaymentAccount,
    };

    private static Recurrence Matching(Loan loan, LoanSchedule schedule, DateOnly generateFrom) => new()
    {
        Label = "Mensualité",
        AccountId = PaymentAccount,
        ToAccountId = CreditAccount,
        Amount = schedule.Payment + loan.MonthlyInsurance,
        StartDate = loan.FirstPaymentDate,
        End = RecurrenceEnd.AfterCount,
        Count = loan.DurationMonths,
        IsInstallment = true,
        GenerateFrom = generateFrom,
    };

    [Fact]
    public void A_free_loan_has_constant_installments_and_the_last_one_clears_the_principal()
    {
        var schedule = LoanSchedule.For(FreeLoan());

        schedule.Payment.ShouldBe(60.58m);
        schedule.Installments[^1].Payment.ShouldBe(60.66m);
        schedule.TotalInterest.ShouldBe(0m);
        schedule.EndDate.ShouldBe(new DateOnly(2028, 12, 7));
    }

    [Fact]
    public void Next_installment_and_remaining_cost_count_only_what_is_still_to_pay()
    {
        var schedule = LoanSchedule.Compute(12_000m, 3.875m, 48, new DateOnly(2026, 1, 5), 6.5m);

        // Le 5 mars, la mensualité du jour est payée : la suivante est celle d'avril.
        schedule.NextAfter(new DateOnly(2026, 3, 5))!.Value.Number.ShouldBe(4);
        schedule.NextAfter(new DateOnly(2025, 12, 31))!.Value.Number.ShouldBe(1);
        schedule.NextAfter(schedule.EndDate).ShouldBeNull();

        var after = new DateOnly(2026, 3, 5);
        schedule.RemainingCostAfter(after).ShouldBe(schedule.Installments.Skip(3).Sum(i => i.Interest + i.Insurance));
        schedule.RemainingCostAfter(new DateOnly(2025, 12, 31)).ShouldBe(schedule.TotalInterest + schedule.TotalInsurance);
        schedule.RemainingCostAfter(schedule.EndDate).ShouldBe(0m);
    }

    [Fact]
    public void A_recurrence_built_on_the_schedule_matches_the_loan()
    {
        var loan = FreeLoan();
        var schedule = LoanSchedule.For(loan);
        var today = new DateOnly(2027, 3, 10);

        LoanRecurrenceCheck.Issues(loan, schedule, Matching(loan, schedule, new DateOnly(2027, 4, 7)), today).ShouldBeEmpty();
    }

    [Fact]
    public void Gaps_between_the_recurrence_and_the_loan_are_reported()
    {
        var loan = FreeLoan();
        var schedule = LoanSchedule.For(loan);
        var today = new DateOnly(2027, 3, 10);

        var wrong = Matching(loan, schedule, new DateOnly(2027, 4, 7));
        wrong.Amount = 60m;
        wrong.AccountId = Guid.NewGuid();
        wrong.ToAccountId = null;
        var issues = LoanRecurrenceCheck.Issues(loan, schedule, wrong, today);
        issues.ShouldContain(i => i.Contains("pas un virement"));
        issues.ShouldContain(i => i.Contains("compte de prélèvement"));
        issues.ShouldContain(i => i.Contains("60,00 €") && i.Contains("60,58 €"));

        var endless = Matching(loan, schedule, new DateOnly(2027, 4, 7));
        endless.End = RecurrenceEnd.Never;
        endless.Count = null;
        endless.IsInstallment = false;
        LoanRecurrenceCheck.Issues(loan, schedule, endless, today).ShouldBe(["La récurrence n'a pas de fin : elle continuera après la dernière mensualité."]);

        var shorter = Matching(loan, schedule, new DateOnly(2027, 4, 7));
        shorter.Count = 12;
        LoanRecurrenceCheck.Issues(loan, schedule, shorter, today)
            .ShouldBe(["La récurrence prévoit encore 9 échéance(s), il reste 21 mensualité(s)."]);
    }
}
