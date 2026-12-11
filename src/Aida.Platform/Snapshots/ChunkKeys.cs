using System.Security.Cryptography;

namespace Aida.Platform.Snapshots;

/// <summary>De dónde sale la clave de cada formato: el único punto que decide cómo se abre o se cifra un archivo.</summary>
/// <remarks>
/// <para>Los dos flujos de trozos no duplican esta decisión. Cifrar y descifrar comparten la misma fuente por formato: si
/// una lectura y una escritura derivaran la clave de dos maneras, una copia que se escribe bien no se leería después.</para>
/// <para>Cada clave en bruto se borra con <c>CryptographicOperations.ZeroMemory</c> en cuanto
/// <see cref="AesGcm"/> ya tiene la suya: el objeto la copia, y la copia en bruto no hace falta más.</para>
/// </remarks>
internal static class ChunkKeys
{
    /// <summary>La clave de AIDACOPIA2: la frase, con la sal y las iteraciones de la cabecera.</summary>
    /// <param name="passphrase">La frase de la copia.</param>
    /// <param name="salt">La sal de la cabecera.</param>
    /// <param name="iterations">Las iteraciones de la cabecera.</param>
    /// <returns>El cifrador del archivo.</returns>
    internal static AesGcm Passphrase(string passphrase, ReadOnlySpan<byte> salt, int iterations) =>
        Cipher(SnapshotFormat.DeriveKey(passphrase, salt, iterations));

    /// <summary>La clave de un archivo de AIDACOPIA3 a partir de la clave de la copia: la que usan la escritura y la verificación.</summary>
    /// <param name="snapshotKey">La clave de la copia; quien llama la borra.</param>
    /// <param name="fileSalt">La sal del archivo.</param>
    /// <returns>El cifrador del archivo.</returns>
    internal static AesGcm FromSnapshotKey(ReadOnlySpan<byte> snapshotKey, ReadOnlySpan<byte> fileSalt) =>
        Cipher(SnapshotFormat.FileKey(snapshotKey, fileSalt));

    /// <summary>La clave de un archivo de AIDACOPIA3 a partir de la frase de recuperación: la que usa la restauración.</summary>
    /// <param name="passphrase">La frase, tal como la escribió quien restaura.</param>
    /// <param name="installSalt">La sal de la instalación, de la cabecera.</param>
    /// <param name="iterations">Las iteraciones, de la cabecera.</param>
    /// <param name="fileSalt">La sal del archivo, de la cabecera.</param>
    /// <returns>El cifrador del archivo.</returns>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.BadPassphrase"/> si la frase no tiene la forma de una frase de
    /// recuperación: ni siquiera se intenta derivar una clave con ella.</exception>
    internal static AesGcm FromPhrase(string passphrase, ReadOnlySpan<byte> installSalt, int iterations, ReadOnlySpan<byte> fileSalt)
    {
        if (!RecoveryPhrase.TryNormalize(passphrase, out var normalized))
        {
            throw new SnapshotException(SnapshotError.BadPassphrase);
        }

        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, iterations);
        try
        {
            return FromSnapshotKey(snapshotKey, fileSalt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }
    }

    private static AesGcm Cipher(byte[] key)
    {
        try
        {
            return new AesGcm(key, SnapshotFormat.TagLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
