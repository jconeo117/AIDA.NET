using Aida.Platform.Identity;
using Aida.Platform.Records;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Recovery;

/// <summary>El SQL de la tabla de recuperaciones de acceso: anotar una, leer las que nadie vio y darlas por vistas.</summary>
/// <remarks>Lo usan <see cref="AccessRecovery"/>, que anota, y <see cref="AccessRecoveryNotices"/>, que lee y cierra. Está aparte para
/// que las reglas de quién puede qué no se mezclen con la tabla, y para que la tabla se escriba en un solo sitio.</remarks>
internal static class AccessRecoveryRows
{
    private const string _columns = "id, recovered_at, user, mode, seen_at IS NOT NULL";

    /// <summary>Anota una recuperación, sin verla todavía.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción de la recuperación: la fila y la cuenta cambian juntas.</param>
    /// <param name="at">Cuándo.</param>
    /// <param name="userId">La cuenta recuperada.</param>
    /// <param name="mode">Cómo: <c>reset</c> o <c>created</c>.</param>
    /// <returns>El número de la recuperación.</returns>
    internal static long Insert(SqliteConnection connection, SqliteTransaction transaction, DateTimeOffset at, long userId, string mode)
    {
        using var insert = UserRows.Command(connection, transaction, "INSERT INTO access_recoveries (recovered_at, user, mode) VALUES ($at, $user, $mode) RETURNING id;");
        insert.Parameters.AddWithValue("$at", RecordFields.Stamp(at));
        insert.Parameters.AddWithValue("$user", userId);
        insert.Parameters.AddWithValue("$mode", mode);
        return (long)insert.ExecuteScalar()!;
    }

    /// <summary>Las recuperaciones que nadie dio por vistas.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <returns>Las filas, por fecha y, a igual fecha, por número.</returns>
    internal static IReadOnlyList<Row> Unseen(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var select = UserRows.Command(connection, transaction, $"SELECT {_columns} FROM access_recoveries WHERE seen_at IS NULL;");
        using var reader = select.ExecuteReader();
        var rows = new List<Row>();
        while (reader.Read())
        {
            rows.Add(Read(reader));
        }

        return [.. rows.OrderBy(row => row.At).ThenBy(row => row.Id)];
    }

    /// <summary>Una recuperación por su número.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <param name="id">El número.</param>
    /// <returns>La fila, o <see langword="null"/> si no existe.</returns>
    internal static Row? Find(SqliteConnection connection, SqliteTransaction? transaction, long id)
    {
        using var select = UserRows.Command(connection, transaction, $"SELECT {_columns} FROM access_recoveries WHERE id = $id;");
        select.Parameters.AddWithValue("$id", id);
        using var reader = select.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>Anota quién dio por vista una recuperación, y cuándo.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción.</param>
    /// <param name="id">El número.</param>
    /// <param name="at">Cuándo.</param>
    /// <param name="userId">Quién.</param>
    /// <returns><see langword="false"/> si ya estaba vista, que es lo que impide que dos personas la cierren a la vez.</returns>
    internal static bool MarkSeen(SqliteConnection connection, SqliteTransaction transaction, long id, DateTimeOffset at, long userId)
    {
        using var update = UserRows.Command(connection, transaction, "UPDATE access_recoveries SET seen_at = $at, seen_by = $by WHERE id = $id AND seen_at IS NULL;");
        update.Parameters.AddWithValue("$at", RecordFields.Stamp(at));
        update.Parameters.AddWithValue("$by", userId);
        update.Parameters.AddWithValue("$id", id);
        return update.ExecuteNonQuery() == 1;
    }

    private static Row Read(SqliteDataReader reader) =>
        new(reader.GetInt64(0), RecordFields.ParseStamp(reader.GetString(1)), reader.GetInt64(2), reader.GetString(3), reader.GetInt64(4) == 1);

    /// <summary>Una fila de la tabla.</summary>
    /// <param name="Id">El número.</param>
    /// <param name="At">Cuándo se recuperó.</param>
    /// <param name="UserId">La cuenta recuperada.</param>
    /// <param name="Mode"><c>reset</c> o <c>created</c>.</param>
    /// <param name="Seen">Si ya la dio por vista alguien.</param>
    internal sealed record Row(long Id, DateTimeOffset At, long UserId, string Mode, bool Seen);
}
