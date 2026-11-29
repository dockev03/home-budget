using HomeBudget.Api.Domain.Accounts;

namespace HomeBudget.Tests.Domain;

/// <summary>Cycles et relevés d'une carte à débit différé (A10).</summary>
public sealed class DeferredCardTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    [Theory]
    // Arrêté en fin de mois (31), débit le 5 du mois suivant.
    [InlineData(31, 5, "2026-11-12", "2026-11-30", "2026-11-01", "2026-12-05")]
    [InlineData(31, 5, "2026-02-28", "2026-02-28", "2026-02-01", "2026-03-05")]
    // Arrêté le 25 : un achat du 26 passe au cycle suivant ; débit le 30 du même mois.
    [InlineData(25, 30, "2026-11-25", "2026-11-25", "2026-10-26", "2026-11-30")]
    [InlineData(25, 30, "2026-11-26", "2026-12-25", "2026-11-26", "2026-12-30")]
    // Débit le 31 un mois de 30 jours : le dernier jour du mois ; jour de débit égal à l'arrêté : le mois suivant.
    [InlineData(15, 31, "2026-11-10", "2026-11-15", "2026-10-16", "2026-11-30")]
    [InlineData(10, 10, "2026-11-10", "2026-11-10", "2026-10-11", "2026-12-10")]
    public void Cycle_ends_at_the_next_cutoff_and_is_debited_on_the_first_debit_day_after_it(
        int cutoff, int debit, string date, string end, string start, string debitDate)
    {
        var cycle = new DeferredCardCycle(cutoff, debit);

        var cycleEnd = cycle.CycleEnd(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        cycleEnd.ShouldBe(DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture));
        cycle.CycleStart(cycleEnd).ShouldBe(DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture));
        cycle.DebitDate(cycleEnd).ShouldBe(DateOnly.Parse(debitDate, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Closed_cycles_run_from_the_opening_cycle_to_the_last_cutoff_before_today()
    {
        var cycle = new DeferredCardCycle(31, 5);

        DeferredCardStatements.ClosedCycles(cycle, D(2026, 1, 15), D(2026, 3, 31)).ShouldBe([D(2026, 1, 31), D(2026, 2, 28)]);
        // Le jour de l'arrêté, le cycle n'est pas encore clôturé ; il l'est le lendemain.
        DeferredCardStatements.ClosedCycles(cycle, D(2026, 1, 15), D(2026, 4, 1)).Last().ShouldBe(D(2026, 3, 31));
    }

    [Fact]
    public void Amount_due_is_what_remains_owed_at_the_cutoff_after_previous_statements()
    {
        DeferredCardStatements.Movement[] movements =
        [
            new(D(2026, 1, 12), -100m),
            new(D(2026, 2, 3), -50m),
            new(D(2026, 2, 20), 20m),
            new(D(2026, 3, 2), -30m),
        ];

        // Encours initial de 10 € à l'ouverture de la carte : il part avec le premier relevé.
        DeferredCardStatements.AmountDue(-10m, movements, [], D(2026, 1, 31)).ShouldBe(110m);
        DeferredCardStatements.AmountDue(-10m, movements, [new(D(2026, 1, 31), 110m)], D(2026, 2, 28)).ShouldBe(30m);
        // Un relevé réglé pour moins que dû (virement modifié à la main) : le reste passe au relevé suivant.
        DeferredCardStatements.AmountDue(-10m, movements, [new(D(2026, 1, 31), 100m)], D(2026, 2, 28)).ShouldBe(40m);
        // Les remboursements l'emportent : montant négatif, crédité au compte courant.
        DeferredCardStatements.AmountDue(0m, [new(D(2026, 1, 12), 25m)], [], D(2026, 1, 31)).ShouldBe(-25m);
    }
}
