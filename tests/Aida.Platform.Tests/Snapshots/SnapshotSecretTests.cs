using System.Buffers.Binary;
using Aida.Platform.Snapshots;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class SnapshotSecretTests
{
    [Fact]
    public void Da_y_vuelve_con_sus_52_bytes_en_el_orden_del_contrato()
    {
        byte[] installSalt =
        [
            0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17,
            0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
        ];
        const int iterations = 0x000A1B2C; // 662 316: dentro de [600 000, MaxIterations] y con bytes distintos
        byte[] key =
        [
            0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27,
            0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F,
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37,
            0x38, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F,
        ];

        // Arreglo escrito a mano: sal(16) + iteraciones uint32 big-endian(4) + clave(32) = 52 bytes
        byte[] expected =
        [
            0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17,
            0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
            0x00, 0x0A, 0x1B, 0x2C,
            0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27,
            0x28, 0x29, 0x2A, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F,
            0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37,
            0x38, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F,
        ];

        Assert.Equal(52, SnapshotSecret.Length);

        using var secret = new SnapshotSecret(key, installSalt, iterations);
        var raw = secret.ToBytes();
        Assert.Equal(expected, raw);

        using var parsed = SnapshotSecret.TryParse(raw);
        Assert.NotNull(parsed);
        Assert.Equal(key, parsed.Key.ToArray());
        Assert.Equal(installSalt, parsed.InstallSalt.ToArray());
        Assert.Equal(iterations, parsed.Iterations);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(51)]
    [InlineData(53)]
    public void TryParse_devuelve_null_con_longitudes_invalidas(int length)
    {
        var raw = new byte[length];
        Assert.Null(SnapshotSecret.TryParse(raw));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData((uint)(SnapshotFormat.Iterations - 1))]
    [InlineData((uint)(SnapshotFormat.MaxIterations + 1))]
    [InlineData(uint.MaxValue)]
    public void TryParse_devuelve_null_con_iteraciones_fuera_de_rango(uint iterations)
    {
        var raw = new byte[SnapshotSecret.Length];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(SnapshotFormat.SaltLength), iterations);
        Assert.Null(SnapshotSecret.TryParse(raw));
    }

    [Theory]
    [InlineData(SnapshotFormat.Iterations)]
    [InlineData(SnapshotFormat.MaxIterations)]
    public void TryParse_acepta_los_extremos_del_rango_de_iteraciones(int iterations)
    {
        var raw = new byte[SnapshotSecret.Length];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(SnapshotFormat.SaltLength), (uint)iterations);
        using var parsed = SnapshotSecret.TryParse(raw);
        Assert.NotNull(parsed);
        Assert.Equal(iterations, parsed.Iterations);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Constructor_rechaza_longitud_mala_de_clave(int keyLength)
    {
        var key = new byte[keyLength];
        var salt = new byte[SnapshotFormat.SaltLength];
        Assert.Throws<ArgumentException>(() => new SnapshotSecret(key, salt, SnapshotFormat.Iterations));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(17)]
    public void Constructor_rechaza_longitud_mala_de_sal(int saltLength)
    {
        var key = new byte[SnapshotFormat.KeyLength];
        var salt = new byte[saltLength];
        Assert.Throws<ArgumentException>(() => new SnapshotSecret(key, salt, SnapshotFormat.Iterations));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(SnapshotFormat.Iterations - 1)]
    [InlineData(SnapshotFormat.MaxIterations + 1)]
    public void Constructor_rechaza_iteraciones_fuera_de_rango(int iterations)
    {
        var key = new byte[SnapshotFormat.KeyLength];
        var salt = new byte[SnapshotFormat.SaltLength];
        Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotSecret(key, salt, iterations));
    }

    [Theory]
    [MemberData(nameof(MatchesCases))]
    public void Matches_compara_sal_e_iteraciones_contra_la_configuracion(
        byte[]? settingsSalt, int? settingsIterations, bool expected)
    {
        var key = Enumerable.Repeat((byte)0x5A, SnapshotFormat.KeyLength).ToArray();
        var salt = Enumerable.Range(1, SnapshotFormat.SaltLength).Select(i => (byte)i).ToArray();
        using var secret = new SnapshotSecret(key, salt, SnapshotFormat.Iterations);

        var settings = new AutoSnapshotSettings(
            "/copias",
            20,
            0,
            14,
            settingsSalt,
            settingsIterations,
            settingsSalt is null ? null : DateTimeOffset.UtcNow);

        Assert.Equal(expected, secret.Matches(settings));
    }

    public static TheoryData<byte[]?, int?, bool> MatchesCases()
    {
        var sameSalt = Enumerable.Range(1, SnapshotFormat.SaltLength).Select(i => (byte)i).ToArray();
        var alteredSalt = (byte[])sameSalt.Clone();
        alteredSalt[7] ^= 0x01;

        return new TheoryData<byte[]?, int?, bool>
        {
            { sameSalt, SnapshotFormat.Iterations, true },
            { alteredSalt, SnapshotFormat.Iterations, false },
            { sameSalt, SnapshotFormat.Iterations + 1, false },
            { null, null, false },
        };
    }

    [Fact]
    public void Dispose_borra_la_clave_a_ceros_y_un_segundo_Dispose_no_falla()
    {
        var key = Enumerable.Repeat((byte)0xA5, SnapshotFormat.KeyLength).ToArray();
        var salt = Enumerable.Repeat((byte)0x3C, SnapshotFormat.SaltLength).ToArray();
        var secret = new SnapshotSecret(key, salt, SnapshotFormat.Iterations);

        Assert.Equal(key, secret.Key.ToArray());

        secret.Dispose();
        Assert.Equal(new byte[SnapshotFormat.KeyLength], secret.Key.ToArray());

        secret.Dispose();
        Assert.Equal(new byte[SnapshotFormat.KeyLength], secret.Key.ToArray());
    }
}
