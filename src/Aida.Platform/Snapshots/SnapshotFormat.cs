using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Aida.Platform.Snapshots;

/// <summary>Las constantes y las piezas del formato <c>.aidacopia</c>, en sus dos versiones.</summary>
/// <remarks>
/// <para>Una cabecera y trozos de 1 MiB, cada uno con su AES-GCM. El número del trozo va en el nonce y en los datos
/// asociados, junto con la cabecera y la marca de último: un trozo cambiado de sitio, uno quitado del final o una
/// cabecera retocada no verifican (ADR 0036).</para>
/// <para><c>AIDACOPIA2</c> es la copia manual de N011, con la frase. <c>AIDACOPIA3</c> es la automática (ADR 0043): la clave
/// de la copia sale de la frase de recuperación, y cada archivo lleva su propia clave, sacada con su sal. Así dos archivos
/// nunca comparten clave, y el nonce, que es solo el número del trozo, no se repite con la misma clave.</para>
/// <para>La 0.1 usaba scrypt y Fernet sobre el archivo entero (<c>snapshot.py:51-53</c>). La biblioteca base no trae
/// scrypt, y la base no cabe entera en memoria: PBKDF2 con las iteraciones de las contraseñas (ADR 0030) y trozos.</para>
/// </remarks>
internal static class SnapshotFormat
{
    internal const int SaltLength = 16;
    internal const int MagicLength = 11;
    internal const int IterationsOffset = MagicLength + SaltLength;
    internal const int HeaderLength = IterationsOffset + 4;
    internal const int RecoverableHeaderLength = HeaderLength + SaltLength;
    internal const int Iterations = 600_000;
    internal const int MaxIterations = 10_000_000;
    internal const int ChunkSize = 1 << 20;
    internal const int TagLength = 16;
    internal const int KeyLength = 32;
    internal const long MaxBytes = 1L << 30;
    internal const int MinPassphrase = 12;
    internal const byte MiddleChunk = 0x00;
    internal const byte LastChunk = 0x01;

    /// <summary>La clave de la copia sale de la frase de recuperación por PBKDF2 y HKDF; su <c>info</c> la separa de otros usos.</summary>
    /// <remarks>Cambiar esta cadena deja ilegibles todas las copias automáticas: es un formato, no un texto.</remarks>
    internal const string SnapshotKeyInfo = "aida-snapshot-v1";

    /// <summary>El uso de la frase para recuperar el acceso: separa esta clave de la de las copias.</summary>
    internal const string RecoveryKeyInfo = "aida-admin-recovery-v1";

    /// <summary>La clave de cada archivo sale de la clave de la copia y de su propia sal; el <c>info</c> la separa de la de la copia.</summary>
    internal const string FileKeyInfo = "aida-snapshot-file";

    internal static ReadOnlySpan<byte> Magic => "AIDACOPIA2\n"u8;

    internal static ReadOnlySpan<byte> RecoverableMagic => "AIDACOPIA3\n"u8;

    /// <summary>La clave de AIDACOPIA2: la frase, con la sal y las iteraciones de la cabecera.</summary>
    /// <remarks>La frase se pasa en bytes y estos se borran al salir: la copia manual sigue igual que en N011.</remarks>
    internal static byte[] DeriveKey(string passphrase, ReadOnlySpan<byte> salt, int iterations)
    {
        var phrase = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(phrase, salt, iterations, HashAlgorithmName.SHA256, KeyLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(phrase);
        }
    }

    /// <summary>La clave de la copia: PBKDF2 de la frase normalizada con la sal de la instalación, y HKDF-Expand.</summary>
    /// <param name="normalizedPhrase">La frase, ya normalizada (32 símbolos, sin guiones).</param>
    /// <param name="installSalt">La sal de la instalación, de 16 bytes.</param>
    /// <param name="iterations">Las iteraciones de PBKDF2, de la cabecera.</param>
    /// <returns>32 bytes; quien llama los borra al terminar.</returns>
    /// <remarks>La maestra es el resultado de PBKDF2 y se borra en cuanto sale la clave de la copia: nunca se usa para cifrar
    /// nada. Las iteraciones pagan cada intento de adivinar la frase, y la sal de la instalación impide que dos equipos
    /// compartan el trabajo.</remarks>
    internal static byte[] SnapshotKey(string normalizedPhrase, ReadOnlySpan<byte> installSalt, int iterations)
    {
        var master = MasterKey(normalizedPhrase, installSalt, iterations);
        try
        {
            var key = new byte[KeyLength];
            HKDF.Expand(HashAlgorithmName.SHA256, master, key, Encoding.UTF8.GetBytes(SnapshotKeyInfo));
            return key;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
        }
    }

