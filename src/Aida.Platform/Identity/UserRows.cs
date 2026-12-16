using System.Globalization;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Identity;

/// <summary>El SQL de la tabla de usuarios: leer filas, insertar y cambiar la contraseña.</summary>
/// <remarks>
/// <para>Lo leen <see cref="UserStore"/> y <c>AccessRecovery</c>. Está aparte para que las dos hablen con la tabla de la misma
/// manera y solo en un sitio: una columna nueva (como <c>must_change_password</c>) se lee en un lugar, no en dos.</para>
/// <para>Aquí no hay reglas. Los permisos, la forma de los datos, la espera y la auditoría son de quien llama, y los valores
/// llegan ya validados y con la huella ya calculada: la huella de una contraseña nunca se calcula ni se compara en este tipo.</para>
/// </remarks>
internal static class UserRows
{
    private const string _columns = "id, user_name, display_name, role, active, professional_registration, must_change_password";

    /// <summary>Crea una orden sobre la conexión, dentro de la transacción si la hay.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, o <see langword="null"/> para leer sin ella.</param>
    /// <param name="sql">La orden.</param>
    /// <returns>La orden, que quien llama borra.</returns>
    internal static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    /// <summary>Un usuario por su identificador.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <param name="userId">El identificador.</param>
    /// <returns>El usuario, o <see langword="null"/> si no existe.</returns>
    internal static UserAccount? ById(SqliteConnection connection, SqliteTransaction? transaction, long userId)
    {
        using var select = Command(connection, transaction, $"SELECT {_columns} FROM users WHERE id = $id;");
        select.Parameters.AddWithValue("$id", userId);
        using var reader = select.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    /// <summary>Todos los usuarios, por nombre y, a igualdad, por identificador.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <returns>La lista. El orden no depende del de la tabla.</returns>
    internal static List<UserAccount> All(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var select = Command(connection, transaction, $"SELECT {_columns} FROM users;");
        using var reader = select.ExecuteReader();
        var users = new List<UserAccount>();
        while (reader.Read())
        {
            users.Add(Read(reader));
        }

        return [.. users.OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Id)];
    }

    /// <summary>Un usuario por el nombre con el que entra, con la huella de su contraseña.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <param name="userName">El nombre, ya en minúsculas y sin espacios.</param>
    /// <returns>La cuenta y su huella; los dos <see langword="null"/> si no existe.</returns>
    internal static (UserAccount? Account, string? Stored) FindByUserName(SqliteConnection connection, SqliteTransaction? transaction,
        string userName)
    {
        using var select = Command(connection, transaction, $"SELECT {_columns}, password FROM users WHERE user_name = $name;");
        select.Parameters.AddWithValue("$name", userName);
        using var reader = select.ExecuteReader();
        return reader.Read() ? (Read(reader), reader.GetString(7)) : (null, null);
    }

    /// <summary>La huella de la contraseña de una cuenta.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción, si la hay.</param>
    /// <param name="userId">La cuenta.</param>
    /// <returns>La huella, o <see langword="null"/> si la cuenta no existe.</returns>
    internal static string? StoredPassword(SqliteConnection connection, SqliteTransaction? transaction, long userId)
    {
        using var select = Command(connection, transaction, "SELECT password FROM users WHERE id = $id;");
        select.Parameters.AddWithValue("$id", userId);
        return select.ExecuteScalar() as string;
    }

    /// <summary>Inserta una cuenta activa.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción.</param>
    /// <param name="userName">El usuario, ya validado.</param>
    /// <param name="displayName">El nombre, ya validado.</param>
    /// <param name="roleId">El rol, ya comprobado contra el catálogo.</param>
    /// <param name="passwordHash">La huella de la contraseña, ya calculada.</param>
    /// <param name="mustChangePassword">Si la contraseña es temporal.</param>
    /// <returns>La cuenta creada, o <see langword="null"/> si ya había otra con ese nombre.</returns>
    internal static UserAccount? Insert(SqliteConnection connection, SqliteTransaction transaction, string userName, string displayName,
        string roleId, string passwordHash, bool mustChangePassword)
    {
        using var insert = Command(connection, transaction, "INSERT INTO users (user_name, display_name, role, password, active, must_change_password) VALUES ($name, $display, $role, $password, 1, $must) ON CONFLICT (user_name) DO NOTHING RETURNING id;");
        insert.Parameters.AddWithValue("$name", userName);
        insert.Parameters.AddWithValue("$display", displayName);
        insert.Parameters.AddWithValue("$role", roleId);
        insert.Parameters.AddWithValue("$password", passwordHash);
        insert.Parameters.AddWithValue("$must", mustChangePassword ? 1 : 0);
        return insert.ExecuteScalar() is long id ? new UserAccount(id, userName, displayName, roleId, true, null, mustChangePassword) : null;
    }

    /// <summary>Pone la huella de una contraseña nueva a una cuenta.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción.</param>
    /// <param name="userId">La cuenta.</param>
    /// <param name="passwordHash">La huella nueva, ya calculada.</param>
    /// <param name="mustChangePassword">Si la contraseña es temporal porque la puso otra persona.</param>
    internal static void SetPassword(SqliteConnection connection, SqliteTransaction transaction, long userId, string passwordHash,
        bool mustChangePassword)
    {
        using var update = Command(connection, transaction, "UPDATE users SET password = $password, must_change_password = $must WHERE id = $id;");
        update.Parameters.AddWithValue("$password", passwordHash);
        update.Parameters.AddWithValue("$must", mustChangePassword ? 1 : 0);
        update.Parameters.AddWithValue("$id", userId);
        update.ExecuteNonQuery();
    }

    /// <summary>Cambia la contraseña solo si sigue siendo la que se comprobó: la contraseña propia, que ya no es temporal.</summary>
    /// <param name="connection">La conexión.</param>
    /// <param name="transaction">La transacción.</param>
    /// <param name="userId">La cuenta.</param>
    /// <param name="seenHash">La huella contra la que se comprobó la contraseña actual.</param>
    /// <param name="passwordHash">La huella nueva, ya calculada.</param>
    /// <returns><see langword="false"/> si en medio alguien cambió la contraseña y ya no hay fila que cambiar.</returns>
    internal static bool SwapPassword(SqliteConnection connection, SqliteTransaction transaction, long userId, string seenHash,
        string passwordHash)
    {
        using var update = Command(connection, transaction, "UPDATE users SET password = $password, must_change_password = 0 WHERE id = $id AND password = $seen;");
        update.Parameters.AddWithValue("$password", passwordHash);
        update.Parameters.AddWithValue("$id", userId);
        update.Parameters.AddWithValue("$seen", seenHash);
        return update.ExecuteNonQuery() == 1;
    }

    /// <summary>Los datos de una cuenta que van a la auditoría.</summary>
    /// <param name="user">La cuenta.</param>
    /// <returns>El identificador, el usuario y el rol; nunca la contraseña.</returns>
    internal static Dictionary<string, string> AuditData(UserAccount user) => new(StringComparer.Ordinal)
    {
        ["user"] = user.Id.ToString(CultureInfo.InvariantCulture),
        ["user_name"] = user.UserName,
        ["role"] = user.RoleId,
    };

    private static UserAccount Read(SqliteDataReader reader) =>
        new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4) == 1,
            reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetInt64(6) == 1);
}
