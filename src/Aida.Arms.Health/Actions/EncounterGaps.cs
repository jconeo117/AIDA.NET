using Aida.Arms.Health.Desk;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;

namespace Aida.Arms.Health.Actions;

/// <summary>Calcula los huecos de una atención y aplica los motivos que eligió el profesional al firmarla (ADR 0042).</summary>
/// <remarks>
/// <para>Sustituye a la escritura automática de un texto fijo en cada hueco (N019, D2). AIDA ya no escribe nada en un hueco por
/// su cuenta: el texto que queda es el motivo que elige quien firma, y así lo firmado dice por qué falta cada cosa.</para>
/// <para>Un hueco se decide por apartado, y solo se parte por ojo si el apartado por ojo está empezado a medias. Un opcional del
/// todo vacío no tiene hueco: no existe para la historia.</para>
/// <para>La regla está aquí y no en la pantalla: el <c>required</c> del selector es comodidad, y si alguien manda el formulario a
/// mano, la herramienta rechaza igual.</para>
/// </remarks>
internal static class EncounterGaps
{
    /// <summary>El prefijo de la clave que guarda el código del motivo de cada campo: <c>absent.&lt;campo&gt;</c>.</summary>
    /// <remarks>Lleva punto como la copia de la identificación (ADR 0041), para que ningún apartado pueda escribirla a mano. El
    /// registro lee el código de aquí, sin depender del texto.</remarks>
    internal const string AbsentPrefix = "absent.";

    /// <summary>Los huecos de una atención, en el orden de los apartados de la plantilla y, dentro de uno, el de sus campos.</summary>
    /// <param name="template">La plantilla, con los apartados y si cada uno admite motivo.</param>
    /// <param name="fields">Los campos de la atención.</param>
    /// <returns>Los huecos; vacío si no falta nada.</returns>
    /// <remarks>El orden es del determinismo: la pantalla y el rechazo lo recorren tal cual, sin ordenar después.</remarks>
    internal static IReadOnlyList<EncounterGap> Of(EncounterTemplate template, IReadOnlyDictionary<string, string> fields)
    {
        var gaps = new List<EncounterGap>();
        foreach (var section in template.Sections)
        {
            var empty = section.FieldKeys.Where(key => fields.GetValueOrDefault(key, string.Empty).Trim().Length == 0).ToList();
            if (empty.Count == 0 || (empty.Count == section.FieldKeys.Count && !section.Required))
            {
                continue;
            }

            if (empty.Count == section.FieldKeys.Count)
            {
                gaps.Add(new EncounterGap(section.Id, section, section.FieldKeys, section.Reason));
            }
            else
            {
                gaps.AddRange(empty.Select(key => new EncounterGap(key, section, [key], section.Reason)));
            }
        }

        return gaps;
    }

    /// <summary>Aplica los motivos a los huecos, o dice por qué no se puede firmar.</summary>
    /// <param name="template">La plantilla, con los motivos del pack.</param>
    /// <param name="fields">Los campos de la atención; se modifican en el sitio: cada hueco recibe su motivo y su código.</param>
    /// <param name="reasons">Los motivos elegidos, por la clave del hueco, con el código del motivo como valor.</param>
    /// <returns>El primer rechazo, en este orden: <c>missing_core</c>, <c>bad_reason</c>, <c>missing_reason</c>; o <see langword="null"/>
    /// si todo hueco tiene su motivo y se aplicaron.</returns>
    /// <remarks>Un motivo vacío cuenta como si faltara: es lo que llega cuando el selector se queda en su primera opción. Un motivo
    /// vacío de una clave que no es un hueco se ignora, por la misma razón.</remarks>
    internal static ToolResult? Apply(EncounterTemplate template, Dictionary<string, string> fields, IReadOnlyDictionary<string, string> reasons)
    {
        var gaps = Of(template, fields);
        if (gaps.Any(gap => !gap.ReasonAllowed))
        {
            return ToolResult.Rejected("missing_core");
        }

        var keys = gaps.Select(gap => gap.Key).ToHashSet(StringComparer.Ordinal);
        var chosen = reasons.Where(pair => pair.Value.Trim().Length > 0).ToList();
        if (chosen.Any(pair => !keys.Contains(pair.Key) || template.AbsentReasonOf(pair.Value.Trim()) is null))
        {
            return ToolResult.Rejected("bad_reason");
        }

        if (gaps.Any(gap => !reasons.TryGetValue(gap.Key, out var code) || code.Trim().Length == 0))
        {
            return ToolResult.Rejected("missing_reason");
        }

        foreach (var gap in gaps)
        {
            var reason = template.AbsentReasonOf(reasons[gap.Key].Trim())!;
            foreach (var key in gap.FieldKeys)
            {
                fields[key] = reason.Label;
                fields[AbsentPrefix + key] = reason.Id;
            }
        }

        return null;
    }
}
