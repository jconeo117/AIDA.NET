using System.Globalization;
using Aida.Platform.Records;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Snapshots;

/// <summary>El único que lee y escribe las tablas de la copia automática: la configuración y la constancia de cada intento.</summary>
/// <remarks>
/// <para>Es un repositorio: nadie más escribe ese SQL. Así una regla que cambie (por ejemplo, cómo se ordenan los intentos)
/// cambia en un solo sitio, y el calendario, el ejecutor y la pantalla no saben de tablas.</para>
/// <para>Los instantes van en el mismo formato que el resto de la base (<see cref="RecordFields"/>), con su desfase, para que se
/// reconstruyan igual y se ordenen con su hora.</para>
/// </remarks>
public sealed class AutoSnapshotStore
{
    private const int SingleRow = 1;

    private readonly PlatformDatabase _database;

    /// <summary>Crea el almacén.</summary>
    /// <param name="database">La base de datos de la plataforma.</param>
    public AutoSnapshotStore(PlatformDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <summary>La configuración guardada.</summary>
    /// <returns>La configuración, o <see langword="null"/> si nunca se guardó un lugar.</returns>
    public AutoSnapshotSettings? Settings()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT folder, hour, minute, keep, install_salt, iterations, phrase_set_at, recovery_check FROM auto_snapshot WHERE id = $id;";
        command.Parameters.AddWithValue("$id", SingleRow);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new AutoSnapshotSettings(
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.IsDBNull(4) ? null : (byte[])reader.GetValue(4),
            reader.IsDBNull(5) ? null : reader.GetInt32(5),
            reader.IsDBNull(6) ? null : RecordFields.ParseStamp(reader.GetString(6)),
            reader.IsDBNull(7) ? null : (byte[])reader.GetValue(7));
    }

