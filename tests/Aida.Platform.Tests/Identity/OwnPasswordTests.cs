using System.Text.Json;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Roles;
using Aida.Platform.Sessions;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Identity;

public sealed class OwnPasswordTests
{
    private static RoleCatalog DefaultCatalog => new([
        new RoleSpec("administracion", "Administración", new HashSet<string> { PlatformPermission.ManageUsers }),
        new RoleSpec("recepcion", "Recepción", new HashSet<string>()),
        new RoleSpec("profesional", "Profesional", new HashSet<string>()),
    ]);

    private static (TestDatabase Db, ManualTime Time, UserStore Store, AuditLog Audit, SessionTracker Sessions) CreateContext()
    {
        var db = new TestDatabase();
        var time = new ManualTime();
        var audit = new AuditLog(db.Database, time);
        var hasher = new PasswordHasher(10);
        var store = new UserStore(db.Database, audit, DefaultCatalog, hasher, time);
        var sessions = new SessionTracker(store, audit, time, TimeSpan.FromMinutes(10));
        return (db, time, store, audit, sessions);
    }

    [Fact]
    public void Create_y_ResetPassword_dejan_temporal_y_CreateFirstAdministrator_no()
    {
        var (db, _, store, _, _) = CreateContext();
        using (db)
        {
            var admin = store.CreateFirstAdministrator("admin", "Admin Principal", "AdminClave1!", "127.0.0.1");
            Assert.False(admin.MustChangePassword);
            Assert.False(store.Find(admin.Id)!.MustChangePassword);

            var user = store.Create(admin.Id, "127.0.0.1", "prof1", "Dra. Uno", "profesional", "TempClave1!");
            Assert.True(user.MustChangePassword);
            Assert.True(store.Find(user.Id)!.MustChangePassword);

            var own = store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", "PropiaClave1!");
            Assert.False(own.MustChangePassword);
            Assert.False(store.Find(user.Id)!.MustChangePassword);

            store.ResetPassword(admin.Id, "127.0.0.1", user.Id, "ResetClave1!");
            Assert.True(store.Find(user.Id)!.MustChangePassword);

            // También si un administrador se restablece su propia cuenta queda temporal
            store.ResetPassword(admin.Id, "127.0.0.1", admin.Id, "AdminReset1!");
            Assert.True(store.Find(admin.Id)!.MustChangePassword);
        }
    }

    [Fact]
    public void Cambiarla_la_hace_propia_entra_con_la_nueva_no_con_la_vieja_y_audita_temporary()
    {
        var (db, _, store, audit, _) = CreateContext();
        using (db)
        {
            var admin = store.CreateFirstAdministrator("admin", "Admin Principal", "AdminClave1!", "127.0.0.1");
            var created = store.Create(admin.Id, "127.0.0.1", "prof1", "Dra. Uno", "profesional", "TempClave1!");

            var changed = store.ChangeOwnPassword(created.Id, "192.168.1.5", "TempClave1!", "PropiaClave1!");
            Assert.False(changed.MustChangePassword);

            // Entra con la nueva y no con la vieja
            var verified = store.Verify("prof1", "PropiaClave1!");
            Assert.Equal(created.Id, verified.Id);
            Assert.False(verified.MustChangePassword);

            var oldErr = Assert.Throws<IdentityException>(() => store.Verify("prof1", "TempClave1!"));
            Assert.Equal(IdentityError.BadCredentials, oldErr.Error);

            // password_changed dice si la anterior era temporal ("yes")
            var firstChange = audit.Lines().Last();
            Assert.Contains("\"kind\": \"password_changed\"", firstChange);
            Assert.Equal("yes", AuditDataValue(firstChange, "temporary"));

            // Segundo cambio (ya era propia -> "no")
            var changedAgain = store.ChangeOwnPassword(created.Id, "192.168.1.5", "PropiaClave1!", "SegundaPropia1!");
            Assert.False(changedAgain.MustChangePassword);

            var secondChange = audit.Lines().Last();
            Assert.Contains("\"kind\": \"password_changed\"", secondChange);
            Assert.Equal("no", AuditDataValue(secondChange, "temporary"));

            Assert.Empty(audit.Verify());
        }
    }

