using Aida.Arms.Health.Setup;

namespace Aida.Arms.Health.Actions;

/// <summary>Pone «No consta.» en los campos vacíos de la atención al firmarla (ADR 0040, N019 D2).</summary>
/// <remarks>
/// <para>Se decide campo a campo y no apartado a apartado: un examen por ojo con el derecho escrito y el izquierdo vacío firma
/// «No consta.» solo en el izquierdo. Así lo firmado dice exactamente qué no se examinó, y no da por hecho un ojo que nadie
/// midió.</para>
/// <para>Un apartado opcional del todo vacío no se toca: no existe para la historia. Uno opcional con algo escrito sí se
/// completa, porque lo que falta en él es algo que se debió escribir.</para>
/// </remarks>
internal static class SectionFill
{
    /// <summary>Rellena con el texto de «No consta.» los campos vacíos que lo necesitan.</summary>
    /// <param name="template">La plantilla, con el texto y los apartados vigentes.</param>
    /// <param name="fields">Los campos del borrador; se modifican en el sitio.</param>
    internal static void NotRecorded(EncounterTemplate template, Dictionary<string, string> fields)
    {
        foreach (var section in template.Sections)
        {
            var empty = section.FieldKeys.Where(key => fields.GetValueOrDefault(key, string.Empty).Trim().Length == 0).ToList();
            if (!section.Required && empty.Count == section.FieldKeys.Count)
            {
                continue;
            }

            foreach (var key in empty)
            {
                fields[key] = template.NotRecorded;
            }
        }
    }
}
