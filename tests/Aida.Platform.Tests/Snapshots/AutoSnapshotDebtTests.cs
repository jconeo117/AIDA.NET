using System.Runtime.Versioning;
using Aida.Platform.Audit;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class AutoSnapshotDebtTests
{
    private static readonly Actor Admin = new("1", "Administración");

    [Fact]
    public void Fallo_al_registrar_intento_lanza_al_minuto_devuelve_null_y_a_la_hora_reintenta()
    {
        using var env = new DebtEnv();
        // Reloj en 2026-11-15 21:00 (después de las 20:00 programadas)
        env.Time.Advance(TimeSpan.FromHours(11));
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");

        // Trigger que impide insertar filas en auto_snapshot_runs (simula disco lleno al registrar)
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER bloquear_runs
                BEFORE INSERT ON auto_snapshot_runs
                BEGIN
                    SELECT RAISE(ABORT, 'disco lleno simulado');
                END;
                """;
            cmd.ExecuteNonQuery();
        }

        // 1. RunIfDue intenta y lanza SqliteException al intentar registrar el intento
        Assert.Throws<SqliteException>(() => env.Runner.RunIfDue());
        Assert.Empty(env.Store.Runs());

        // 2. Al minuto devuelve null gracias a _attemptedAt en memoria (no martillea cada minuto)
        env.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(env.Runner.RunIfDue());

        // 3. A la hora y un minuto vuelve a intentarlo
        env.Time.Advance(TimeSpan.FromHours(1));
        Assert.Throws<SqliteException>(() => env.Runner.RunIfDue());

        // 4. Si se libera el disco (quitamos el trigger) y pasa otra hora y un minuto, completa
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DROP TRIGGER bloquear_runs;";
            cmd.ExecuteNonQuery();
        }

        env.Time.Advance(TimeSpan.FromMinutes(61));
        var succeeded = env.Runner.RunIfDue();
        Assert.NotNull(succeeded);
        Assert.True(succeeded.Succeeded);
        Assert.Single(env.Store.Runs());
    }

    [Fact]
    public void Carpeta_de_paso_imposible_de_crear_da_prepare_failed_en_constancia_y_auditoria()
    {
        using var env = new DebtEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");

        // Reemplazamos la carpeta de paso por un archivo con su nombre (falla igual en Linux y Windows)
        if (Directory.Exists(env.Paths.TemporaryDirectory))
        {
            Directory.Delete(env.Paths.TemporaryDirectory, true);
        }

        File.WriteAllText(env.Paths.TemporaryDirectory, "bloqueo");

        var run = env.Runner.RunNow(Admin, "ws1");

        Assert.False(run.Succeeded);
        Assert.Equal("prepare_failed", run.Reason);

        var runs = env.Store.Runs();
        var recorded = Assert.Single(runs);
        Assert.False(recorded.Succeeded);
        Assert.Equal("prepare_failed", recorded.Reason);

        Assert.Contains(env.Audit.Lines(), l => l.Contains("\"kind\": \"auto_snapshot_failed\"") && l.Contains("prepare_failed"));
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void Temporal_que_no_se_deja_borrar_no_cambia_resultado_y_la_copia_siguiente_lo_borra_sin_tocar_ajenos()
    {
        using var env = new DebtEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");

        // Archivo ajeno .tmp en la carpeta de copias
        var ajenoTmp = Path.Combine(env.BackupFolder, "otro-programa.tmp");
        File.WriteAllText(ajenoTmp, "no tocar");

        // Provocamos verify_failed (arm_schema más nuevo) y además hacemos que borrar nuestro .tmp lance IOException
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO arm_schema (arm, version) VALUES ('agenda', 99);";
            cmd.ExecuteNonQuery();
        }

        var runnerBlockDelete = new AutoSnapshotRunner(
            env.Store,
            env.Writer,
            env.Keyring,
            env.Audit,
            env.Paths,
            env.Protector,
            new Dictionary<string, int> { ["agenda"] = 1 },
            env.Time,
            path => throw new IOException($"Archivo ocupado: {path}"));

        // No debe lanzar 500/IOException: devuelve el resultado del intento (verify_failed)
        var failed = runnerBlockDelete.RunNow(Admin, "ws1");
        Assert.False(failed.Succeeded);
        Assert.Equal("verify_failed", failed.Reason);

        var leftTmps = Directory.GetFiles(env.BackupFolder, "aida-*.aidacopia.tmp");
        var orphanedTmp = Assert.Single(leftTmps);
        Assert.True(File.Exists(ajenoTmp));

        // Quitamos el bloqueo de verificación y ejecutamos una copia siguiente con borrado normal
        using (var conn = env.Database.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM arm_schema WHERE arm = 'agenda';";
            cmd.ExecuteNonQuery();
        }

        env.Time.Advance(TimeSpan.FromMinutes(2));
        var ok = env.Runner.RunNow(Admin, "ws1");
        Assert.True(ok.Succeeded);

        // Nuestro temporal anterior se borró, y el .tmp ajeno sigue intacto
        Assert.False(File.Exists(orphanedTmp));
        Assert.Empty(Directory.GetFiles(env.BackupFolder, "aida-*.aidacopia.tmp"));
        Assert.True(File.Exists(ajenoTmp));
        Assert.Equal("no tocar", File.ReadAllText(ajenoTmp));
    }

    [Fact]
    public void TryOpen_con_carpeta_keys_sin_permiso_da_KeyFileBlocked_en_linux_sin_root()
    {
        if (!OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess)
        {
            return;
        }

        RunLinuxPermissionCheck();
    }

    [SupportedOSPlatform("linux")]
    private static void RunLinuxPermissionCheck()
    {
        using var env = new DebtEnv();
        env.Setup.SetPlace(Admin, "ws1", env.BackupFolder, 20, 0, 7);
        env.Setup.NewPhrase(Admin, "ws1");

        var keysDir = Path.GetDirectoryName(env.Paths.SnapshotKeyFile)!;
        var originalMode = File.GetUnixFileMode(keysDir);
        try
        {
            File.SetUnixFileMode(keysDir, UnixFileMode.None);

            var ex = Assert.Throws<AutoSnapshotException>(() => env.Keyring.TryOpen());
            Assert.Equal(AutoSnapshotError.KeyFileBlocked, ex.Error);
            Assert.Equal(SnapshotKeyState.Blocked, env.Runner.Status().Key);
        }
        finally
        {
            File.SetUnixFileMode(keysDir, originalMode);
        }
    }

    private sealed class DebtEnv : IDisposable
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

        public DebtEnv()
        {
            Dir = Path.Combine(Path.GetTempPath(), "aida-debt-" + Guid.NewGuid().ToString("n"));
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
            Runner = new AutoSnapshotRunner(Store, Writer, Keyring, Audit, Paths, Protector, new Dictionary<string, int>(), Time);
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
