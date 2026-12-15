using Aida.Platform.Audit;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class AutoSnapshotSetupTests
{
    private static readonly Actor Admin = new("admin", "Administración");

    [Fact]
    public void SetPlace_rechaza_en_el_orden_NotAbsolute_FolderMissing_TimeOutOfRange_KeepOutOfRange()
    {
        using var env = new SetupEnv();
        var existingFolder = env.BackupFolder;
        var missingFolder = Path.Combine(env.Dir, "no-existe");

        // 1. Ruta relativa o vacía -> NotAbsolute (aunque hora y keep también sean malos)
        var e1 = Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", "relativa/copias", 99, 99, 1));
        Assert.Equal(AutoSnapshotError.NotAbsolute, e1.Error);
        Assert.Equal("not_absolute", e1.Code);

        var e1b = Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", "   ", 99, 99, 1));
        Assert.Equal(AutoSnapshotError.NotAbsolute, e1b.Error);

        // 2. Ruta absoluta que no existe -> FolderMissing (aunque hora y keep sean malos)
        var e2 = Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", missingFolder, 99, 99, 1));
        Assert.Equal(AutoSnapshotError.FolderMissing, e2.Error);
        Assert.Equal("folder_missing", e2.Code);
        Assert.False(Directory.Exists(missingFolder));

        // 3. Carpeta existe, hora o minuto fuera de rango -> TimeOutOfRange (aunque keep sea malo)
        Assert.Equal(AutoSnapshotError.TimeOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, -1, 0, 1)).Error);
        Assert.Equal(AutoSnapshotError.TimeOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, 24, 0, 1)).Error);
        Assert.Equal(AutoSnapshotError.TimeOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, 20, -1, 1)).Error);
        Assert.Equal(AutoSnapshotError.TimeOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, 20, 60, 1)).Error);

        // 4. Carpeta y hora válidas, keep fuera de [7, 30] -> KeepOutOfRange
        Assert.Equal(AutoSnapshotError.KeepOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, 20, 0, 6)).Error);
        Assert.Equal(AutoSnapshotError.KeepOutOfRange,
            Assert.Throws<AutoSnapshotException>(() => env.Setup.SetPlace(Admin, "ws1", existingFolder, 20, 0, 31)).Error);

        // Ningún rechazo guardó configuración ni dejó auditoría
        Assert.Null(env.Store.Settings());
        Assert.Empty(env.Audit.Lines());

        // Límites válidos: 0:00 con 7 y 23:59 con 30
        env.Setup.SetPlace(Admin, "ws1", existingFolder, 0, 0, 7);
        var saved = env.Store.Settings();
        Assert.NotNull(saved);
        Assert.Equal(0, saved.Hour);
        Assert.Equal(0, saved.Minute);
        Assert.Equal(7, saved.Keep);

        env.Setup.SetPlace(Admin, "ws1", existingFolder, 23, 59, 30);
        saved = env.Store.Settings();
        Assert.NotNull(saved);
        Assert.Equal(23, saved.Hour);
        Assert.Equal(59, saved.Minute);
        Assert.Equal(30, saved.Keep);
    }

    [Fact]
    public void NewPhrase_sin_lugar_da_NotConfigured()
    {
        using var env = new SetupEnv();
        var ex = Assert.Throws<AutoSnapshotException>(() => env.Setup.NewPhrase(Admin, "ws1"));
        Assert.Equal(AutoSnapshotError.NotConfigured, ex.Error);
        Assert.Equal("not_configured", ex.Code);
        Assert.Null(env.Keyring.TryOpen());
        Assert.Empty(env.Audit.Lines());
    }

    [Fact]
    public void NewPhrase_guarda_clave_y_sal_y_la_auditoria_no_lleva_la_frase_ni_la_sal()
    {
        using var env = new SetupEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 21, 30, 14);
        var phrase = env.Setup.NewPhrase(Admin, "ws1");
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));

        var settings = env.Store.Settings();
        Assert.NotNull(settings);
        Assert.True(settings.HasPhrase);
        Assert.NotNull(settings.InstallSalt);
        Assert.Equal(SnapshotFormat.SaltLength, settings.InstallSalt.Length);
        Assert.Equal(SnapshotFormat.Iterations, settings.Iterations);
        Assert.Equal(env.Time.GetLocalNow(), settings.PhraseSetAt);
        Assert.NotNull(env.Keyring.TryOpen());

        // Cambiar el lugar después conserva la frase
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 22, 0, 10);
        var afterPlace = env.Store.Settings();
        Assert.NotNull(afterPlace);
        Assert.True(afterPlace.HasPhrase);
        Assert.Equal(settings.InstallSalt, afterPlace.InstallSalt);

        // Auditoría: tiene auto_snapshot_configured y auto_snapshot_phrase_set, nunca la frase ni la sal
        var allAudit = string.Join("\n", env.Audit.Lines());
        Assert.Contains("\"kind\": \"auto_snapshot_configured\"", allAudit);
        Assert.Contains("\"kind\": \"auto_snapshot_phrase_set\"", allAudit);
        Assert.DoesNotContain(phrase, allAudit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(normalized, allAudit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(settings.InstallSalt), allAudit, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(settings.InstallSalt), allAudit, StringComparison.Ordinal);
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void Store_SavePhrase_sin_lugar_lanza_y_Runs_ordena_del_mas_reciente_al_mas_viejo()
    {
        using var env = new SetupEnv();
        Assert.Throws<InvalidOperationException>(() => env.Store.SavePhrase(new byte[16], SnapshotFormat.Iterations, env.Time.GetLocalNow(), new byte[32]));

        var t1 = env.Time.GetLocalNow();
        var t2 = t1.AddMinutes(5);
        var id1 = env.Store.AddRun(t1, t1.AddSeconds(2), true, "aida-1.aidacopia", 100, null, "schedule", "system");
        var id2 = env.Store.AddRun(t2, t2.AddSeconds(1), false, null, null, "folder_missing", "manual", "admin");
        var id3 = env.Store.AddRun(t2, t2.AddSeconds(3), true, "aida-2.aidacopia", 200, null, "manual", "admin");

        var runs = env.Store.Runs();
        Assert.Equal([id3, id2, id1], runs.Select(r => r.Id).ToArray());
        Assert.Equal(id3, env.Store.LastSucceeded()?.Id);
        Assert.Equal(id2, env.Store.LastFailed()?.Id);
        Assert.Equal(id3, env.Store.LastAttempt()?.Id);
    }

    [Fact]
    public void Todos_los_codigos_de_AutoSnapshotError_salen_en_snake_case()
    {
        Assert.Equal("not_configured", AutoSnapshotError.NotConfigured.Of());
        Assert.Equal("not_absolute", AutoSnapshotError.NotAbsolute.Of());
        Assert.Equal("folder_missing", AutoSnapshotError.FolderMissing.Of());
        Assert.Equal("keep_out_of_range", AutoSnapshotError.KeepOutOfRange.Of());
        Assert.Equal("time_out_of_range", AutoSnapshotError.TimeOutOfRange.Of());
        Assert.Equal("no_phrase", AutoSnapshotError.NoPhrase.Of());
        Assert.Equal("key_missing", AutoSnapshotError.KeyMissing.Of());
        Assert.Equal("write_failed", AutoSnapshotError.WriteFailed.Of());
        Assert.Equal("verify_failed", AutoSnapshotError.VerifyFailed.Of());
        Assert.Equal("too_large", AutoSnapshotError.TooLarge.Of());
    }

    private sealed class SetupEnv : IDisposable
    {
        public string Dir { get; }
        public string BackupFolder { get; }
        public ServerPaths Paths { get; }
        public PlatformDatabase Database { get; }
        public ManualTime Time { get; }
        public AuditLog Audit { get; }
        public AutoSnapshotStore Store { get; }
        public SnapshotKeyring Keyring { get; }
        public AutoSnapshotSetup Setup { get; }

        public SetupEnv()
        {
            Dir = Path.Combine(Path.GetTempPath(), "aida-setup-" + Guid.NewGuid().ToString("n"));
            BackupFolder = Path.Combine(Dir, "copias");
            Directory.CreateDirectory(BackupFolder);
            Paths = new ServerPaths(Path.Combine(Dir, "packs"), Path.Combine(Dir, "data"));
            Directory.CreateDirectory(Paths.DataDirectory);
            var protector = new DevelopmentKeyProtector();
            MachineKey.OpenOrCreate(Paths.MachineKeyFile, protector);
            Database = new PlatformDatabase(Paths.DatabaseFile);
            Time = new ManualTime();
            Audit = new AuditLog(Database, Time);
            Store = new AutoSnapshotStore(Database);
            Keyring = new SnapshotKeyring(Paths, protector);
            Setup = new AutoSnapshotSetup(Store, Keyring, Audit, Time);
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
