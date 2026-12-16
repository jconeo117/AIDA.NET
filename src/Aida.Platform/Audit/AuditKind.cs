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

    /// <summary>Alguien cambió su propia contraseña.</summary>
    /// <remarks>Lleva si la anterior era temporal: es lo que dice desde cuándo la contraseña es solo de su dueño (ADR 0044).</remarks>
    public static AuditKind PasswordChanged { get; } = new("password_changed");

    /// <summary>Se recuperó el acceso de administración con la frase: una contraseña nueva, o una cuenta nueva.</summary>
    /// <remarks>La firma la cuenta recuperada, y lleva si fue <c>reset</c> o <c>created</c>. Nunca lleva la frase (ADR 0044).</remarks>
    public static AuditKind AccessRecovered { get; } = new("access_recovered");

    /// <summary>Falló un intento de recuperar el acceso, con su motivo.</summary>
    /// <remarks>La firma el sistema, porque nadie ha demostrado ser nadie. Lleva el motivo y nunca la frase ni el usuario escrito.</remarks>
    public static AuditKind AccessRecoveryFailed { get; } = new("access_recovery_failed");

    /// <summary>Alguien que gestiona usuarios dio por visto el aviso de una recuperación.</summary>
    public static AuditKind AccessRecoverySeen { get; } = new("access_recovery_seen");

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

    /// <summary>Se cambió la carpeta, la hora o cuántas copias guarda la copia automática.</summary>
    /// <remarks>Lleva la carpeta y los números, nunca la frase ni la clave: la auditoría es la prueba de quién cambió la copia (ADR 0043).</remarks>
    public static AuditKind AutoSnapshotConfigured { get; } = new("auto_snapshot_configured");

    /// <summary>Se generó una frase de recuperación nueva para las copias automáticas.</summary>
    /// <remarks>Sin datos: la frase, la sal y la clave nunca salen a la auditoría.</remarks>
    public static AuditKind AutoSnapshotPhraseSet { get; } = new("auto_snapshot_phrase_set");

    /// <summary>Se hizo y se verificó una copia automática, o una copia manual desde el panel.</summary>
    /// <remarks>Lleva el archivo, su tamaño y el disparo (programado o manual), para que la constancia diga qué pasó.</remarks>
    public static AuditKind AutoSnapshotCreated { get; } = new("auto_snapshot_created");

    /// <summary>Falló un intento de copia automática, con su motivo.</summary>
    /// <remarks>No se reparte ninguna copia vieja tras un fallo: la auditoría dice por qué no hay copia nueva.</remarks>
    public static AuditKind AutoSnapshotFailed { get; } = new("auto_snapshot_failed");

    /// <summary>Las clases de la plataforma: las de N007, las de la copia de seguridad (N011), las de los documentos (N016), el registro profesional (N018), las copias automáticas (N021) y la contraseña propia y la recuperación del acceso (N022).</summary>
    public static IReadOnlyList<AuditKind> Platform { get; } =
        [SessionOpened, SessionClosed, Locked, Unlocked, UserCreated, UserDisabled, PasswordReset, PasswordChanged, AccessRecovered, AccessRecoveryFailed, AccessRecoverySeen, SnapshotCreated, SnapshotRestored, RecordsListed, RecordViewed, UserRegistrationChanged,
            AutoSnapshotConfigured, AutoSnapshotPhraseSet, AutoSnapshotCreated, AutoSnapshotFailed];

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
