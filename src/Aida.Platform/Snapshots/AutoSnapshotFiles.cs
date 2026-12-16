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

    private static readonly Regex _temporaryName = new(
        $"^{Prefix}[0-9]{{8}}-[0-9]{{6}}{Regex.Escape(Extension)}{Regex.Escape(TemporaryExtension)}$", RegexOptions.CultureInvariant);

    /// <summary>El nombre definitivo de una copia que empieza en ese instante.</summary>
    internal static string FinalName(DateTimeOffset startedAt) =>
        $"{Prefix}{startedAt.ToString(NameFormat, CultureInfo.InvariantCulture)}{Extension}";

    /// <summary>El nombre del archivo mientras se escribe: no cuenta como copia hasta que se verifica y se renombra.</summary>
    internal static string TemporaryName(DateTimeOffset startedAt) => FinalName(startedAt) + TemporaryExtension;

    /// <summary>Si un nombre es de una copia automática, con el patrón exacto.</summary>
    internal static bool IsCopyName(string name) => _name.IsMatch(name);

    /// <summary>Si un nombre es de un temporal de los nuestros, con el patrón exacto.</summary>
    internal static bool IsTemporaryName(string name) => _temporaryName.IsMatch(name);

    /// <summary>Borra los temporales de intentos anteriores que quedaron en la carpeta.</summary>
    /// <param name="folder">La carpeta de las copias.</param>
    /// <param name="delete">Cómo se borra un archivo, por su ruta completa.</param>
    /// <remarks>Un temporal que no se dejó borrar no estropea nada, pero uno por hora llena la carpeta. Se vuelve a intentar al
    /// empezar cada copia. Solo toca el nombre exacto de los nuestros.</remarks>
    internal static void DeleteTemporaries(string folder, Action<string> delete)
    {
        List<string> temporaries;
        try
        {
            temporaries = Directory.EnumerateFiles(folder)
                .Where(path => IsTemporaryName(Path.GetFileName(path)))
                .Order(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var path in temporaries)
        {
            DeleteTemporary(path, delete);
        }
    }

    /// <summary>Borra el temporal de este intento, si existe.</summary>
    /// <param name="temporary">La ruta del temporal; <see langword="null"/> si el intento no llegó a crearlo o ya lo renombró.</param>
    /// <param name="delete">Cómo se borra un archivo, por su ruta completa.</param>
    /// <remarks>Si está ocupado se queda, y lo recoge la copia siguiente: el resultado del intento ya está decidido, y un fallo al
    /// limpiar no puede taparlo.</remarks>
    internal static void DeleteTemporary(string? temporary, Action<string> delete)
    {
        if (temporary is null || !File.Exists(temporary))
        {
            return;
        }

        try
        {
            delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Se queda donde está: DeleteTemporaries lo vuelve a intentar al empezar la copia siguiente.
        }
    }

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
