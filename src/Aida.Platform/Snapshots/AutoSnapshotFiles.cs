using System.Globalization;
using System.Text.RegularExpressions;

namespace Aida.Platform.Snapshots;

/// <summary>Los nombres de las copias automáticas, y el reparto de las viejas.</summary>
/// <remarks>
/// <para>El reparto solo toca los archivos cuyo nombre cumple el patrón exacto. Una carpeta de copias puede tener más
/// archivos de otras cosas; borrar uno que no es nuestro sería un daño que nadie esperaría de una copia (ADR 0043).</para>
/// <para>El nombre lleva la fecha y la hora en que empieza el intento: así, ordenar por nombre es ordenar por antigüedad.</para>
/// </remarks>
internal static class AutoSnapshotFiles
{
    private const string Prefix = "aida-";
    private const string Extension = ".aidacopia";
    private const string TemporaryExtension = ".tmp";
    private const string NameFormat = "yyyyMMdd-HHmmss";

    private static readonly Regex _name = new($"^{Prefix}[0-9]{{8}}-[0-9]{{6}}{Regex.Escape(Extension)}$", RegexOptions.CultureInvariant);

    /// <summary>El nombre definitivo de una copia que empieza en ese instante.</summary>
    internal static string FinalName(DateTimeOffset startedAt) =>
        $"{Prefix}{startedAt.ToString(NameFormat, CultureInfo.InvariantCulture)}{Extension}";

    /// <summary>El nombre del archivo mientras se escribe: no cuenta como copia hasta que se verifica y se renombra.</summary>
    internal static string TemporaryName(DateTimeOffset startedAt) => FinalName(startedAt) + TemporaryExtension;

    /// <summary>Si un nombre es de una copia automática, con el patrón exacto.</summary>
    internal static bool IsCopyName(string name) => _name.IsMatch(name);

    /// <summary>Borra las copias automáticas que pasan de las que se guardan, empezando por las más viejas.</summary>
    /// <param name="folder">La carpeta de las copias.</param>
    /// <param name="keep">Cuántas se guardan.</param>
    /// <param name="delete">Cómo se borra un archivo, por su ruta completa.</param>
    /// <returns>Cuántas copias viejas no se dejaron borrar; 0 si se borraron todas las que sobraban.</returns>
    /// <remarks>Intenta cada una por separado: una ocupada por otro programa no impide borrar las demás. Las que quedan se
    /// vuelven a intentar con la copia siguiente, porque siguen sobrando.</remarks>
    internal static int Prune(string folder, int keep, Action<string> delete)
    {
        var copies = Directory.EnumerateFiles(folder)
            .Select(Path.GetFileName)
            .Where(name => name is not null && IsCopyName(name))
            .Order(StringComparer.Ordinal)
            .Reverse()
            .ToList();
        var leftover = 0;
        foreach (var old in copies.Skip(keep))
        {
            try
            {
                delete(Path.Combine(folder, old!));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                leftover++;
            }
        }

        return leftover;
    }
}
