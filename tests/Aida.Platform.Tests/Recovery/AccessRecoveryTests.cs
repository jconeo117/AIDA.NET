using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.Paths;
using Aida.Platform.Recovery;
using Aida.Platform.Roles;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Recovery;

public sealed class AccessRecoveryTests
{
    private static RoleCatalog DefaultCatalog => new([
        new RoleSpec("administracion", "Administración", new HashSet<string> { PlatformPermission.ManageUsers }),
        new RoleSpec("recepcion", "Recepción", new HashSet<string>()),
        new RoleSpec("profesional", "Profesional", new HashSet<string>()),
    ]);

    [Fact]
    public void SnapshotKey_y_RecoveryCheck_coinciden_con_vector_fijo_independiente()
    {
        // Vector calculado independientemente en Python (hashlib.pbkdf2_hmac + HKDF-Expand-SHA256)
        const string normalizedPhrase = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        byte[] installSalt =
        [
            0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17,
            0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
        ];
        const int iterations = 600_000;

        var expectedSnapshotKey = Convert.FromHexString("6a8b0f88d1faf7d16b7c22481e72f577416fdbbfdba5213eee3665197b3345dc");
        var expectedRecoveryCheck = Convert.FromHexString("f0fcc389dc02bde530c9660634537d3be34e44286a236760fbfe596deb6f53b2");

        var actualSnapshotKey = SnapshotFormat.SnapshotKey(normalizedPhrase, installSalt, iterations);
        var actualRecoveryCheck = SnapshotFormat.RecoveryCheck(normalizedPhrase, installSalt, iterations);

        Assert.Equal(expectedSnapshotKey, actualSnapshotKey);
        Assert.Equal(expectedRecoveryCheck, actualRecoveryCheck);
        Assert.NotEqual(actualSnapshotKey, actualRecoveryCheck);
    }

