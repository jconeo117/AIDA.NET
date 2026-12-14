using Aida.Platform.Audit;
using Aida.Platform.Keys;
using Aida.Platform.Paths;

namespace Aida.Platform.Snapshots;

/// <summary>Hace las copias automáticas y manuales de la carpeta: escribe, verifica, renombra, reparte y deja constancia.</summary>
/// <remarks>
/// <para>Un solo intento a la vez: el programado y el «Hacer una copia ahora» no se pisan (cerrojo). Todos los pasos de un
/// intento pasan por un solo camino de fallo, que borra el temporal, registra el motivo y no reparte nada: una copia nueva
/// que no se pudo verificar nunca borra las buenas que ya están en la carpeta (ADR 0043).</para>
/// <para>El reloj entra por <see cref="TimeProvider"/>, no por <c>DateTime.Now</c>, para que la hora de la copia sea la que
/// se prueba.</para>
/// </remarks>
public sealed class AutoSnapshotRunner
{
    /// <summary>El actor con el que se registran las copias programadas: el sistema, no una persona.</summary>
    public static Actor SystemActor { get; } = new("system", "AIDA");

    /// <summary>El puesto de las copias programadas.</summary>
    public const string SystemWorkstation = "system";

    private const string ScheduleTrigger = "schedule";
    private const string ManualTrigger = "manual";

    private readonly Lock _gate = new();
    private readonly AutoSnapshotStore _store;
    private readonly SnapshotWriter _writer;
    private readonly SnapshotKeyring _keyring;
    private readonly AuditLog _audit;
    private readonly ServerPaths _paths;
    private readonly IKeyProtector _protector;
    private readonly IReadOnlyDictionary<string, int> _armSchemaVersions;
    private readonly TimeProvider _time;
    private readonly Action<string> _delete;

    /// <summary>Crea el ejecutor.</summary>
    /// <param name="store">El almacén de la configuración y la constancia.</param>
    /// <param name="writer">El escritor de copias.</param>
    /// <param name="keyring">El llavero de la clave de las copias.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="paths">Las rutas.</param>
    /// <param name="protector">El protector de este equipo, para la verificación.</param>
    /// <param name="armSchemaVersions">La versión de esquema que conoce este AIDA de cada brazo.</param>
    /// <param name="time">El reloj.</param>
    public AutoSnapshotRunner(AutoSnapshotStore store, SnapshotWriter writer, SnapshotKeyring keyring, AuditLog audit,
        ServerPaths paths, IKeyProtector protector, IReadOnlyDictionary<string, int> armSchemaVersions, TimeProvider time)
        : this(store, writer, keyring, audit, paths, protector, armSchemaVersions, time, File.Delete)
    {
    }

