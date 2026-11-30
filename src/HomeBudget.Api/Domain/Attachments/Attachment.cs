namespace HomeBudget.Api.Domain.Attachments;

/// <summary>
/// Pièce jointe d'une opération (B7) : photo d'un ticket, facture, fiche de paie ; ou document d'un compte (A11) :
/// RIB, contrat, conditions tarifaires. Elle est rattachée à une opération ou à un compte, jamais aux deux. Le
/// fichier est stocké une seule fois sous son empreinte SHA-256 (<c>/data/attachments/{sha256}</c>) et n'est jamais
/// modifié ; deux pièces jointes peuvent partager le même fichier. Elle suit la visibilité de son opération ou de son
/// compte (R8).
/// </summary>
public sealed class Attachment : AuditableEntity
{
    public const int MaxFileNameLength = 200;
    public const int MaxContentTypeLength = 64;
    public const int HashLength = 64;

    /// <summary>Taille maximale d'un fichier (10 Mio).</summary>
    public const long MaxSize = 10L * 1024 * 1024;

    /// <summary>Nombre maximal de pièces jointes par opération.</summary>
    public const int MaxPerTransaction = 20;

    /// <summary>Nombre maximal de documents par compte.</summary>
    public const int MaxPerAccount = 20;

    /// <summary>Opération de la pièce jointe (B7) ; null pour un document de compte.</summary>
    public Guid? TransactionId { get; set; }

    /// <summary>Compte du document (A11) ; null pour une pièce jointe d'opération.</summary>
    public Guid? AccountId { get; set; }

    /// <summary>Nom d'origine du fichier, affiché et proposé au téléchargement.</summary>
    public required string FileName { get; set; }

    /// <summary>Type reconnu sur les premiers octets du fichier, jamais celui annoncé par le client.</summary>
    public required string ContentType { get; set; }

    public long Size { get; set; }

    /// <summary>Empreinte SHA-256 du contenu, en hexadécimal minuscule : nom du fichier sur le disque.</summary>
    public required string Sha256 { get; set; }
}
