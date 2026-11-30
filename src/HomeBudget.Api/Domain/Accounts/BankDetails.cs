using System.Globalization;
using System.Numerics;
using System.Text;

namespace HomeBudget.Api.Domain.Accounts;

/// <summary>Relevé d'identité bancaire français, déduit d'un IBAN FR (ou d'un territoire qui suit le même format).</summary>
public sealed record FrenchRib(string BankCode, string BranchCode, string AccountNumber, string Key);

/// <summary>
/// Contrôles des coordonnées bancaires (A11), sans bibliothèque tierce : IBAN (ISO 13616, clé modulo 97 et longueur
/// par pays), BIC (ISO 9362) et RIB français déduit de l'IBAN.
/// </summary>
public static class BankDetails
{
    public const int MaxIbanLength = 34;
    public const int MaxBicLength = 11;
    public const int MaxBankNameLength = 100;
    public const int MaxHolderNameLength = 100;
    public const int MaxAddressLength = 300;

    /// <summary>Longueur de l'IBAN des pays du registre SWIFT (version 2024), pour refuser une saisie tronquée.</summary>
    private static readonly Dictionary<string, int> Lengths =
        ("AD24 AE23 AL28 AT20 AZ28 BA20 BE16 BG22 BH22 BI27 BR29 BY28 CH21 CR22 CY28 CZ24 "
        + "DE22 DJ27 DK18 DO28 EE20 EG29 ES24 FI18 FK18 FO18 FR27 GB22 GE22 GI23 GL18 GR27 "
        + "GT28 HN28 HR21 HU28 IE22 IL23 IQ23 IS26 IT27 JO30 KW30 KZ20 LB28 LC32 LI21 LT20 "
        + "LU20 LV21 LY25 MC27 MD24 ME22 MK19 MN20 MR27 MT31 MU30 NI28 NL18 NO15 OM23 PK24 "
        + "PL28 PS29 PT25 QA29 RO24 RS22 RU33 SA24 SC31 SD18 SE24 SI19 SK24 SM27 SO23 ST25 "
        + "SV28 TL23 TN24 TR26 UA29 VA22 VG24 XK20 YE30")
        .Split(' ')
        .ToDictionary(e => e[..2], e => int.Parse(e[2..], CultureInfo.InvariantCulture), StringComparer.Ordinal);

    /// <summary>Pays dont l'IBAN porte un RIB français : France, Monaco (même format, 27 caractères).</summary>
    private static readonly HashSet<string> FrenchFormat = new(StringComparer.Ordinal) { "FR", "MC" };

    /// <summary>Retire espaces et tirets, et passe en majuscules.</summary>
    public static string Normalize(string value) =>
        new string(value.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();

    /// <summary>Message d'erreur d'un IBAN déjà normalisé, ou null s'il est valide.</summary>
    public static string? IbanError(string iban)
    {
        if (iban.Length < 5 || iban.Length > MaxIbanLength || !iban.All(char.IsAsciiLetterOrDigit)
            || !char.IsAsciiLetter(iban[0]) || !char.IsAsciiLetter(iban[1]) || !char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3]))
        {
            return "IBAN mal formé : deux lettres du pays, deux chiffres de clé, puis lettres et chiffres.";
        }
        if (!Lengths.TryGetValue(iban[..2], out var length))
        {
            return "Pays de l'IBAN inconnu.";
        }
        if (iban.Length != length)
        {
            return $"Un IBAN {iban[..2]} compte {length} caractères (ici {iban.Length}).";
        }
        return Mod97(iban[4..] + iban[..4]) == 1 ? null : "Clé de l'IBAN incorrecte : vérifiez la saisie.";
    }

    /// <summary>Message d'erreur d'un BIC déjà normalisé, ou null s'il est valide.</summary>
    public static string? BicError(string bic) =>
        bic.Length is 8 or 11 && bic[..6].All(char.IsAsciiLetter) && bic[6..].All(char.IsAsciiLetterOrDigit) && Lengths.ContainsKey(bic[4..6])
            ? null
            : "BIC mal formé : 8 ou 11 caractères (banque, pays, ville, agence).";

    /// <summary>RIB français d'un IBAN valide, ou null s'il n'est pas au format français.</summary>
    public static FrenchRib? RibOf(string? iban) =>
        iban is { Length: 27 } && FrenchFormat.Contains(iban[..2])
            ? new FrenchRib(iban[4..9], iban[9..14], iban[14..25], iban[25..27])
            : null;

    /// <summary>IBAN groupé par quatre caractères, pour l'affichage.</summary>
    public static string Format(string iban)
    {
        var builder = new StringBuilder(iban.Length + (iban.Length / 4));
        for (var i = 0; i < iban.Length; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                builder.Append(' ');
            }
            builder.Append(iban[i]);
        }
        return builder.ToString();
    }

    /// <summary>Quatre derniers caractères, pour reconnaître le compte sans exposer l'IBAN.</summary>
    public static string? Last4(string? iban) => iban is { Length: >= 4 } ? iban[^4..] : null;

    /// <summary>Reste de la division par 97, les lettres valant 10 (A) à 35 (Z).</summary>
    private static int Mod97(string value)
    {
        var digits = new StringBuilder(value.Length * 2);
        foreach (var c in value)
        {
            digits.Append(char.IsAsciiDigit(c) ? (c - '0').ToString(CultureInfo.InvariantCulture) : (c - 'A' + 10).ToString(CultureInfo.InvariantCulture));
        }
        return (int)(BigInteger.Parse(digits.ToString(), CultureInfo.InvariantCulture) % 97);
    }
}
