namespace Aida.Platform.Snapshots;

/// <summary>Un intento de copia automática o manual, tal como queda en la constancia.</summary>
/// <remarks>Es lo que se consulta para el estado, el aviso y el CSV; la auditoría encadenada guarda la prueba (ADR 0043, D4).</remarks>
/// <param name="Id">El número del intento.</param>
/// <param name="StartedAt">Cuándo empezó.</param>
/// <param name="FinishedAt">Cuándo terminó, bien o mal.</param>
/// <param name="Succeeded">Si la copia se hizo, se verificó y se renombró.</param>
/// <param name="File">El nombre del archivo, si salió bien; <see langword="null"/> si no.</param>
/// <param name="Bytes">El tamaño del archivo, si salió bien.</param>
/// <param name="Reason">El código del motivo del fallo, de <see cref="AutoSnapshotError"/>; <see langword="null"/> si salió bien.</param>
/// <param name="Trigger">Quién lo pidió: <c>schedule</c> o <c>manual</c>.</param>
/// <param name="Actor">Quién lo pidió: el sistema o la persona.</param>
public sealed record AutoSnapshotRun(long Id, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, bool Succeeded,
    string? File, long? Bytes, string? Reason, string Trigger, string Actor);
