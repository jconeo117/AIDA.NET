using System.Globalization;
using System.Text.RegularExpressions;
using Aida.Platform.Packs;
using YamlDotNet.RepresentationModel;

namespace Aida.Arms.Health.Setup;

/// <summary>Lee la forma de la plantilla de <c>encounter.yaml</c>: los grupos, los apartados, los retirados y las medidas.</summary>
/// <remarks>
/// <para>Vive aparte de <see cref="EncounterTemplate"/> para que la plantilla sea lo que usa la atención, y las reglas de carga
/// estén en un solo sitio. Un archivo que no cuadra no arranca el brazo: un apartado mal leído se firmaría sin que nadie lo
/// viera, y eso es peor que no arrancar.</para>
/// <para>Las reglas que se comprueban: cada tipo es uno de los conocidos; cada apartado declara un grupo que existe; un
/// retirado no repite el id de un apartado vigente; la agudeza, la presión y la visión próxima tienen su bloque de medidas,
/// con un rango coherente y valores no vacíos; los motivos de lo vacío son una lista no vacía, sin repetidos (ADR 0042).</para>
/// </remarks>
internal static class EncounterTemplateReader
{
    private static readonly Regex _identifier = new("^[a-z][a-z_]*$", RegexOptions.CultureInvariant);

    /// <summary>Los grupos, en el orden del archivo.</summary>
    /// <param name="root">El mapa raíz de <c>encounter.yaml</c>.</param>
    /// <param name="path">La ruta, para el mensaje de error.</param>
    /// <returns>Los grupos; obligatorios, porque cada apartado pertenece a uno.</returns>
    /// <exception cref="InvalidDataException">Si falta la lista, un grupo no es un mapa o su id no cuadra.</exception>
    internal static IReadOnlyList<EncounterGroup> Groups(YamlMappingNode root, string path) =>
        Items(root, "groups", path, required: true, "grupo")
            .Select(map => new EncounterGroup(Identifier(Required(map, "id", path, "un grupo"), path, "grupo"), Required(map, "label", path, "un grupo")))
            .ToList();

    /// <summary>Los apartados vigentes, en el orden del archivo.</summary>
    /// <param name="root">El mapa raíz de <c>encounter.yaml</c>.</param>
    /// <param name="path">La ruta, para el mensaje de error.</param>
    /// <param name="groups">Los grupos declarados; cada apartado tiene que usar uno.</param>
    /// <returns>Los apartados.</returns>
    /// <exception cref="InvalidDataException">Si un apartado se repite, su grupo no existe, o un tipo, un indicador o un id no cuadra.</exception>
    internal static IReadOnlyList<EncounterSection> Sections(YamlMappingNode root, string path, IReadOnlyList<EncounterGroup> groups)
    {
        var found = new List<EncounterSection>();
        foreach (var map in Items(root, "sections", path, required: true, "apartado"))
        {
            var id = Identifier(Required(map, "id", path, "un apartado"), path, "apartado");
            if (found.Any(section => section.Id == id))
            {
                throw Invalid(path, $"el apartado «{id}» aparece dos veces");
            }

            var group = Required(map, "group", path, "un apartado");
            if (!groups.Any(declared => declared.Id == group))
            {
                throw Invalid(path, $"el grupo «{group}» de «{id}» no está declarado en 'groups'");
            }

            var required = Flag(map, "required", path, id, absent: null);
            var reason = Flag(map, "reason", path, id, absent: true);
            if (!reason && !required)
            {
                throw Invalid(path, $"«{id}» no puede tener 'reason: false' si es opcional: no hay nada que exigir");
            }

            found.Add(new EncounterSection(id, Required(map, "label", path, "un apartado"), required,
                Kind(map, id, path), group, Flag(map, "carry", path, id, absent: false), reason));
        }

        return found;
    }

