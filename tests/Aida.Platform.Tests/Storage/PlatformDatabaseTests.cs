using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Roles;
using Aida.Platform.Sealing;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Storage;

public sealed class PlatformDatabaseTests
{
    [Fact]
    public void Crea_el_esquema_en_la_version_8()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-schema-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
            var db = new PlatformDatabase(dbPath);
            using (var conn = db.Open())
            {
                using var cmdVer = conn.CreateCommand();
                cmdVer.CommandText = "PRAGMA user_version;";
                var ver = (long)cmdVer.ExecuteScalar()!;
                Assert.Equal(8, ver);

                using var cmdTables = conn.CreateCommand();
                cmdTables.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;";
                using var reader = cmdTables.ExecuteReader();
                var tables = new List<string>();
                while (reader.Read())
                {
                    tables.Add(reader.GetString(0));
                }

                Assert.Contains("users", tables);
                Assert.Contains("ledger", tables);
                Assert.Contains("arm_schema", tables);
                Assert.Contains("people", tables);
                Assert.Contains("records", tables);
                Assert.Contains("record_notes", tables);
                Assert.Contains("auto_snapshot", tables);
                Assert.Contains("auto_snapshot_runs", tables);
                Assert.Contains("access_recoveries", tables);
            }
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
    public void Abrir_dos_veces_no_lo_rehace()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-schema-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
            var db1 = new PlatformDatabase(dbPath);
            using (var conn1 = db1.Open())
            {
                using var insert = conn1.CreateCommand();
                insert.CommandText = "INSERT INTO users (user_name, display_name, role, password, active) VALUES ('test', 'Test', 'admin', 'hash', 1);";
                insert.ExecuteNonQuery();
            }

            // Abrir por segunda vez
            var db2 = new PlatformDatabase(dbPath);
            using (var conn2 = db2.Open())
            {
                using var select = conn2.CreateCommand();
                select.CommandText = "SELECT count(*) FROM users;";
                var count = (long)select.ExecuteScalar()!;
                Assert.Equal(1, count);
            }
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
    public void Un_archivo_de_una_version_mas_nueva_no_se_abre()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-schema-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
            // Creamos un archivo SQLite con versión 9
            using (var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version = 9;";
                cmd.ExecuteNonQuery();
            }

