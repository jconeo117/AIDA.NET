using Aida.Arms.Health.Setup;

namespace Aida.Web.Components.Pages.Health;

/// <summary>El rótulo de cada campo de un apartado por ojo, de agudeza o de presión: el ojo y la corrección, con los textos del pack.</summary>
/// <remarks>Está en la web porque es lo que se ve, y los textos salen de <c>encounter.yaml</c> (lección 15). La posición del campo
/// dentro de <see cref="EncounterSection.FieldKeys"/> decide el ojo y la corrección: por eso el orden de esas claves es también
/// el orden de la pantalla.</remarks>
internal static class FieldCaption
{
    /// <summary>El rótulo de un campo.</summary>
    /// <param name="template">Los textos del pack.</param>
    /// <param name="section">El apartado al que pertenece el campo.</param>
    /// <param name="index">La posición del campo dentro de <see cref="EncounterSection.FieldKeys"/>.</param>
    /// <returns>El ojo, y en la agudeza también la corrección; vacío en un apartado de texto.</returns>
    internal static string Of(EncounterTemplate template, EncounterSection section, int index) => section.Kind switch
    {
        SectionKind.PerEye or SectionKind.Pressure => template[index == 0 ? "eye_right" : "eye_left"],
        SectionKind.Acuity => $"{template[index < 2 ? "eye_right" : "eye_left"]} · {template[index % 2 == 0 ? "acuity_uncorrected" : "acuity_corrected"]}",
        _ => string.Empty,
    };
}
