using System.Globalization;
using System.Security.Cryptography;
using Aida.Platform.Audit;

namespace Aida.Platform.Snapshots;

/// <summary>Configura la copia automática: el lugar, la hora y la frase de recuperación, con su auditoría.</summary>
/// <remarks>
/// <para>Es lo que cambia administración. Cada cambio valida lo que recibe antes de tocar nada, y deja su línea en la
/// auditoría con sus datos escalares: nunca la frase, la sal ni la clave (ADR 0043).</para>
/// <para>Generar la frase pide la contraseña de quien la genera, en el punto de entrada (D6): aquí solo se genera. La frase se
/// pinta una vez; después de devolverla no se guarda en ningún sitio.</para>
/// </remarks>
public sealed class AutoSnapshotSetup
{
    private const int MinKeep = 7;
    private const int MaxKeep = 30;
    private const int HoursInDay = 24;
    private const int MinutesInHour = 60;
    private const int SaltLength = SnapshotFormat.SaltLength;

    private readonly AutoSnapshotStore _store;
    private readonly SnapshotKeyring _keyring;
    private readonly AuditLog _audit;
    private readonly TimeProvider _time;

    /// <summary>Crea el configurador.</summary>
    /// <param name="store">El almacén de la configuración.</param>
    /// <param name="keyring">El llavero donde se guarda la clave de las copias.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="time">El reloj, para el instante de la frase.</param>
    public AutoSnapshotSetup(AutoSnapshotStore store, SnapshotKeyring keyring, AuditLog audit, TimeProvider time)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _keyring = keyring ?? throw new ArgumentNullException(nameof(keyring));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Guarda el lugar y la hora de la copia diaria.</summary>
    /// <param name="actor">Quien lo cambia.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="folder">La carpeta, con ruta absoluta y ya existente: no se crea.</param>
    /// <param name="hour">La hora, de 0 a 23.</param>
    /// <param name="minute">El minuto, de 0 a 59.</param>
    /// <param name="keep">Cuántas copias se guardan, de 7 a 30.</param>
    /// <exception cref="AutoSnapshotException">Con el primer motivo que falla, en este orden: <see cref="AutoSnapshotError.NotAbsolute"/>,
    /// <see cref="AutoSnapshotError.FolderMissing"/>, <see cref="AutoSnapshotError.TimeOutOfRange"/> y
    /// <see cref="AutoSnapshotError.KeepOutOfRange"/>. Ninguno guarda nada.</exception>
    /// <remarks>La carpeta tiene que existir y no se crea: una carpeta creada sin querer en el disco del equipo no protege de
    /// nada, y la copia se quedaría en el mismo sitio que la base.</remarks>
    public void SetPlace(Actor actor, string workstation, string folder, int hour, int minute, int keep)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            throw new AutoSnapshotException(AutoSnapshotError.NotAbsolute);
        }

        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full))
        {
            throw new AutoSnapshotException(AutoSnapshotError.FolderMissing);
        }

        if (hour is < 0 or >= HoursInDay || minute is < 0 or >= MinutesInHour)
        {
            throw new AutoSnapshotException(AutoSnapshotError.TimeOutOfRange);
        }

        if (keep is < MinKeep or > MaxKeep)
        {
            throw new AutoSnapshotException(AutoSnapshotError.KeepOutOfRange);
        }

        _store.SavePlace(full, hour, minute, keep);
        _audit.Record(AuditKind.AutoSnapshotConfigured, actor, workstation, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["folder"] = full,
            ["hour"] = hour.ToString(CultureInfo.InvariantCulture),
            ["minute"] = minute.ToString(CultureInfo.InvariantCulture),
            ["keep"] = keep.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>Genera una frase de recuperación nueva, la guarda para las copias y la devuelve para pintarla una vez.</summary>
    /// <param name="actor">Quien la genera; la auditoría lo guarda.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <returns>La frase, con sus grupos, para el kit. Es la única vez que sale de este objeto.</returns>
    /// <exception cref="AutoSnapshotException"><see cref="AutoSnapshotError.NotConfigured"/> si aún no se guardó el lugar;
    /// <see cref="AutoSnapshotError.KeyFileBlocked"/> si el archivo de la clave está ocupado, y entonces la frase no cambia.</exception>
    /// <remarks>
    /// <para>Una frase nueva deja sin poder abrir las copias anteriores con ella: eso se avisa en la pantalla, y por eso pide la
    /// contraseña en el punto de entrada (ADR 0043, D6).</para>
    /// <para>La clave se guarda primero, con su sal y sus iteraciones, y la base después. El orden no importa para la seguridad:
    /// si la segunda escritura falla, las dos mitades no coinciden, no se copia y se avisa (ADR 0043).</para>
    /// </remarks>
    public string NewPhrase(Actor actor, string workstation)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (_store.Settings() is null)
        {
            throw new AutoSnapshotException(AutoSnapshotError.NotConfigured);
        }

        var phrase = RecoveryPhrase.Generate();
        if (!RecoveryPhrase.TryNormalize(phrase, out var normalized))
        {
            throw new InvalidOperationException("la frase generada no se normaliza: el generador y la normalización no concuerdan");
        }

        var installSalt = RandomNumberGenerator.GetBytes(SaltLength);
        var iterations = SnapshotFormat.Iterations;
        var snapshotKey = SnapshotFormat.SnapshotKey(normalized, installSalt, iterations);
        try
        {
            using var secret = new SnapshotSecret(snapshotKey, installSalt, iterations);
            _keyring.Store(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(snapshotKey);
        }

        var recoveryCheck = SnapshotFormat.RecoveryCheck(normalized, installSalt, iterations);
        var now = _time.GetLocalNow();
        _store.SavePhrase(installSalt, iterations, now, recoveryCheck);
        _audit.Record(AuditKind.AutoSnapshotPhraseSet, actor, workstation, new Dictionary<string, string>(StringComparer.Ordinal));
        return phrase;
    }
}
