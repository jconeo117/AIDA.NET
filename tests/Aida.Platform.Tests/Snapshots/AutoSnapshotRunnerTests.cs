using System.Text;
using System.Text.Json;
using Aida.Platform.Audit;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class AutoSnapshotRunnerTests
{
    private static readonly Actor Admin = new("admin", "Administración");

    [Fact]
    public void Una_copia_buena_deja_archivo_final_sin_tmp_fila_ok_y_auditoria()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        env.Setup.NewPhrase(Admin, "ws1");

        var run = env.Runner.RunNow(Admin, "ws1");

        Assert.True(run.Succeeded);
        Assert.Null(run.Reason);
        Assert.NotNull(run.File);
        Assert.NotNull(run.Bytes);
        Assert.True(run.Bytes > 0);
        Assert.Equal("manual", run.Trigger);
        Assert.Equal(Admin.Id, run.Actor);

        var finalPath = Path.Combine(env.BackupFolder, run.File);
        Assert.True(File.Exists(finalPath));
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "*.tmp"));

        var runs = env.Store.Runs();
        Assert.Single(runs);
        Assert.True(runs[0].Succeeded);
        Assert.Equal(run.File, runs[0].File);

        var createdLine = env.Audit.Lines().Single(l => l.Contains("\"kind\": \"auto_snapshot_created\""));
        Assert.Contains(run.File, createdLine);
        Assert.Contains("trigger", createdLine);
        Assert.Contains("manual", createdLine);
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void Fallos_no_phrase_key_missing_folder_missing_y_verify_failed_dejan_fila_auditoria_sin_tmp_y_sin_borrar_anteriores()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);

        // Creamos 8 copias anteriores para demostrar que NINGUN fallo dispara el reparto (Keep = 7)
        var oldFiles = SeedOldCopies(env.BackupFolder, 8);

        // 1. no_phrase
        var rNoPhrase = env.Runner.RunNow(Admin, "ws1");
        AssertFailedRun(rNoPhrase, "no_phrase", env, oldFiles);

        // Generamos frase para los siguientes casos
        env.Setup.NewPhrase(Admin, "ws1");

        // 2. key_missing (borramos snapshot.key)
        var savedKey = File.ReadAllBytes(env.Paths.SnapshotKeyFile);
        File.Delete(env.Paths.SnapshotKeyFile);
        var rKeyMissing = env.Runner.RunNow(Admin, "ws1");
        AssertFailedRun(rKeyMissing, "key_missing", env, oldFiles);
        File.WriteAllBytes(env.Paths.SnapshotKeyFile, savedKey);

        // 3. verify_failed (provocamos que SnapshotVerifier falle por versión de brazo más nueva)
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO arm_schema (arm, version) VALUES ('agenda', 99);";
            cmd.ExecuteNonQuery();
        }

        var failingVerifierRunner = env.CreateRunner(new Dictionary<string, int> { ["agenda"] = 1 });
        var rVerifyFailed = failingVerifierRunner.RunNow(Admin, "ws1");
        AssertFailedRun(rVerifyFailed, "verify_failed", env, oldFiles);
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "*.tmp"));

        // 4. folder_missing (quitamos la carpeta de copias)
        var missingDir = Path.Combine(env.Dir, "carpeta-desconectada");
        Directory.CreateDirectory(missingDir);
        env.Setup.SetPlace(Admin, "ws1", missingDir, 20, 0, 7);
        Directory.Delete(missingDir);

        var rFolderMissing = env.Runner.RunNow(Admin, "ws1");
        Assert.False(rFolderMissing.Succeeded);
        Assert.Equal("folder_missing", rFolderMissing.Reason);
        Assert.Contains(env.Audit.Lines(), l => l.Contains("\"kind\": \"auto_snapshot_failed\"") && l.Contains("folder_missing"));
        Assert.Equal(4, env.Store.Runs().Count);
        Assert.All(oldFiles, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public void Reparto_con_keep_7_y_nueve_viejas_deja_siete_mas_nuevas_y_dos_ajenos_intactos()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");

        // 9 copias viejas anteriores a la hora del reloj (2026-11-15 10:20:30)
        var oldFiles = SeedOldCopies(env.BackupFolder, 9);
        var notasPath = Path.Combine(env.BackupFolder, "notas.txt");
        var otraPath = Path.Combine(env.BackupFolder, "aida-otra.aidacopia");
        File.WriteAllText(notasPath, "notas de la clínica");
        File.WriteAllText(otraPath, "copia con otro nombre");

        var run = env.Runner.RunNow(Admin, "ws1");
        Assert.True(run.Succeeded);
        Assert.NotNull(run.File);

        var remaining = Directory.GetFiles(env.BackupFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();

        // Quedan los 2 ajenos + exactamente 7 copias (las 6 más nuevas de las viejas + la recién hecha)
        Assert.Equal(9, remaining.Count);
        Assert.True(File.Exists(notasPath));
        Assert.Equal("notas de la clínica", File.ReadAllText(notasPath));
        Assert.True(File.Exists(otraPath));
        Assert.Equal("copia con otro nombre", File.ReadAllText(otraPath));

        // Las 3 más viejas (índices 0, 1, 2) se borraron; las 6 más nuevas (índices 3..8) y la nueva siguen
        for (var i = 0; i < 3; i++)
        {
            Assert.False(File.Exists(oldFiles[i]), $"Debió borrarse la copia vieja {oldFiles[i]}");
        }

        for (var i = 3; i < 9; i++)
        {
            Assert.True(File.Exists(oldFiles[i]), $"Debió conservarse {oldFiles[i]}");
        }

        Assert.True(File.Exists(Path.Combine(env.BackupFolder, run.File)));
    }

    [Fact]
    public async Task Dos_intentos_a_la_vez_no_se_pisan()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        env.Setup.NewPhrase(Admin, "ws1");

        // Dos RunNow concurrentes avanzan el reloj entre intentos o compiten por el mismo nombre bajo el cerrojo
        var t1 = Task.Run(() => env.Runner.RunNow(Admin, "ws1"));
        var t2 = Task.Run(() =>
        {
            Thread.Sleep(5);
            env.Time.Advance(TimeSpan.FromSeconds(2));
            return env.Runner.RunNow(Admin, "ws2");
        });

        var results = await Task.WhenAll(t1, t2);
        Assert.All(results, r => Assert.NotNull(r));
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "*.tmp"));
        Assert.Equal(2, env.Store.Runs().Count);
        Assert.Contains(results, r => r.Succeeded);
    }

    [Fact]
    public void RunIfDue_no_hace_nada_si_no_toca_y_ejecuta_con_actor_del_sistema_si_toca()
    {
        using var env = new RunnerEnv();

        // Sin configurar -> null
        Assert.Null(env.Runner.RunIfDue());

        // Configurado sin frase -> null
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        Assert.Null(env.Runner.RunIfDue());

        // Con frase y sin copias previas -> toca y usa actor del sistema
        env.Setup.NewPhrase(Admin, "ws1");
        var first = env.Runner.RunIfDue();
        Assert.NotNull(first);
        Assert.True(first.Succeeded);
        Assert.Equal("schedule", first.Trigger);
        Assert.Equal(AutoSnapshotRunner.SystemActor.Id, first.Actor);

        // Inmediatamente después -> ya hecha, no toca
        Assert.Null(env.Runner.RunIfDue());
        Assert.Single(env.Store.Runs());
    }

    [Fact]
    public void La_frase_no_aparece_en_ningun_byte_de_datos_base_ni_copias()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        var phrase = env.Setup.NewPhrase(Admin, "ws1");
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));

        var run = env.Runner.RunNow(Admin, "ws1");
        Assert.True(run.Succeeded);

        // Cerramos conexiones para que se vuelque todo el WAL y leemos todos los archivos de datos y copias
        SqliteConnection.ClearAllPools();

        var needles = new[]
        {
            Encoding.UTF8.GetBytes(phrase),
            Encoding.UTF8.GetBytes(normalized),
            Encoding.UTF8.GetBytes(phrase.ToLowerInvariant()),
            Encoding.UTF8.GetBytes(normalized.ToLowerInvariant()),
            Encoding.Unicode.GetBytes(phrase),
            Encoding.Unicode.GetBytes(normalized),
        };

        var filesToScan = Directory.GetFiles(env.Paths.DataDirectory, "*", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(env.BackupFolder, "*", SearchOption.AllDirectories))
            .ToList();

        Assert.NotEmpty(filesToScan);
        foreach (var file in filesToScan)
        {
            var bytes = File.ReadAllBytes(file);
            foreach (var needle in needles)
            {
                Assert.False(bytes.AsSpan().IndexOf(needle) >= 0,
                    $"Se encontró la frase en claro en el archivo {file}");
            }
        }
    }

    [Fact]
    public void Status_refleja_clave_disponible_y_atraso_solo_con_frase()
    {
        using var env = new RunnerEnv();

        // Sin configurar
        var s0 = env.Runner.Status();
        Assert.Null(s0.Settings);
        Assert.False(s0.KeyAvailable);
        Assert.False(s0.Stale);

        // Configurado sin frase
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        var s1 = env.Runner.Status();
        Assert.NotNull(s1.Settings);
        Assert.False(s1.KeyAvailable);
        Assert.False(s1.Stale);

        // Con frase pero sin copias todavía -> atrasada
        env.Setup.NewPhrase(Admin, "ws1");
        var s2 = env.Runner.Status();
        Assert.True(s2.KeyAvailable);
        Assert.True(s2.Stale);

        // Tras copia buena -> al día
        Assert.True(env.Runner.RunNow(Admin, "ws1").Succeeded);
        var s3 = env.Runner.Status();
        Assert.True(s3.KeyAvailable);
        Assert.False(s3.Stale);
        Assert.NotNull(s3.LastSucceeded);

        // 27 horas después -> atrasada
        env.Time.Advance(TimeSpan.FromHours(27));
        Assert.True(env.Runner.Status().Stale);
    }

    [Fact]
    public void Fallo_a_medias_al_guardar_sal_impide_copiar_refleja_estado_y_una_frase_nueva_se_restaura_con_ella()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);

        // 1. Se genera una frase y se hace una copia buena
        var firstPhrase = env.Setup.NewPhrase(Admin, "ws1");
        var firstRun = env.Runner.RunNow(Admin, "ws1");
        Assert.True(firstRun.Succeeded);
        Assert.NotNull(firstRun.File);
        var goodFilePath = Path.Combine(env.BackupFolder, firstRun.File);
        Assert.True(File.Exists(goodFilePath));
        Assert.True(env.Runner.Status().KeyAvailable);

        // 2. Trigger de SQLite que aborta el siguiente UPDATE de install_salt
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER abortar_update_sal
                BEFORE UPDATE OF install_salt ON auto_snapshot
                BEGIN
                    SELECT RAISE(ABORT, 'fallo simulado al guardar sal');
                END;
                """;
            cmd.ExecuteNonQuery();
        }

        // 3. NewPhrase lanza tras haber escrito la clave nueva en el llavero
        env.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Throws<SqliteException>(() => env.Setup.NewPhrase(Admin, "ws1"));

        // 4. RunNow da key_missing, no aparece ninguna copia nueva ni .tmp, y la buena sigue en su sitio
        var failedRun = env.Runner.RunNow(Admin, "ws1");
        Assert.False(failedRun.Succeeded);
        Assert.Equal("key_missing", failedRun.Reason);
        Assert.Null(failedRun.File);
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "*.tmp"));
        var filesAfterFailure = Directory.GetFiles(env.BackupFolder);
        Assert.Single(filesAfterFailure);
        Assert.Equal(goodFilePath, filesAfterFailure[0]);

        // 5. Status().KeyAvailable es false
        Assert.False(env.Runner.Status().KeyAvailable);

        // 6. Se quita el trigger, se genera otra frase, se copia y esa copia se restaura con ESA frase
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DROP TRIGGER abortar_update_sal;";
            cmd.ExecuteNonQuery();
        }

        env.Time.Advance(TimeSpan.FromMinutes(1));
        var secondPhrase = env.Setup.NewPhrase(Admin, "ws1");
        Assert.True(env.Runner.Status().KeyAvailable);

        var secondRun = env.Runner.RunNow(Admin, "ws1");
        Assert.True(secondRun.Succeeded);
        Assert.NotNull(secondRun.File);
        var secondFilePath = Path.Combine(env.BackupFolder, secondRun.File);
        Assert.True(File.Exists(secondFilePath));

        // Restauración en otro equipo vacío con la segunda frase
        using var target = new RunnerEnv();
        var stager = new SnapshotStager(target.Paths, target.Protector, new Dictionary<string, int>());
        using (var input = File.OpenRead(secondFilePath))
        {
            stager.Stage(input, secondPhrase);
        }

        Assert.True(File.Exists(Path.Combine(target.Paths.RestoreStagingDirectory, SnapshotEntries.Database)));

        // La primera frase no abre la segunda copia
        using (var input = File.OpenRead(secondFilePath))
        {
            var ex = Assert.Throws<SnapshotException>(() => stager.Stage(input, firstPhrase));
            Assert.Equal(SnapshotError.BadPassphrase, ex.Error);
        }
    }

    [Fact]
    public void Fallo_a_medias_en_el_primer_uso_sin_frase_anterior_da_no_phrase()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);

        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER abortar_update_sal_inicial
                BEFORE UPDATE OF install_salt ON auto_snapshot
                BEGIN
                    SELECT RAISE(ABORT, 'fallo simulado en primer uso');
                END;
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.Throws<SqliteException>(() => env.Setup.NewPhrase(Admin, "ws1"));

        var run = env.Runner.RunNow(Admin, "ws1");
        Assert.False(run.Succeeded);
        Assert.Equal("no_phrase", run.Reason);
        Assert.Empty(Directory.GetFiles(env.BackupFolder));
        Assert.False(env.Runner.Status().KeyAvailable);
    }

    [Fact]
    public void La_cabecera_de_una_copia_lleva_la_sal_y_las_iteraciones_del_llavero()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        env.Setup.NewPhrase(Admin, "ws1");

        byte[] keyringSalt;
        int keyringIterations;
        using (var secret = env.Keyring.TryOpen())
        {
            Assert.NotNull(secret);
            keyringSalt = secret.InstallSalt.ToArray();
            keyringIterations = secret.Iterations;
        }

        var run = env.Runner.RunNow(Admin, "ws1");
        Assert.True(run.Succeeded);
        Assert.NotNull(run.File);

        var header = new byte[SnapshotFormat.RecoverableHeaderLength];
        using (var stream = File.OpenRead(Path.Combine(env.BackupFolder, run.File)))
        {
            stream.ReadExactly(header);
        }

        Assert.True(SnapshotFormat.Salt(header).SequenceEqual(keyringSalt));
        Assert.Equal((uint)keyringIterations, SnapshotFormat.IterationsOf(header));
    }

    [Fact]
    public void Una_vieja_que_no_se_deja_borrar_deja_copia_ok_actualiza_LastSucceeded_no_reintenta_en_una_hora_y_registra_leftover()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        var oldFiles = SeedOldCopies(env.BackupFolder, 7);

        var runner = env.CreateRunner(path =>
        {
            if (string.Equals(path, oldFiles[0], StringComparison.Ordinal))
            {
                throw new IOException("archivo ocupado por otro programa");
            }

            File.Delete(path);
        });

        var run = runner.RunNow(Admin, "ws1");

        Assert.True(run.Succeeded);
        Assert.Null(run.Reason);
        Assert.NotNull(run.File);
        Assert.NotNull(run.Bytes);
        Assert.True(run.Bytes > 0);
        Assert.True(File.Exists(Path.Combine(env.BackupFolder, run.File)));
        Assert.True(File.Exists(oldFiles[0]));

        var status = runner.Status();
        Assert.NotNull(status.LastSucceeded);
        Assert.Equal(run.File, status.LastSucceeded.File);

        env.Time.Advance(TimeSpan.FromMinutes(61));
        Assert.Null(runner.RunIfDue());

        var createdLine = env.Audit.Lines().Single(l => l.Contains("\"kind\": \"auto_snapshot_created\""));
        Assert.Equal("1", AuditDataValue(createdLine, "leftover"));
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void Si_sobran_tres_y_falla_la_primera_las_otras_dos_se_borran_y_la_pendiente_se_borra_en_la_siguiente_copia()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        var oldFiles = SeedOldCopies(env.BackupFolder, 9);

        string? blockedPath = null;
        var failFirst = true;
        var runner = env.CreateRunner(path =>
        {
            if (failFirst)
            {
                failFirst = false;
                blockedPath = path;
                throw new IOException("primera copia vieja bloqueada");
            }

            File.Delete(path);
        });

        var firstRun = runner.RunNow(Admin, "ws1");
        Assert.True(firstRun.Succeeded);
        Assert.NotNull(blockedPath);
        Assert.True(File.Exists(blockedPath));

        var excess = oldFiles[..3];
        Assert.Contains(blockedPath, excess);
        foreach (var other in excess.Where(p => !string.Equals(p, blockedPath, StringComparison.Ordinal)))
        {
            Assert.False(File.Exists(other), $"Debió borrarse {other} aunque falló la primera");
        }

        var firstCreatedLine = env.Audit.Lines().Single(l => l.Contains("\"kind\": \"auto_snapshot_created\""));
        Assert.Equal("1", AuditDataValue(firstCreatedLine, "leftover"));

        // En la siguiente copia, con el borrado ya sano, la que quedó se borra y la auditoría no lleva leftover
        env.Time.Advance(TimeSpan.FromMinutes(1));
        var secondRun = env.Runner.RunNow(Admin, "ws1");
        Assert.True(secondRun.Succeeded);
        Assert.False(File.Exists(blockedPath), "La copia vieja que había quedado debió borrarse en la copia siguiente");

        var createdLines = env.Audit.Lines().Where(l => l.Contains("\"kind\": \"auto_snapshot_created\"")).ToList();
        Assert.Equal(2, createdLines.Count);
        Assert.Null(AuditDataValue(createdLines[1], "leftover"));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("unauthorized")]
    public void Reparto_tolera_IOException_y_UnauthorizedAccessException_con_leftover_en_auditoria(string failureKind)
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        var oldFiles = SeedOldCopies(env.BackupFolder, 7);

        var runner = env.CreateRunner(path =>
        {
            if (string.Equals(path, oldFiles[0], StringComparison.Ordinal))
            {
                throw failureKind == "io"
                    ? new IOException("archivo ocupado")
                    : new UnauthorizedAccessException("archivo de solo lectura");
            }

            File.Delete(path);
        });

        var run = runner.RunNow(Admin, "ws1");

        Assert.True(run.Succeeded);
        Assert.True(File.Exists(oldFiles[0]));
        var createdLine = env.Audit.Lines().Single(l => l.Contains("\"kind\": \"auto_snapshot_created\""));
        Assert.Equal("1", AuditDataValue(createdLine, "leftover"));
    }

    [Fact]
    public void Reparto_deja_salir_una_excepcion_que_no_es_IO_ni_UnauthorizedAccess()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        SeedOldCopies(env.BackupFolder, 7);

        var runner = env.CreateRunner(_ => throw new InvalidOperationException("error inesperado"));

        Assert.Throws<InvalidOperationException>(() => runner.RunNow(Admin, "ws1"));
    }

    [Fact]
    public void Sin_copias_pendientes_de_borrar_la_linea_de_auditoria_no_lleva_leftover()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        SeedOldCopies(env.BackupFolder, 8);

        var run = env.Runner.RunNow(Admin, "ws1");

        Assert.True(run.Succeeded);
        var createdLine = env.Audit.Lines().Single(l => l.Contains("\"kind\": \"auto_snapshot_created\""));
        Assert.Null(AuditDataValue(createdLine, "leftover"));
        Assert.DoesNotContain("leftover", createdLine, StringComparison.Ordinal);
    }

    [Fact]
    public void Con_el_archivo_de_clave_ocupado_Status_es_Blocked_y_RunNow_da_key_file_blocked_sin_tmp_ni_borrar_nada()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");
        var oldFiles = SeedOldCopies(env.BackupFolder, 8);

        using (new FileStream(env.Paths.SnapshotKeyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var status = env.Runner.Status();
            Assert.Equal(SnapshotKeyState.Blocked, status.Key);
            Assert.False(status.KeyAvailable);

            var run = env.Runner.RunNow(Admin, "ws1");
            AssertFailedRun(run, "key_file_blocked", env, oldFiles);
        }

        var recoveredStatus = env.Runner.Status();
        Assert.Equal(SnapshotKeyState.Available, recoveredStatus.Key);
        Assert.True(recoveredStatus.KeyAvailable);
    }

    [Fact]
    public void NewPhrase_con_archivo_de_clave_ocupado_no_deja_tmp_y_si_lanza_no_cambia_la_base_ni_rompe_la_frase_anterior()
    {
        using var env = new RunnerEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 14);
        var originalPhrase = env.Setup.NewPhrase(Admin, "ws1");
        var originalRun = env.Runner.RunNow(Admin, "ws1");
        Assert.True(originalRun.Succeeded);
        Assert.NotNull(originalRun.File);
        var originalCopyPath = Path.Combine(env.BackupFolder, originalRun.File);

        var settingsBefore = env.Store.Settings()!;
        var saltBefore = settingsBefore.InstallSalt!.ToArray();
        var iterationsBefore = settingsBefore.Iterations;
        var phraseSetAtBefore = settingsBefore.PhraseSetAt;

        var threwBlocked = false;
        env.Time.Advance(TimeSpan.FromMinutes(1));
        using (new FileStream(env.Paths.SnapshotKeyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try
            {
                env.Setup.NewPhrase(Admin, "ws1");
            }
            catch (AutoSnapshotException ex)
            {
                Assert.Equal(AutoSnapshotError.KeyFileBlocked, ex.Error);
                threwBlocked = true;
            }

            Assert.False(File.Exists(env.Paths.SnapshotKeyFile + ".tmp"));
        }

        Assert.False(File.Exists(env.Paths.SnapshotKeyFile + ".tmp"));

        if (threwBlocked)
        {
            var settingsAfter = env.Store.Settings()!;
            Assert.Equal(saltBefore, settingsAfter.InstallSalt);
            Assert.Equal(iterationsBefore, settingsAfter.Iterations);
            Assert.Equal(phraseSetAtBefore, settingsAfter.PhraseSetAt);
            Assert.Equal(SnapshotKeyState.Available, env.Runner.Status().Key);
        }

        // La frase anterior sigue restaurando la copia hecha con ella
        using var target = new RunnerEnv();
        var stager = new SnapshotStager(target.Paths, target.Protector, new Dictionary<string, int>());
        using (var input = File.OpenRead(originalCopyPath))
        {
            stager.Stage(input, originalPhrase);
        }

        Assert.True(File.Exists(Path.Combine(target.Paths.RestoreStagingDirectory, SnapshotEntries.Database)));
    }

    private static string? AuditDataValue(string auditLine, string key)
    {
        using var outer = JsonDocument.Parse(auditLine);
        var dataJson = outer.RootElement.GetProperty("data").GetString()!;
        using var data = JsonDocument.Parse(dataJson);
        return data.RootElement.TryGetProperty(key, out var value) ? value.GetString() : null;
    }

    private static string[] SeedOldCopies(string folder, int count)
    {
        var files = new string[count];
        var baseTime = new DateTimeOffset(2026, 11, 1, 20, 0, 0, TimeSpan.FromHours(-5));
        for (var i = 0; i < count; i++)
        {
            var name = $"aida-{baseTime.AddDays(i):yyyyMMdd-HHmmss}.aidacopia";
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, $"copia-vieja-{i}");
            files[i] = path;
        }

        return files;
    }

    private static void AssertFailedRun(AutoSnapshotRun run, string expectedReason, RunnerEnv env, string[] oldFiles)
    {
        Assert.False(run.Succeeded);
        Assert.Equal(expectedReason, run.Reason);
        Assert.Null(run.File);
        Assert.Null(run.Bytes);
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "*.tmp"));
        Assert.Contains(env.Audit.Lines(), l => l.Contains("\"kind\": \"auto_snapshot_failed\"") && l.Contains(expectedReason));
        Assert.All(oldFiles, f => Assert.True(File.Exists(f), $"Un fallo ({expectedReason}) no debe borrar {f}"));
    }

    private sealed class RunnerEnv : IDisposable
    {
        public string Dir { get; }
        public string BackupFolder { get; }
        public ServerPaths Paths { get; }
        public IKeyProtector Protector { get; }
        public PlatformDatabase Database { get; }
        public ManualTime Time { get; }
        public AuditLog Audit { get; }
        public AutoSnapshotStore Store { get; }
        public SnapshotKeyring Keyring { get; }
        public AutoSnapshotSetup Setup { get; }
        public SnapshotWriter Writer { get; }
        public AutoSnapshotRunner Runner { get; }

        public RunnerEnv()
        {
            Dir = Path.Combine(Path.GetTempPath(), "aida-runner-" + Guid.NewGuid().ToString("n"));
            BackupFolder = Path.Combine(Dir, "copias");
            Directory.CreateDirectory(BackupFolder);
            Paths = new ServerPaths(Path.Combine(Dir, "packs"), Path.Combine(Dir, "data"));
            Directory.CreateDirectory(Paths.DataDirectory);
            Directory.CreateDirectory(Paths.ConfigDirectory);
            Directory.CreateDirectory(Paths.TemporaryDirectory);
            Protector = new DevelopmentKeyProtector();
            var machineKey = MachineKey.OpenOrCreate(Paths.MachineKeyFile, Protector);
            Database = new PlatformDatabase(Paths.DatabaseFile);
            Time = new ManualTime();
            Audit = new AuditLog(Database, Time);
            Store = new AutoSnapshotStore(Database);
            Keyring = new SnapshotKeyring(Paths, Protector);
            Setup = new AutoSnapshotSetup(Store, Keyring, Audit, Time);
            Writer = new SnapshotWriter(Database, machineKey, Paths, Time);
            Runner = CreateRunner(new Dictionary<string, int>());
        }

        public AutoSnapshotRunner CreateRunner(IReadOnlyDictionary<string, int> armSchemaVersions) =>
            new(Store, Writer, Keyring, Audit, Paths, Protector, armSchemaVersions, Time);

        public AutoSnapshotRunner CreateRunner(Action<string> delete) =>
            new(Store, Writer, Keyring, Audit, Paths, Protector, new Dictionary<string, int>(), Time, delete);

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
