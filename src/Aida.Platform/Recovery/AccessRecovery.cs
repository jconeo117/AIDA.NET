using System.Security.Cryptography;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Roles;
using Aida.Platform.Snapshots;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Recovery;

/// <summary>Recupera el acceso de administración con la frase de recuperación vigente.</summary>
/// <remarks>
/// <para>Si el único administrador olvida su contraseña o se va, nadie gestiona usuarios, copias ni ajustes, y la empresa no debe ser
/// la salida: para ayudar tendría que abrir la base (ADR 0044). La frase que quien administra guarda en papel resuelve las dos pérdidas.
/// La base guarda un comprobante de la frase y nunca la frase, así que quien lea la base no puede presentarla.</para>
/// <para>La frase se comprueba antes que nada: con una frase mala no se dice si la cuenta existe. No hay espera tras los fallos, porque
/// 160 bits no se adivinan y una espera solo estorbaría al dueño; en cambio todo intento deja su línea, y quien gestiona usuarios ve
/// un aviso (<see cref="AccessRecoveryNotices"/>). La contraseña que se pone aquí la elige quien la va a usar, así que no es temporal.</para>
/// </remarks>
public sealed class AccessRecovery
{
    private const string ResetMode = "reset";
    private const string CreatedMode = "created";

    private readonly PlatformDatabase _database;
    private readonly AutoSnapshotStore _snapshots;
    private readonly AuditLog _audit;
    private readonly RoleCatalog _roles;
    private readonly PasswordHasher _hasher;
    private readonly TimeProvider _time;

    /// <summary>Crea el recuperador.</summary>
    /// <param name="database">La base de datos.</param>
    /// <param name="snapshots">El almacén de la copia automática, donde está el comprobante de la frase.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="roles">Los roles declarados.</param>
    /// <param name="hasher">El calculador de huellas.</param>
    /// <param name="time">El reloj.</param>
    public AccessRecovery(PlatformDatabase database, AutoSnapshotStore snapshots, AuditLog audit, RoleCatalog roles,
        PasswordHasher hasher, TimeProvider time)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _roles = roles ?? throw new ArgumentNullException(nameof(roles));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Si hay una frase con la que recuperar.</summary>
    /// <returns><see langword="true"/> si la instalación tiene el comprobante de su frase vigente.</returns>
    /// <remarks>Una frase generada antes de N022 no tiene comprobante: hay que generar otra (ADR 0044).</remarks>
    public bool IsAvailable() => Check() is not null;

    /// <summary>Pone una contraseña nueva a una cuenta activa que gestiona usuarios.</summary>
    /// <param name="phrase">La frase de recuperación, tal como se escribió.</param>
    /// <param name="userName">El usuario de la cuenta.</param>
    /// <param name="password">La contraseña nueva, que elige quien la va a usar.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <returns>La cuenta, con la contraseña nueva.</returns>
    /// <exception cref="IdentityException"><see cref="IdentityError.RecoveryUnavailable"/> sin frase; después, por este orden:
    /// <see cref="IdentityError.BadRecoveryPhrase"/>, la forma del usuario o de la contraseña, y
    /// <see cref="IdentityError.NotAdministrator"/> si la cuenta no existe, está desactivada o no gestiona usuarios.</exception>
    /// <remarks>Cada fallo, salvo la falta de frase, deja <c>access_recovery_failed</c> a nombre del sistema: nadie ha demostrado ser nadie.</remarks>
    public UserAccount ResetAdministrator(string phrase, string userName, string password, string workstation) =>
        Recover(phrase, workstation, () => Reset(userName, password, workstation));