    [Fact]
    public void La_actual_mala_cuenta_para_la_espera_y_llega_a_Wait()
    {
        var (db, time, store, _, _) = CreateContext();
        using (db)
        {
            var admin = store.CreateFirstAdministrator("admin", "Admin Principal", "AdminClave1!", "127.0.0.1");
            var user = store.Create(admin.Id, "127.0.0.1", "prof1", "Dra. Uno", "profesional", "TempClave1!");

            for (var i = 1; i <= 4; i++)
            {
                var ex = Assert.Throws<IdentityException>(() =>
                    store.ChangeOwnPassword(user.Id, "127.0.0.1", "MalaClave1!", "NuevaClave1!"));
                Assert.Equal(IdentityError.BadCredentials, ex.Error);
                Assert.Equal(5 - i, store.AttemptsLeft("prof1"));
            }

            // Quinto fallo -> Wait
            var fifth = Assert.Throws<IdentityException>(() =>
                store.ChangeOwnPassword(user.Id, "127.0.0.1", "MalaClave1!", "NuevaClave1!"));
            Assert.Equal(IdentityError.Wait, fifth.Error);

            // Incluso con la actual correcta sigue en Wait hasta que pasen 30s
            var blocked = Assert.Throws<IdentityException>(() =>
                store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", "NuevaClave1!"));
            Assert.Equal(IdentityError.Wait, blocked.Error);

            time.Advance(TimeSpan.FromSeconds(30));
            var ok = store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", "NuevaClave1!");
            Assert.False(ok.MustChangePassword);
        }
    }

    [Fact]
    public void Igual_a_la_actual_da_SamePassword_y_longitudes_9_y_129_fallan_10_y_128_pasan()
    {
        var (db, _, store, _, _) = CreateContext();
        using (db)
        {
            var admin = store.CreateFirstAdministrator("admin", "Admin Principal", "AdminClave1!", "127.0.0.1");
            var user = store.Create(admin.Id, "127.0.0.1", "prof1", "Dra. Uno", "profesional", "TempClave1!");

            var same = Assert.Throws<IdentityException>(() =>
                store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", "TempClave1!"));
            Assert.Equal(IdentityError.SamePassword, same.Error);

            var short9 = Assert.Throws<IdentityException>(() =>
                store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", new string('a', 9)));
            Assert.Equal(IdentityError.PasswordFormat, short9.Error);

            var long129 = Assert.Throws<IdentityException>(() =>
                store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", new string('a', 129)));
            Assert.Equal(IdentityError.PasswordFormat, long129.Error);

            var len10 = new string('b', 10);
            var after10 = store.ChangeOwnPassword(user.Id, "127.0.0.1", "TempClave1!", len10);
            Assert.False(after10.MustChangePassword);

            var len128 = new string('c', 128);
            var after128 = store.ChangeOwnPassword(user.Id, "127.0.0.1", len10, len128);
            Assert.False(after128.MustChangePassword);
            Assert.Equal(user.Id, store.Verify("prof1", len128).Id);
        }
    }

    [Fact]
    public void Base_version_7_con_usuarios_sube_a_la_8_todos_temporales_y_sus_datos_no_cambian()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-v7-to-v8-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
            var hasher = new PasswordHasher(10);
            var hashAdmin = hasher.Hash("ClaveAdminV7!");
            var hashProf = hasher.Hash("ClaveProfV7!");

            using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE users (
                        id INTEGER PRIMARY KEY,
                        user_name TEXT NOT NULL UNIQUE,
                        display_name TEXT NOT NULL,
                        role TEXT NOT NULL,
                        password TEXT NOT NULL,
                        active INTEGER NOT NULL CHECK (active IN (0, 1)),
                        professional_registration TEXT
                    ) STRICT;
                    CREATE TABLE ledger (
                        seq INTEGER PRIMARY KEY,
                        digest TEXT NOT NULL UNIQUE,
                        line TEXT NOT NULL
                    ) STRICT;
                    CREATE TABLE arm_schema (
                        arm TEXT PRIMARY KEY,
                        version INTEGER NOT NULL
                    ) STRICT;
                    CREATE TABLE people (
                        id INTEGER PRIMARY KEY,
                        name BLOB NOT NULL,
                        phone BLOB NOT NULL,
                        phone_index TEXT NOT NULL,
                        document_type TEXT,
                        document_number BLOB,
                        document_index TEXT UNIQUE,
                        birth_date BLOB,
                        sex BLOB,
                        occupation BLOB,
                        address BLOB,
                        payer BLOB,
                        CHECK ((document_type IS NULL) = (document_number IS NULL) AND (document_number IS NULL) = (document_index IS NULL))
                    ) STRICT;
                    CREATE TABLE records (
                        id INTEGER PRIMARY KEY,
                        kind TEXT NOT NULL,
                        person INTEGER NOT NULL REFERENCES people(id),
                        status TEXT NOT NULL CHECK (status IN ('draft', 'signed')),
                        content BLOB NOT NULL,
                        content_hash TEXT,
                        author TEXT NOT NULL,
                        reference TEXT,
                        created_at TEXT NOT NULL,
                        updated_at TEXT NOT NULL,
                        signed_at TEXT,
                        signed_workstation TEXT
                    ) STRICT;
                    CREATE TABLE record_notes (
                        id INTEGER PRIMARY KEY,
                        record INTEGER NOT NULL REFERENCES records(id),
                        content BLOB NOT NULL,
                        content_hash TEXT NOT NULL,
                        author TEXT NOT NULL,
                        signed_at TEXT NOT NULL,
                        signed_workstation TEXT NOT NULL
                    ) STRICT;
                    CREATE TABLE auto_snapshot (
                        id INTEGER PRIMARY KEY CHECK (id = 1),
                        folder TEXT NOT NULL,
                        hour INTEGER NOT NULL CHECK (hour BETWEEN 0 AND 23),
                        minute INTEGER NOT NULL CHECK (minute BETWEEN 0 AND 59),
                        keep INTEGER NOT NULL CHECK (keep BETWEEN 1 AND 365),
                        install_salt BLOB,
                        iterations INTEGER,
                        phrase_set_at TEXT,
                        CHECK ((install_salt IS NULL) = (iterations IS NULL) AND (iterations IS NULL) = (phrase_set_at IS NULL))
                    ) STRICT;
                    CREATE TABLE auto_snapshot_runs (
                        id INTEGER PRIMARY KEY,
                        started_at TEXT NOT NULL,
                        finished_at TEXT NOT NULL,
                        trigger TEXT NOT NULL CHECK (trigger IN ('schedule', 'manual')),
                        actor TEXT NOT NULL,
                        succeeded INTEGER NOT NULL CHECK (succeeded IN (0, 1)),
                        file TEXT,
                        bytes INTEGER,
                        reason TEXT
                    ) STRICT;
                    PRAGMA user_version = 7;
                    """;
                cmd.ExecuteNonQuery();

                using var ins = conn.CreateCommand();
                ins.CommandText = """
                    INSERT INTO users (id, user_name, display_name, role, password, active, professional_registration)
                    VALUES (1, 'admin', 'Ana Directora', 'administracion', $h1, 1, NULL),
                           (2, 'prof1', 'Dr. Luis', 'profesional', $h2, 1, 'RM-7777');
                    """;
                ins.Parameters.AddWithValue("$h1", hashAdmin);
                ins.Parameters.AddWithValue("$h2", hashProf);
                ins.ExecuteNonQuery();
            }

            var upgraded = new PlatformDatabase(dbPath);
            using (var conn = upgraded.Open())
            {
                using var ver = conn.CreateCommand();
                ver.CommandText = "PRAGMA user_version;";
                Assert.Equal(8L, (long)ver.ExecuteScalar()!);
            }

            var time = new ManualTime();
            var audit = new AuditLog(upgraded, time);
            var users = new UserStore(upgraded, audit, DefaultCatalog, hasher, time);

            var all = users.List();
            Assert.Equal(2, all.Count);
            Assert.All(all, u => Assert.True(u.MustChangePassword));

            var admin = users.Verify("admin", "ClaveAdminV7!");
            Assert.Equal("Ana Directora", admin.DisplayName);
            Assert.Equal("administracion", admin.RoleId);
            Assert.Null(admin.ProfessionalRegistration);
            Assert.True(admin.MustChangePassword);

            var prof = users.Verify("prof1", "ClaveProfV7!");
            Assert.Equal("Dr. Luis", prof.DisplayName);
            Assert.Equal("profesional", prof.RoleId);
            Assert.Equal("RM-7777", prof.ProfessionalRegistration);
            Assert.True(prof.MustChangePassword);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void CloseAllOf_cierra_todas_las_de_esa_cuenta_menos_la_indicada_y_ninguna_de_otra()
    {
        var (db, _, store, audit, sessions) = CreateContext();
        using (db)
        {
            var admin = store.CreateFirstAdministrator("admin", "Admin", "AdminClave1!", "127.0.0.1");
            var other = store.Create(admin.Id, "127.0.0.1", "recep1", "Recepción", "recepcion", "RecepClave1!");

            var s1 = sessions.Open(admin, "ws-1");
            var s2 = sessions.Open(admin, "ws-2");
            var s3 = sessions.Open(admin, "ws-3");
            var sOther = sessions.Open(other, "ws-other");

            var closedBefore = audit.Lines().Count(l => l.Contains("\"kind\": \"session_closed\""));
            sessions.CloseAllOf(admin.Id, except: s2);

            Assert.Equal(SessionStatus.None, sessions.Check(s1).Status);
            Assert.Equal(SessionStatus.Active, sessions.Check(s2).Status);
            Assert.Equal(SessionStatus.None, sessions.Check(s3).Status);
            Assert.Equal(SessionStatus.Active, sessions.Check(sOther).Status);

            var closedAfter = audit.Lines().Count(l => l.Contains("\"kind\": \"session_closed\""));
            Assert.Equal(closedBefore + 2, closedAfter);

            // Sin except cierra también la restante de admin, sin tocar la de other
            sessions.CloseAllOf(admin.Id);
            Assert.Equal(SessionStatus.None, sessions.Check(s2).Status);
            Assert.Equal(SessionStatus.Active, sessions.Check(sOther).Status);
            Assert.Empty(audit.Verify());
        }
    }

    private static string? AuditDataValue(string auditLine, string key)
    {
        using var outer = JsonDocument.Parse(auditLine);
        var dataJson = outer.RootElement.GetProperty("data").GetString()!;
        using var data = JsonDocument.Parse(dataJson);
        return data.RootElement.TryGetProperty(key, out var value) ? value.GetString() : null;
    }
}
