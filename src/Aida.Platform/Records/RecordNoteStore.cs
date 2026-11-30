using System.Globalization;
using Aida.Platform.Sealing;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Records;

/// <summary>Las notas aclaratorias de los documentos firmados: se añaden firmadas y no se cambian ni se borran.</summary>
/// <remarks>
/// <para>Es la única puerta a la tabla <c>record_notes</c>, como <c>RecordStore</c> lo es de <c>records</c>. Una nota no tiene
/// borrador: se firma al escribirla, con su propio autor y su propia huella, y esa huella va atada a la del documento que
/// aclara. Así una nota colada sobre otro documento no cuadra.</para>
/// <para>El contenido va sellado (ADR 0029). Los <em>triggers</em> de la base impiden añadir a un documento que no está
/// firmado, cambiar una nota y borrarla. Este código lo comprueba antes, para dar un error que se pueda explicar.</para>
/// </remarks>
public sealed class RecordNoteStore
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;
    private readonly Sealer _sealer;

    /// <summary>Crea el almacén sobre una transacción abierta.</summary>
    /// <param name="connection">La conexión de la petición.</param>
    /// <param name="transaction">La transacción de la petición; la nota se confirma con ella.</param>
    /// <param name="sealer">El sellador del contenido.</param>
    public RecordNoteStore(SqliteConnection connection, SqliteTransaction transaction, Sealer sealer)
    {
        _connection = connection;
        _transaction = transaction;
        _sealer = sealer;
    }

    /// <summary>Añade una nota firmada a un documento firmado.</summary>
    /// <param name="record">El documento firmado que aclara.</param>
    /// <param name="author">Quien la escribe y la firma.</param>
    /// <param name="fields">Los campos de la nota, por su nombre.</param>
    /// <param name="workstation">Desde qué puesto se firma.</param>
    /// <param name="at">El instante de la firma.</param>
    /// <returns>La nota, con su id y su huella.</returns>
    /// <exception cref="InvalidOperationException">Si el documento no existe o no está firmado.</exception>
    /// <remarks>La huella cubre al autor, los campos, el documento, la huella de ese documento y la fecha. Si cualquiera cambiara
    /// en la base, la huella que se recalcula ya no coincide. El instante se guarda tal como se firma, sin los décimos: la
    /// nota que se devuelve tiene la misma fecha que la que se leerá después.</remarks>
    public RecordNote Add(long record, string author, IReadOnlyDictionary<string, string> fields, string workstation, DateTimeOffset at)
    {
        var recordHash = SignedHash(record);
        var stamped = RecordFields.ParseStamp(RecordFields.Stamp(at));
        var canonical = RecordFields.Canonical(fields);
        var hash = Signature(author, record, recordHash, canonical, stamped);
        using var command = Command("""
            INSERT INTO record_notes (record, content, content_hash, author, signed_at, signed_workstation)
            VALUES ($record, $content, $hash, $author, $at, $workstation) RETURNING id;
            """);
        command.Parameters.AddWithValue("$record", record);
        command.Parameters.AddWithValue("$content", _sealer.Seal(canonical));
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$author", author);
        command.Parameters.AddWithValue("$at", RecordFields.Stamp(stamped));
        command.Parameters.AddWithValue("$workstation", workstation);
        var id = (long)command.ExecuteScalar()!;
        return new RecordNote(id, record, author, RecordFields.Parse(canonical), hash, stamped, workstation);
    }

    /// <summary>Las notas de un documento, por fecha de firma y, a igualdad, por id.</summary>
    /// <param name="record">El documento.</param>
    /// <returns>Las notas, la más antigua primero; vacío si no tiene ninguna.</returns>
    public IReadOnlyList<RecordNote> For(long record)
    {
        using var command = Command("""
            SELECT id, author, content, content_hash, signed_at, signed_workstation
            FROM record_notes WHERE record = $record ORDER BY signed_at, id;
            """);
        command.Parameters.AddWithValue("$record", record);
        using var reader = command.ExecuteReader();
        var found = new List<RecordNote>();
        while (reader.Read())
        {
            found.Add(new RecordNote(
                reader.GetInt64(0),
                record,
                reader.GetString(1),
                RecordFields.Parse(_sealer.Open((byte[])reader[2])),
                reader.GetString(3),
                RecordFields.ParseStamp(reader.GetString(4)),
                reader.GetString(5)));
        }

        return found;
    }

    /// <summary>La huella de la firma de una nota: el autor, los campos, el documento, su huella y la fecha.</summary>
    /// <param name="author">Quien firma.</param>
    /// <param name="record">El documento que aclara.</param>
    /// <param name="recordHash">La huella de la firma de ese documento.</param>
    /// <param name="canonicalFields">La forma canónica de los campos, tal como se sella.</param>
    /// <param name="signedAt">El instante de la firma.</param>
    /// <returns>La huella, de 64 caracteres.</returns>
    internal static string Signature(string author, long record, string recordHash, string canonicalFields, DateTimeOffset signedAt) =>
        RecordFields.Digest(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["author"] = author,
            ["fields"] = canonicalFields,
            ["record"] = record.ToString(CultureInfo.InvariantCulture),
            ["record_hash"] = recordHash,
            ["signed_at"] = signedAt.ToString(RecordFields.DateFormat, CultureInfo.InvariantCulture),
        });

    private string SignedHash(long record)
    {
        using var command = Command("SELECT status, content_hash FROM records WHERE id = $id;");
        command.Parameters.AddWithValue("$id", record);
        using var reader = command.ExecuteReader();
        if (!reader.Read() || reader.GetString(0) != "signed")
        {
            throw new InvalidOperationException($"el documento {record} no existe o no está firmado");
        }

        return reader.GetString(1);
    }

    private SqliteCommand Command(string sql)
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = sql;
        return command;
    }
}
