namespace HomeBudget.Api.Domain.Accounts;

/// <summary>
/// Logo d'un compte (A11), en général celui de sa banque. Recadré et réduit par le navigateur avant l'envoi, il pèse
/// quelques Ko : il est rangé dans la base, à part de <see cref="Account"/> pour ne pas être chargé à chaque requête ni
/// changer la version du compte. Il suit la visibilité du compte (R8) et fait partie de la sauvegarde du foyer.
/// </summary>
public sealed class AccountLogo
{
    /// <summary>Taille maximale reçue (128 Kio).</summary>
    public const int MaxSize = 128 * 1024;

    public const int MaxContentTypeLength = 32;

    public Guid AccountId { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public byte[] Content { get; set; } = [];

    /// <summary>Date du dernier envoi : le front l'ajoute à l'adresse du logo pour ne pas servir l'ancienne copie.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