            var ex = Assert.Throws<InvalidOperationException>(() => new PlatformDatabase(dbPath));
            Assert.Contains("la base de datos es de la versión 9 y este AIDA solo conoce hasta la 8", ex.Message);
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
    public void Un_archivo_de_la_version_1_sube_a_la_8()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-migrate-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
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
                        active INTEGER NOT NULL CHECK (active IN (0, 1))
                    ) STRICT;
                    CREATE TABLE ledger (
                        seq INTEGER PRIMARY KEY,
                        digest TEXT NOT NULL UNIQUE,
                        line TEXT NOT NULL
                    ) STRICT;
                    PRAGMA user_version = 1;
                    """;
                cmd.ExecuteNonQuery();

                using var insert = conn.CreateCommand();
                insert.CommandText = "INSERT INTO users (user_name, display_name, role, password, active) VALUES ('u1', 'Ana', 'admin', 'pass', 1);";
                insert.ExecuteNonQuery();
            }

            var db = new PlatformDatabase(dbPath);
            using (var conn = db.Open())
            {
                using var cmdVer = conn.CreateCommand();
                cmdVer.CommandText = "PRAGMA user_version;";
                Assert.Equal(8L, (long)cmdVer.ExecuteScalar()!);

                using var cmdTables = conn.CreateCommand();
                cmdTables.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;";
                using var reader = cmdTables.ExecuteReader();
                var tables = new List<string>();
                while (reader.Read())
                {
                    tables.Add(reader.GetString(0));
                }

                Assert.Contains("arm_schema", tables);
                Assert.Contains("users", tables);
                Assert.Contains("ledger", tables);
                Assert.Contains("people", tables);
                Assert.Contains("records", tables);
                Assert.Contains("record_notes", tables);
                Assert.Contains("auto_snapshot", tables);
                Assert.Contains("auto_snapshot_runs", tables);
                Assert.Contains("access_recoveries", tables);

                using var cmdUser = conn.CreateCommand();
                cmdUser.CommandText = "SELECT count(*) FROM users WHERE user_name = 'u1';";
                Assert.Equal(1L, (long)cmdUser.ExecuteScalar()!);
            }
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
    public void Un_archivo_de_la_version_3_sube_a_la_8_sin_tocar_people()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-migrate-v3-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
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
                        active INTEGER NOT NULL CHECK (active IN (0, 1))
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
                        CHECK ((document_type IS NULL) = (document_number IS NULL) AND (document_number IS NULL) = (document_index IS NULL))
                    ) STRICT;
                    CREATE INDEX people_phone ON people(phone_index);
                    PRAGMA user_version = 3;
                    """;
                cmd.ExecuteNonQuery();

                using var insert = conn.CreateCommand();
                insert.CommandText = "INSERT INTO people (id, name, phone, phone_index) VALUES (1, X'0102', X'0304', 'idx1');";
                insert.ExecuteNonQuery();
            }

            var db = new PlatformDatabase(dbPath);
            using (var conn = db.Open())
            {
                using var cmdVer = conn.CreateCommand();
                cmdVer.CommandText = "PRAGMA user_version;";
                Assert.Equal(8L, (long)cmdVer.ExecuteScalar()!);

                using var cmdCount = conn.CreateCommand();
                cmdCount.CommandText = "SELECT count(*) FROM people WHERE id = 1;";
                Assert.Equal(1L, (long)cmdCount.ExecuteScalar()!);

                using var cmdRecords = conn.CreateCommand();
                cmdRecords.CommandText = "SELECT count(*) FROM records;";
                Assert.Equal(0L, (long)cmdRecords.ExecuteScalar()!);

                using var cmdNotes = conn.CreateCommand();
                cmdNotes.CommandText = "SELECT count(*) FROM record_notes;";
                Assert.Equal(0L, (long)cmdNotes.ExecuteScalar()!);
            }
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
    public void Una_base_en_la_version_5_sube_a_la_8_conservando_persona_y_usuario_y_Verify_funciona()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "aida-migrate-v5-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "aida.db");
        try
        {
            var key = MachineKey.OpenOrCreate(Path.Combine(tempDir, "machine.key"), new DevelopmentKeyProtector());
            var sealer = new Sealer(key);
            var personKeys = PersonKeys.From(key);
            var hasher = new PasswordHasher(10);
            var passwordHash = hasher.Hash("ClavePreMigracion1!");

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
                        active INTEGER NOT NULL CHECK (active IN (0, 1))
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
                        CHECK ((document_type IS NULL) = (document_number IS NULL) AND (document_number IS NULL) = (document_index IS NULL))
                    ) STRICT;
                    CREATE INDEX people_phone ON people(phone_index);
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
                        signed_workstation TEXT,
                        CHECK ((status = 'signed') = (content_hash IS NOT NULL)),
                        CHECK ((status = 'signed') = (signed_at IS NOT NULL))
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
                    PRAGMA user_version = 5;
                    """;
                cmd.ExecuteNonQuery();

                using var insUser = conn.CreateCommand();
                insUser.CommandText = "INSERT INTO users (id, user_name, display_name, role, password, active) VALUES (1, 'prof1', 'Dra. Antes', 'profesional', $pwd, 1);";
                insUser.Parameters.AddWithValue("$pwd", passwordHash);
                insUser.ExecuteNonQuery();

                using var insPerson = conn.CreateCommand();
                insPerson.CommandText = "INSERT INTO people (id, name, phone, phone_index, document_type, document_number, document_index, birth_date, sex) VALUES (1, $name, $phone, 'idx1', 'CC', $doc, 'didx1', $birth, $sex);";
                insPerson.Parameters.AddWithValue("$name", sealer.Seal("Elena Antes"));
                insPerson.Parameters.AddWithValue("$phone", sealer.Seal("3001234567"));
                insPerson.Parameters.AddWithValue("$doc", sealer.Seal("12345678"));
                insPerson.Parameters.AddWithValue("$birth", sealer.Seal("1985-04-12"));
                insPerson.Parameters.AddWithValue("$sex", sealer.Seal("M"));
                insPerson.ExecuteNonQuery();
            }

            var db = new PlatformDatabase(dbPath);
            using (var conn = db.Open())
            {
                using var cmdVer = conn.CreateCommand();
                cmdVer.CommandText = "PRAGMA user_version;";
                Assert.Equal(8L, (long)cmdVer.ExecuteScalar()!);

                using var tx = conn.BeginTransaction();
                var people = new PersonStore(conn, tx, sealer, personKeys);
                var person = people.Find(1);
                Assert.NotNull(person);
                Assert.Equal("Elena Antes", person.Name);
                Assert.Equal("3001234567", person.Phone);
                Assert.Equal("CC", person.Details.DocumentType);
                Assert.Equal("12345678", person.Details.DocumentNumber);
                Assert.Equal(new DateOnly(1985, 4, 12), person.Details.BirthDate);
                Assert.Equal("M", person.Details.Sex);
                Assert.Null(person.Details.Occupation);
                Assert.Null(person.Details.Address);
                Assert.Null(person.Details.Payer);
            }

            var time = new ManualTime();
            var audit = new AuditLog(db, time);
            var roles = new RoleCatalog([
                new RoleSpec("administracion", "Administración", new HashSet<string> { PlatformPermission.ManageUsers }),
                new RoleSpec("profesional", "Profesional", new HashSet<string>()),
            ]);
            var users = new UserStore(db, audit, roles, hasher, time);

            var verified = users.Verify("prof1", "ClavePreMigracion1!");
            Assert.Equal(1L, verified.Id);
            Assert.Equal("prof1", verified.UserName);
            Assert.Equal("Dra. Antes", verified.DisplayName);
            Assert.Null(verified.ProfessionalRegistration);

            var bad = Assert.Throws<IdentityException>(() => users.Verify("prof1", "ClaveEquivocada1!"));
            Assert.Equal(IdentityError.BadCredentials, bad.Error);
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
}
