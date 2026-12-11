using System.Security.Cryptography;
using System.Text.Json;
using Aida.Platform.Keys;
using Aida.Platform.Paths;

namespace Aida.Platform.Snapshots;

/// <summary>Comprueba una copia recién escrita: la descifra entera, la extrae y revisa la base, sin dejar nada en la carpeta de las copias.</summary>
/// <remarks>
/// <para>Una copia que no se puede leer es peor que no tenerla: por eso se verifica antes de darla por buena (ADR 0043). La
/// verificación usa el mismo lector que la restauración, <see cref="SnapshotReader"/>, para que pase solo lo que se restauraría.</para>
/// <para>La carpeta de paso se borra siempre, también si algo falla: la base de la copia no se queda en claro en el equipo.</para>
/// </remarks>
internal static class SnapshotVerifier
{
    /// <summary>Verifica un archivo de AIDACOPIA3 con la clave de su copia.</summary>
    /// <param name="file">El archivo que se acaba de escribir.</param>
    /// <param name="snapshotKey">La clave de la copia; quien llama la borra.</param>
    /// <param name="paths">Las rutas: la carpeta de paso sale de la temporal de la instalación.</param>
    /// <param name="protector">El protector de este equipo, con el que se extrae la clave.</param>
    /// <param name="armSchemaVersions">La versión de esquema que conoce este AIDA de cada brazo.</param>
    /// <exception cref="SnapshotException">Con el motivo del fallo: <see cref="SnapshotError.BadFile"/> si no se puede leer, o
    /// <see cref="SnapshotError.TooNew"/> si la base es de un AIDA más nuevo.</exception>
    internal static void Verify(string file, ReadOnlySpan<byte> snapshotKey, ServerPaths paths, IKeyProtector protector,
        IReadOnlyDictionary<string, int> armSchemaVersions)
    {
        var staging = Path.Combine(paths.TemporaryDirectory, $"verify-{RandomNumberGenerator.GetHexString(32, lowercase: true)}");
        Directory.CreateDirectory(staging);
        try
        {
            using var input = File.OpenRead(file);
            using var decrypting = new ChunkDecryptingStream(input, snapshotKey);
            SnapshotReader.Read(decrypting, staging, protector);
            StagedDatabase.Check(Path.Combine(staging, SnapshotEntries.Database), armSchemaVersions);
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or EndOfStreamException or JsonException)
        {
            throw new SnapshotException(SnapshotError.BadFile, exception);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }
}
