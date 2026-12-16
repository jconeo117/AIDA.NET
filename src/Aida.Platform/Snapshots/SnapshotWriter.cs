using System.Formats.Tar;
using System.Globalization;
using System.Security.Cryptography;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Snapshots;

/// <summary>Hace la copia: la base, la configuración y la clave del equipo, cifradas con una frase.</summary>
/// <remarks>
/// <para>Es <c>create_snapshot</c> de la 0.1 (<c>snapshot.py:69-90</c>), con dos diferencias (ADR 0036): entra la base
/// entera, en una copia coherente hecha con <c>VACUUM INTO</c>, que recoge lo que aún está en el WAL, y entra la clave
/// **en bruto**, porque el archivo <c>machine.key</c> va envuelto con DPAPI y no serviría en otro equipo.</para>
/// <para>Quien tiene el archivo y la frase lo puede leer todo. Por eso pide un permiso propio y queda en la auditoría.</para>
/// </remarks>
public sealed class SnapshotWriter
{
    private readonly PlatformDatabase _database;
    private readonly MachineKey _key;
    private readonly ServerPaths _paths;
    private readonly TimeProvider _time;

    /// <summary>Crea el escritor.</summary>
    /// <param name="database">La base que se copia.</param>
    /// <param name="key">La clave del equipo.</param>
    /// <param name="paths">Las rutas: la configuración y la carpeta de paso.</param>
    /// <param name="time">El reloj del manifiesto.</param>
    public SnapshotWriter(PlatformDatabase database, MachineKey key, ServerPaths paths, TimeProvider time)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _key = key ?? throw new ArgumentNullException(nameof(key));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Escribe la copia cifrada con la frase de la copia manual (AIDACOPIA2).</summary>
    /// <param name="output">Adónde se escribe. No se cierra.</param>
    /// <param name="passphrase">La frase, de 12 caracteres o más.</param>
    /// <returns>Cuántos archivos lleva, sin contar el manifiesto.</returns>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.Weak"/> si la frase es corta;
    /// <see cref="SnapshotError.TooLarge"/> si pasa de 1 GiB.</exception>
    /// <remarks>La copia de la base se borra al terminar, también tras un error: no queda ninguna copia en claro en la carpeta de paso.</remarks>
    public int Write(Stream output, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (passphrase is null || passphrase.Length < SnapshotFormat.MinPassphrase)
        {
            throw new SnapshotException(SnapshotError.Weak);
        }

        var staged = Stage();
        try
        {
            using var cipher = new ChunkEncryptingStream(output, passphrase);
            return Archive(cipher, staged);
        }
        finally
        {
            DeleteCopy(staged.Copy);
        }
    }

    /// <summary>Escribe la copia cifrada con la clave de la copia automática (AIDACOPIA3), una clave por archivo.</summary>
    /// <param name="output">Adónde se escribe. No se cierra.</param>
    /// <param name="snapshotKey">La clave de la copia; quien llama la borra.</param>
    /// <param name="installSalt">La sal de la instalación, que la cabecera guarda.</param>
    /// <param name="iterations">Las iteraciones con las que se hizo la clave de la copia.</param>
    /// <returns>Cuántos archivos lleva, sin contar el manifiesto.</returns>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.TooLarge"/> si pasa de 1 GiB.</exception>
    /// <remarks>Lo llama solo la copia automática. Su cuerpo es el de <see cref="Write"/>: solo cambia quién cifra, así que las dos
    /// copias contienen exactamente lo mismo y la copia manual de N011 no cambia de comportamiento.</remarks>
    internal int WriteRecoverable(Stream output, ReadOnlySpan<byte> snapshotKey, ReadOnlySpan<byte> installSalt, int iterations)
    {
        ArgumentNullException.ThrowIfNull(output);
        var staged = Stage();
        try
        {
            using var cipher = new ChunkEncryptingStream(output, snapshotKey, installSalt, iterations);
            return Archive(cipher, staged);
        }
        finally
        {
            DeleteCopy(staged.Copy);
        }
    }

