using System.Text.RegularExpressions;

namespace Aida.Platform.Audit;

/// <summary>Una clase de hecho de la auditoría, con el nombre que se escribe en la línea.</summary>
/// <remarks>
/// <para>Las siete de la plataforma son sus valores estáticos, con el mismo nombre que en la 0.1 (<c>audit.py:28-52</c>).
/// Las de un brazo las declara el brazo con <see cref="Declare"/>, y la composición se las pasa a <see cref="AuditLog"/>,
/// que rechaza las demás (ADR 0035). Así la plataforma no nombra ningún brazo y una clase que nadie declaró sigue sin
/// escribirse.</para>
/// <para>Era un <c>enum</c> en N007; el nombre en el disco no cambia, así que la cadena sigue verificando.</para>
/// </remarks>
public sealed partial record AuditKind
{
    private AuditKind(string name) => Name = name;

    /// <summary>Alguien entró.</summary>
    public static AuditKind SessionOpened { get; } = new("session_opened");

    /// <summary>Alguien salió.</summary>
    public static AuditKind SessionClosed { get; } = new("session_closed");

    /// <summary>El puesto se bloqueó por inactividad.</summary>
    public static AuditKind Locked { get; } = new("locked");

    /// <summary>Quien estaba volvió a entrar tras el bloqueo.</summary>
    public static AuditKind Unlocked { get; } = new("unlocked");

    /// <summary>Se creó un usuario.</summary>
    public static AuditKind UserCreated { get; } = new("user_created");

    /// <summary>Se desactivó un usuario.</summary>
    public static AuditKind UserDisabled { get; } = new("user_disabled");

    /// <summary>Un administrador puso una contraseña nueva a un usuario.</summary>
    public static AuditKind PasswordReset { get; } = new("password_reset");

    /// <summary>Se hizo una copia de la instalación, y quién la descargó.</summary>
    public static AuditKind SnapshotCreated { get; } = new("snapshot_created");

    /// <summary>Se aplicó una copia restaurada, firmada por quien entró primero después.</summary>
    public static AuditKind SnapshotRestored { get; } = new("snapshot_restored");

    /// <summary>Se abrió la lista de documentos de una persona.</summary>
    /// <remarks>Quien mira la lista deja huella: sin ella no se sabe quién vio los datos de una persona (ley de confidencialidad).
    /// Nunca lleva el contenido del documento.</remarks>
    public static AuditKind RecordsListed { get; } = new("records_listed");

    /// <summary>Se abrió un documento.</summary>
    /// <remarks>Cada apertura queda, no solo la primera: el registro de accesos se pide por acceso. Nunca lleva el contenido.</remarks>
    public static AuditKind RecordViewed { get; } = new("record_viewed");

    /// <summary>Se anotó, cambió o borró el registro profesional de un usuario.</summary>
    /// <remarks>Queda sin el número: la auditoría dice quién cambió a quién, no el dato. El dato vive en la cuenta.</remarks>
    public static AuditKind UserRegistrationChanged { get; } = new("user_registration_changed");

    /// <summary>Las clases de la plataforma: las de N007, las de la copia de seguridad (N011), las de los documentos (N016) y, al final, el registro profesional (N018).</summary>
    public static IReadOnlyList<AuditKind> Platform { get; } =
        [SessionOpened, SessionClosed, Locked, Unlocked, UserCreated, UserDisabled, PasswordReset, SnapshotCreated, SnapshotRestored, RecordsListed, RecordViewed, UserRegistrationChanged];

    /// <summary>El nombre que se escribe en el campo <c>kind</c> de la línea.</summary>
    public string Name { get; }

    /// <summary>Declara la clase de hecho de un brazo.</summary>
    /// <param name="name">Su nombre en la línea (<c>^[a-z][a-z_]*$</c>).</param>
    /// <returns>La clase.</returns>
    /// <exception cref="ArgumentException">Si el nombre no cumple el patrón.</exception>
    public static AuditKind Declare(string name) =>
        name is not null && NamePattern().IsMatch(name)
            ? new AuditKind(name)
            : throw new ArgumentException($"«{name}» no es un nombre de clase de hecho válido", nameof(name));

    /// <inheritdoc/>
    public override string ToString() => Name;

    [GeneratedRegex("^[a-z][a-z_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
