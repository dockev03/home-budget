using System.Text.RegularExpressions;

namespace HomeBudget.Api.Domain.Transactions;

/// <summary>Mode de paiement d'une opération (B14), en entrée comme en sortie. Liste fixe.</summary>
public enum PaymentMethod
{
    /// <summary>Carte bancaire.</summary>
    Card,

    /// <summary>Chèque, avec son numéro (B15).</summary>
    Check,

    /// <summary>Prélèvement.</summary>
    DirectDebit,

    /// <summary>Virement (reçu ou émis vers un tiers ; un virement entre deux comptes du foyer n'a pas de mode).</summary>
    Transfer,

    /// <summary>Espèces (retrait ou dépense).</summary>
    Cash,

    PayPal,

    Wero,

    Other,
}

/// <summary>Numéros absents entre deux chèques connus d'un même chéquier.</summary>
public sealed record CheckGap(string After, string Before, IReadOnlyList<string> Missing);

/// <summary>Règles des chèques (B15) et repérage du mode de paiement dans un relevé importé (B14).</summary>
public static partial class PaymentMethods
{
    /// <summary>Longueur maximale d'un numéro de chèque.</summary>
    public const int MaxCheckNumberLength = 20;

    /// <summary>Un chèque est encaissable un an et huit jours après son émission (art. L131-59 du Code monétaire et financier).</summary>
    public static DateOnly CheckExpiry(DateOnly issued) => issued.AddYears(1).AddDays(8);

    /// <summary>Numéro de chèque nettoyé (chiffres seuls), ou null s'il est vide ou n'est pas un nombre.</summary>
    public static string? NormalizeCheckNumber(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxCheckNumberLength || !trimmed.All(char.IsAsciiDigit)
            ? null
            : trimmed;
    }

    /// <summary>Deux numéros désignent le même chèque, zéros de tête ignorés (« 0001234 » = « 1234 »).</summary>
    public static bool SameCheck(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.TrimStart('0'), b.TrimStart('0'), StringComparison.Ordinal);

    /// <summary>
    /// Mode et numéro de chèque d'une opération de relevé : le type OFX (<c>TRNTYPE</c>) et le numéro fourni par le
    /// fichier (<c>CHECKNUM</c>, champ N du QIF) d'abord, puis les abréviations usuelles des libellés bancaires
    /// français (« CB », « PRLV », « VIR », « CHQ », « RETRAIT DAB »…). Null si rien n'est reconnu.
    /// </summary>
    public static (PaymentMethod? Method, string? CheckNumber) Detect(string label, string? ofxType = null, string? checkNumber = null)
    {
        var number = NormalizeCheckNumber(checkNumber);
        var text = label.ToUpperInvariant();
        PaymentMethod? fromType = ofxType?.Trim().ToUpperInvariant() switch
        {
            "CHECK" => PaymentMethod.Check,
            "DIRECTDEBIT" => PaymentMethod.DirectDebit,
            "POS" => PaymentMethod.Card,
            "ATM" or "CASH" => PaymentMethod.Cash,
            "XFER" or "DIRECTDEP" => PaymentMethod.Transfer,
            _ => null,
        };
        // Un type générique (DEBIT, CREDIT, OTHER…) laisse la place au libellé.
        var method = fromType ?? FromLabel(text);
        if (method is null && number is not null)
        {
            method = PaymentMethod.Check;
        }
        if (method == PaymentMethod.Check && number is null && CheckLabel().Match(text) is { Success: true } m)
        {
            number = NormalizeCheckNumber(m.Groups["n"].Value);
        }
        return (method, method == PaymentMethod.Check ? number : null);
    }

    /// <summary>Nombre maximal de chèques manquants signalés entre deux numéros connus ; au-delà, c'est un autre chéquier.</summary>
    public const int MaxCheckGap = 10;

    /// <summary>
    /// Chèques manquants dans une suite de numéros (B15) : numéros absents entre deux numéros connus d'un même
    /// chéquier (même longueur, au plus <see cref="MaxCheckGap"/> manquants). Un écart plus grand est un autre chéquier.
    /// </summary>
    public static IReadOnlyList<CheckGap> Gaps(IEnumerable<string> numbers)
    {
        var gaps = new List<CheckGap>();
        foreach (var book in numbers.Select(NormalizeCheckNumber).OfType<string>().Where(n => n.Length <= 18)
            .Distinct().GroupBy(n => n.Length))
        {
            var sorted = book.Select(n => (Text: n, Value: long.Parse(n, System.Globalization.CultureInfo.InvariantCulture)))
                .OrderBy(n => n.Value).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                var (before, after) = (sorted[i - 1], sorted[i]);
                var missing = after.Value - before.Value - 1;
                if (missing is >= 1 and <= MaxCheckGap)
                {
                    gaps.Add(new CheckGap(before.Text, after.Text, [.. Enumerable.Range(1, (int)missing)
                        .Select(k => (before.Value + k).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(book.Key, '0'))]));
                }
            }
        }
        return gaps;
    }

    private static PaymentMethod? FromLabel(string text)
    {
        // PayPal et Wero passent souvent par un prélèvement ou un virement : leur nom l'emporte.
        if (text.Contains("PAYPAL", StringComparison.Ordinal))
        {
            return PaymentMethod.PayPal;
        }
        if (Word(text, "WERO"))
        {
            return PaymentMethod.Wero;
        }
        if (CheckLabel().IsMatch(text) || text.StartsWith("REMISE CHEQUE", StringComparison.Ordinal) || text.StartsWith("REM CHQ", StringComparison.Ordinal))
        {
            return PaymentMethod.Check;
        }
        if (text.StartsWith("PRLV", StringComparison.Ordinal) || text.StartsWith("PRELEVEMENT", StringComparison.Ordinal)
            || text.StartsWith("PRÉLÈVEMENT", StringComparison.Ordinal) || text.StartsWith("ECH PRET", StringComparison.Ordinal))
        {
            return PaymentMethod.DirectDebit;
        }
        if (text.StartsWith("VIR", StringComparison.Ordinal) && (text.Length == 3 || !char.IsLetter(text[3]) || text.StartsWith("VIREMENT", StringComparison.Ordinal)))
        {
            return PaymentMethod.Transfer;
        }
        if (text.StartsWith("RETRAIT", StringComparison.Ordinal) || text.StartsWith("RET DAB", StringComparison.Ordinal) || Word(text, "DAB"))
        {
            return PaymentMethod.Cash;
        }
        if (text.StartsWith("CB ", StringComparison.Ordinal) || text.StartsWith("CB*", StringComparison.Ordinal)
            || text.StartsWith("CARTE ", StringComparison.Ordinal) || text.StartsWith("PAIEMENT CB", StringComparison.Ordinal)
            || text.StartsWith("PAIEMENT PAR CARTE", StringComparison.Ordinal) || text.StartsWith("ACHAT CB", StringComparison.Ordinal))
        {
            return PaymentMethod.Card;
        }
        return null;
    }

    private static bool Word(string text, string word) =>
        Regex.IsMatch(text, $@"(^|[^A-Z]){word}([^A-Z]|$)", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    /// <summary>« CHQ 1234567 », « CHEQUE N° 1234567 », « CHÈQUE 0001234 »…</summary>
    [GeneratedRegex(@"^(?:CHQ|CH[EÈ]QUE)\.?\s*(?:N[°O]?\.?\s*)?(?<n>\d{1,20})?\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex CheckLabel();
}
