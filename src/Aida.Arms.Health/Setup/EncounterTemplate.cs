using System.Collections.Frozen;
using Aida.Platform.Packs;
using YamlDotNet.RepresentationModel;

namespace Aida.Arms.Health.Setup;

/// <summary>Los apartados, los grupos, las medidas, los motivos de lo vacío y los textos de pantalla de la atención, de <c>packs/health/encounter.yaml</c>.</summary>
/// <remarks>
/// <para>Los textos van en el pack y no en el código (lección 15): las palabras del idioma no se escriben en un literal. Por
/// eso un archivo sin uno de los textos de <see cref="RequiredKeys"/> no arranca: la pantalla no puede quedarse con una
/// etiqueta en blanco delante de la persona que firma.</para>
/// <para>Los apartados se leen en el orden del archivo y no se ordenan: ese orden es el que ve quien escribe y el que se
/// muestra al firmar. La forma del archivo la comprueba <see cref="EncounterTemplateReader"/>.</para>
/// </remarks>
public sealed class EncounterTemplate
{
    private readonly FrozenDictionary<string, string> _texts;

    private EncounterTemplate(IReadOnlyList<EncounterGroup> groups, IReadOnlyList<EncounterSection> sections,
        IReadOnlyList<EncounterSection> retired, MeasureRules measures, IReadOnlyList<AbsentReason> absentReasons,
        FrozenDictionary<string, string> texts)
    {
        Groups = groups;
        Sections = sections;
        Retired = retired;
        Measures = measures;
        AbsentReasons = absentReasons;
        _texts = texts;
    }

    /// <summary>Las claves de texto que el archivo debe traer; sin una, no arranca.</summary>
    /// <remarks>Incluye los motivos de rechazo que la pantalla explica con su propio texto. Los demás motivos caen en
    /// <c>reason_failed</c>, que sí es obligatorio.</remarks>
    public static IReadOnlyList<string> RequiredKeys { get; } =
    [
        "title", "card_link", "new_button", "save_button", "review_button", "sign_button", "password_label",
        "draft_of", "signed_by", "hash_label", "back_link", "empty_list", "complete_link",
        "reason_incomplete_person", "reason_bad_password", "reason_wait", "reason_forbidden", "reason_failed",
        "notes_title", "note_by", "note_text", "note_reason", "note_add", "note_sign", "reason_missing_note", "reason_not_signed",
        "identity_title", "identity_document", "identity_birth_date", "identity_sex", "identity_phone", "identity_occupation",
        "identity_address", "identity_payer", "registration_line", "reason_missing_registration", "reason_temporary_password",
        "eye_right", "eye_left", "pressure_unit",
        "carried_from", "carried_link", "reason_bad_measure", "reason_unknown_field",
        "gaps_title", "gap_choose", "core_missing", "back_to_edit", "reason_missing_reason", "reason_missing_core", "reason_bad_reason",
    ];

    /// <summary>Los grupos de apartados, en el orden del archivo: cada uno es un encabezado de la pantalla.</summary>
    public IReadOnlyList<EncounterGroup> Groups { get; }

    /// <summary>Los apartados vigentes, en el orden del archivo.</summary>
    public IReadOnlyList<EncounterSection> Sections { get; }

    /// <summary>Los apartados de la plantilla 1 que ya no se usan, con su nombre de entonces; solo para leer lo firmado con ellos.</summary>
    public IReadOnlyList<EncounterSection> Retired { get; }

    /// <summary>Los valores aceptados de la agudeza visual, la presión intraocular y la visión próxima.</summary>
    public MeasureRules Measures { get; }

    /// <summary>Los motivos que el profesional puede elegir para un campo vacío, en el orden del archivo.</summary>
    public IReadOnlyList<AbsentReason> AbsentReasons { get; }

    /// <summary>Un texto de pantalla por su clave.</summary>
    /// <param name="key">La clave, de <see cref="RequiredKeys"/> o de un apartado del pack.</param>
    /// <returns>El texto.</returns>
    /// <exception cref="KeyNotFoundException">Si la clave no está en el archivo.</exception>
    public string this[string key] => _texts[key];

    /// <summary>El apartado vigente al que pertenece un campo del documento.</summary>
    /// <param name="fieldKey">La clave del campo, como <c>agudeza_visual-right-corrected</c>.</param>
    /// <returns>El apartado, o <see langword="null"/> si la clave no es de ningún apartado vigente (un retirado no cuenta).</returns>
    /// <remarks>Lo usa <c>guardar_atencion</c> para rechazar una clave que no existe, y la validación de medidas para saber qué
    /// tipo de valor se espera en cada campo.</remarks>
    public EncounterSection? SectionOf(string fieldKey) => Sections.FirstOrDefault(section => section.FieldKeys.Contains(fieldKey, StringComparer.Ordinal));

    /// <summary>El motivo de lo vacío con ese código.</summary>
    /// <param name="id">El código del motivo, como <c>no_aplica</c>.</param>
    /// <returns>El motivo, o <see langword="null"/> si el pack no tiene un motivo con ese código.</returns>
    /// <remarks>Lo usan la aplicación de los motivos al firmar y la lista de la pantalla. Se llama así porque <see cref="Reason"/>
    /// ya explica un rechazo con su texto, y dos métodos con la misma firma no pueden convivir.</remarks>
    public AbsentReason? AbsentReasonOf(string id) => AbsentReasons.FirstOrDefault(reason => reason.Id == id);

    /// <summary>El texto que explica un motivo de rechazo (<c>reason_&lt;código&gt;</c>).</summary>
    /// <param name="reason">El código del motivo.</param>
    /// <returns>El texto del motivo, o el de <c>reason_failed</c> si el motivo no tiene el suyo.</returns>
    public string Reason(string reason) => _texts.GetValueOrDefault($"reason_{reason}") ?? _texts["reason_failed"];

    /// <summary>Lee la plantilla.</summary>
    /// <param name="path">La ruta de <c>encounter.yaml</c>.</param>
    /// <returns>La plantilla.</returns>
    /// <exception cref="InvalidDataException">Si falta algo, si la forma no cuadra, o si falta un texto de <see cref="RequiredKeys"/>.
    /// El mensaje dice la ruta.</exception>
    public static EncounterTemplate Load(string path)
    {
        var root = PlatformYaml.ReadRoot(path);
        var groups = EncounterTemplateReader.Groups(root, path);
        var sections = EncounterTemplateReader.Sections(root, path, groups);
        return new EncounterTemplate(groups, sections, EncounterTemplateReader.Retired(root, path, sections),
            EncounterTemplateReader.Measures(root, path, sections), EncounterTemplateReader.AbsentReasons(root, path),
            ReadTexts(root, path));
    }

    private static FrozenDictionary<string, string> ReadTexts(YamlMappingNode root, string path)
    {
        if (PlatformYaml.Child(root, "texts") is not YamlMappingNode map)
        {
            throw new InvalidDataException($"{path}: falta la sección 'texts'");
        }

        var texts = map.Children
            .Select(pair => KeyValuePair.Create(PlatformYaml.Text(pair.Key) ?? string.Empty, PlatformYaml.Text(pair.Value)))
            .Where(pair => pair.Value is not null)
            .ToFrozenDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.Ordinal);
        var missing = RequiredKeys.Where(key => !texts.ContainsKey(key)).ToList();
        return missing.Count == 0
            ? texts
            : throw new InvalidDataException($"{path}: faltan textos de la atención: {string.Join(", ", missing)}");
    }
}
