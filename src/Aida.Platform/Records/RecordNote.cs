namespace Aida.Platform.Records;

/// <summary>Una nota aclaratoria: nace firmada, con su huella atada a la del documento que aclara.</summary>
/// <remarks>Una nota no se corrige ni se borra: si algo está mal, se escribe otra nota. Por eso no tiene estado ni borrador, y
/// su huella es la que se verifica (ADR 0040).</remarks>
/// <param name="Id">El identificador de la nota.</param>
/// <param name="Record">El documento firmado que aclara.</param>
/// <param name="Author">Quien la escribió y la firmó.</param>
/// <param name="Fields">Los campos de la nota, por su nombre.</param>
/// <param name="ContentHash">La huella de la firma de la nota.</param>
/// <param name="SignedAt">Cuándo se firmó.</param>
/// <param name="Workstation">Desde qué puesto se firmó.</param>
public sealed record RecordNote(long Id, long Record, string Author, IReadOnlyDictionary<string, string> Fields,
    string ContentHash, DateTimeOffset SignedAt, string Workstation);
