using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Aida.Platform.Snapshots;

/// <summary>La clave de las copias automáticas con la sal y las iteraciones de las que salió: las tres van siempre juntas.</summary>
/// <remarks>Por separado se pueden desparejar: una clave nueva con la sal vieja da copias que pasan su comprobación y que
/// ninguna frase abre (ADR 0043). Quien lo abre lo suelta con <c>using</c>, y al soltarlo se borra la clave.</remarks>
public sealed class SnapshotSecret : IDisposable
{
    internal const int Length = SnapshotFormat.SaltLength + IterationsLength + SnapshotFormat.KeyLength;

    private const int IterationsLength = 4;
    private const int KeyOffset = SnapshotFormat.SaltLength + IterationsLength;

    private readonly byte[] _key;
    private readonly byte[] _installSalt;

    /// <summary>Junta la clave con la sal y las iteraciones de las que salió.</summary>
    /// <param name="key">La clave de las copias, de 32 bytes.</param>
    /// <param name="installSalt">La sal de la instalación, de 16 bytes.</param>
    /// <param name="iterations">Las iteraciones de PBKDF2.</param>
    /// <exception cref="ArgumentException">Si la clave o la sal no tienen su longitud.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Si las iteraciones están fuera de su rango.</exception>
    /// <remarks>Copia lo que recibe: quien llama borra lo suyo.</remarks>
    internal SnapshotSecret(ReadOnlySpan<byte> key, ReadOnlySpan<byte> installSalt, int iterations)
    {
        if (key.Length != SnapshotFormat.KeyLength)
        {
            throw new ArgumentException("la clave de las copias mide 32 bytes", nameof(key));
        }

        if (installSalt.Length != SnapshotFormat.SaltLength)
        {
            throw new ArgumentException("la sal de la instalación mide 16 bytes", nameof(installSalt));
        }

        if (!InRange(iterations))
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, "las iteraciones están fuera de su rango");
        }

        _key = key.ToArray();
        _installSalt = installSalt.ToArray();
        Iterations = iterations;
    }

    /// <summary>La clave de las copias; a ceros una vez soltado el secreto.</summary>
    internal ReadOnlySpan<byte> Key => _key;

    /// <summary>La sal de la instalación.</summary>
    internal ReadOnlySpan<byte> InstallSalt => _installSalt;

    /// <summary>Las iteraciones de PBKDF2.</summary>
    internal int Iterations { get; }

    /// <summary>Si sale de la misma sal y las mismas iteraciones que la última frase que AIDA mostró.</summary>
    /// <param name="settings">La configuración de la base, con la sal y las iteraciones de esa frase.</param>
    /// <returns><see langword="true"/> si la sal es igual byte a byte y las iteraciones coinciden.</returns>
    /// <remarks>Es el único sitio que compara: lo usan la copia y el estado, para que el panel no diga que todo está bien
    /// mientras la copia se rechaza.</remarks>
    public bool Matches(AutoSnapshotSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.InstallSalt is not null
            && settings.InstallSalt.AsSpan().SequenceEqual(_installSalt)
            && settings.Iterations == Iterations;
    }

    /// <summary>La terna en claro, para envolverla: la sal, las iteraciones en big-endian y la clave.</summary>
    /// <returns>52 bytes; quien llama los borra.</returns>
    internal byte[] ToBytes()
    {
        var raw = new byte[Length];
        _installSalt.CopyTo(raw, 0);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(SnapshotFormat.SaltLength), (uint)Iterations);
        _key.CopyTo(raw, KeyOffset);
        return raw;
    }

    /// <summary>Lee la terna de sus bytes en claro.</summary>
    /// <param name="raw">Los bytes, en el orden de <see cref="ToBytes"/>.</param>
    /// <returns><see langword="null"/> si la longitud o las iteraciones no valen.</returns>
    internal static SnapshotSecret? TryParse(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != Length)
        {
            return null;
        }

        var iterations = BinaryPrimitives.ReadUInt32BigEndian(raw[SnapshotFormat.SaltLength..]);
        return InRange(iterations)
            ? new SnapshotSecret(raw[KeyOffset..], raw[..SnapshotFormat.SaltLength], (int)iterations)
            : null;
    }

    /// <summary>Borra la clave de la memoria; se puede llamar más de una vez.</summary>
    public void Dispose() => CryptographicOperations.ZeroMemory(_key);

    private static bool InRange(long iterations) =>
        iterations >= SnapshotFormat.Iterations && iterations <= SnapshotFormat.MaxIterations;
}
