using System.Globalization;
using Aida.Arms.Health.Setup;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Actions;

/// <summary>Trae a un borrador nuevo lo que la persona ya tenía escrito en su última atención firmada (N019, E2).</summary>
/// <remarks>
/// <para>Los antecedentes, la corrección y los medicamentos previos, y los resultados de exámenes complementarios se copian una
/// vez a cada atención nueva, en vez de volver a escribirse en cada control. Solo se copian los apartados marcados
/// <c>carry</c>, y solo lo que tiene texto y no se firmó con un motivo: un campo con motivo no es un dato que traer.</para>
/// <para>El origen es la firmada más reciente. Una atención en borrador más reciente no vale: no se firmó, y su texto puede
/// ser una prueba a medias que nadie revisó.</para>
/// <para>Deja <c>carried.from</c> con el id del origen, para que quien revise el borrador sepa de dónde vino cada texto. La
/// clave lleva punto, como la copia de la identificación (ADR 0041), así ningún apartado puede escribirla a mano.</para>
/// </remarks>
internal static class EncounterCarry
{
    /// <summary>La clave del campo que guarda el id de la atención de la que se copió.</summary>
    internal const string CarriedFrom = "carried.from";

    /// <summary>Copia a un borrador recién creado lo traído de la última firmada de la persona.</summary>
    /// <param name="records">El almacén de los documentos de la petición.</param>
    /// <param name="template">La plantilla, con los apartados que se traen.</param>
    /// <param name="person">La persona.</param>
    /// <param name="draft">El borrador recién creado.</param>
    /// <param name="at">El instante de la copia.</param>
    /// <returns>El id de la atención de la que se copió, o <see langword="null"/> si no hay firmada o no había nada que traer.</returns>
    internal static long? Into(RecordStore records, EncounterTemplate template, long person, long draft, DateTimeOffset at)
    {
        var origin = records.ListFor(person, HealthDeclarations.RecordKind).FirstOrDefault(summary => summary.Status == RecordStatus.Signed);
        if (origin is null || records.Open(origin.Id) is not { } source)
        {
            return null;
        }

        var carried = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in template.Sections.Where(section => section.Carry).SelectMany(section => section.FieldKeys))
        {
            var value = source.Fields.GetValueOrDefault(key, string.Empty);
            if (value.Trim().Length > 0 && !source.Fields.ContainsKey(EncounterGaps.AbsentPrefix + key))
            {
                carried[key] = value;
            }
        }

        if (carried.Count == 0)
        {
            return null;
        }

        carried[CarriedFrom] = origin.Id.ToString(CultureInfo.InvariantCulture);
        records.SaveDraft(draft, carried, at);
        return origin.Id;
    }
}
