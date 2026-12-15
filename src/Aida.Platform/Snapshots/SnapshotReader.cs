using System.Formats.Tar;
using System.Globalization;
using System.Security.Cryptography;
using Aida.Platform.Keys;

namespace Aida.Platform.Snapshots;

/// <summary>Lee una copia ya descifrada y la deja en una carpeta: el único lector de entradas, para restaurar y para verificar.</summary>
/// <remarks>
/// <para>Restaurar (<see cref="SnapshotStager"/>) y verificar (<see cref="SnapshotVerifier"/>) tienen que leer exactamente lo mismo.
/// Si cada uno tuviera su lector, una copia podría verificar bien y restaurarse mal, o al revés; por eso hay uno solo.</para>
/// <para>Solo acepta las entradas de la lista cerrada de <see cref="SnapshotEntries"/>, una vez cada una, y exige el manifiesto
/// y la base con la clave: una copia sin ellos no es de AIDA.</para>
/// </remarks>
internal static class SnapshotReader
{
    /// <summary>Extrae la copia en <paramref name="staging"/> y devuelve su manifiesto.</summary>
    /// <param name="decrypted">La copia ya descifrada, en su tar. No se cierra.</param>
    /// <param name="staging">La carpeta donde se dejan la base y la clave envuelta.</param>
    /// <param name="protector">El protector de este equipo, con el que se envuelve la clave que trae la copia.</param>
    /// <returns>El manifiesto.</returns>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.UnsafePath"/> o <see cref="SnapshotError.BadFile"/>, según la entrada.</exception>
    internal static IReadOnlyDictionary<string, string> Read(Stream decrypted, string staging, IKeyProtector protector)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string>? manifest = null;
        using var tar = new TarReader(decrypted, leaveOpen: true);
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
            {
                throw new SnapshotException(SnapshotError.UnsafePath);
            }

            if (!SnapshotEntries.IsAllowed(entry.Name) || !names.Add(entry.Name))
            {
                throw new SnapshotException(SnapshotError.UnsafePath);
            }

            if (names.Count == 1 && entry.Name != SnapshotEntries.Manifest)
            {
                throw new SnapshotException(SnapshotError.BadFile);
            }

            if (entry.Name == SnapshotEntries.Manifest)
            {
                manifest = SnapshotManifest.ReadEntry(entry);
            }
            else
            {
                Save(entry, staging, protector);
            }
        }

        // Lo que queda después del tar también cuenta: el descifrado verifica el último trozo y el fin del archivo.
        decrypted.CopyTo(Stream.Null);
        if (manifest is null || !names.Contains(SnapshotEntries.Database) || !names.Contains(SnapshotEntries.Key))
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        return manifest["files"] == (names.Count - 1).ToString(CultureInfo.InvariantCulture)
            ? manifest
            : throw new SnapshotException(SnapshotError.BadFile);
    }

    private static void Save(TarEntry entry, string staging, IKeyProtector protector)
    {
        if (entry.Name == SnapshotEntries.Key)
        {
            SaveKey(entry, staging, protector);
            return;
        }

        var target = entry.Name == SnapshotEntries.Database
            ? Path.Combine(staging, SnapshotEntries.Database)
            : Path.Combine(staging, entry.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        entry.DataStream?.CopyTo(output);
    }

    private static void SaveKey(TarEntry entry, string staging, IKeyProtector protector)
    {
        if (entry.Length != MachineKey.Length || entry.DataStream is null)
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        var raw = new byte[MachineKey.Length];
        try
        {
            entry.DataStream.ReadExactly(raw);
            MachineKey.WriteNew(Path.Combine(staging, "keys", "machine.key"), raw, protector);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
