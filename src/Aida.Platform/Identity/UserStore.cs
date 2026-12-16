using Aida.Platform.Audit;
using Aida.Platform.Roles;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Identity;

/// <summary>Los usuarios del servidor: entrar, crear, desactivar y restablecer la contraseña.</summary>
/// <remarks>
/// Es <c>ProfileStore</c> de la 0.1 (<c>identity.py:78-232</c>) con usuario y contraseña en vez de perfil y PIN, y sin
/// códigos de recuperación: la contraseña la restablece un administrador (ADR 0030). Cada cambio y su línea de
/// auditoría van en la misma transacción. El permiso se comprueba aquí y no solo en la página: una acción fuera del
/// rol no se ejecuta aunque alguien llame sin pasar por ella (ADR 0020).
/// </remarks>
public sealed class UserStore
{
    private readonly PlatformDatabase _database;
    private readonly AuditLog _audit;
    private readonly RoleCatalog _roles;
    private readonly PasswordHasher _hasher;
    private readonly LoginThrottle _throttle;
    private readonly string _decoy;

    /// <summary>Crea el almacén.</summary>
    /// <param name="database">La base de datos.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="roles">Los roles declarados.</param>
    /// <param name="hasher">El calculador de huellas.</param>
    /// <param name="time">El reloj de las esperas.</param>
    public UserStore(PlatformDatabase database, AuditLog audit, RoleCatalog roles, PasswordHasher hasher, TimeProvider time)
    {
        _database = database;
        _audit = audit;
        _roles = roles;
        _hasher = hasher;
        _throttle = new LoginThrottle(time);
        _decoy = hasher.Hash("aida-señuelo-sin-uso");
    }