    /// <summary>Guarda la carpeta, la hora y cuántas copias se guardan, sin tocar la frase.</summary>
    /// <param name="folder">La carpeta, con ruta absoluta.</param>
    /// <param name="hour">La hora, de 0 a 23.</param>
    /// <param name="minute">El minuto, de 0 a 59.</param>
    /// <param name="keep">Cuántas copias se guardan, de 7 a 30.</param>
    /// <remarks>Cambiar el lugar no cambia la frase: la clave de las copias ya hechas sigue sirviendo.</remarks>
    public void SavePlace(string folder, int hour, int minute, int keep)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO auto_snapshot (id, folder, hour, minute, keep) VALUES ($id, $folder, $hour, $minute, $keep)
            ON CONFLICT(id) DO UPDATE SET folder = excluded.folder, hour = excluded.hour, minute = excluded.minute, keep = excluded.keep;
            """;
        command.Parameters.AddWithValue("$id", SingleRow);
        command.Parameters.AddWithValue("$folder", folder);
        command.Parameters.AddWithValue("$hour", hour);
        command.Parameters.AddWithValue("$minute", minute);
        command.Parameters.AddWithValue("$keep", keep);
        command.ExecuteNonQuery();
    }

    /// <summary>Guarda la sal de la instalación, las iteraciones, el instante de la frase y su comprobante.</summary>
    /// <param name="installSalt">La sal de la instalación, de 16 bytes.</param>
    /// <param name="iterations">Las iteraciones de PBKDF2.</param>
    /// <param name="at">Cuándo se generó la frase.</param>
    /// <param name="recoveryCheck">El comprobante de la frase para recuperar el acceso, de 32 bytes.</param>
    /// <exception cref="InvalidOperationException">Si no hay lugar guardado: la frase va después del lugar.</exception>
    /// <remarks>El comprobante va en la misma escritura que la sal: si fueran dos, una frase podría quedar vigente para las copias y
    /// no para recuperar el acceso, o al revés (ADR 0044).</remarks>
    public void SavePhrase(byte[] installSalt, int iterations, DateTimeOffset at, byte[] recoveryCheck)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE auto_snapshot SET install_salt = $salt, iterations = $iterations, phrase_set_at = $at, recovery_check = $check WHERE id = $id;";
        command.Parameters.AddWithValue("$id", SingleRow);
        command.Parameters.AddWithValue("$salt", installSalt);
        command.Parameters.AddWithValue("$iterations", iterations);
        command.Parameters.AddWithValue("$at", RecordFields.Stamp(at));
        command.Parameters.AddWithValue("$check", recoveryCheck);
        if (command.ExecuteNonQuery() != SingleRow)
        {
            throw new InvalidOperationException("no hay lugar guardado para la frase de recuperación");
        }
    }

    /// <summary>Añade un intento a la constancia.</summary>
    /// <returns>El número del intento.</returns>
    /// <remarks>Lo que sale en la constancia es lo que se escribe aquí: el motivo es un código, nunca el texto de un error.</remarks>
    public long AddRun(DateTimeOffset startedAt, DateTimeOffset finishedAt, bool succeeded, string? file, long? bytes, string? reason,
        string trigger, string actor)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO auto_snapshot_runs (started_at, finished_at, outcome, file, bytes, reason, trigger, actor)
            VALUES ($started, $finished, $outcome, $file, $bytes, $reason, $trigger, $actor);
            """;
        command.Parameters.AddWithValue("$started", RecordFields.Stamp(startedAt));
        command.Parameters.AddWithValue("$finished", RecordFields.Stamp(finishedAt));
        command.Parameters.AddWithValue("$outcome", succeeded ? "ok" : "failed");
        command.Parameters.AddWithValue("$file", (object?)file ?? DBNull.Value);
        command.Parameters.AddWithValue("$bytes", (object?)bytes ?? DBNull.Value);
        command.Parameters.AddWithValue("$reason", (object?)reason ?? DBNull.Value);
        command.Parameters.AddWithValue("$trigger", trigger);
        command.Parameters.AddWithValue("$actor", actor);
        command.ExecuteNonQuery();
        using var last = connection.CreateCommand();
        last.CommandText = "SELECT last_insert_rowid();";
        return (long)last.ExecuteScalar()!;
    }

    /// <summary>Todos los intentos, del más reciente al más viejo.</summary>
    /// <returns>La constancia, en ese orden: por la hora de inicio y, a igual hora, por el número.</returns>
    public IReadOnlyList<AutoSnapshotRun> Runs() => Select("SELECT * FROM auto_snapshot_runs ORDER BY started_at DESC, id DESC;");

    /// <summary>La última copia buena.</summary>
    /// <returns>El intento, o <see langword="null"/> si nunca hubo una copia buena.</returns>
    public AutoSnapshotRun? LastSucceeded() => First("SELECT * FROM auto_snapshot_runs WHERE outcome = 'ok' ORDER BY started_at DESC, id DESC LIMIT 1;");

    /// <summary>El último intento fallido.</summary>
    /// <returns>El intento, o <see langword="null"/> si nunca falló ninguno.</returns>
    /// <remarks>Se pide aparte de <see cref="LastAttempt"/>: un fallo de ayer sigue siendo lo que la pantalla tiene que decir, aunque hoy
    /// haya salido bien.</remarks>
    public AutoSnapshotRun? LastFailed() => First("SELECT * FROM auto_snapshot_runs WHERE outcome = 'failed' ORDER BY started_at DESC, id DESC LIMIT 1;");

    /// <summary>El último intento, bueno o malo.</summary>
    /// <returns>El intento, o <see langword="null"/> si nunca se intentó.</returns>
    /// <remarks>El reintento de una hora cuenta desde aquí: un intento fallido no vuelve a escribir en la carpeta cada minuto.</remarks>
    public AutoSnapshotRun? LastAttempt() => First("SELECT * FROM auto_snapshot_runs ORDER BY started_at DESC, id DESC LIMIT 1;");

    private AutoSnapshotRun? First(string sql) => Select(sql).FirstOrDefault();

    private IReadOnlyList<AutoSnapshotRun> Select(string sql)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var runs = new List<AutoSnapshotRun>();
        while (reader.Read())
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    private static AutoSnapshotRun ReadRun(SqliteDataReader reader) => new(
        reader.GetInt64(reader.GetOrdinal("id")),
        RecordFields.ParseStamp(reader.GetString(reader.GetOrdinal("started_at"))),
        RecordFields.ParseStamp(reader.GetString(reader.GetOrdinal("finished_at"))),
        reader.GetString(reader.GetOrdinal("outcome")) == "ok",
        reader.IsDBNull(reader.GetOrdinal("file")) ? null : reader.GetString(reader.GetOrdinal("file")),
        reader.IsDBNull(reader.GetOrdinal("bytes")) ? null : reader.GetInt64(reader.GetOrdinal("bytes")),
        reader.IsDBNull(reader.GetOrdinal("reason")) ? null : reader.GetString(reader.GetOrdinal("reason")),
        reader.GetString(reader.GetOrdinal("trigger")),
        reader.GetString(reader.GetOrdinal("actor")));
}
