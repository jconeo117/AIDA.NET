namespace Aida.Arms.Health.Setup;

/// <summary>Un apartado de la atención: lo que se escribe en él, con su nombre, su tipo, su grupo y si es obligatorio.</summary>
/// <remarks>Los apartados vienen de <c>encounter.yaml</c>, en su orden: la pantalla los pinta así y la firma los guarda así.
/// Un campo obligatorio vacío se firma con el texto «No consta.» (ADR 0040): se marca aquí para que la pantalla avise antes.
/// Un apartado de la plantilla 1 que ya no existe se lee como un apartado de texto no obligatorio (ver <c>retired</c>).</remarks>
/// <param name="Id">El identificador del apartado (<c>^[a-z][a-z_]*$</c>); es la base de las claves de sus campos.</param>
/// <param name="Label">El nombre que ve la persona que escribe.</param>
/// <param name="Required">Si un campo vacío no se puede firmar sin el aviso.</param>
/// <param name="Kind">Cómo se escribe: un texto, un texto por ojo, la agudeza o la presión.</param>
/// <param name="Group">El grupo al que pertenece, de <c>groups</c>.</param>
/// <param name="Carry">Si al crear una atención nueva se trae lo que se escribió aquí en la última firmada.</param>
public sealed record EncounterSection(string Id, string Label, bool Required, SectionKind Kind = SectionKind.Text,
    string Group = "", bool Carry = false)
{
    /// <summary>Las claves de sus campos en el documento, en el orden en que se escriben y se leen.</summary>
    /// <remarks>Las claves por ojo llevan guion (<c>-right</c>, <c>-left</c>) y la agudeza, además, la corrección. El guion no
    /// puede estar en un id de apartado, y el punto queda para la copia de la identificación (ADR 0041): así ninguna clave de
    /// un apartado puede confundirse con una clave de la copia.</remarks>
    public IReadOnlyList<string> FieldKeys { get; } = FieldKeysOf(Id, Kind);

    private static IReadOnlyList<string> FieldKeysOf(string id, SectionKind kind) => kind switch
    {
        SectionKind.Acuity =>
        [
            $"{id}-right-uncorrected", $"{id}-right-corrected", $"{id}-left-uncorrected", $"{id}-left-corrected",
        ],
        SectionKind.PerEye or SectionKind.Pressure => [$"{id}-right", $"{id}-left"],
        _ => [id],
    };
}
