using HomeBudget.Api.Domain.Transactions;

namespace HomeBudget.Tests.Domain;

public sealed class PaymentMethodTests
{
    [Theory]
    [InlineData("CB CARREFOUR 12/11", PaymentMethod.Card, null)]
    [InlineData("PAIEMENT PAR CARTE X1234 BOULANGERIE", PaymentMethod.Card, null)]
    [InlineData("PRLV SEPA EDF", PaymentMethod.DirectDebit, null)]
    [InlineData("PRELEVEMENT DE OPERATEUR TEL", PaymentMethod.DirectDebit, null)]
    [InlineData("VIR SEPA EMPLOYEUR SA", PaymentMethod.Transfer, null)]
    [InlineData("VIREMENT DE M DUPONT", PaymentMethod.Transfer, null)]
    [InlineData("CHQ 1234567", PaymentMethod.Check, "1234567")]
    [InlineData("CHEQUE N° 0001234", PaymentMethod.Check, "0001234")]
    [InlineData("Chèque 42", PaymentMethod.Check, "42")]
    [InlineData("REMISE CHEQUE 3 CHQ", PaymentMethod.Check, null)]
    [InlineData("RETRAIT DAB 15/11 PARIS", PaymentMethod.Cash, null)]
    [InlineData("PRLV SEPA PAYPAL EUROPE", PaymentMethod.PayPal, null)]
    [InlineData("VIR INST WERO M DURAND", PaymentMethod.Wero, null)]
    public void Bank_labels_give_the_payment_method(string label, PaymentMethod method, string? number) =>
        PaymentMethods.Detect(label).ShouldBe((method, number));

    [Theory]
    [InlineData("VIRGIN MOBILE")] // « VIR » suivi d'une lettre : pas un virement
    [InlineData("CHEQUIER COMMANDE")]
    [InlineData("CHEQUES DEJEUNER")]
    [InlineData("SUPERMARCHE")]
    [InlineData("WEROTEC")] // nom contenant « WERO »
    public void Unknown_labels_give_no_method(string label) =>
        PaymentMethods.Detect(label).ShouldBe(((PaymentMethod?)null, (string?)null));

    [Fact]
    public void Ofx_type_and_check_number_come_first()
    {
        PaymentMethods.Detect("ACHAT", "POS").ShouldBe((PaymentMethod.Card, null));
        PaymentMethods.Detect("CHEQUE", "CHECK", " 1234567 ").ShouldBe((PaymentMethod.Check, "1234567"));
        // Un type générique laisse parler le libellé ; un numéro de chèque seul suffit.
        PaymentMethods.Detect("PRLV SEPA EDF", "DEBIT").ShouldBe((PaymentMethod.DirectDebit, null));
        PaymentMethods.Detect("JARDINIER", "DEBIT", "7654321").ShouldBe((PaymentMethod.Check, "7654321"));
        // Le numéro n'est gardé que pour un chèque.
        PaymentMethods.Detect("CB BOULANGERIE", "POS", "12").ShouldBe((PaymentMethod.Card, null));
    }

    [Fact]
    public void Check_numbers_are_digits_and_compare_without_leading_zeros()
    {
        PaymentMethods.NormalizeCheckNumber(" 0012 ").ShouldBe("0012");
        PaymentMethods.NormalizeCheckNumber("12A").ShouldBeNull();
        PaymentMethods.NormalizeCheckNumber(new string('1', 21)).ShouldBeNull();
        PaymentMethods.SameCheck("0001234", "1234").ShouldBeTrue();
        PaymentMethods.SameCheck("1234", "1235").ShouldBeFalse();
        PaymentMethods.SameCheck(null, "1").ShouldBeFalse();
    }

    [Fact]
    public void A_check_expires_one_year_and_eight_days_after_it_was_written() =>
        PaymentMethods.CheckExpiry(new DateOnly(2026, 2, 28)).ShouldBe(new DateOnly(2027, 3, 8));

    [Fact]
    public void Gaps_list_missing_checks_within_a_checkbook_only()
    {
        var gaps = PaymentMethods.Gaps(["0001230", "0001233", "0001234", "0001234", "0001250", "77", "79", "abc"]);

        gaps.Count.ShouldBe(2);
        gaps[0].ShouldBe(new CheckGap("0001230", "0001233", ["0001231", "0001232"]), new CheckGapComparer());
        // 1234 → 1250 : 15 numéros, au-delà de l'écart signalé (autre chéquier).
        gaps[1].Missing.ShouldBe(["78"]);
    }

    private sealed class CheckGapComparer : IEqualityComparer<CheckGap>
    {
        public bool Equals(CheckGap? x, CheckGap? y) =>
            x is not null && y is not null && x.After == y.After && x.Before == y.Before && x.Missing.SequenceEqual(y.Missing);

        public int GetHashCode(CheckGap obj) => obj.After.GetHashCode(StringComparison.Ordinal);
    }
}
