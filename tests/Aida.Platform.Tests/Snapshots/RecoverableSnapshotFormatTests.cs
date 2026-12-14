using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Sealing;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class RecoverableSnapshotFormatTests
{
    private const string ManualPassphrase = "frase_manual_segura_12";

    [Fact]
    public void Aidacopia3_da_y_vuelve_de_WriteRecoverable_a_la_restauracion_con_la_frase()
    {
        using var env = new TestEnv();
        var phrase = RecoveryPhrase.Generate();
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, SnapshotFormat.Iterations);

        using var memory = new MemoryStream();
        try
        {
            var files = env.Writer.WriteRecoverable(memory, snapshotKey, installSalt, SnapshotFormat.Iterations);
            Assert.True(files >= 0);
            Assert.True(memory.Length > SnapshotFormat.RecoverableHeaderLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }

        // Restauración en otro equipo con la frase en minúsculas y sin guiones
        using var target = new TestEnv();
        var stager = new SnapshotStager(target.Paths, target.Protector, new Dictionary<string, int>());
        memory.Position = 0;
        var messyPhrase = phrase.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant();
        stager.Stage(memory, messyPhrase);

        Assert.True(File.Exists(Path.Combine(target.Paths.RestoreStagingDirectory, SnapshotEntries.Database)));
        var stagedKeyPath = Path.Combine(target.Paths.RestoreStagingDirectory, "keys", "machine.key");
        Assert.True(File.Exists(stagedKeyPath));

        var stagedKey = MachineKey.OpenOrCreate(stagedKeyPath, target.Protector);
        var sealer = new Sealer(stagedKey);
        Assert.Equal("dato secreto clinico", sealer.Open(env.SealedSample));
    }

    [Fact]
    public void La_clave_de_un_archivo_es_FileKey_y_no_la_clave_de_copias_descifrando_a_mano()
    {
        var phrase = RecoveryPhrase.Generate();
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, SnapshotFormat.Iterations);
        var plainInput = Encoding.UTF8.GetBytes("contenido critico de prueba para verificar HKDF por archivo");

        byte[] encrypted;
        using (var memory = new MemoryStream())
        {
            using (var writer = new ChunkEncryptingStream(memory, snapshotKey, installSalt, SnapshotFormat.Iterations))
            {
                writer.Write(plainInput);
            }

            encrypted = memory.ToArray();
        }

        // Cabecera de 47 bytes: magia(11) + installSalt(16) + iterations(4) + fileSalt(16)
        Assert.True(encrypted.Length > SnapshotFormat.RecoverableHeaderLength + 5 + SnapshotFormat.TagLength);
        var header = encrypted.AsSpan(0, SnapshotFormat.RecoverableHeaderLength);
        Assert.True(header[..SnapshotFormat.MagicLength].SequenceEqual("AIDACOPIA3\n"u8));
        Assert.True(SnapshotFormat.Salt(header).SequenceEqual(installSalt));
        Assert.Equal((uint)SnapshotFormat.Iterations, SnapshotFormat.IterationsOf(header));

        var fileSalt = SnapshotFormat.FileSalt(header).ToArray();
        var offset = SnapshotFormat.RecoverableHeaderLength;
        var flag = encrypted[offset];
        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(encrypted.AsSpan(offset + 1, 4));
        Assert.Equal(SnapshotFormat.LastChunk, flag);
        Assert.Equal(plainInput.Length, length);

        var cipher = encrypted.AsSpan(offset + 5, length).ToArray();
        var tag = encrypted.AsSpan(offset + 5 + length, SnapshotFormat.TagLength).ToArray();
        var nonce = new byte[12];
        SnapshotFormat.Nonce(0, nonce);
        var aad = SnapshotFormat.AssociatedData(header, 0, flag);

        // 1. Con FileKey(snapshotKey, fileSalt) descifra a mano y coincide con el claro
        var fileKey = SnapshotFormat.FileKey(snapshotKey, fileSalt);
        try
        {
            var decrypted = new byte[length];
            using var aesFile = new AesGcm(fileKey, SnapshotFormat.TagLength);
            aesFile.Decrypt(nonce, cipher, tag, decrypted, aad);
            Assert.Equal(plainInput, decrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fileKey);
        }

        // 2. Con snapshotKey directamente NO descifra
        try
        {
            var wrongOut = new byte[length];
            using var aesDirect = new AesGcm(snapshotKey, SnapshotFormat.TagLength);
            Assert.ThrowsAny<CryptographicException>(() => aesDirect.Decrypt(nonce, cipher, tag, wrongOut, aad));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }
    }

    [Fact]
    public void Dos_copias_seguidas_tienen_sales_de_archivo_distintas()
    {
        var snapshotKey = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        try
        {
            var copy1 = EncryptRecoverable("mismo contenido"u8.ToArray(), snapshotKey, installSalt);
            var copy2 = EncryptRecoverable("mismo contenido"u8.ToArray(), snapshotKey, installSalt);

            var fileSalt1 = SnapshotFormat.FileSalt(copy1.AsSpan(0, SnapshotFormat.RecoverableHeaderLength)).ToArray();
            var fileSalt2 = SnapshotFormat.FileSalt(copy2.AsSpan(0, SnapshotFormat.RecoverableHeaderLength)).ToArray();

            Assert.NotEqual(fileSalt1, fileSalt2);
            Assert.NotEqual(copy1, copy2);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }
    }

    [Theory]
    [InlineData(0)]                                      // magia
    [InlineData(SnapshotFormat.MagicLength)]             // sal de la instalación (inicio)
    [InlineData(SnapshotFormat.MagicLength + 15)]        // sal de la instalación (fin)
    [InlineData(SnapshotFormat.IterationsOffset)]        // iteraciones (byte alto)
    [InlineData(SnapshotFormat.IterationsOffset + 3)]    // iteraciones (byte bajo)
    [InlineData(SnapshotFormat.HeaderLength)]            // sal del archivo (inicio)
    [InlineData(SnapshotFormat.HeaderLength + 15)]       // sal del archivo (fin)
    public void Un_byte_cambiado_en_la_cabecera_de_Aidacopia3_falla_nunca_lee(int byteIndex)
    {
        var phrase = RecoveryPhrase.Generate();
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, SnapshotFormat.Iterations);
        var payload = "datos que nunca deben leerse si cambia la cabecera"u8.ToArray();

        byte[] encrypted;
        try
        {
            encrypted = EncryptRecoverable(payload, snapshotKey, installSalt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }

        var tampered = (byte[])encrypted.Clone();
        tampered[byteIndex] ^= 0x01;

        var ex = Assert.Throws<SnapshotException>(() =>
        {
            using var input = new MemoryStream(tampered);
            using var reader = new ChunkDecryptingStream(input, phrase);
            var buffer = new byte[payload.Length];
            reader.ReadExactly(buffer);
        });

        Assert.True(ex.Error is SnapshotError.BadFile or SnapshotError.BadPassphrase,
            $"Se esperaba BadFile o BadPassphrase y salió {ex.Error}");
    }

    [Fact]
    public void Aidacopia2_hecho_con_Write_se_sigue_restaurando_con_cabecera_y_aad_de_antes()
    {
        using var source = new TestEnv();
        using var output = new MemoryStream();
        source.Writer.Write(output, ManualPassphrase);
        var bytes = output.ToArray();

        // Cabecera de AIDACOPIA2: 31 bytes (11 magia + 16 sal + 4 iteraciones)
        Assert.Equal(31, SnapshotFormat.HeaderLength);
        var header = bytes.AsSpan(0, SnapshotFormat.HeaderLength);
        Assert.True(header[..11].SequenceEqual("AIDACOPIA2\n"u8));
        Assert.Equal((uint)SnapshotFormat.Iterations, BinaryPrimitives.ReadUInt32BigEndian(header[27..31]));

        // Datos asociados de AIDACOPIA2: 31 + 8 + 1 = 40 bytes
        var aad = SnapshotFormat.AssociatedData(header, 0, SnapshotFormat.MiddleChunk);
        Assert.Equal(40, aad.Length);
        Assert.True(aad.AsSpan(0, 31).SequenceEqual(header));
        Assert.Equal(0L, BinaryPrimitives.ReadInt64BigEndian(aad.AsSpan(31, 8)));
        Assert.Equal(SnapshotFormat.MiddleChunk, aad[39]);

        // Restauración con SnapshotStager sigue funcionando
        using var target = new TestEnv();
        var stager = new SnapshotStager(target.Paths, target.Protector, new Dictionary<string, int>());
        output.Position = 0;
        stager.Stage(output, ManualPassphrase);
        Assert.True(File.Exists(Path.Combine(target.Paths.RestoreStagingDirectory, SnapshotEntries.Database)));

        // El constructor de verificación (con snapshotKey) rechaza AIDACOPIA2 con BadFile
        var dummyKey = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
        try
        {
            output.Position = 0;
            var ex = Assert.Throws<SnapshotException>(() => new ChunkDecryptingStream(output, dummyKey));
            Assert.Equal(SnapshotError.BadFile, ex.Error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dummyKey);
        }
    }

    [Fact]
    public void Frase_equivocada_o_malformada_sobre_Aidacopia3_da_BadPassphrase()
    {
        var goodPhrase = RecoveryPhrase.Generate();
        var wrongPhrase = RecoveryPhrase.Generate();
        while (wrongPhrase == goodPhrase)
        {
            wrongPhrase = RecoveryPhrase.Generate();
        }

        Assert.True(RecoveryPhrase.TryNormalize(goodPhrase, out var normalized));
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, SnapshotFormat.Iterations);
        byte[] encrypted;
        try
        {
            encrypted = EncryptRecoverable("secreto"u8.ToArray(), snapshotKey, installSalt);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }

        // Frase válida pero equivocada -> BadPassphrase al leer el primer trozo
        using (var s1 = new MemoryStream(encrypted))
        using (var r1 = new ChunkDecryptingStream(s1, wrongPhrase))
        {
            var ex1 = Assert.Throws<SnapshotException>(() => r1.Read(new byte[16]));
            Assert.Equal(SnapshotError.BadPassphrase, ex1.Error);
        }

        // Frase malformada (contiene U) -> BadPassphrase en el constructor sin derivar
        using (var s2 = new MemoryStream(encrypted))
        {
            var ex2 = Assert.Throws<SnapshotException>(() => new ChunkDecryptingStream(s2, "UUUU-UUUU-UUUU-UUUU-UUUU-UUUU-UUUU-UUUU"));
            Assert.Equal(SnapshotError.BadPassphrase, ex2.Error);
        }

        // Frase demasiado corta -> BadPassphrase
        using (var s3 = new MemoryStream(encrypted))
        {
            var ex3 = Assert.Throws<SnapshotException>(() => new ChunkDecryptingStream(s3, "corta"));
            Assert.Equal(SnapshotError.BadPassphrase, ex3.Error);
        }
    }

    [Fact]
    public void ChunkEncryptingStream_Aidacopia3_valida_sal_e_iteraciones()
    {
        var key = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
        var salt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        try
        {
            using var mem = new MemoryStream();
            Assert.Throws<ArgumentException>(() => new ChunkEncryptingStream(mem, key, new byte[15], SnapshotFormat.Iterations));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ChunkEncryptingStream(mem, key, salt, SnapshotFormat.Iterations - 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ChunkEncryptingStream(mem, key, salt, SnapshotFormat.MaxIterations + 1));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    [Fact]
    public void SnapshotKeyring_guarda_abre_y_devuelve_null_si_falta_o_no_se_abre()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-keyring-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var paths = new ServerPaths(Path.Combine(tempDir, "packs"), tempDir);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.SnapshotKeyFile)!);
            var protector = new DevelopmentKeyProtector();
            var keyring = new SnapshotKeyring(paths, protector);

            // Sin archivo -> null
            Assert.Null(keyring.TryOpen());

            // Guardar y abrir
            var key = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            using (var secret = new SnapshotSecret(key, salt, SnapshotFormat.Iterations))
            {
                keyring.Store(secret);
            }

            Assert.True(File.Exists(paths.SnapshotKeyFile));
            Assert.False(File.Exists(paths.SnapshotKeyFile + ".tmp"));

            using (var opened = keyring.TryOpen())
            {
                Assert.NotNull(opened);
                Assert.Equal(key, opened.Key.ToArray());
                Assert.Equal(salt, opened.InstallSalt.ToArray());
                Assert.Equal(SnapshotFormat.Iterations, opened.Iterations);
            }

            // Sobrescribir con clave, sal e iteraciones nuevas
            var key2 = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt2 = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            var iterations2 = SnapshotFormat.Iterations + 1000;
            using (var secret2 = new SnapshotSecret(key2, salt2, iterations2))
            {
                keyring.Store(secret2);
            }

            using (var opened2 = keyring.TryOpen())
            {
                Assert.NotNull(opened2);
                Assert.Equal(key2, opened2.Key.ToArray());
                Assert.Equal(salt2, opened2.InstallSalt.ToArray());
                Assert.Equal(iterations2, opened2.Iterations);
            }

            // Con otro protector (otro equipo) -> null
            var otherProtector = new FailingUnprotectProtector();
            var otherKeyring = new SnapshotKeyring(paths, otherProtector);
            Assert.Null(otherKeyring.TryOpen());

            // Con longitud incorrecta -> null
            File.WriteAllBytes(paths.SnapshotKeyFile, protector.Protect([1, 2, 3]));
            Assert.Null(keyring.TryOpen());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SnapshotKeyring_Store_funciona_en_instalacion_nueva_sin_carpeta_keys()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-keyring-new-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var paths = new ServerPaths(Path.Combine(tempDir, "packs"), tempDir);
            var keyring = new SnapshotKeyring(paths, new DevelopmentKeyProtector());
            var key = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            using (var secret = new SnapshotSecret(key, salt, SnapshotFormat.Iterations))
            {
                keyring.Store(secret);
            }

            using var opened = keyring.TryOpen();
            Assert.NotNull(opened);
            Assert.Equal(key, opened.Key.ToArray());
            Assert.Equal(salt, opened.InstallSalt.ToArray());
            Assert.Equal(SnapshotFormat.Iterations, opened.Iterations);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SnapshotVerifier_valida_copia_buena_rechaza_danada_y_limpia_carpeta_temporal()
    {
        using var env = new TestEnv();
        var phrase = RecoveryPhrase.Generate();
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));
        var installSalt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, SnapshotFormat.Iterations);
        var file = Path.Combine(env.Dir, "copia.aidacopia");
        try
        {
            using (var output = File.Create(file))
            {
                env.Writer.WriteRecoverable(output, snapshotKey, installSalt, SnapshotFormat.Iterations);
            }

            // Buena pasa y limpia verify-*
            SnapshotVerifier.Verify(file, snapshotKey, env.Paths, env.Protector, new Dictionary<string, int>());
            Assert.Empty(Directory.GetDirectories(env.Paths.TemporaryDirectory));

            // Archivo truncado falla con BadFile y limpia verify-*
            var corrupted = Path.Combine(env.Dir, "rota.aidacopia");
            File.WriteAllBytes(corrupted, [1, 2, 3, 4]);
            var ex = Assert.Throws<SnapshotException>(() =>
                SnapshotVerifier.Verify(corrupted, snapshotKey, env.Paths, env.Protector, new Dictionary<string, int>()));
            Assert.Equal(SnapshotError.BadFile, ex.Error);
            Assert.Empty(Directory.GetDirectories(env.Paths.TemporaryDirectory));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }
    }

    [Fact]
    public void SnapshotKeyring_con_archivo_ocupado_lanza_KeyFileBlocked_y_al_soltarlo_abre_la_misma_clave()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-keyring-lock-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var paths = new ServerPaths(Path.Combine(tempDir, "packs"), tempDir);
            var protector = new DevelopmentKeyProtector();
            var keyring = new SnapshotKeyring(paths, protector);

            // Sin carpeta keys ni archivo -> null
            Assert.False(Directory.Exists(Path.GetDirectoryName(paths.SnapshotKeyFile)!));
            Assert.Null(keyring.TryOpen());

            // Con carpeta keys pero sin archivo -> null
            Directory.CreateDirectory(Path.GetDirectoryName(paths.SnapshotKeyFile)!);
            Assert.Null(keyring.TryOpen());

            var key = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            using (var secret = new SnapshotSecret(key, salt, SnapshotFormat.Iterations))
            {
                keyring.Store(secret);
            }

            // Con clave de otro equipo -> null
            var otherKeyring = new SnapshotKeyring(paths, new FailingUnprotectProtector());
            Assert.Null(otherKeyring.TryOpen());

            // Con archivo ocupado (FileShare.None) -> lanza KeyFileBlocked
            using (new FileStream(paths.SnapshotKeyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var ex = Assert.Throws<AutoSnapshotException>(() => keyring.TryOpen());
                Assert.Equal(AutoSnapshotError.KeyFileBlocked, ex.Error);
            }

            // Al soltar el archivo vuelve a abrir exactamente la misma clave
            using var reopened = keyring.TryOpen();
            Assert.NotNull(reopened);
            Assert.Equal(key, reopened.Key.ToArray());
            Assert.Equal(salt, reopened.InstallSalt.ToArray());
            Assert.Equal(SnapshotFormat.Iterations, reopened.Iterations);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SnapshotKeyring_Store_con_archivo_ocupado_no_deja_tmp_y_si_lanza_conserva_la_clave_anterior()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-keyring-store-lock-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var paths = new ServerPaths(Path.Combine(tempDir, "packs"), tempDir);
            var keyring = new SnapshotKeyring(paths, new DevelopmentKeyProtector());

            var key1 = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt1 = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            using (var secret1 = new SnapshotSecret(key1, salt1, SnapshotFormat.Iterations))
            {
                keyring.Store(secret1);
            }

            var key2 = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
            var salt2 = RandomNumberGenerator.GetBytes(SnapshotFormat.SaltLength);
            var threwBlocked = false;
            using (new FileStream(paths.SnapshotKeyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var secret2 = new SnapshotSecret(key2, salt2, SnapshotFormat.Iterations + 1))
            {
                try
                {
                    keyring.Store(secret2);
                }
                catch (AutoSnapshotException ex)
                {
                    Assert.Equal(AutoSnapshotError.KeyFileBlocked, ex.Error);
                    threwBlocked = true;
                }

                Assert.False(File.Exists(paths.SnapshotKeyFile + ".tmp"));
            }

            Assert.False(File.Exists(paths.SnapshotKeyFile + ".tmp"));

            using var opened = keyring.TryOpen();
            Assert.NotNull(opened);
            if (threwBlocked)
            {
                Assert.Equal(key1, opened.Key.ToArray());
                Assert.Equal(salt1, opened.InstallSalt.ToArray());
                Assert.Equal(SnapshotFormat.Iterations, opened.Iterations);
            }
            else
            {
                Assert.Equal(key2, opened.Key.ToArray());
                Assert.Equal(salt2, opened.InstallSalt.ToArray());
                Assert.Equal(SnapshotFormat.Iterations + 1, opened.Iterations);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Cabecera_con_iteraciones_justo_por_encima_del_tope_da_BadFile()
    {
        var header = new byte[SnapshotFormat.RecoverableHeaderLength + 16];
        "AIDACOPIA3\n"u8.CopyTo(header);
        RandomNumberGenerator.Fill(header.AsSpan(SnapshotFormat.MagicLength, SnapshotFormat.SaltLength));
        BinaryPrimitives.WriteUInt32BigEndian(
            header.AsSpan(SnapshotFormat.IterationsOffset, 4),
            (uint)(SnapshotFormat.MaxIterations + 1));
        RandomNumberGenerator.Fill(header.AsSpan(SnapshotFormat.HeaderLength, SnapshotFormat.SaltLength));

        var dummyKey = RandomNumberGenerator.GetBytes(SnapshotFormat.KeyLength);
        try
        {
            using var inputByKey = new MemoryStream(header);
            var exByKey = Assert.Throws<SnapshotException>(() => new ChunkDecryptingStream(inputByKey, dummyKey));
            Assert.Equal(SnapshotError.BadFile, exByKey.Error);

            using var inputByPhrase = new MemoryStream(header);
            var exByPhrase = Assert.Throws<SnapshotException>(() => new ChunkDecryptingStream(inputByPhrase, RecoveryPhrase.Generate()));
            Assert.Equal(SnapshotError.BadFile, exByPhrase.Error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dummyKey);
        }
    }

    private static byte[] EncryptRecoverable(byte[] data, byte[] snapshotKey, byte[] installSalt)
    {
        using var memory = new MemoryStream();
        using (var writer = new ChunkEncryptingStream(memory, snapshotKey, installSalt, SnapshotFormat.Iterations))
        {
            writer.Write(data);
        }

        return memory.ToArray();
    }

    private sealed class FailingUnprotectProtector : IKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => (byte[])plaintext.Clone();
        public byte[] Unprotect(byte[] protectedData) => throw new CryptographicException("clave de otro equipo");
    }

    private sealed class TestEnv : IDisposable
    {
        public string Dir { get; }
        public ServerPaths Paths { get; }
        public PlatformDatabase Database { get; }
        public IKeyProtector Protector { get; }
        public SnapshotWriter Writer { get; }
        public byte[] SealedSample { get; }

        public TestEnv()
        {
            Dir = Path.Combine(Path.GetTempPath(), "aida-fmt-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(Dir);
            Paths = new ServerPaths(Path.Combine(Dir, "packs"), Path.Combine(Dir, "data"));
            Directory.CreateDirectory(Paths.DataDirectory);
            Directory.CreateDirectory(Paths.ConfigDirectory);
            Directory.CreateDirectory(Paths.TemporaryDirectory);
            Protector = new DevelopmentKeyProtector();
            var machineKey = MachineKey.OpenOrCreate(Paths.MachineKeyFile, Protector);
            SealedSample = new Sealer(machineKey).Seal("dato secreto clinico");
            Database = new PlatformDatabase(Paths.DatabaseFile);
            Writer = new SnapshotWriter(Database, machineKey, Paths, new ManualTime());
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(Dir))
            {
                Directory.Delete(Dir, recursive: true);
            }
        }
    }
}