    [Fact]
    public void Recuperacion_acepta_frase_tal_cual_minusculas_sin_guiones_y_con_espacios()
    {
        using var env = new RecoveryEnv();
        var admin = env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var phrase = env.ConfigureAndGeneratePhrase(admin.Actor);
        Assert.True(env.Recovery.IsAvailable());

        // 1. Tal como sale
        var r1 = env.Recovery.ResetAdministrator(phrase, "admin", "NuevaClave1!", "127.0.0.1");
        Assert.Equal(admin.Id, r1.Id);
        Assert.False(env.Users.Verify("admin", "NuevaClave1!").MustChangePassword);

        // 2. En minúsculas
        var lower = phrase.ToLowerInvariant();
        env.Recovery.ResetAdministrator(lower, "admin", "NuevaClave2!", "127.0.0.1");
        Assert.Equal(admin.Id, env.Users.Verify("admin", "NuevaClave2!").Id);

        // 3. Sin guiones
        var noDashes = phrase.Replace("-", string.Empty, StringComparison.Ordinal);
        env.Recovery.ResetAdministrator(noDashes, "admin", "NuevaClave3!", "127.0.0.1");
        Assert.Equal(admin.Id, env.Users.Verify("admin", "NuevaClave3!").Id);

        // 4. Con espacios y minúsculas (creando cuenta nueva)
        var withSpaces = $"  {phrase.Replace("-", "  ", StringComparison.Ordinal).ToLowerInvariant()}  ";
        var created = env.Recovery.CreateAdministrator(withSpaces, "admin2", "Luis Nuevo", "ClaveNueva4!", "127.0.0.1");
        Assert.Equal("admin2", created.UserName);
        Assert.Equal("administracion", created.RoleId);
        Assert.False(created.MustChangePassword);
        Assert.False(env.Users.Verify("admin2", "ClaveNueva4!").MustChangePassword);

        // Al crear va user_created antes que access_recovered con mode=created
        var lines = env.Audit.Lines();
        Assert.Contains("\"kind\": \"user_created\"", lines[^2]);
        Assert.Contains("\"kind\": \"access_recovered\"", lines[^1]);
        Assert.Equal("created", AuditDataValue(lines[^1], "mode"));
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void Frase_anterior_simbolo_cambiado_y_31_simbolos_dan_BadRecoveryPhrase_igual_exista_o_no_la_cuenta()
    {
        using var env = new RecoveryEnv();
        var admin = env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var oldPhrase = env.ConfigureAndGeneratePhrase(admin.Actor);
        var currentPhrase = env.Setup.NewPhrase(admin.Actor, "127.0.0.1");

        // Un símbolo cambiado
        var flippedChar = currentPhrase[0] == '0' ? '1' : '0';
        var oneChanged = flippedChar + currentPhrase[1..];

        // 31 símbolos (sin guiones, falta uno)
        Assert.True(RecoveryPhrase.TryNormalize(currentPhrase, out var normalized));
        var short31 = normalized[..31];

        foreach (var badPhrase in new[] { oldPhrase, oneChanged, short31 })
        {
            var exExisting = Assert.Throws<IdentityException>(() =>
                env.Recovery.ResetAdministrator(badPhrase, "admin", "IntentoClave1!", "127.0.0.1"));
            var exMissing = Assert.Throws<IdentityException>(() =>
                env.Recovery.ResetAdministrator(badPhrase, "noexiste", "IntentoClave1!", "127.0.0.1"));

            Assert.Equal(IdentityError.BadRecoveryPhrase, exExisting.Error);
            Assert.Equal(exExisting.Error, exMissing.Error);
        }

        // Las líneas de auditoría registran access_recovery_failed del sistema con reason=bad_phrase y sin usuario
        var failedLines = env.Audit.Lines().Where(l => l.Contains("\"kind\": \"access_recovery_failed\"")).ToList();
        Assert.Equal(6, failedLines.Count);
        Assert.All(failedLines, line =>
        {
            Assert.Contains("\"actor\": \"system\"", line);
            Assert.Equal("bad_phrase", AuditDataValue(line, "reason"));
            Assert.DoesNotContain("noexiste", line);
        });
        Assert.Empty(env.Notices.Pending(admin));
        Assert.Empty(env.Audit.Verify());
    }

    [Fact]
    public void No_se_recupera_cuenta_desactivada_recepcion_ni_inexistente()
    {
        using var env = new RecoveryEnv();
        var admin = env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var disabledAdmin = env.Users.Create(admin.Id, "127.0.0.1", "admin_off", "Ex Admin", "administracion", "TempClave1!");
        env.Users.Disable(admin.Id, "127.0.0.1", disabledAdmin.Id);
        env.Users.Create(admin.Id, "127.0.0.1", "recep1", "Carlos", "recepcion", "TempClave2!");

        var phrase = env.ConfigureAndGeneratePhrase(admin.Actor);

        foreach (var target in new[] { "admin_off", "recep1", "nadie" })
        {
            var ex = Assert.Throws<IdentityException>(() =>
                env.Recovery.ResetAdministrator(phrase, target, "IntentoClave1!", "127.0.0.1"));
            Assert.Equal(IdentityError.NotAdministrator, ex.Error);
        }

        var failed = env.Audit.Lines().Where(l => l.Contains("\"kind\": \"access_recovery_failed\"")).ToList();
        Assert.Equal(3, failed.Count);
        Assert.All(failed, line => Assert.Equal("not_administrator", AuditDataValue(line, "reason")));
        Assert.Empty(env.Notices.Pending(admin));
    }

    [Fact]
    public void Nombre_repetido_y_contrasena_corta_no_dejan_cuenta_ni_fila_ni_access_recovered()
    {
        using var env = new RecoveryEnv();
        var admin = env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var phrase = env.ConfigureAndGeneratePhrase(admin.Actor);

        var dup = Assert.Throws<IdentityException>(() =>
            env.Recovery.CreateAdministrator(phrase, "admin", "Otra Ana", "ClaveValida1!", "127.0.0.1"));
        Assert.Equal(IdentityError.Duplicate, dup.Error);

        var shortPass = Assert.Throws<IdentityException>(() =>
            env.Recovery.CreateAdministrator(phrase, "admin_nuevo", "Nuevo Admin", "corta9999", "127.0.0.1"));
        Assert.Equal(IdentityError.PasswordFormat, shortPass.Error);

        Assert.Single(env.Users.List());
        Assert.Empty(env.Notices.Pending(admin));
        Assert.DoesNotContain(env.Audit.Lines(), l => l.Contains("\"kind\": \"access_recovered\""));
        var failed = env.Audit.Lines().Where(l => l.Contains("\"kind\": \"access_recovery_failed\"")).ToList();
        Assert.Equal(2, failed.Count);
        Assert.All(failed, line => Assert.Equal("rejected", AuditDataValue(line, "reason")));
    }

    [Fact]
    public void Sin_frase_da_RecoveryUnavailable_sin_auditoria()
    {
        using var env = new RecoveryEnv();
        env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        Assert.False(env.Recovery.IsAvailable());

        var linesBefore = env.Audit.Lines().Count;
        var ex = Assert.Throws<IdentityException>(() =>
            env.Recovery.ResetAdministrator("0000-0000-0000-0000-0000-0000-0000-0000", "admin", "NuevaClave1!", "127.0.0.1"));
        Assert.Equal(IdentityError.RecoveryUnavailable, ex.Error);
        Assert.Equal(linesBefore, env.Audit.Lines().Count);
    }

    [Fact]
    public void Ni_la_frase_ni_la_clave_de_recuperacion_estan_en_la_base_ni_en_la_auditoria()
    {
        using var env = new RecoveryEnv();
        var admin = env.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var phrase = env.ConfigureAndGeneratePhrase(admin.Actor);
        Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));

