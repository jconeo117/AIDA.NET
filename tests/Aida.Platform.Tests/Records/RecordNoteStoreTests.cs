using System.Globalization;
using System.Text;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Records;
using Aida.Platform.Sealing;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Platform.Tests.Records;

public sealed class RecordNoteStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;
    private readonly PlatformDatabase _db;
    private readonly Sealer _sealer;
    private readonly PersonKeys _keys;
    private readonly DateTimeOffset _now = new(2026, 11, 29, 14, 30, 0, TimeSpan.FromHours(-5));

    public RecordNoteStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aida-recordnotes-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "aida.db");
        _db = new PlatformDatabase(_dbPath);

        var key = MachineKey.OpenOrCreate(Path.Combine(_dir, "machine.key"), new DevelopmentKeyProtector());
        _sealer = new Sealer(key);
        _keys = PersonKeys.From(key);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    private (long PersonId, long RecordId, string RecordHash) CreateSignedRecord(SqliteConnection conn, SqliteTransaction tx)
    {
        var personId = new PersonStore(conn, tx, _sealer, _keys).Add("Persona Nota", "3005556677").Id;
        var records = new RecordStore(conn, tx, _sealer);
        var recordId = records.CreateDraft("test_kind", personId, "prof-1", null, _now);
        records.SaveDraft(recordId, new Dictionary<string, string> { ["campo"] = "valor inicial" }, _now);
        var hash = records.Sign(recordId, "ws-1", _now.AddMinutes(1));
        return (personId, recordId, hash);
    }

    [Fact]
    public void Anadir_y_leer_en_orden_y_recalcular_huella()
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();
        var (_, recordId, recordHash) = CreateSignedRecord(conn, tx);
        var store = new RecordStore(conn, tx, _sealer);

        var f2 = new Dictionary<string, string> { ["text"] = "Segunda temporalmente", ["reason"] = "Corrección" };
        var f1 = new Dictionary<string, string> { ["text"] = "Primera temporalmente", ["reason"] = "Omisión" };
        var f3 = new Dictionary<string, string> { ["text"] = "Mismo instante posterior", ["reason"] = "Detalle" };

        var n2 = store.Notes.Add(recordId, "prof-2", f2, "ws-2", _now.AddMinutes(10));
        var n1 = store.Notes.Add(recordId, "prof-1", f1, "ws-1", _now.AddMinutes(5));
        var n3 = store.Notes.Add(recordId, "prof-2", f3, "ws-2", _now.AddMinutes(10));

        var notes = store.Notes.For(recordId);
        Assert.Equal(3, notes.Count);
        Assert.Equal([n1.Id, n2.Id, n3.Id], notes.Select(n => n.Id));
        Assert.Equal("Primera temporalmente", notes[0].Fields["text"]);
        Assert.Equal("Omisión", notes[0].Fields["reason"]);

        // La huella se recalcula con la fórmula: author, fields canónico, record, record_hash, signed_at
        var expectedHash = RecordFields.Digest(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["author"] = "prof-2",
            ["fields"] = RecordFields.Canonical(f2),
            ["record"] = recordId.ToString(CultureInfo.InvariantCulture),
            ["record_hash"] = recordHash,
            ["signed_at"] = n2.SignedAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        });
        Assert.Equal(expectedHash, n2.ContentHash);
        Assert.Equal(expectedHash, notes[1].ContentHash);
    }

    [Fact]
    public void Nota_sobre_borrador_falla_en_Add_y_en_INSERT_directo()
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();
        var personId = new PersonStore(conn, tx, _sealer, _keys).Add("Persona Borrador", "3001119988").Id;
        var store = new RecordStore(conn, tx, _sealer);
        var draftId = store.CreateDraft("test_kind", personId, "prof-1", null, _now);

        Assert.Throws<InvalidOperationException>(() =>
            store.Notes.Add(draftId, "prof-1", new Dictionary<string, string> { ["text"] = "A", ["reason"] = "B" }, "ws", _now));

        Assert.Throws<InvalidOperationException>(() =>
            store.Notes.Add(999999, "prof-1", new Dictionary<string, string> { ["text"] = "A", ["reason"] = "B" }, "ws", _now));

        using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO record_notes (record, content, content_hash, author, signed_at, signed_workstation)
            VALUES ($r, X'01', 'h', 'prof-1', '2026-11-29T14:30:00-05:00', 'ws');
            """;
        insert.Parameters.AddWithValue("$r", draftId);
        var ex = Assert.Throws<SqliteException>(() => insert.ExecuteNonQuery());
        Assert.Contains("record_notes: solo sobre lo firmado", ex.Message);
    }

    [Fact]
    public void Update_y_delete_directos_sobre_una_nota_fallan_por_triggers()
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();
        var (_, recordId, _) = CreateSignedRecord(conn, tx);
        var store = new RecordStore(conn, tx, _sealer);
        var note = store.Notes.Add(recordId, "prof-1", new Dictionary<string, string> { ["text"] = "Nota", ["reason"] = "Motivo" }, "ws", _now);

        using var cmdUpdate = conn.CreateCommand();
        cmdUpdate.Transaction = tx;
        cmdUpdate.CommandText = "UPDATE record_notes SET author = 'intruso' WHERE id = $id;";
        cmdUpdate.Parameters.AddWithValue("$id", note.Id);
        var exUp = Assert.Throws<SqliteException>(() => cmdUpdate.ExecuteNonQuery());
        Assert.Contains("record_notes: una nota no se cambia", exUp.Message);

        using var cmdDelete = conn.CreateCommand();
        cmdDelete.Transaction = tx;
        cmdDelete.CommandText = "DELETE FROM record_notes WHERE id = $id;";
        cmdDelete.Parameters.AddWithValue("$id", note.Id);
        var exDel = Assert.Throws<SqliteException>(() => cmdDelete.ExecuteNonQuery());
        Assert.Contains("record_notes: una nota no se borra", exDel.Message);
    }

    [Fact]
    public void En_los_bytes_de_record_notes_no_aparece_el_texto_ni_el_motivo()
    {
        const string textoSecreto = "AclaracionClinicaUltraConfidencial999";
        const string motivoSecreto = "ErrorDeRedaccionConfidencial888";

        using (var conn = _db.Open())
        using (var tx = conn.BeginTransaction())
        {
            var (_, recordId, _) = CreateSignedRecord(conn, tx);
            var store = new RecordStore(conn, tx, _sealer);
            store.Notes.Add(recordId, "prof-1", new Dictionary<string, string>
            {
                ["text"] = textoSecreto,
                ["reason"] = motivoSecreto,
            }, "ws", _now);
            tx.Commit();
        }

        using (var conn = _db.Open())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT content FROM record_notes;";
            var blobText = Encoding.UTF8.GetString((byte[])cmd.ExecuteScalar()!);
            Assert.DoesNotContain(textoSecreto, blobText);
            Assert.DoesNotContain(motivoSecreto, blobText);
        }

        SqliteConnection.ClearAllPools();
        var dbBytes = File.ReadAllBytes(_dbPath);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(textoSecreto), dbBytes);
        Assert.DoesNotContain(Encoding.UTF8.GetBytes(motivoSecreto), dbBytes);
    }

    [Fact]
    public void Una_base_en_la_version_4_sube_a_la_7_sin_tocar_records()
    {
        var v4Path = Path.Combine(_dir, "v4.db");
        using (var conn = new SqliteConnection($"Data Source={v4Path};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE users (id INTEGER PRIMARY KEY, user_name TEXT NOT NULL UNIQUE, display_name TEXT NOT NULL, role TEXT NOT NULL, password TEXT NOT NULL, active INTEGER NOT NULL CHECK (active IN (0, 1))) STRICT;
                CREATE TABLE ledger (seq INTEGER PRIMARY KEY, digest TEXT NOT NULL UNIQUE, line TEXT NOT NULL) STRICT;
                CREATE TABLE arm_schema (arm TEXT PRIMARY KEY, version INTEGER NOT NULL) STRICT;
                CREATE TABLE people (id INTEGER PRIMARY KEY, name BLOB NOT NULL, phone BLOB NOT NULL, phone_index TEXT NOT NULL, document_type TEXT, document_number BLOB, document_index TEXT UNIQUE, birth_date BLOB, sex BLOB) STRICT;
                CREATE TABLE records (id INTEGER PRIMARY KEY, kind TEXT NOT NULL, person INTEGER NOT NULL REFERENCES people(id), status TEXT NOT NULL CHECK (status IN ('draft', 'signed')), content BLOB NOT NULL, content_hash TEXT, author TEXT NOT NULL, reference TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, signed_at TEXT, signed_workstation TEXT) STRICT;
                INSERT INTO people (id, name, phone, phone_index) VALUES (1, X'01', X'02', 'idx');
                INSERT INTO records (id, kind, person, status, content, content_hash, author, created_at, updated_at, signed_at, signed_workstation)
                VALUES (7, 'health_encounter', 1, 'signed', X'AA', 'hash7', 'prof1', '2026-11-20T10:00:00-05:00', '2026-11-20T10:00:00-05:00', '2026-11-20T10:05:00-05:00', 'ws1');
                PRAGMA user_version = 4;
                """;
            cmd.ExecuteNonQuery();
        }

        var upgraded = new PlatformDatabase(v4Path);
        using (var conn = upgraded.Open())
        {
            using var ver = conn.CreateCommand();
            ver.CommandText = "PRAGMA user_version;";
            Assert.Equal(7L, (long)ver.ExecuteScalar()!);

            using var rec = conn.CreateCommand();
            rec.CommandText = "SELECT content_hash FROM records WHERE id = 7;";
            Assert.Equal("hash7", (string)rec.ExecuteScalar()!);

            using var notes = conn.CreateCommand();
            notes.CommandText = "SELECT count(*) FROM record_notes;";
            Assert.Equal(0L, (long)notes.ExecuteScalar()!);
        }
    }
}
