using Aida.Arms.Health.Setup;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Desk;

/// <summary>Arma la vista de una atención a partir de lo que leyó la base: sus apartados, su estado y sus notas.</summary>
/// <remarks>Está aparte del mostrador para que <c>HealthDesk</c> solo decida permisos y pida datos. Las reglas de qué se pinta
/// (los obligatorios vacíos de un borrador, las notas solo en lo firmado) viven aquí, en un solo sitio.</remarks>
internal static class EncounterViews
{
    /// <summary>La vista de una atención.</summary>
    /// <param name="content">La atención, con sus campos y su huella.</param>
    /// <param name="notes">Sus notas aclaratorias, en orden; se ignoran si la atención es un borrador.</param>
    /// <param name="names">Los nombres de los usuarios, por su identificador de actor.</param>
    /// <param name="personName">El nombre de la persona.</param>
    /// <param name="mine">Si quien mira es el autor.</param>
    /// <param name="template">Los apartados, en su orden.</param>
    /// <returns>La vista.</returns>
    internal static EncounterView Of(RecordContent content, IReadOnlyList<RecordNote> notes, IReadOnlyDictionary<string, string> names,
        string personName, bool mine, EncounterTemplate template)
    {
        var summary = content.Summary;
        var draft = summary.Status == RecordStatus.Draft;
        var fields = template.Sections
            .Select(section => KeyValuePair.Create(section, content.Fields.GetValueOrDefault(section.Id, string.Empty)))
            .ToList();
        var missing = fields
            .Where(pair => draft && pair.Key.Required && pair.Value.Trim().Length == 0)
            .Select(pair => pair.Key)
            .ToList();
        var signedNotes = draft
            ? new List<EncounterNote>()
            : notes.Select(note => new EncounterNote(note.Id, names.GetValueOrDefault(note.Author, note.Author), note.SignedAt,
                note.Fields.GetValueOrDefault("text", string.Empty), note.Fields.GetValueOrDefault("reason", string.Empty), note.ContentHash))
                .ToList();
        return new EncounterView(summary.Id, summary.Person, personName, summary.Status,
            names.GetValueOrDefault(summary.Author, summary.Author), summary.CreatedAt, summary.SignedAt, content.ContentHash,
            fields, missing, draft && mine, signedNotes);
    }
}
