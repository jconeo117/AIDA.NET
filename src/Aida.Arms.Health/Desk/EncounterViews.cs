using System.Globalization;
using Aida.Arms.Health.Actions;
using Aida.Arms.Health.Setup;
using Aida.Platform.People;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Desk;

/// <summary>Arma la vista de una atención a partir de lo que leyó la base: sus apartados, su estado, sus notas y su identificación.</summary>
/// <remarks>Está aparte del mostrador para que <c>HealthDesk</c> solo decida permisos y pida datos. Las reglas de qué se pinta
/// viven aquí, en un solo sitio: en un borrador, todo lo vigente para escribir; en lo firmado, lo vigente con texto o
/// obligatorio, y los retirados con texto; las notas solo en lo firmado; la identidad, de la copia.</remarks>
internal static class EncounterViews
{
    /// <summary>La vista de una atención.</summary>
    /// <param name="content">La atención, con sus campos y su huella.</param>
    /// <param name="notes">Sus notas aclaratorias, en orden; se ignoran si la atención es un borrador.</param>
    /// <param name="names">Los nombres de los usuarios, por su identificador de actor.</param>
    /// <param name="person">La persona, de hoy; <see langword="null"/> si ya no existe.</param>
    /// <param name="mine">Si quien mira es el autor.</param>
    /// <param name="template">Los apartados vigentes y los retirados, en su orden.</param>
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
        var entries = Entries(content.Fields, template, draft);
        var missing = draft
            ? template.Sections.Where(section => section.Required && HasEmpty(section, content.Fields)).ToList()
            : [];
        var signedNotes = draft
            ? new List<EncounterNote>()
            : notes.Select(note => new EncounterNote(note.Id, names.GetValueOrDefault(note.Author, note.Author), note.SignedAt,
                note.Fields.GetValueOrDefault("text", string.Empty), note.Fields.GetValueOrDefault("reason", string.Empty), note.ContentHash,
                Registration(note.Fields)))
                .ToList();
        return new EncounterView(summary.Id, summary.Person, identity.Name, summary.Status,
            names.GetValueOrDefault(summary.Author, summary.Author), summary.CreatedAt, summary.SignedAt, content.ContentHash,
            entries, missing, draft && mine, signedNotes, identity, draft ? null : Registration(content.Fields),
            CarriedFrom(content.Fields));
    }

    /// <summary>Los apartados que se pintan: los vigentes que tocan (todos en un borrador) y después los retirados con texto.</summary>
    /// <remarks>Un opcional del todo vacío en lo firmado no existe para la historia, y no se pinta (N018, D5; N019, E1). Un
    /// retirado con texto sí se pinta: es lo que se firmó con la plantilla 1, y no se pierde por cambiar la plantilla.</remarks>
    private static List<EncounterEntry> Entries(IReadOnlyDictionary<string, string> fields, EncounterTemplate template, bool draft)
    {
        var entries = new List<EncounterEntry>();
        foreach (var section in template.Sections)
        {
            if (draft || section.Required || HasText(section, fields))
            {
                entries.Add(new EncounterEntry(section, Values(section, fields), false));
            }
        }

        foreach (var section in template.Retired.Where(section => HasText(section, fields)))
        {
            entries.Add(new EncounterEntry(section, Values(section, fields), true));
        }

        return entries;
    }

    private static List<KeyValuePair<string, string>> Values(EncounterSection section, IReadOnlyDictionary<string, string> fields) =>
        section.FieldKeys.Select(key => KeyValuePair.Create(key, fields.GetValueOrDefault(key, string.Empty))).ToList();

    private static bool HasText(EncounterSection section, IReadOnlyDictionary<string, string> fields) =>
        section.FieldKeys.Any(key => fields.GetValueOrDefault(key, string.Empty).Trim().Length > 0);

    private static bool HasEmpty(EncounterSection section, IReadOnlyDictionary<string, string> fields) =>
        section.FieldKeys.Any(key => fields.GetValueOrDefault(key, string.Empty).Trim().Length == 0);

    private static EncounterIdentity EmptyIdentity() => new(string.Empty, string.Empty, null, null, null, null, null, null, null);

    private static string? Registration(IReadOnlyDictionary<string, string> fields) =>
        fields.TryGetValue(EncounterSnapshot.SignerRegistration, out var registration) ? registration : null;

    private static long? CarriedFrom(IReadOnlyDictionary<string, string> fields) =>
        fields.TryGetValue(EncounterCarry.CarriedFrom, out var origin) && long.TryParse(origin, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
}