        // Calculamos la clave de recuperación (antes del SHA-256) para comprobar que tampoco se guardó
        var settings = env.Store.Settings()!;
        var master = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(normalized),
            settings.InstallSalt!,
            settings.Iterations!.Value,
            HashAlgorithmName.SHA256,
            SnapshotFormat.KeyLength);
        var recoveryKey = new byte[SnapshotFormat.KeyLength];
        HKDF.Expand(HashAlgorithmName.SHA256, master, recoveryKey, Encoding.UTF8.GetBytes(SnapshotFormat.RecoveryKeyInfo));

        // Hacemos un intento fallido y una recuperación exitosa
        Assert.Throws<IdentityException>(() =>
            env.Recovery.ResetAdministrator("0000-0000-0000-0000-0000-0000-0000-0000", "admin", "OtraClave1!", "127.0.0.1"));
        env.Recovery.ResetAdministrator(phrase, "admin", "Recuperada1!", "127.0.0.1");

        var auditAll = string.Join("\n", env.Audit.Lines());
        Assert.DoesNotContain(phrase, auditAll, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(normalized, auditAll, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(recoveryKey), auditAll, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(recoveryKey), auditAll, StringComparison.Ordinal);

        SqliteConnection.ClearAllPools();
        var dbBytes = File.ReadAllBytes(env.Paths.DatabaseFile);
        Assert.False(ContainsBytes(dbBytes, Encoding.UTF8.GetBytes(phrase)));
        Assert.False(ContainsBytes(dbBytes, Encoding.UTF8.GetBytes(normalized)));
        Assert.False(ContainsBytes(dbBytes, recoveryKey));
    }

    [Fact]
    public void Sirve_despues_de_restaurar_una_copia_en_carpeta_vacia_con_otro_protector()
    {
        string phrase;
        string copyFile;
        using var envA = new RecoveryEnv(new XorProtector(0x5A));
        var adminA = envA.Users.CreateFirstAdministrator("admin", "Ana Directora", "AdminClave1!", "127.0.0.1");
        envA.Setup.SetPlace(adminA.Actor, "127.0.0.1", envA.BackupFolder, 20, 0, 7);
        phrase = envA.Setup.NewPhrase(adminA.Actor, "127.0.0.1");

        var runnerA = new AutoSnapshotRunner(envA.Store, envA.Writer, envA.Keyring, envA.Audit, envA.Paths, envA.Protector, new Dictionary<string, int>(), envA.Time);
        var run = runnerA.RunNow(adminA.Actor, "127.0.0.1");
        Assert.True(run.Succeeded);
        copyFile = Path.Combine(envA.BackupFolder, run.File!);

        // Servidor B vacío con otro protector
        var dirB = Path.Combine(Path.GetTempPath(), "aida-rec-restore-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dirB);
        try
        {
            var pathsB = new ServerPaths(Path.Combine(dirB, "packs"), Path.Combine(dirB, "data"));
            Directory.CreateDirectory(pathsB.DataDirectory);
            var protectorB = new XorProtector(0xA5);

            var stager = new SnapshotStager(pathsB, protectorB, new Dictionary<string, int>());
            using (var input = File.OpenRead(copyFile))
            {
                stager.Stage(input, phrase);
            }

            var timeB = new ManualTime();
            Assert.Equal(PendingRestore.Installed, SnapshotInstaller.ApplyPending(pathsB, timeB));

            var dbB = new PlatformDatabase(pathsB.DatabaseFile);
            var auditB = new AuditLog(dbB, timeB);
            var storeB = new AutoSnapshotStore(dbB);
            var hasherB = new PasswordHasher(10);
            var usersB = new UserStore(dbB, auditB, DefaultCatalog, hasherB, timeB);
            var recoveryB = new AccessRecovery(dbB, storeB, auditB, DefaultCatalog, hasherB, timeB);

            Assert.True(recoveryB.IsAvailable());
            var recovered = recoveryB.ResetAdministrator(phrase, "admin", "TrasRestaurar1!", "127.0.0.1");
            Assert.Equal(adminA.Id, recovered.Id);
            Assert.Equal(adminA.Id, usersB.Verify("admin", "TrasRestaurar1!").Id);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(dirB))
            {
                Directory.Delete(dirB, true);
            }
        }
    }

    [Fact]
    public void Avisos_lo_ve_quien_gestiona_no_recepcion_recuperada_no_quita_salvo_unica_y_visto_dos_veces_deja_una_linea()
    {
        using var env = new RecoveryEnv();
        var admin1 = env.Users.CreateFirstAdministrator("admin1", "Ana Directora", "AdminClave1!", "127.0.0.1");
        var recep = env.Users.Create(admin1.Id, "127.0.0.1", "recep1", "Carlos", "recepcion", "TempClave1!");
        var phrase = env.ConfigureAndGeneratePhrase(admin1.Actor);

        // Recuperación creando una segunda cuenta de administración
        var admin2 = env.Recovery.CreateAdministrator(phrase, "admin2", "Luis Nuevo", "AdminClave2!", "127.0.0.1");

        // Lo ven quienes gestionan usuarios, NO recepción
        Assert.Empty(env.Notices.Pending(recep));
        var pendingForAdmin1 = env.Notices.Pending(admin1);
        var notice = Assert.Single(pendingForAdmin1);
        Assert.True(notice.Created);
        Assert.Equal(admin2.Id, notice.Account.Id);
        Assert.Single(env.Notices.Pending(admin2));

        // La cuenta recuperada NO puede quitarlo habiendo otra que gestiona usuarios
        Assert.False(env.Notices.CanDismiss(admin2, notice));
        var forbidden = Assert.Throws<IdentityException>(() => env.Notices.Dismiss(admin2.Id, "127.0.0.1", notice.Id));
        Assert.Equal(IdentityError.Forbidden, forbidden.Error);

        // Recepción tampoco puede
        Assert.False(env.Notices.CanDismiss(recep, notice));
        Assert.Throws<IdentityException>(() => env.Notices.Dismiss(recep.Id, "127.0.0.1", notice.Id));

        // La otra administradora sí puede; darlo por visto dos veces deja UNA sola línea
        Assert.True(env.Notices.CanDismiss(admin1, notice));
        env.Notices.Dismiss(admin1.Id, "127.0.0.1", notice.Id);
        env.Notices.Dismiss(admin1.Id, "127.0.0.1", notice.Id);

        Assert.Empty(env.Notices.Pending(admin1));
        var seenLines = env.Audit.Lines().Where(l => l.Contains("\"kind\": \"access_recovery_seen\"")).ToList();
        Assert.Single(seenLines);
        Assert.Equal(notice.Id.ToString(), AuditDataValue(seenLines[0], "recovery"));

        // Si la cuenta recuperada es la ÚNICA activa que gestiona usuarios, SÍ puede quitar su propio aviso
        env.Users.Disable(admin2.Id, "127.0.0.1", admin1.Id);
        env.Recovery.ResetAdministrator(phrase, "admin2", "AdminClave3!", "127.0.0.1");
        var soloNotice = Assert.Single(env.Notices.Pending(admin2));
        Assert.False(soloNotice.Created);
        Assert.True(env.Notices.CanDismiss(admin2, soloNotice));
        env.Notices.Dismiss(admin2.Id, "127.0.0.1", soloNotice.Id);
        Assert.Empty(env.Notices.Pending(admin2));
        Assert.Empty(env.Audit.Verify());
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;

    private static string? AuditDataValue(string auditLine, string key)
    {
        using var outer = JsonDocument.Parse(auditLine);
        var dataJson = outer.RootElement.GetProperty("data").GetString()!;
        using var data = JsonDocument.Parse(dataJson);
        return data.RootElement.TryGetProperty(key, out var value) ? value.GetString() : null;
    }

    private sealed class XorProtector(byte mask) : IKeyProtector
    {
        public byte[] Protect(byte[] raw) => raw.Select(b => (byte)(b ^ mask)).ToArray();
        public byte[] Unprotect(byte[] wrapped) => wrapped.Select(b => (byte)(b ^ mask)).ToArray();
    }

    private sealed class RecoveryEnv : IDisposable
    {
        public string Dir { get; }
        public string BackupFolder { get; }
        public ServerPaths Paths { get; }
        public IKeyProtector Protector { get; }
        public PlatformDatabase Database { get; }
        public ManualTime Time { get; }
        public AuditLog Audit { get; }
        public PasswordHasher Hasher { get; }
        public UserStore Users { get; }
        public AutoSnapshotStore Store { get; }
        public SnapshotKeyring Keyring { get; }
        public AutoSnapshotSetup Setup { get; }
        public SnapshotWriter Writer { get; }
        public AccessRecovery Recovery { get; }
        public AccessRecoveryNotices Notices { get; }

        public RecoveryEnv(IKeyProtector? protector = null)
        {
            Dir = Path.Combine(Path.GetTempPath(), "aida-recovery-" + Guid.NewGuid().ToString("n"));
            BackupFolder = Path.Combine(Dir, "copias");
            Directory.CreateDirectory(BackupFolder);
            Paths = new ServerPaths(Path.Combine(Dir, "packs"), Path.Combine(Dir, "data"));
            Directory.CreateDirectory(Paths.DataDirectory);
            Directory.CreateDirectory(Paths.ConfigDirectory);
            Directory.CreateDirectory(Paths.TemporaryDirectory);
            Protector = protector ?? new DevelopmentKeyProtector();
            var machineKey = MachineKey.OpenOrCreate(Paths.MachineKeyFile, Protector);
            Database = new PlatformDatabase(Paths.DatabaseFile);
            Time = new ManualTime();
            Audit = new AuditLog(Database, Time);
            Hasher = new PasswordHasher(10);
            Users = new UserStore(Database, Audit, DefaultCatalog, Hasher, Time);
            Store = new AutoSnapshotStore(Database);
            Keyring = new SnapshotKeyring(Paths, Protector);
            Setup = new AutoSnapshotSetup(Store, Keyring, Audit, Time);
            Writer = new SnapshotWriter(Database, machineKey, Paths, Time);
            Recovery = new AccessRecovery(Database, Store, Audit, DefaultCatalog, Hasher, Time);
            Notices = new AccessRecoveryNotices(Database, Audit, DefaultCatalog, Time);
        }

        public string ConfigureAndGeneratePhrase(Actor actor)
        {
            Setup.SetPlace(actor, "127.0.0.1", BackupFolder, 20, 0, 7);
            return Setup.NewPhrase(actor, "127.0.0.1");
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
