using HomeBudget.Api.Domain.Accounts;

namespace HomeBudget.Tests.Domain;

/// <summary>Contrôle des coordonnées bancaires (A11) : IBAN (ISO 13616), BIC (ISO 9362) et RIB français.</summary>
public sealed class BankDetailsTests
{
    [Theory]
    [InlineData("FR76 3000 6000 0112 3456 7890 189")]
    [InlineData("fr7630006000011234567890189")]
    [InlineData("DE89 3704 0044 0532 0130 00")]
    [InlineData("GB82-WEST-1234-5698-7654-32")]
    [InlineData("BE68539007547034")]
    [InlineData("MC5811222000010123456789030")]
    public void Valid_ibans_are_accepted_once_normalized(string value) =>
        BankDetails.IbanError(BankDetails.Normalize(value)).ShouldBeNull();

    [Theory]
    [InlineData("FR7630006000011234567890188", "Clé")]
    [InlineData("FR763000600001123456789018", "27 caractères")]
    [InlineData("ZZ7630006000011234567890189", "Pays")]
    [InlineData("7630006000011234567890189FR", "mal formé")]
    [InlineData("FR76300060000112345678901$9", "mal formé")]
    [InlineData("FR", "mal formé")]
    public void Invalid_ibans_are_refused_with_a_reason(string iban, string reason) =>
        BankDetails.IbanError(iban).ShouldNotBeNull().ShouldContain(reason);

    [Theory]
    [InlineData("BNPAFRPP", true)]
    [InlineData("BNPAFRPPXXX", true)]
    [InlineData("DEUTDEFF500", true)]
    [InlineData("BNPAFRP", false)]
    [InlineData("BNPAZZPP", false)]
    [InlineData("BNP1FRPP", false)]
    [InlineData("BNPAFRPPXX", false)]
    public void Bic_is_checked(string bic, bool valid) =>
        (BankDetails.BicError(bic) is null).ShouldBe(valid);

    [Fact]
    public void French_iban_gives_the_rib_and_is_formatted_by_groups_of_four()
    {
        const string iban = "FR7630006000011234567890189";
        BankDetails.RibOf(iban).ShouldBe(new FrenchRib("30006", "00001", "12345678901", "89"));
        BankDetails.RibOf("DE89370400440532013000").ShouldBeNull();
        BankDetails.RibOf(null).ShouldBeNull();
        BankDetails.Format(iban).ShouldBe("FR76 3000 6000 0112 3456 7890 189");
        BankDetails.Last4(iban).ShouldBe("0189");
    }
}
