namespace Aida.Arms.Health.Desk;

/// <summary>Una nota aclaratoria, como la pinta la pantalla: quién la firmó, cuándo, qué aclara y por qué.</summary>
/// <remarks>Las notas no se corrigen: una mala se aclara con otra. Por eso la pantalla las muestra todas, en orden, debajo de la
/// atención, y la huella de cada una se ve igual que la de la atención (ADR 0040). El registro de quien la firmó va con ella
/// porque una nota sin registro no vale como firma profesional (ADR 0041).</remarks>
/// <param name="Id">El identificador de la nota.</param>
/// <param name="AuthorName">El nombre de quien la firmó.</param>
/// <param name="SignedAt">Cuándo se firmó.</param>
/// <param name="Text">Qué se aclara.</param>
/// <param name="Reason">El motivo.</param>
/// <param name="ContentHash">La huella de la firma de la nota.</param>
/// <param name="AuthorRegistration">El registro profesional de quien la firmó; <see langword="null"/> si la nota es anterior a la copia.</param>
public sealed record EncounterNote(long Id, string AuthorName, DateTimeOffset SignedAt, string Text, string Reason, string ContentHash,
    string? AuthorRegistration);
