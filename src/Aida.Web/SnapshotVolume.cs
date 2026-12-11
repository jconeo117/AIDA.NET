namespace Aida.Web;

/// <summary>Dice si dos carpetas están en el mismo volumen: el mismo disco, o el mismo punto de montaje.</summary>
/// <remarks>
/// <para>Una copia en el mismo disco que la base no protege de nada: si el disco falla, se pierden las dos. Por eso el panel avisa.
/// En Linux la raíz de todas las rutas es <c>/</c>, así que se compara el punto de montaje más largo que contiene cada una, y no la
/// raíz de la ruta: si no, todas las carpetas parecerían del mismo disco.</para>
/// </remarks>
internal static class SnapshotVolume
{
    /// <summary>Si las dos rutas están en el mismo volumen.</summary>
    /// <param name="folder">La carpeta de las copias.</param>
    /// <param name="dataDirectory">La carpeta de datos de AIDA.</param>
    /// <returns><see langword="true"/> si las dos están en el mismo volumen.</returns>
    internal static bool Same(string folder, string dataDirectory) => MountOf(folder) == MountOf(dataDirectory);

    private static string MountOf(string path)
    {
        var full = Path.GetFullPath(path);
        return DriveInfo.GetDrives()
            .Select(drive => drive.RootDirectory.FullName)
            .Where(root => Contains(root, full))
            .OrderByDescending(root => root.Length)
            .FirstOrDefault() ?? Path.GetPathRoot(full) ?? string.Empty;
    }

    private static bool Contains(string root, string full)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.Equals(root, StringComparison.Ordinal) || full.StartsWith(prefix, StringComparison.Ordinal);
    }
}