    /// <summary>Crea una cuenta nueva, con el primer rol que gestiona usuarios.</summary>
    /// <param name="phrase">La frase de recuperación, tal como se escribió.</param>
    /// <param name="userName">El usuario de la cuenta nueva.</param>
    /// <param name="displayName">El nombre con el que firma.</param>
    /// <param name="password">La contraseña, que elige quien la va a usar.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <returns>La cuenta creada.</returns>
    /// <exception cref="IdentityException"><see cref="IdentityError.RecoveryUnavailable"/> sin frase; después, por este orden:
    /// <see cref="IdentityError.BadRecoveryPhrase"/>, la forma de los datos y <see cref="IdentityError.Duplicate"/>.</exception>
    /// <remarks>Es la salida cuando el administrador se fue: entrar con la cuenta de otro pondría a su nombre lo que haga quien llega.
    /// El alta deja <c>user_created</c> antes de <c>access_recovered</c>, para que todas las altas se encuentren igual.</remarks>
    public UserAccount CreateAdministrator(string phrase, string userName, string displayName, string password, string workstation) =>
        Recover(phrase, workstation, () => Create(userName, displayName, password, workstation));

    private (byte[] Salt, int Iterations, byte[] Check)? Check() =>
        _snapshots.Settings() is { InstallSalt: { } salt, Iterations: { } iterations, RecoveryCheck: { } check } ? (salt, iterations, check) : null;

    /// <summary>Los pasos comunes: sin frase no hay nada que mirar; con frase, esta se comprueba antes que cualquier otra cosa.</summary>
    private UserAccount Recover(string phrase, string workstation, Func<UserAccount> apply)
    {
        var (salt, iterations, check) = Check() ?? throw new IdentityException(IdentityError.RecoveryUnavailable);
        try
        {
            RequirePhrase(phrase, salt, iterations, check);
            return apply();
        }
        catch (IdentityException failure)
        {
            _audit.Record(AuditKind.AccessRecoveryFailed, AutoSnapshotRunner.SystemActor, workstation, new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["reason"] = ReasonOf(failure.Error),
            });
            throw;
        }
    }

    private static void RequirePhrase(string phrase, byte[] salt, int iterations, byte[] check)
    {
        if (phrase is null || !RecoveryPhrase.TryNormalize(phrase, out var normalized))
        {
            throw new IdentityException(IdentityError.BadRecoveryPhrase);
        }

        var candidate = SnapshotFormat.RecoveryCheck(normalized, salt, iterations);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(candidate, check))
            {
                throw new IdentityException(IdentityError.BadRecoveryPhrase);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(candidate);
        }
    }

    private UserAccount Reset(string userName, string password, string workstation)
    {
        var name = CredentialRules.UserName(userName);
        CredentialRules.Password(password);
        var hash = _hasher.Hash(password);
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var account = UserRows.FindByUserName(connection, transaction, name).Account is { Active: true } found
            && _roles.Allows(found.RoleId, PlatformPermission.ManageUsers)
            ? found
            : throw new IdentityException(IdentityError.NotAdministrator);
        UserRows.SetPassword(connection, transaction, account.Id, hash, mustChangePassword: false);
        Record(connection, transaction, account, ResetMode, workstation);
        transaction.Commit();
        return account;
    }

    private UserAccount Create(string userName, string displayName, string password, string workstation)
    {
        var name = CredentialRules.UserName(userName);
        var display = CredentialRules.DisplayName(displayName);
        CredentialRules.Password(password);
        var hash = _hasher.Hash(password);
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var account = UserRows.Insert(connection, transaction, name, display, _roles.FirstAdministratorRole.Id, hash, mustChangePassword: false)
            ?? throw new IdentityException(IdentityError.Duplicate);
        _audit.Record(connection, transaction, AuditKind.UserCreated, account.Actor, workstation, UserRows.AuditData(account));
        Record(connection, transaction, account, CreatedMode, workstation);
        transaction.Commit();
        return account;
    }

    /// <summary>Anota la recuperación y su línea de auditoría, firmada por la cuenta recuperada.</summary>
    private void Record(SqliteConnection connection, SqliteTransaction transaction, UserAccount account, string mode, string workstation)
    {
        AccessRecoveryRows.Insert(connection, transaction, _time.GetLocalNow(), account.Id, mode);
        var data = UserRows.AuditData(account);
        data["mode"] = mode;
        _audit.Record(connection, transaction, AuditKind.AccessRecovered, account.Actor, workstation, data);
    }

    private static string ReasonOf(IdentityError error) => error switch
    {
        IdentityError.BadRecoveryPhrase => "bad_phrase",
        IdentityError.NotAdministrator => "not_administrator",
        _ => "rejected",
    };
}
