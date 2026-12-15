using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Roles;
using Aida.Platform.Storage;
using Microsoft.Data.Sqlite;

namespace Aida.Platform.Recovery;

/// <summary>Los avisos de recuperación de acceso: quién los ve y quién puede darlos por vistos.</summary>
/// <remarks>
/// <para>Recuperar el acceso lo puede hacer quien tenga la hoja y el equipo de AIDA. El aviso lo delata: quien gestiona usuarios ve la fecha y
/// la cuenta hasta que alguien lo da por visto, y eso también queda en la auditoría (ADR 0044).</para>
/// <para>La cuenta recuperada no puede quitar su propio aviso, salvo que sea la única activa que gestiona usuarios: si pudiera, quien
/// se hizo administrador con la hoja borraría la huella de lo que hizo, pero sin otro administrador nadie más podría verlo.</para>
/// </remarks>
public sealed class AccessRecoveryNotices
{
    private readonly PlatformDatabase _database;
    private readonly AuditLog _audit;
    private readonly RoleCatalog _roles;
    private readonly TimeProvider _time;

    /// <summary>Crea el almacén de avisos.</summary>
    /// <param name="database">La base de datos.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="roles">Los roles declarados.</param>
    /// <param name="time">El reloj.</param>
    public AccessRecoveryNotices(PlatformDatabase database, AuditLog audit, RoleCatalog roles, TimeProvider time)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _roles = roles ?? throw new ArgumentNullException(nameof(roles));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Los avisos que quien mira tiene que ver.</summary>
    /// <param name="viewer">Quien mira.</param>
    /// <returns>Los no vistos, por fecha y después por número; vacío si no gestiona usuarios.</returns>
    public IReadOnlyList<AccessRecoveryNotice> Pending(UserAccount viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (!Manages(viewer))
        {
            return [];
        }

        using var connection = _database.Open();
        var notices = new List<AccessRecoveryNotice>();
        foreach (var row in AccessRecoveryRows.Unseen(connection, null))
        {
            if (UserRows.ById(connection, null, row.UserId) is { } account)
            {
                notices.Add(new AccessRecoveryNotice(row.Id, row.At, account, row.Mode == "created"));
            }
        }

        return notices;
    }

    /// <summary>Si quien mira puede dar por visto un aviso.</summary>
    /// <param name="viewer">Quien mira.</param>
    /// <param name="notice">El aviso.</param>
    /// <returns><see langword="true"/> si gestiona usuarios y no es la cuenta recuperada, o es la única activa que gestiona usuarios.</returns>
    public bool CanDismiss(UserAccount viewer, AccessRecoveryNotice notice)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(notice);
        using var connection = _database.Open();
        return Allowed(connection, null, viewer, notice.Account.Id);
    }

    /// <summary>Da por visto un aviso.</summary>
    /// <param name="actorId">Quién lo da por visto.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="noticeId">El número del aviso.</param>
    /// <exception cref="IdentityException"><see cref="IdentityError.Forbidden"/> si quien lo pide no gestiona usuarios, o es la cuenta
    /// recuperada y hay otra que gestione usuarios.</exception>
    /// <remarks>La regla de <see cref="CanDismiss"/> se repite aquí, dentro de la transacción: una página que no pinta el botón no es una
    /// puerta cerrada. Uno ya visto o que no existe no cambia nada ni deja línea.</remarks>
    public void Dismiss(long actorId, string workstation, long noticeId)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        var actor = UserRows.ById(connection, transaction, actorId) is { Active: true } found && Manages(found)
            ? found
            : throw new IdentityException(IdentityError.Forbidden);
        if (AccessRecoveryRows.Find(connection, transaction, noticeId) is not { Seen: false } row)
        {
            return;
        }

        if (!Allowed(connection, transaction, actor, row.UserId))
        {
            throw new IdentityException(IdentityError.Forbidden);
        }

        if (!AccessRecoveryRows.MarkSeen(connection, transaction, noticeId, _time.GetLocalNow(), actor.Id))
        {
            return;
        }

        _audit.Record(connection, transaction, AuditKind.AccessRecoverySeen, actor.Actor, workstation, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["recovery"] = noticeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        transaction.Commit();
    }

    private bool Manages(UserAccount user) => user.Active && _roles.Allows(user.RoleId, PlatformPermission.ManageUsers);

    private bool Allowed(SqliteConnection connection, SqliteTransaction? transaction, UserAccount viewer, long recoveredId)
    {
        if (!Manages(viewer))
        {
            return false;
        }

        return viewer.Id != recoveredId
            || UserRows.All(connection, transaction).Count(user => Manages(user)) == 1;
    }
}