    /// <summary>Crea el ejecutor eligiendo cómo se borran las copias viejas.</summary>
    /// <param name="store">El almacén de la configuración y la constancia.</param>
    /// <param name="writer">El escritor de copias.</param>
    /// <param name="keyring">El llavero de la clave de las copias.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="paths">Las rutas.</param>
    /// <param name="protector">El protector de este equipo, para la verificación.</param>
    /// <param name="armSchemaVersions">La versión de esquema que conoce este AIDA de cada brazo.</param>
    /// <param name="time">El reloj.</param>
    /// <param name="delete">Cómo se borra un archivo, por su ruta completa.</param>
    /// <remarks>Existe porque en Linux no hay forma de que un borrado falle sin que falle también la escritura, y ese fallo hay
    /// que poder probarlo.</remarks>
    internal AutoSnapshotRunner(AutoSnapshotStore store, SnapshotWriter writer, SnapshotKeyring keyring, AuditLog audit,
        ServerPaths paths, IKeyProtector protector, IReadOnlyDictionary<string, int> armSchemaVersions, TimeProvider time,
        Action<string> delete)
    {
        _delete = delete ?? throw new ArgumentNullException(nameof(delete));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
        _keyring = keyring ?? throw new ArgumentNullException(nameof(keyring));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _armSchemaVersions = armSchemaVersions ?? throw new ArgumentNullException(nameof(armSchemaVersions));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Cómo está la copia automática, para el panel y el aviso.</summary>
    /// <returns>El estado. Sin frase no hay copia atrasada: hay otro aviso.</returns>
    public AutoSnapshotStatus Status()
    {
        var settings = _store.Settings();
        var key = KeyStateOf(settings);
        var lastSucceeded = _store.LastSucceeded();
        var stale = settings is { HasPhrase: true } && AutoSnapshotSchedule.IsStale(_time.GetLocalNow(), lastSucceeded?.FinishedAt);
        return new AutoSnapshotStatus(settings, key, lastSucceeded, _store.LastFailed(), stale);
    }

    /// <summary>Hace la copia programada, si toca.</summary>
    /// <returns>El intento, si lo hubo; <see langword="null"/> si aún no toca.</returns>
    /// <remarks>Lo llama el servicio de fondo cada minuto. Un intento que falla queda registrado y no vuelve a intentarse hasta
    /// dentro de una hora.</remarks>
    public AutoSnapshotRun? RunIfDue()
    {
        lock (_gate)
        {
            var settings = _store.Settings();
            if (settings is null || !AutoSnapshotSchedule.IsDue(settings, _time.GetLocalNow(), _store.LastSucceeded()?.FinishedAt, _store.LastAttempt()?.FinishedAt))
            {
                return null;
            }

            return Attempt(ScheduleTrigger, SystemActor, SystemWorkstation);
        }
    }

    /// <summary>Hace una copia ahora, a petición de una persona.</summary>
    /// <param name="actor">Quien la pide; la constancia lo guarda.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <returns>El intento, bueno o malo.</returns>
    public AutoSnapshotRun RunNow(Actor actor, string workstation)
    {
        ArgumentNullException.ThrowIfNull(actor);
        lock (_gate)
        {
            return Attempt(ManualTrigger, actor, workstation);
        }
    }

    /// <summary>Un intento: los pasos en orden, y un solo camino de fallo.</summary>
    /// <remarks>Lo llaman <see cref="RunIfDue"/> y <see cref="RunNow"/> bajo el cerrojo. Los pasos son pequeños y tienen nombre:
    /// leer la configuración, abrir la clave, escribir, verificar, renombrar y repartir. Un motivo conocido va a la constancia;
    /// una excepción que no es nuestra se vuelve a lanzar, para que se vea en el registro en vez de tragársela.</remarks>
    private AutoSnapshotRun Attempt(string trigger, Actor actor, string workstation)
    {
        var started = _time.GetLocalNow();
        string? temporary = null;
        try
        {
            var settings = RequireSettings();
            using var secret = RequireSecret(settings);
            RequireFolder(settings.Folder);
            temporary = Path.Combine(settings.Folder, AutoSnapshotFiles.TemporaryName(started));
            var final = Path.Combine(settings.Folder, AutoSnapshotFiles.FinalName(started));
            var bytes = WriteCopy(temporary, secret);
            Verify(temporary, secret);
            File.Move(temporary, final);
            temporary = null;

            // Desde aquí la copia es buena: lo que no se pueda borrar se anota, pero no la convierte en fallida (ADR 0043).
            var leftover = Prune(settings.Folder, settings.Keep);
            return Succeed(started, trigger, actor, workstation, Path.GetFileName(final), bytes, leftover);
        }
        catch (Exception failure) when (failure is AutoSnapshotException or SnapshotException or IOException or UnauthorizedAccessException)
        {
            return Fail(started, trigger, actor, workstation, ReasonOf(failure));
        }
        finally
        {
            RemoveTemporary(temporary);
        }
    }

    private AutoSnapshotSettings RequireSettings()
    {
        var settings = _store.Settings() ?? throw new AutoSnapshotException(AutoSnapshotError.NotConfigured);
        return settings.HasPhrase ? settings : throw new AutoSnapshotException(AutoSnapshotError.NoPhrase);
    }

    private SnapshotSecret RequireSecret(AutoSnapshotSettings settings)
    {
        var secret = _keyring.TryOpen();
        if (secret is not null && secret.Matches(settings))
        {
            return secret;
        }

        secret?.Dispose();
        throw new AutoSnapshotException(AutoSnapshotError.KeyMissing);
    }

    private static void RequireFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new AutoSnapshotException(AutoSnapshotError.FolderMissing);
        }
    }

    /// <summary>Escribe la copia en el temporal, y devuelve su tamaño ya cerrado.</summary>
    private long WriteCopy(string temporary, SnapshotSecret secret)
    {
        try
        {
            using (var output = File.Create(temporary))
            {
                _writer.WriteRecoverable(output, secret.Key, secret.InstallSalt, secret.Iterations);
            }

            return new FileInfo(temporary).Length;
        }
        catch (SnapshotException exception) when (exception.Error == SnapshotError.TooLarge)
        {
            throw new AutoSnapshotException(AutoSnapshotError.TooLarge, exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AutoSnapshotException(AutoSnapshotError.WriteFailed, exception);
        }
    }

    /// <summary>Verifica el temporal con el mismo lector que la restauración: si no pasa, no se renombra.</summary>
    private void Verify(string temporary, SnapshotSecret secret)
    {
        try
        {
            SnapshotVerifier.Verify(temporary, secret.Key, _paths, _protector, _armSchemaVersions);
        }
        catch (SnapshotException exception)
        {
            throw new AutoSnapshotException(AutoSnapshotError.VerifyFailed, exception);
        }
    }

    /// <summary>Reparte las copias viejas, sin que un fallo estropee la copia nueva.</summary>
    /// <returns>Lo que va a la auditoría: <see langword="null"/> si no quedó ninguna, cuántas quedaron, o <c>unknown</c> si no se
    /// pudo ni leer la carpeta.</returns>
    private string? Prune(string folder, int keep)
    {
        try
        {
            var leftover = AutoSnapshotFiles.Prune(folder, keep, _delete);
            return leftover == 0 ? null : leftover.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }

    private AutoSnapshotRun Succeed(DateTimeOffset started, string trigger, Actor actor, string workstation, string file, long bytes,
        string? leftover)
    {
        var finished = _time.GetLocalNow();
        var id = _store.AddRun(started, finished, true, file, bytes, null, trigger, actor.Id);
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["file"] = file,
            ["bytes"] = bytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["trigger"] = trigger,
        };
        if (leftover is not null)
        {
            data["leftover"] = leftover;
        }

        _audit.Record(AuditKind.AutoSnapshotCreated, actor, workstation, data);
        return new AutoSnapshotRun(id, started, finished, true, file, bytes, null, trigger, actor.Id);
    }

    private AutoSnapshotRun Fail(DateTimeOffset started, string trigger, Actor actor, string workstation, string reason)
    {
        var finished = _time.GetLocalNow();
        var id = _store.AddRun(started, finished, false, null, null, reason, trigger, actor.Id);
        _audit.Record(AuditKind.AutoSnapshotFailed, actor, workstation, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["reason"] = reason,
            ["trigger"] = trigger,
        });
        return new AutoSnapshotRun(id, started, finished, false, null, null, reason, trigger, actor.Id);
    }

    private static string ReasonOf(Exception failure) => failure is AutoSnapshotException known ? known.Code : AutoSnapshotError.WriteFailed.Of();

    private static void RemoveTemporary(string? temporary)
    {
        if (temporary is not null && File.Exists(temporary))
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Cómo está la clave. Un archivo ocupado es un estado, no una excepción: el estado se pinta en cada página.</summary>
    private SnapshotKeyState KeyStateOf(AutoSnapshotSettings? settings)
    {
        if (settings is not { HasPhrase: true })
        {
            return SnapshotKeyState.Missing;
        }

        try
        {
            using var secret = _keyring.TryOpen();
            return secret is not null && secret.Matches(settings) ? SnapshotKeyState.Available : SnapshotKeyState.Missing;
        }
        catch (AutoSnapshotException exception) when (exception.Error == AutoSnapshotError.KeyFileBlocked)
        {
            return SnapshotKeyState.Blocked;
        }
    }
}
