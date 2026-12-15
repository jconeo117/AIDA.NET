namespace Aida.Platform.Snapshots;

/// <summary>Cómo está la copia automática: si tiene lugar y frase, cuándo fue la última buena y si está atrasada.</summary>
/// <remarks>La pantalla lee esto y no calcula nada: el aviso de la cabecera y el panel salen de la misma respuesta.</remarks>
/// <param name="Settings">La configuración; <see langword="null"/> si nunca se guardó un lugar.</param>
/// <param name="Key">Cómo está la clave de la copia en este equipo.</param>
/// <param name="LastSucceeded">La última copia buena; <see langword="null"/> si no hay ninguna.</param>
/// <param name="LastFailed">El último intento fallido; <see langword="null"/> si no hay ninguno.</param>
/// <param name="Stale">Si la última copia buena es demasiado vieja. Solo tiene sentido con frase.</param>
public sealed record AutoSnapshotStatus(AutoSnapshotSettings? Settings, SnapshotKeyState Key,
    AutoSnapshotRun? LastSucceeded, AutoSnapshotRun? LastFailed, bool Stale)
{
    /// <summary>Si la clave se abre y coincide con la base: se puede copiar.</summary>
    /// <remarks>Se calcula de <see cref="Key"/> para que no puedan decir cosas distintas.</remarks>
    public bool KeyAvailable => Key == SnapshotKeyState.Available;
}