    /// <summary>Hace la copia coherente de la base y revisa el tamaño, antes de que salga ningún byte al archivo.</summary>
    /// <returns>La copia de la base y los archivos de configuración que entran.</returns>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.NotPrepared"/> si no se puede crear la carpeta de paso, copiar la
    /// base o medir los archivos; <see cref="SnapshotError.TooLarge"/> si pasa de 1 GiB.</exception>
    /// <remarks>El tamaño se mira antes de cifrar: pasarse del tope no deja un archivo a medias en la carpeta de las copias. Los
    /// fallos de la carpeta de paso se traducen aquí, donde se sabe qué se estaba haciendo: la copia manual los muestra como un
    /// motivo y la automática los registra, en vez de que un error de almacenamiento llegue al navegador como un 500. Si limpiar
    /// la copia a medias también falla, ese segundo fallo se descarta y la causa original es la que sale.</remarks>
    private Staged Stage()
    {
        var copy = Path.Combine(_paths.TemporaryDirectory, $"{RandomNumberGenerator.GetHexString(32, lowercase: true)}.db");
        try
        {
            Directory.CreateDirectory(_paths.TemporaryDirectory);
            CopyDatabase(copy);
            var configFiles = ConfigFiles();
            var total = new FileInfo(copy).Length + MachineKey.Length + configFiles.Sum(path => new FileInfo(path).Length);
            if (total > SnapshotFormat.MaxBytes)
            {
                throw new SnapshotException(SnapshotError.TooLarge);
            }

            return new Staged(copy, configFiles);
        }
        catch (Exception failure)
        {
            DeleteCopyQuietly(copy);
            if (failure is SqliteException or IOException or UnauthorizedAccessException)
            {
                throw new SnapshotException(SnapshotError.NotPrepared, failure);
            }

            throw;
        }
    }

    /// <summary>Escribe el tar de la copia, con su manifiesto, en el flujo cifrador que recibe.</summary>
    /// <param name="cipher">El flujo que cifra. Quien lo crea lo cierra: así el último trozo sale después del tar.</param>
    /// <param name="staged">La base copiada y los archivos de configuración.</param>
    /// <returns>Cuántos archivos lleva, sin contar el manifiesto.</returns>
    private int Archive(Stream cipher, Staged staged)
    {
        var files = 2 + staged.ConfigFiles.Count;
        using var tar = new TarWriter(cipher, TarEntryFormat.Ustar, leaveOpen: true);
        WriteManifest(tar, files);
        using (var database = File.OpenRead(staged.Copy))
        {
            Add(tar, SnapshotEntries.Database, database);
        }

        WriteKey(tar);
        foreach (var path in staged.ConfigFiles)
        {
            using var data = File.OpenRead(path);
            Add(tar, SnapshotEntries.ConfigPrefix + new FileInfo(path).Name, data);
        }

        return files;
    }

    private void CopyDatabase(string destinationFile)
    {
        using var source = _database.Open();
        using var command = source.CreateCommand();
        command.CommandText = "VACUUM INTO $path;";
        command.Parameters.AddWithValue("$path", destinationFile);
        command.ExecuteNonQuery();
    }

    private IReadOnlyList<string> ConfigFiles()
    {
        if (!Directory.Exists(_paths.ConfigDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(_paths.ConfigDirectory)
            .Where(path => SnapshotEntries.IsAllowed(SnapshotEntries.ConfigPrefix + new FileInfo(path).Name))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private void WriteManifest(TarWriter tar, int files)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["aida_version"] = SnapshotManifest.AidaVersion(),
            ["created"] = SnapshotManifest.Timestamp(_time.GetLocalNow()),
            ["files"] = files.ToString(CultureInfo.InvariantCulture),
            ["format"] = SnapshotManifest.Format,
        };
        using var manifest = new MemoryStream(SnapshotManifest.Serialize(values));
        Add(tar, SnapshotEntries.Manifest, manifest);
    }

    private void WriteKey(TarWriter tar)
    {
        var raw = _key.Export();
        try
        {
            using var stream = new MemoryStream(raw);
            Add(tar, SnapshotEntries.Key, stream);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    private static void Add(TarWriter tar, string name, Stream data) =>
        tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = data });

    /// <summary>Lo que la copia necesita de la base y de la configuración, ya comprobado en tamaño.</summary>
    /// <param name="Copy">La copia de la base, en la carpeta de paso.</param>
    /// <param name="ConfigFiles">Los archivos de configuración que entran, en orden.</param>
    private sealed record Staged(string Copy, IReadOnlyList<string> ConfigFiles);

    private static void DeleteCopy(string copy)
    {
        File.Delete(copy);
        File.Delete($"{copy}-wal");
        File.Delete($"{copy}-shm");
    }

    /// <summary>Limpia la copia a medias de un intento que ya falló, sin que la limpieza tape la causa.</summary>
    /// <remarks>Si la carpeta de paso no deja borrar, lo que importa es por qué falló el intento, no por qué falló la limpieza.</remarks>
    private static void DeleteCopyQuietly(string copy)
    {
        try
        {
            DeleteCopy(copy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Queda un archivo de paso que ningún intento reutiliza; el que falló ya tiene su motivo.
        }
    }
}
