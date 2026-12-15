using System.Collections.Immutable;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Storage;

/// <summary>El esquema de la base de datos y su versión.</summary>
/// <remarks>La versión va en <c>PRAGMA user_version</c>. Un archivo más nuevo que este código no se abre: un dato
/// mal leído es peor que no leerlo (<c>persistence.py:33-35</c> de la 0.1 lo dice del guardado).</remarks>
internal static class Schema
{
    internal const int Version = 8;

    private const string _version1 = """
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
        """;

    private const string _version2 = """
        CREATE TABLE arm_schema (
            arm TEXT PRIMARY KEY,
            version INTEGER NOT NULL
        ) STRICT;
        """;

    private const string _version3 = """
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
        """;

    private const string _version4 = """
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
        CREATE INDEX records_person ON records(person, kind);
        CREATE TRIGGER records_signed_no_update BEFORE UPDATE ON records WHEN OLD.status = 'signed'
        BEGIN SELECT RAISE(ABORT, 'records: lo firmado no se cambia'); END;
        CREATE TRIGGER records_signed_no_delete BEFORE DELETE ON records WHEN OLD.status = 'signed'
        BEGIN SELECT RAISE(ABORT, 'records: lo firmado no se borra'); END;
        """;

    private const string _version5 = """
        CREATE TABLE record_notes (
            id INTEGER PRIMARY KEY,
            record INTEGER NOT NULL REFERENCES records(id),
            content BLOB NOT NULL,
            content_hash TEXT NOT NULL,
            author TEXT NOT NULL,
            signed_at TEXT NOT NULL,
            signed_workstation TEXT NOT NULL
        ) STRICT;
        CREATE INDEX record_notes_record ON record_notes(record);
        CREATE TRIGGER record_notes_only_signed BEFORE INSERT ON record_notes
        WHEN (SELECT status FROM records WHERE id = NEW.record) IS NOT 'signed'
        BEGIN SELECT RAISE(ABORT, 'record_notes: solo sobre lo firmado'); END;
        CREATE TRIGGER record_notes_no_update BEFORE UPDATE ON record_notes
        BEGIN SELECT RAISE(ABORT, 'record_notes: una nota no se cambia'); END;
        CREATE TRIGGER record_notes_no_delete BEFORE DELETE ON record_notes
        BEGIN SELECT RAISE(ABORT, 'record_notes: una nota no se borra'); END;
        """;

    private const string _version6 = """
        ALTER TABLE people ADD COLUMN occupation BLOB;
        ALTER TABLE people ADD COLUMN address BLOB;
        ALTER TABLE people ADD COLUMN payer BLOB;
        ALTER TABLE users ADD COLUMN professional_registration TEXT;
        """;

    private const string _version7 = """
        CREATE TABLE auto_snapshot (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            folder TEXT NOT NULL,
            hour INTEGER NOT NULL CHECK (hour BETWEEN 0 AND 23),
            minute INTEGER NOT NULL CHECK (minute BETWEEN 0 AND 59),
            keep INTEGER NOT NULL CHECK (keep BETWEEN 7 AND 30),
            install_salt BLOB,
            iterations INTEGER,
            phrase_set_at TEXT,
            CHECK ((install_salt IS NULL) = (iterations IS NULL) AND (iterations IS NULL) = (phrase_set_at IS NULL))
        ) STRICT;
        CREATE TABLE auto_snapshot_runs (
            id INTEGER PRIMARY KEY,
            started_at TEXT NOT NULL,
            finished_at TEXT NOT NULL,
            outcome TEXT NOT NULL CHECK (outcome IN ('ok', 'failed')),
            file TEXT,
            bytes INTEGER,
            reason TEXT,
            trigger TEXT NOT NULL CHECK (trigger IN ('schedule', 'manual')),
            actor TEXT NOT NULL
        ) STRICT;
        CREATE INDEX auto_snapshot_runs_started ON auto_snapshot_runs(started_at);
        """;

    private const string _version8 = """
        ALTER TABLE users ADD COLUMN must_change_password INTEGER NOT NULL DEFAULT 0 CHECK (must_change_password IN (0, 1));
        UPDATE users SET must_change_password = 1;
        ALTER TABLE auto_snapshot ADD COLUMN recovery_check BLOB;
        CREATE TABLE access_recoveries (
            id INTEGER PRIMARY KEY,
            recovered_at TEXT NOT NULL,
            user INTEGER NOT NULL REFERENCES users(id),
            mode TEXT NOT NULL CHECK (mode IN ('reset', 'created')),
            seen_at TEXT,
            seen_by INTEGER REFERENCES users(id),
            CHECK ((seen_at IS NULL) = (seen_by IS NULL))
        ) STRICT;
        """;

    private static readonly ImmutableArray<string> _steps = [_version1, _version2, _version3, _version4, _version5, _version6, _version7, _version8];

    internal static void Apply(SqliteConnection connection)
    {
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            wal.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        var current = ReadVersion(connection, transaction);
        if (current > Version)
        {
            throw new InvalidOperationException($"la base de datos es de la versión {current} y este AIDA solo conoce hasta la {Version}");
        }

        if (current < Version)
        {
            using var create = connection.CreateCommand();
            create.Transaction = transaction;
            create.CommandText = string.Concat(_steps.Skip((int)current)) + $"PRAGMA user_version = {Version};";
            create.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static long ReadVersion(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA user_version;";
        return (long)command.ExecuteScalar()!;
    }
}
