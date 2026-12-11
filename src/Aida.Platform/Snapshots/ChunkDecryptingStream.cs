using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Aida.Platform.Snapshots;

/// <summary>Descifra y verifica la copia por trozos mientras se lee: AIDACOPIA2 con la frase, o AIDACOPIA3 con la frase de recuperación o con la clave de la copia.</summary>
/// <remarks>
/// <para>Cada error de la copia sale como <see cref="SnapshotException"/> con su motivo (ADR 0036). Un trozo que no
/// verifica en el primer lugar es la frase equivocada; en cualquier otro, la copia está manipulada o dañada. Por eso
/// los dos casos tienen motivos distintos: la pantalla pide la frase de nuevo solo cuando de verdad puede servir.</para>
/// <para>Su lectura devuelve 0 solo después de verificar el trozo último y el fin del archivo: un byte de más
/// tras el último trozo no se acepta.</para>
/// </remarks>
internal sealed class ChunkDecryptingStream : Stream
{
    private readonly Stream _input;
    private readonly long _maxBytes;
    private readonly byte[] _header;
    private readonly AesGcm _aes;
    private byte[] _plain = [];
    private int _position;
    private long _index;
    private long _total;
    private bool _lastSeen;
    private bool _disposed;

    /// <summary>Lee la cabecera y deriva la clave desde la frase: la de la copia manual, o la de recuperación.</summary>
    /// <param name="input">De dónde se lee. No se cierra.</param>
    /// <param name="passphrase">La frase de la copia; en AIDACOPIA3, la frase de recuperación.</param>
    /// <param name="maxBytes">El tope de contenido en claro.</param>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.BadFile"/> si la cabecera es corta, la magia no
    /// coincide o las iteraciones están fuera de su rango. Ese rango evita que un archivo fabricado pida 2³² iteraciones.
    /// <see cref="SnapshotError.BadPassphrase"/> si es AIDACOPIA3 y la frase no tiene la forma de una frase de recuperación.</exception>
    internal ChunkDecryptingStream(Stream input, string passphrase, long maxBytes = SnapshotFormat.MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(passphrase);
        _input = input;
        _maxBytes = maxBytes;
        _header = ReadHeader();
        _aes = SnapshotFormat.IsRecoverable(_header)
            ? ChunkKeys.FromPhrase(passphrase, SnapshotFormat.Salt(_header), (int)SnapshotFormat.IterationsOf(_header), SnapshotFormat.FileSalt(_header))
            : ChunkKeys.Passphrase(passphrase, SnapshotFormat.Salt(_header), (int)SnapshotFormat.IterationsOf(_header));
    }

    /// <summary>Lee la cabecera y deriva la clave desde la clave de la copia: lo usa la verificación, que no tiene la frase.</summary>
    /// <param name="input">De dónde se lee. No se cierra.</param>
    /// <param name="snapshotKey">La clave de la copia; quien llama la borra.</param>
    /// <param name="maxBytes">El tope de contenido en claro.</param>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.BadFile"/> si la cabecera no es de AIDACOPIA3, o no cuadra como
    /// antes. Una copia manual de AIDACOPIA2 no se verifica con una clave de copia: no la tiene.</exception>
    /// <remarks>Quien verifica una copia automática ya tiene la clave del equipo, y no debe pedir la frase de nuevo: la verificación
    /// ocurre sin que nadie escriba nada (ADR 0043).</remarks>
    internal ChunkDecryptingStream(Stream input, ReadOnlySpan<byte> snapshotKey, long maxBytes = SnapshotFormat.MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _maxBytes = maxBytes;
        _header = ReadHeader();
        if (!SnapshotFormat.IsRecoverable(_header))
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        _aes = ChunkKeys.FromSnapshotKey(snapshotKey, SnapshotFormat.FileSalt(_header));
    }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    /// <exception cref="SnapshotException">El motivo del error de la copia, según la tabla de ADR 0036.</exception>
    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.IsEmpty)
        {
            return 0;
        }

        while (_position == _plain.Length)
        {
            if (_lastSeen)
            {
                EnsureEndOfInput();
                return 0;
            }

            ReadChunk();
        }

        var count = Math.Min(buffer.Length, _plain.Length - _position);
        _plain.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _aes.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Lee la magia y, según sea, el resto de la cabecera; comprueba las iteraciones antes de derivar nada.</summary>
    /// <returns>La cabecera entera, de 31 bytes (AIDACOPIA2) o de 47 (AIDACOPIA3).</returns>
    private byte[] ReadHeader()
    {
        Span<byte> magic = stackalloc byte[SnapshotFormat.MagicLength];
        ReadExactlyOrBadFile(magic);
        var recoverable = magic.SequenceEqual(SnapshotFormat.RecoverableMagic);
        if (!recoverable && !magic.SequenceEqual(SnapshotFormat.Magic))
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        var header = new byte[recoverable ? SnapshotFormat.RecoverableHeaderLength : SnapshotFormat.HeaderLength];
        magic.CopyTo(header);
        ReadExactlyOrBadFile(header.AsSpan(SnapshotFormat.MagicLength));
        var iterations = SnapshotFormat.IterationsOf(header);
        if (iterations < SnapshotFormat.Iterations || iterations > SnapshotFormat.MaxIterations)
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        return header;
    }

    private void ReadChunk()
    {
        Span<byte> prefix = stackalloc byte[5];
        ReadExactlyOrBadFile(prefix);
        var flag = prefix[0];
        var length = BinaryPrimitives.ReadUInt32BigEndian(prefix[1..]);
        if (flag is not (SnapshotFormat.MiddleChunk or SnapshotFormat.LastChunk))
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        var valid = flag == SnapshotFormat.MiddleChunk
            ? length == SnapshotFormat.ChunkSize
            : length <= SnapshotFormat.ChunkSize;
        if (!valid)
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }

        if (_total + length > _maxBytes)
        {
            throw new SnapshotException(SnapshotError.TooLarge);
        }

        var cipher = new byte[length];
        var tag = new byte[SnapshotFormat.TagLength];
        ReadExactlyOrBadFile(cipher);
        ReadExactlyOrBadFile(tag);
        var plain = new byte[length];
        Span<byte> nonce = stackalloc byte[12];
        SnapshotFormat.Nonce(_index, nonce);
        var aad = SnapshotFormat.AssociatedData(_header, _index, flag);
        try
        {
            _aes.Decrypt(nonce, cipher, tag, plain, aad);
        }
        catch (CryptographicException)
        {
            throw new SnapshotException(_index == 0 ? SnapshotError.BadPassphrase : SnapshotError.BadFile);
        }

        _plain = plain;
        _position = 0;
        _total += length;
        _index++;
        _lastSeen = flag == SnapshotFormat.LastChunk;
    }

    private void EnsureEndOfInput()
    {
        if (_input.ReadByte() != -1)
        {
            throw new SnapshotException(SnapshotError.BadFile);
        }
    }

    private void ReadExactlyOrBadFile(Span<byte> buffer)
    {
        try
        {
            _input.ReadExactly(buffer);
        }
        catch (EndOfStreamException exception)
        {
            throw new SnapshotException(SnapshotError.BadFile, exception);
        }
    }
}
