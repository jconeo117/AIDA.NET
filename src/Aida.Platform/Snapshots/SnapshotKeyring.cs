using System.Security.Cryptography;
using Aida.Platform.Keys;
using Aida.Platform.Paths;

namespace Aida.Platform.Snapshots;

/// <summary>Guarda en el equipo la clave de las copias automáticas, envuelta con su protección, y la vuelve a abrir.</summary>
/// <remarks>
/// <para>Es lo único de la copia automática que queda en el disco del equipo, y solo sirve en este equipo: el protector la
/// envuelve con la clave del equipo (ADR 0043, D2). La frase y la clave maestra no se guardan nunca.</para>
/// <para>Si la clave no se puede abrir (otro equipo, o una restauración que trajo otra clave del equipo), <see cref="TryOpen"/>
/// devuelve <see langword="null"/> y la pantalla pide generar la frase de nuevo, en vez de fallar en silencio.</para>
/// </remarks>
public sealed class SnapshotKeyring
{
    private const string TemporaryExtension = ".tmp";

    private readonly ServerPaths _paths;
    private readonly IKeyProtector _protector;

    /// <summary>Crea el llavero.</summary>
    /// <param name="paths">Las rutas, con la del archivo de la clave.</param>
    /// <param name="protector">El protector de la clave en este equipo.</param>
    public SnapshotKeyring(ServerPaths paths, IKeyProtector protector)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
    }

    /// <summary>Guarda la clave de la copia con su sal y sus iteraciones, sustituyendo la anterior.</summary>
    /// <param name="secret">La terna en claro. Quien llama la suelta.</param>
    /// <remarks>Se escribe en un archivo temporal y luego se renombra: si la escritura falla a mitad, la clave anterior sigue
    /// en su sitio y las copias ya hechas con ella siguen abriéndose. Crea la carpeta de la clave si no existe: el llavero no supone
    /// que otro la haya creado.</remarks>
    public void Store(SnapshotSecret secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        var file = _paths.SnapshotKeyFile;
        var temporary = file + TemporaryExtension;
        var raw = secret.ToBytes();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Delete(temporary);
            MachineKey.WriteNew(temporary, raw, _protector);
            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    /// <summary>Abre la clave de la copia guardada en este equipo, con su sal y sus iteraciones.</summary>
    /// <returns>La terna; quien llama la suelta. <see langword="null"/> si no hay clave guardada, no se puede abrir aquí o no
    /// tiene la forma esperada.</returns>
    /// <remarks>Cualquier fallo al abrir se lee como «no hay clave»: lo que importa a quien mira es si se puede hacer una copia
    /// hoy, no por qué no se abre, y el motivo queda en el estado de la copia.</remarks>
    public SnapshotSecret? TryOpen()
    {
        if (!File.Exists(_paths.SnapshotKeyFile))
        {
            return null;
        }

        byte[] raw;
        try
        {
            raw = _protector.Unprotect(File.ReadAllBytes(_paths.SnapshotKeyFile));
        }
        catch (CryptographicException)
        {
            return null;
        }

        try
        {
            return SnapshotSecret.TryParse(raw);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