    /// <summary>El comprobante de la frase: con él se sabe si una frase es la vigente, sin guardarla.</summary>
    /// <param name="normalizedPhrase">La frase, ya normalizada.</param>
    /// <param name="installSalt">La sal de la instalación.</param>
    /// <param name="iterations">Las iteraciones de PBKDF2.</param>
    /// <returns>SHA-256 de la clave de recuperación, 32 bytes.</returns>
    /// <remarks>Es una huella y no la clave: quien lea la base no puede presentarla en lugar de la frase (ADR 0044). La clave de
    /// recuperación y la de las copias salen de la misma maestra con un <c>info</c> distinto, así que una no da la otra.</remarks>
    internal static byte[] RecoveryCheck(string normalizedPhrase, ReadOnlySpan<byte> installSalt, int iterations)
    {
        var master = MasterKey(normalizedPhrase, installSalt, iterations);
        var key = new byte[KeyLength];
        try
        {
            HKDF.Expand(HashAlgorithmName.SHA256, master, key, Encoding.UTF8.GetBytes(RecoveryKeyInfo));
            return SHA256.HashData(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>La maestra: PBKDF2 de la frase normalizada con la sal de la instalación.</summary>
    /// <remarks>Es común a la clave de las copias y al comprobante; quien la pide la borra en cuanto saca lo suyo.</remarks>
    private static byte[] MasterKey(string normalizedPhrase, ReadOnlySpan<byte> installSalt, int iterations)
    {
        var phrase = Encoding.UTF8.GetBytes(normalizedPhrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(phrase, installSalt, iterations, HashAlgorithmName.SHA256, KeyLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(phrase);
        }
    }

    /// <summary>La clave de un archivo de AIDACOPIA3: HKDF de la clave de la copia, con la sal del archivo.</summary>
    /// <param name="snapshotKey">La clave de la copia.</param>
    /// <param name="fileSalt">La sal de este archivo, de 16 bytes.</param>
    /// <returns>32 bytes; quien llama los borra al terminar.</returns>
    /// <remarks>Cada archivo tiene su sal, y por eso su clave: el nonce de los trozos vuelve a empezar en cero en cada
    /// archivo, y con una clave por archivo eso no repite ninguna pareja clave-nonce de AES-GCM.</remarks>
    internal static byte[] FileKey(ReadOnlySpan<byte> snapshotKey, ReadOnlySpan<byte> fileSalt)
    {
        var key = new byte[KeyLength];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, snapshotKey, key, fileSalt, Encoding.UTF8.GetBytes(FileKeyInfo));
        return key;
    }

    /// <summary>La cabecera de AIDACOPIA2: la magia, la sal y las iteraciones.</summary>
    internal static byte[] LegacyHeader(ReadOnlySpan<byte> salt, int iterations)
    {
        var header = new byte[HeaderLength];
        Magic.CopyTo(header);
        salt.CopyTo(header.AsSpan(MagicLength));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(IterationsOffset), (uint)iterations);
        return header;
    }

    /// <summary>La cabecera de AIDACOPIA3: la magia, la sal de la instalación, las iteraciones y la sal del archivo.</summary>
    internal static byte[] RecoverableHeader(ReadOnlySpan<byte> installSalt, int iterations, ReadOnlySpan<byte> fileSalt)
    {
        var header = new byte[RecoverableHeaderLength];
        RecoverableMagic.CopyTo(header);
        installSalt.CopyTo(header.AsSpan(MagicLength));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(IterationsOffset), (uint)iterations);
        fileSalt.CopyTo(header.AsSpan(HeaderLength));
        return header;
    }

    /// <summary>Si una cabecera es de AIDACOPIA3; la magia ya está validada por quien la lee.</summary>
    internal static bool IsRecoverable(ReadOnlySpan<byte> header) => header[..MagicLength].SequenceEqual(RecoverableMagic);

    /// <summary>La sal de la cabecera: la de la frase en AIDACOPIA2, la de la instalación en AIDACOPIA3.</summary>
    internal static ReadOnlySpan<byte> Salt(ReadOnlySpan<byte> header) => header.Slice(MagicLength, SaltLength);

    /// <summary>La sal del archivo, que solo tiene AIDACOPIA3.</summary>
    internal static ReadOnlySpan<byte> FileSalt(ReadOnlySpan<byte> header) => header.Slice(HeaderLength, SaltLength);

    /// <summary>Las iteraciones de la cabecera, sin interpretar: quien las lee comprueba el rango antes de usarlas.</summary>
    internal static uint IterationsOf(ReadOnlySpan<byte> header) => BinaryPrimitives.ReadUInt32BigEndian(header[IterationsOffset..]);

    internal static void Nonce(long index, Span<byte> nonce)
    {
        nonce[..4].Clear();
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], index);
    }

    /// <summary>Los datos asociados: la cabecera entera, el número del trozo y la marca de último.</summary>
    /// <remarks>Llevan la cabecera de su longitud real, de 31 o de 47 bytes: así ningún trozo sirve con otra cabecera, y los
    /// bytes de AIDACOPIA2 son los mismos de siempre.</remarks>
    internal static byte[] AssociatedData(ReadOnlySpan<byte> header, long index, byte flag)
    {
        var aad = new byte[header.Length + 9];
        header.CopyTo(aad);
        BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(header.Length), index);
        aad[header.Length + 8] = flag;
        return aad;
    }
}
