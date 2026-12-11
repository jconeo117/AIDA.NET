using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Aida.Platform.Snapshots;

/// <summary>Cifra la copia por trozos mientras se escribe, en AIDACOPIA2 (con la frase) o en AIDACOPIA3 (con la clave de la copia).</summary>
/// <remarks>
/// <para>Un trozo lleno no se emite hasta que llega el byte siguiente: así el último trozo siempre existe, y es el único
/// que lleva la marca de fin. Si el último se emitiera al llenarse, un archivo cortado justo en un límite de trozo
/// parecería completo (ADR 0036).</para>
/// <para>No cierra la salida: quien escribe la copia decide cuándo se cierra el archivo.</para>
/// </remarks>
internal sealed class ChunkEncryptingStream : Stream
{
    private readonly Stream _output;
    private readonly long _maxBytes;
    private readonly byte[] _header;
    private readonly byte[] _buffer = new byte[SnapshotFormat.ChunkSize];
    private readonly AesGcm _aes;
    private int _filled;
    private long _index;
    private long _total;
    private bool _disposed;

    /// <summary>Crea el cifrador de AIDACOPIA2 y escribe la cabecera.</summary>
    /// <param name="output">Adónde se escribe. No se cierra.</param>
    /// <param name="passphrase">La frase, con la que se deriva la clave.</param>
    /// <param name="maxBytes">El tope de contenido en claro.</param>
    /// <remarks>La sal es aleatoria en cada copia: dos copias de lo mismo no se parecen, y la frase no se puede probar en lote.</remarks>
    internal ChunkEncryptingStream(Stream output, string passphrase, long maxBytes = SnapshotFormat.MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(passphrase);
        _output = output;
        _maxBytes = maxBytes;
        var salt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        _header = SnapshotFormat.LegacyHeader(salt, SnapshotFormat.Iterations);
        _aes = ChunkKeys.Passphrase(passphrase, salt, SnapshotFormat.Iterations);
        _output.Write(_header);
    }

    /// <summary>Crea el cifrador de AIDACOPIA3 y escribe la cabecera.</summary>
    /// <param name="output">Adónde se escribe. No se cierra.</param>
    /// <param name="snapshotKey">La clave de la copia, de la que sale la de este archivo. Quien llama la borra.</param>
    /// <param name="installSalt">La sal de la instalación, que la cabecera guarda para poder rehacer la clave de la copia.</param>
    /// <param name="iterations">Las iteraciones con las que se hizo la clave de la copia.</param>
    /// <param name="maxBytes">El tope de contenido en claro.</param>
    /// <exception cref="ArgumentException">Si la sal no mide 16 bytes o las iteraciones están fuera de su rango: una copia así no
    /// se podría abrir después, y es mejor fallar antes de escribir nada.</exception>
    /// <remarks>Cada archivo saca su clave con una sal nueva, así que dos copias con la misma clave de copia no comparten clave de
    /// archivo: el nonce de los trozos empieza en cero en cada una, y con una clave por archivo no se repite ninguna pareja.</remarks>
    internal ChunkEncryptingStream(Stream output, ReadOnlySpan<byte> snapshotKey, ReadOnlySpan<byte> installSalt, int iterations,
        long maxBytes = SnapshotFormat.MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (installSalt.Length != SnapshotFormat.SaltLength)
        {
            throw new ArgumentException("la sal de la instalación mide 16 bytes", nameof(installSalt));
        }

        if (iterations < SnapshotFormat.Iterations || iterations > SnapshotFormat.MaxIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, "las iteraciones están fuera de su rango");
        }

        _output = output;
        _maxBytes = maxBytes;
        var fileSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        _header = SnapshotFormat.RecoverableHeader(installSalt, iterations, fileSalt);
        _aes = ChunkKeys.FromSnapshotKey(snapshotKey, fileSalt);
        _output.Write(_header);
    }

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush() => _output.Flush();

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    /// <exception cref="SnapshotException"><see cref="SnapshotError.TooLarge"/> si el contenido pasa del tope.</exception>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_total + buffer.Length > _maxBytes)
        {
            throw new SnapshotException(SnapshotError.TooLarge);
        }

        while (!buffer.IsEmpty)
        {
            if (_filled == SnapshotFormat.ChunkSize)
            {
                EmitChunk(SnapshotFormat.MiddleChunk);
            }

            var take = Math.Min(SnapshotFormat.ChunkSize - _filled, buffer.Length);
            buffer[..take].CopyTo(_buffer.AsSpan(_filled));
            _filled += take;
            _total += take;
            buffer = buffer[take..];
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            try
            {
                if (_filled == SnapshotFormat.ChunkSize)
                {
                    EmitChunk(SnapshotFormat.MiddleChunk);
                    _filled = 0;
                }

                EmitChunk(SnapshotFormat.LastChunk);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(_buffer);
                _aes.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    private void EmitChunk(byte flag)
    {
        Span<byte> nonce = stackalloc byte[12];
        SnapshotFormat.Nonce(_index, nonce);
        var aad = SnapshotFormat.AssociatedData(_header, _index, flag);
        var cipher = new byte[_filled];
        var tag = new byte[SnapshotFormat.TagLength];
        _aes.Encrypt(nonce, _buffer.AsSpan(0, _filled), cipher, tag, aad);
        Span<byte> prefix = stackalloc byte[5];
        prefix[0] = flag;
        BinaryPrimitives.WriteUInt32BigEndian(prefix[1..], (uint)_filled);
        _output.Write(prefix);
        _output.Write(cipher);
        _output.Write(tag);
        _index++;
        _filled = 0;
    }
}
