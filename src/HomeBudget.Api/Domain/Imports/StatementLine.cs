using HomeBudget.Api.Domain.Transactions;

namespace HomeBudget.Api.Domain.Imports;

public enum ImportFormat
{
    Csv,
    Ofx,
    Qif,
}

/// <summary>
/// Opération lue dans un relevé bancaire, avant tout rapprochement.
/// </summary>
/// <param name="Line">Numéro de ligne du fichier (CSV, QIF) ou rang de l'opération (OFX), à partir de 1.</param>
/// <param name="Label">Libellé brut, espaces superflus retirés.</param>
/// <param name="ExternalId">Identifiant unique fourni par la banque (FITID de l'OFX), s'il existe.</param>
/// <param name="PaymentMethod">Mode de paiement repéré (B14) : type OFX, numéro de chèque ou libellé bancaire.</param>
/// <param name="CheckNumber">Numéro du chèque (B15), s'il est connu.</param>
public sealed record StatementLine(
    int Line,
    DateOnly Date,
    decimal Amount,
    string Label,
    string? ExternalId,
    PaymentMethod? PaymentMethod = null,
    string? CheckNumber = null)
{
    /// <summary>Opération lue, avec le mode de paiement et le numéro de chèque repérés dans son libellé ou le fichier.</summary>
    public static StatementLine Create(
        int line, DateOnly date, decimal amount, string label, string? externalId, string? ofxType = null, string? checkNumber = null)
    {
        var (method, number) = PaymentMethods.Detect(label, ofxType, checkNumber);
        return new StatementLine(line, date, amount, label, externalId, method, number);
    }
}

/// <summary>Ligne du fichier qui n'a pas pu être lue.</summary>
public sealed record StatementError(int Line, string Message);

public sealed record StatementReadResult(ImportFormat Format, IReadOnlyList<StatementLine> Lines, IReadOnlyList<StatementError> Errors);