    /// <summary>Los apartados retirados de la plantilla 1, para leer lo firmado con ellos.</summary>
    /// <param name="root">El mapa raíz de <c>encounter.yaml</c>.</param>
    /// <param name="path">La ruta, para el mensaje de error.</param>
    /// <param name="sections">Los apartados vigentes; un retirado no puede repetir uno de ellos.</param>
    /// <returns>Los retirados, como apartados de texto no obligatorios; vacío si la lista no está.</returns>
    /// <exception cref="InvalidDataException">Si un retirado se repite o su id sigue vigente.</exception>
    internal static IReadOnlyList<EncounterSection> Retired(YamlMappingNode root, string path, IReadOnlyList<EncounterSection> sections)
    {
        var found = new List<EncounterSection>();
        foreach (var map in Items(root, "retired", path, required: false, "apartado retirado"))
        {
            var id = Identifier(Required(map, "id", path, "un apartado retirado"), path, "apartado retirado");
            if (sections.Any(section => section.Id == id))
            {
                throw Invalid(path, $"el apartado retirado «{id}» sigue vigente");
            }

            if (found.Any(section => section.Id == id))
            {
                throw Invalid(path, $"el apartado retirado «{id}» aparece dos veces");
            }

            found.Add(new EncounterSection(id, Required(map, "label", path, "un apartado retirado"), false));
        }

        return found;
    }

    /// <summary>Los motivos de lo vacío, en el orden del archivo.</summary>
    /// <param name="root">El mapa raíz de <c>encounter.yaml</c>.</param>
    /// <param name="path">La ruta, para el mensaje de error.</param>
    /// <returns>Los motivos; nunca vacío, porque un hueco que no admite motivo se firma con uno escrito.</returns>
    /// <exception cref="InvalidDataException">Si la lista falta o está vacía, un código se repite o no cuadra, o un texto está vacío.</exception>
    internal static IReadOnlyList<AbsentReason> AbsentReasons(YamlMappingNode root, string path)
    {
        var found = new List<AbsentReason>();
        foreach (var map in Items(root, "absent_reasons", path, required: true, "motivo"))
        {
            var id = Identifier(Required(map, "id", path, "un motivo"), path, "motivo");
            if (found.Any(reason => reason.Id == id))
            {
                throw Invalid(path, $"el motivo «{id}» aparece dos veces");
            }

            var label = Required(map, "label", path, "un motivo");
            if (label.Trim().Length == 0)
            {
                throw Invalid(path, $"el texto del motivo «{id}» está vacío");
            }

            found.Add(new AbsentReason(id, label));
        }

        return found.Count > 0 ? found : throw Invalid(path, "la lista 'absent_reasons' está vacía");
    }

    /// <summary>Las medidas: el rango y los valores de la agudeza, la presión y la visión próxima.</summary>
    /// <param name="root">El mapa raíz de <c>encounter.yaml</c>.</param>
    /// <param name="path">La ruta, para el mensaje de error.</param>
    /// <param name="sections">Los apartados vigentes; si hay agudeza o presión, su bloque es obligatorio.</param>
    /// <returns>Las reglas de medida.</returns>
    /// <exception cref="InvalidDataException">Si falta un bloque que un apartado necesita, el rango está al revés, o un valor de
    /// la lista está vacío.</exception>
    internal static MeasureRules Measures(YamlMappingNode root, string path, IReadOnlyList<EncounterSection> sections)
    {
        var block = PlatformYaml.Child(root, "measures") as YamlMappingNode;
        var acuity = block is null ? null : PlatformYaml.Child(block, "acuity") as YamlMappingNode;
        var pressure = block is null ? null : PlatformYaml.Child(block, "pressure") as YamlMappingNode;
        var near = block is null ? null : PlatformYaml.Child(block, "near") as YamlMappingNode;
        if ((acuity is null && sections.Any(section => section.Kind == SectionKind.Acuity))
            || (pressure is null && sections.Any(section => section.Kind == SectionKind.Pressure))
            || (near is null && sections.Any(section => section.Kind == SectionKind.Near)))
        {
            throw Invalid(path, "hay apartados de agudeza, de presión o de visión próxima y falta su bloque en 'measures'");
        }

        return new MeasureRules(
            acuity is null ? null : Acuity(acuity, path),
            pressure is null ? null : Pressure(pressure, path),
            near is null ? null : Near(near, path));
    }

