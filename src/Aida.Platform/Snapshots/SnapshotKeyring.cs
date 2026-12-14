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
/// <para>«No hay clave» y «no se puede leer ahora» son cosas distintas: un archivo ocupado por otro programa, o sin permiso,
/// sale como <see cref="AutoSnapshotError.KeyFileBlocked"/> y no pide una frase nueva, porque la guardada puede seguir
/// valiendo (ADR 0043).</para>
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
    /// <exception cref="AutoSnapshotException"><see cref="AutoSnapshotError.KeyFileBlocked"/> si el archivo está ocupado o sin
    /// permiso. La clave anterior sigue en su sitio.</exception>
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
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new AutoSnapshotException(AutoSnapshotError.KeyFileBlocked, RemoveLeftover(temporary, failure));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    /// <summary>Abre la clave de la copia guardada en este equipo, con su sal y sus iteraciones.</summary>
    /// <returns>La terna; quien llama la suelta. <see langword="null"/> si no hay clave guardada, no es de este equipo o no
    /// tiene la forma esperada.</returns>
    /// <exception cref="AutoSnapshotException"><see cref="AutoSnapshotError.KeyFileBlocked"/> si el archivo está ocupado o sin
    /// permiso: la clave puede estar bien, pero ahora no se puede saber.</exception>
    /// <remarks>Decide la lectura, sin preguntar antes si el archivo existe: con la carpeta sin permiso esa pregunta contesta que
    /// no, y eso llevaría a pedir una frase nueva cuando la guardada sigue valiendo.</remarks>
    public SnapshotSecret? TryOpen()
    {
        byte[] raw;
        try
        {
            raw = _protector.Unprotect(File.ReadAllBytes(_paths.SnapshotKeyFile));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or CryptographicException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AutoSnapshotException(AutoSnapshotError.KeyFileBlocked, exception);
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

    /// <summary>Borra el temporal que haya quedado, sin tapar el fallo que lo dejó.</summary>
    /// <returns>El fallo original, o los dos juntos si tampoco se pudo borrar.</returns>
    private static Exception RemoveLeftover(string temporary, Exception failure)
    {
        try
        {
            File.Delete(temporary);
            return failure;
        }
        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
        {
            return new AggregateException(failure, cleanup);
        }
    }
}
