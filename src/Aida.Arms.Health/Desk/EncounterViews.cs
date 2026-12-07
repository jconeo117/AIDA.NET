using Aida.Arms.Health.Actions;
using Aida.Arms.Health.Setup;
using Aida.Platform.People;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Desk;

/// <summary>Arma la vista de una atención a partir de lo que leyó la base: sus apartados, su estado, sus notas y su identificación.</summary>
/// <remarks>Está aparte del mostrador para que <c>HealthDesk</c> solo decida permisos y pida datos. Las reglas de qué se pinta
/// (los obligatorios vacíos de un borrador, las notas solo en lo firmado, los opcionales vacíos fuera del borrador, la
/// identidad de la copia) viven aquí, en un solo sitio.</remarks>
internal static class EncounterViews
{
    /// <summary>La vista de una atención.</summary>
    /// <param name="content">La atención, con sus campos y su huella.</param>
    /// <param name="notes">Sus notas aclaratorias, en orden; se ignoran si la atención es un borrador.</param>
    /// <param name="names">Los nombres de los usuarios, por su identificador de actor.</param>
    /// <param name="person">La persona, de hoy; <see langword="null"/> si ya no existe.</param>
    /// <param name="mine">Si quien mira es el autor.</param>
    /// <param name="template">Los apartados, en su orden.</param>
    /// <returns>La vista.</returns>
    /// <remarks>En lo firmado, la identidad sale de la copia que se hizo al firmar (ADR 0041), y no de la persona de hoy: si la
    /// persona se mudó, la historia firmada conserva la dirección de entonces. Un borrador, o una firmada antes de la copia,
    /// toma la persona de hoy.</remarks>
    internal static EncounterView Of(RecordContent content, IReadOnlyList<RecordNote> notes, IReadOnlyDictionary<string, string> names,
        Person? person, bool mine, EncounterTemplate template)
    {
        var summary = content.Summary;
        var draft = summary.Status == RecordStatus.Draft;
        var identity = (draft ? null : EncounterSnapshot.Identity(content.Fields))
            ?? (person is null ? EmptyIdentity() : EncounterSnapshot.Identity(person));
        var fields = template.Sections
            .Where(section => draft || section.Required || content.Fields.GetValueOrDefault(section.Id, string.Empty).Trim().Length > 0)
            .Select(section => KeyValuePair.Create(section, content.Fields.GetValueOrDefault(section.Id, string.Empty)))
            .ToList();
        var missing = fields
            .Where(pair => draft && pair.Key.Required && pair.Value.Trim().Length == 0)
            .Select(pair => pair.Key)
            .ToList();
        var signedNotes = draft
            ? new List<EncounterNote>()
            : notes.Select(note => new EncounterNote(note.Id, names.GetValueOrDefault(note.Author, note.Author), note.SignedAt,
                note.Fields.GetValueOrDefault("text", string.Empty), note.Fields.GetValueOrDefault("reason", string.Empty), note.ContentHash,
                Registration(note.Fields)))
                .ToList();
        return new EncounterView(summary.Id, summary.Person, identity.Name, summary.Status,
            names.GetValueOrDefault(summary.Author, summary.Author), summary.CreatedAt, summary.SignedAt, content.ContentHash,
            fields, missing, draft && mine, signedNotes, identity, draft ? null : Registration(content.Fields));
    }

    private static EncounterIdentity EmptyIdentity() => new(string.Empty, string.Empty, null, null, null, null, null, null, null);

    private static string? Registration(IReadOnlyDictionary<string, string> fields) =>
        fields.TryGetValue(EncounterSnapshot.SignerRegistration, out var registration) ? registration : null;
}