    private static MeasureRules.AcuityLimits Acuity(YamlMappingNode map, string path)
    {
        var numerator = Integer(map, "numerator", path);
        var min = Integer(map, "min", path);
        var max = Integer(map, "max", path);
        RangeOf(min, max, "agudeza", path);
        return new MeasureRules.AcuityLimits(numerator, min, max, Values(map, "agudeza", path));
    }

    private static MeasureRules.PressureLimits Pressure(YamlMappingNode map, string path)
    {
        var min = Integer(map, "min", path);
        var max = Integer(map, "max", path);
        RangeOf(min, max, "presión", path);
        return new MeasureRules.PressureLimits(min, max, Values(map, "presión", path));
    }

    private static MeasureRules.NearLimits Near(YamlMappingNode map, string path)
    {
        var prefix = Required(map, "prefix", path, "una medida").Trim();
        if (prefix.Length == 0)
        {
            throw Invalid(path, "el 'prefix' de la visión próxima está vacío");
        }

        var min = Integer(map, "min", path);
        var max = Integer(map, "max", path);
        RangeOf(min, max, "visión próxima", path);
        return new MeasureRules.NearLimits(prefix, min, max, Values(map, "visión próxima", path));
    }

    private static void RangeOf(int min, int max, string measure, string path)
    {
        if (min > max)
        {
            throw Invalid(path, $"el mínimo de la {measure} es mayor que el máximo");
        }
    }

    private static IReadOnlyList<string> Values(YamlMappingNode map, string measure, string path)
    {
        if (PlatformYaml.Child(map, "values") is not YamlSequenceNode list)
        {
            throw Invalid(path, $"falta la lista 'values' de la {measure}");
        }

        return list.Select(node => PlatformYaml.Text(node)?.Trim() is { Length: > 0 } value
                ? value
                : throw Invalid(path, $"hay un valor vacío en la lista de la {measure}"))
            .ToList();
    }

    private static int Integer(YamlMappingNode map, string key, string path) =>
        int.TryParse(Required(map, key, path, "una medida"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Invalid(path, $"'{key}' tiene que ser un número entero");

    private static SectionKind Kind(YamlMappingNode map, string id, string path) => PlatformYaml.Text(PlatformYaml.Child(map, "kind")) switch
    {
        null or "text" => SectionKind.Text,
        "per_eye" => SectionKind.PerEye,
        "acuity" => SectionKind.Acuity,
        "pressure" => SectionKind.Pressure,
        "near" => SectionKind.Near,
        var other => throw Invalid(path, $"el tipo «{other}» de «{id}» no existe (text, per_eye, acuity, pressure o near)"),
    };

    /// <summary>Un indicador sí o no. Si falta, vale <paramref name="absent"/>; si no lo es, se exige.</summary>
    private static bool Flag(YamlMappingNode map, string key, string path, string id, bool? absent)
    {
        if (PlatformYaml.Child(map, key) is null)
        {
            return absent ?? throw Invalid(path, $"falta '{key}' en «{id}»");
        }

        return PlatformYaml.Text(PlatformYaml.Child(map, key)) switch
        {
            "true" => true,
            "false" => false,
            _ => throw Invalid(path, $"'{key}' de «{id}» debe ser true o false"),
        };
    }

    private static string Identifier(string id, string path, string what) =>
        _identifier.IsMatch(id) ? id : throw Invalid(path, $"el {what} «{id}» no es un identificador válido (^[a-z][a-z_]*$)");

    private static IReadOnlyList<YamlMappingNode> Items(YamlMappingNode root, string key, string path, bool required, string what)
    {
        var node = PlatformYaml.Child(root, key);
        if (node is null)
        {
            if (required)
            {
                throw Invalid(path, $"falta la lista '{key}'");
            }

            return [];
        }

        if (node is not YamlSequenceNode list)
        {
            throw Invalid(path, $"'{key}' tiene que ser una lista");
        }

        return list.Select(item => item as YamlMappingNode ?? throw Invalid(path, $"cada {what} es un mapa")).ToList();
    }

    private static string Required(YamlMappingNode map, string key, string path, string what) =>
        PlatformYaml.Text(PlatformYaml.Child(map, key)) ?? throw Invalid(path, $"falta '{key}' en {what}");

    private static InvalidDataException Invalid(string path, string message) => new($"{path}: {message}");
}
