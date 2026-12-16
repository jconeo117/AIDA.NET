using System.Globalization;
using Aida.Platform.Audit;

namespace Aida.Platform.Snapshots;

/// <summary>Deja constancia de cada intento de copia automática: la fila de intentos y la línea de auditoría.</summary>
/// <remarks>
/// <para>Sale del ejecutor para que este solo decida qué pasos da y en qué orden. Escribir el resultado es otra responsabilidad:
/// qué dato va a cada sitio, y que lo que se guarda en la constancia y en la auditoría no se separe.</para>
/// <para>Si no se puede escribir (el equipo de AIDA sin sitio), la excepción sale tal cual. El ejecutor no vuelve a intentar el
/// mismo minuto: apunta en memoria cuándo terminó el intento (ADR 0043).</para>
/// </remarks>
internal sealed class AutoSnapshotJournal
{
    private readonly AutoSnapshotStore _store;
    private readonly AuditLog _audit;
    private readonly TimeProvider _time;

    /// <summary>Crea el registro.</summary>
    /// <param name="store">La constancia de los intentos.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="time">El reloj, para la hora en que termina el intento.</param>
    internal AutoSnapshotJournal(AutoSnapshotStore store, AuditLog audit, TimeProvider time)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Anota un intento que salió bien.</summary>
    /// <param name="started">Cuándo empezó.</param>
    /// <param name="trigger">Qué lo pidió: <c>schedule</c> o <c>manual</c>.</param>
    /// <param name="actor">Quien lo hizo.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="file">El nombre de la copia.</param>
    /// <param name="bytes">Lo que ocupa.</param>
    /// <param name="leftover">Cuántas copias viejas no se pudieron borrar, o <c>unknown</c>; <see langword="null"/> si ninguna.</param>
    /// <returns>El intento, ya guardado.</returns>
    /// <remarks>Las copias viejas que se quedaron no vuelven fallida la nueva: la auditoría solo las cuenta (ADR 0043).</remarks>
    internal AutoSnapshotRun Succeeded(DateTimeOffset started, string trigger, Actor actor, string workstation, string file, long bytes,
        string? leftover)
    {
        var finished = _time.GetLocalNow();
        var id = _store.AddRun(started, finished, true, file, bytes, null, trigger, actor.Id);
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["file"] = file,
            ["bytes"] = bytes.ToString(CultureInfo.InvariantCulture),
            ["trigger"] = trigger,
        };
        if (leftover is not null)
        {
            data["leftover"] = leftover;
        }

        _audit.Record(AuditKind.AutoSnapshotCreated, actor, workstation, data);
        return new AutoSnapshotRun(id, started, finished, true, file, bytes, null, trigger, actor.Id);
    }

    /// <summary>Anota un intento que falló.</summary>
    /// <param name="started">Cuándo empezó.</param>
    /// <param name="trigger">Qué lo pidió: <c>schedule</c> o <c>manual</c>.</param>
    /// <param name="actor">Quien lo hizo.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="reason">El código del motivo.</param>
    /// <returns>El intento, ya guardado.</returns>
    /// <remarks>Un fallo no borra ninguna copia anterior: el reparto solo corre después de una copia buena.</remarks>
    internal AutoSnapshotRun Failed(DateTimeOffset started, string trigger, Actor actor, string workstation, string reason)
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
}