    /// <summary>Si ya hay algún usuario.</summary>
    /// <returns><see langword="true"/> si lo hay.</returns>
    public bool HasUsers()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS (SELECT 1 FROM users);";
        return (long)command.ExecuteScalar()! == 1;
    }

    /// <summary>Crea el primer usuario, con el primer rol que gestiona usuarios. Firma su propia creación.</summary>
    /// <param name="userName">El usuario.</param>
    /// <param name="displayName">El nombre.</param>
    /// <param name="password">La contraseña.</param>
    /// <param name="workstation">Desde qué puesto. La página solo lo admite desde el propio servidor.</param>
    /// <returns>El usuario creado.</returns>
    /// <exception cref="IdentityException">Si ya hay usuarios o algún dato no tiene la forma pedida.</exception>
    public UserAccount CreateFirstAdministrator(string userName, string displayName, string password, string workstation)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using (var exists = UserRows.Command(connection, transaction, "SELECT EXISTS (SELECT 1 FROM users);"))
        {
            if ((long)exists.ExecuteScalar()! == 1)
            {
                throw new IdentityException(IdentityError.AlreadyInitialized);
            }
        }

        var created = Insert(connection, transaction, userName, displayName, _roles.FirstAdministratorRole.Id, password, mustChange: false);
        _audit.Record(connection, transaction, AuditKind.UserCreated, created.Actor, workstation, UserRows.AuditData(created));
        transaction.Commit();
        return created;
    }

    /// <summary>Comprueba el usuario y la contraseña.</summary>
    /// <param name="userName">El usuario escrito.</param>
    /// <param name="password">La contraseña escrita.</param>
    /// <returns>El usuario, si es suyo y está activo.</returns>
    /// <exception cref="IdentityException"><see cref="IdentityError.Wait"/> o <see cref="IdentityError.BadCredentials"/>,
    /// que no dice si falló el usuario o la contraseña.</exception>
    public UserAccount Verify(string userName, string password)
    {
        var key = userName.Trim().ToLowerInvariant();
        if (_throttle.Wait(key) > TimeSpan.Zero)
        {
            throw new IdentityException(IdentityError.Wait);
        }

        var (account, stored) = FindByUserName(key);
        var matches = _hasher.Verify(password, stored ?? _decoy);
        if (account is null || !account.Active || !matches)
        {
            throw new IdentityException(_throttle.Fail(key) ? IdentityError.Wait : IdentityError.BadCredentials);
        }

        _throttle.Succeed(key);
        return account;
    }

    /// <summary>Cuántos fallos quedan antes de tener que esperar.</summary>
    /// <param name="userName">El usuario escrito.</param>
    /// <returns>De 1 a 5.</returns>
    public int AttemptsLeft(string userName) => _throttle.AttemptsLeft(userName.Trim().ToLowerInvariant());

    /// <summary>Crea un usuario.</summary>
    /// <param name="actorId">Quién lo crea; tiene que poder gestionar usuarios.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="userName">El usuario.</param>
    /// <param name="displayName">El nombre.</param>
    /// <param name="roleId">El rol.</param>
    /// <param name="password">La contraseña inicial.</param>
    /// <returns>El usuario creado, con la contraseña temporal.</returns>
    /// <exception cref="IdentityException">Si quien lo pide no puede, o algún dato no vale.</exception>
    /// <remarks>La contraseña la escribe quien administra, así que no puede ser la que firme: hasta que su dueño la cambie solo sirve
    /// para entrar a cambiarla (ADR 0044).</remarks>
    public UserAccount Create(long actorId, string workstation, string userName, string displayName, string roleId, string password)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var actor = Manager(connection, transaction, actorId);
        var created = Insert(connection, transaction, userName, displayName, roleId, password, mustChange: true);
        _audit.Record(connection, transaction, AuditKind.UserCreated, actor.Actor, workstation, UserRows.AuditData(created));
        transaction.Commit();
        return created;
    }

    /// <summary>Pone una contraseña nueva a otro usuario.</summary>
    /// <param name="actorId">Quién la pone; tiene que poder gestionar usuarios.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="userId">A quién.</param>
    /// <param name="password">La contraseña nueva.</param>
    /// <exception cref="IdentityException">Si quien lo pide no puede, el usuario no existe o la contraseña no vale.</exception>
    /// <remarks>La nueva contraseña es temporal también si alguien se restablece la suya: la escribió quien administra, y esa es la
    /// que no puede firmar (ADR 0044).</remarks>
    public void ResetPassword(long actorId, string workstation, long userId, string password)
    {
        CredentialRules.Password(password);
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var actor = Manager(connection, transaction, actorId);
        var target = UserRows.ById(connection, transaction, userId) ?? throw new IdentityException(IdentityError.Unknown);
        UserRows.SetPassword(connection, transaction, userId, _hasher.Hash(password), mustChangePassword: true);
        _audit.Record(connection, transaction, AuditKind.PasswordReset, actor.Actor, workstation, UserRows.AuditData(target));
        transaction.Commit();
        _throttle.Succeed(target.UserName);
    }

    /// <summary>Cambia la contraseña propia, escribiendo la actual.</summary>
    /// <param name="userId">Quién la cambia: la cuenta de la sesión.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="current">La contraseña de ahora.</param>
    /// <param name="password">La nueva.</param>
    /// <returns>La cuenta, ya sin contraseña temporal.</returns>
    /// <exception cref="IdentityException">Si la actual no es la suya (con la misma espera que al entrar), la nueva no tiene la
    /// forma pedida o es igual a la actual.</exception>
    /// <remarks>Es lo que hace que una firma sea de quien firma: desde este cambio, administración ya no conoce la contraseña
    /// (ADR 0044). Si alguien la restableció mientras tanto, no se pisa: la actual ya no es la que se comprobó.</remarks>
    public UserAccount ChangeOwnPassword(long userId, string workstation, string current, string password)
    {
        CredentialRules.Password(password);
        using var connection = _database.Open();
        var account = UserRows.ById(connection, null, userId) is { Active: true } found ? found : throw new IdentityException(IdentityError.Unknown);
        var seen = UserRows.StoredPassword(connection, null, userId) ?? throw new IdentityException(IdentityError.Unknown);
        if (_throttle.Wait(account.UserName) > TimeSpan.Zero)
        {
            throw new IdentityException(IdentityError.Wait);
        }

        if (!_hasher.Verify(current, seen))
        {
            throw new IdentityException(_throttle.Fail(account.UserName) ? IdentityError.Wait : IdentityError.BadCredentials);
        }

        if (string.Equals(current, password, StringComparison.Ordinal))
        {
            throw new IdentityException(IdentityError.SamePassword);
        }

        // La huella nueva se calcula antes de abrir la transacción: así el cerrojo de escritura no espera al cálculo.
        var hash = _hasher.Hash(password);
        using var transaction = connection.BeginTransaction();
        if (!UserRows.SwapPassword(connection, transaction, userId, seen, hash))
        {
            throw new IdentityException(IdentityError.BadCredentials);
        }

        var data = UserRows.AuditData(account);
        data["temporary"] = account.MustChangePassword ? "yes" : "no";
        _audit.Record(connection, transaction, AuditKind.PasswordChanged, account.Actor, workstation, data);
        transaction.Commit();
        _throttle.Succeed(account.UserName);
        return account with { MustChangePassword = false };
    }

    /// <summary>Desactiva un usuario: deja de poder entrar, y sus hechos siguen a su nombre.</summary>
    /// <param name="actorId">Quién lo desactiva; tiene que poder gestionar usuarios.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="userId">A quién.</param>
    /// <exception cref="IdentityException">Si quien lo pide no puede, el usuario no existe o es el último que gestiona usuarios.</exception>
    public void Disable(long actorId, string workstation, long userId)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var actor = Manager(connection, transaction, actorId);
        var target = UserRows.ById(connection, transaction, userId) ?? throw new IdentityException(IdentityError.Unknown);
        var managers = UserRows.All(connection, transaction).Count(u => u.Active && _roles.Allows(u.RoleId, PlatformPermission.ManageUsers));
        if (target.Active && _roles.Allows(target.RoleId, PlatformPermission.ManageUsers) && managers <= 1)
        {
            throw new IdentityException(IdentityError.LastAdministrator);
        }

        using var update = UserRows.Command(connection, transaction, "UPDATE users SET active = 0 WHERE id = $id;");
        update.Parameters.AddWithValue("$id", userId);
        update.ExecuteNonQuery();
        _audit.Record(connection, transaction, AuditKind.UserDisabled, actor.Actor, workstation, UserRows.AuditData(target));
        transaction.Commit();
    }

    /// <summary>Anota, cambia o borra el registro profesional de un usuario.</summary>
    /// <param name="actorId">Quién lo anota; tiene que poder gestionar usuarios.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="userId">De quién.</param>
    /// <param name="registration">El registro, tal como se escribió; vacío lo borra.</param>
    /// <exception cref="IdentityException">Si quien lo pide no puede, el usuario no existe o el registro no tiene la forma pedida.</exception>
    /// <remarks>Lo anota quien gestiona usuarios y no el propio profesional: es un dato que se comprueba con su tarjeta. Queda en la
    /// auditoría (<c>user_registration_changed</c>), sin el número. El número va en claro, como el resto de la cuenta (ADR 0029).</remarks>
    public void SetRegistration(long actorId, string workstation, long userId, string registration)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var actor = Manager(connection, transaction, actorId);
        var target = UserRows.ById(connection, transaction, userId) ?? throw new IdentityException(IdentityError.Unknown);
        var value = CredentialRules.Registration(registration);
        using var update = UserRows.Command(connection, transaction, "UPDATE users SET professional_registration = $registration WHERE id = $id;");
        update.Parameters.AddWithValue("$registration", (object?)value ?? DBNull.Value);
        update.Parameters.AddWithValue("$id", userId);
        update.ExecuteNonQuery();
        _audit.Record(connection, transaction, AuditKind.UserRegistrationChanged, actor.Actor, workstation, UserRows.AuditData(target));
        transaction.Commit();
    }

    /// <summary>Un usuario por su identificador.</summary>
    /// <param name="userId">El identificador.</param>
    /// <returns>El usuario, o <see langword="null"/> si no existe.</returns>
    public UserAccount? Find(long userId)
    {
        using var connection = _database.Open();
        return UserRows.ById(connection, null, userId);
    }

    /// <summary>Todos los usuarios, por nombre y, a igualdad, por identificador.</summary>
    /// <returns>La lista. El orden no depende del de la tabla (<c>identity.py:105-112</c>).</returns>
    public IReadOnlyList<UserAccount> List()
    {
        using var connection = _database.Open();
        return UserRows.All(connection, null);
    }

    private (UserAccount? Account, string? Stored) FindByUserName(string userName)
    {
        using var connection = _database.Open();
        return UserRows.FindByUserName(connection, null, userName);
    }

    private UserAccount Manager(SqliteConnection connection, SqliteTransaction transaction, long actorId)
    {
        var actor = UserRows.ById(connection, transaction, actorId);
        return actor is { Active: true } && _roles.Allows(actor.RoleId, PlatformPermission.ManageUsers)
            ? actor
            : throw new IdentityException(IdentityError.Forbidden);
    }

    private UserAccount Insert(SqliteConnection connection, SqliteTransaction transaction, string userName, string displayName, string roleId,
        string password, bool mustChange)
    {
        var name = CredentialRules.UserName(userName);
        var display = CredentialRules.DisplayName(displayName);
        CredentialRules.Password(password);
        if (!_roles.Contains(roleId))
        {
            throw new IdentityException(IdentityError.RoleUnknown);
        }

        return UserRows.Insert(connection, transaction, name, display, roleId, _hasher.Hash(password), mustChange)
            ?? throw new IdentityException(IdentityError.Duplicate);
    }
}
