namespace Aida.Arms.Health.Setup;

/// <summary>Un apartado de la atención: lo que se escribe en él, con su nombre, su tipo, su grupo y si es obligatorio.</summary>
/// <remarks>Los apartados vienen de <c>encounter.yaml</c>, en su orden: la pantalla los pinta así y la firma los guarda así.
/// Un campo obligatorio vacío no se firma sin un motivo que elija el profesional (ADR 0042): se marca aquí para que la pantalla
/// avise antes. Un apartado de la plantilla 1 que ya no existe se lee como un apartado de texto no obligatorio (ver <c>retired</c>).</remarks>
/// <param name="Id">El identificador del apartado (<c>^[a-z][a-z_]*$</c>); es la base de las claves de sus campos.</param>
/// <param name="Label">El nombre que ve la persona que escribe.</param>
/// <param name="Required">Si un campo vacío no se puede firmar sin el aviso.</param>
/// <param name="Kind">Cómo se escribe: un texto, un texto por ojo, la agudeza, la presión o la visión próxima.</param>
/// <param name="Group">El grupo al que pertenece, de <c>groups</c>.</param>
/// <param name="Carry">Si al crear una atención nueva se trae lo que se escribió aquí en la última firmada.</param>
/// <param name="Reason">Si un hueco de este apartado admite un motivo. En los que no, hay que escribir algo para firmar.</param>
public sealed record EncounterSection(string Id, string Label, bool Required, SectionKind Kind = SectionKind.Text,
    string Group = "", bool Carry = false, bool Reason = true)
{
    /// <summary>Las claves de sus campos en el documento, en el orden en que se escriben y se leen.</summary>
    /// <remarks>Las claves por ojo llevan guion (<c>-right</c>, <c>-left</c>). El guion no puede estar en un id de apartado, y el
    /// punto queda para la copia de la identificación (ADR 0041) y para los motivos (<c>absent.</c>): así ninguna clave de un
    /// apartado puede confundirse con una de esas.</remarks>
    public IReadOnlyList<string> FieldKeys { get; } = FieldKeysOf(Id, Kind);

    private static IReadOnlyList<string> FieldKeysOf(string id, SectionKind kind) => kind switch
    {
        SectionKind.Acuity or SectionKind.Near or SectionKind.PerEye or SectionKind.Pressure => [$"{id}-right", $"{id}-left"],
        _ => [id],
    };
}
