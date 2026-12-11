namespace Aida.Platform.Snapshots;

/// <summary>Cuándo toca la copia automática: una función pura, sin reloj ni base, que decide con la hora que recibe.</summary>
/// <remarks>
/// <para>Es pura para que el calendario se pruebe sin esperar a las dos de la mañana, y para que el arranque no dependa de
/// nada que no sea la hora que se le da (ADR 0043). Cubre también el arranque: si la aplicación estuvo apagada a la hora
/// programada, la última copia es anterior al último momento programado, y la copia se hace al encender.</para>
/// </remarks>
public static class AutoSnapshotSchedule
{
    /// <summary>Cuánto se espera tras un intento fallido antes de reintentar.</summary>
    /// <remarks>Una hora: lo bastante corto para que un disco desconectado se recupere el mismo día, y lo bastante largo para no
    /// escribir en la carpeta cada minuto mientras el fallo dura.</remarks>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>Cuánto puede tener la última copia buena antes de que la copia esté atrasada.</summary>
    /// <remarks>Veintiséis horas: veinticuatro más un margen. Con 24 exactas, la copia de las 20:00 de ayer avisaría a las 20:01.</remarks>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(26);

    /// <summary>El último momento programado que no es posterior a <paramref name="now"/>.</summary>
    /// <param name="settings">La hora y el minuto de la copia diaria.</param>
    /// <param name="now">El instante de referencia.</param>
    /// <returns>Hoy a esa hora si ya llegó; si no, ayer a esa hora.</returns>
    public static DateTimeOffset LastSlot(AutoSnapshotSettings settings, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, settings.Hour, settings.Minute, 0, now.Offset);
        return today <= now ? today : today.AddDays(-1);
    }

    /// <summary>Si toca hacer la copia ahora.</summary>
    /// <param name="settings">La configuración; sin frase, nunca toca.</param>
    /// <param name="now">El instante de referencia.</param>
    /// <param name="lastSucceeded">Cuándo fue la última copia buena; <see langword="null"/> si nunca.</param>
    /// <param name="lastAttempt">Cuándo fue el último intento, bueno o malo; <see langword="null"/> si nunca.</param>
    /// <returns><see langword="true"/> si hay frase, no hay copia buena desde el último momento programado, y el último intento
    /// (si lo hubo) es de hace al menos <see cref="RetryAfter"/>.</returns>
    /// <remarks>El reintento espera una hora desde el último intento, no desde la última copia buena: un fallo no debe volver a
    /// escribir en la carpeta cada minuto.</remarks>
    public static bool IsDue(AutoSnapshotSettings settings, DateTimeOffset now, DateTimeOffset? lastSucceeded, DateTimeOffset? lastAttempt) =>
        settings.HasPhrase
        && (lastSucceeded is null || lastSucceeded < LastSlot(settings, now))
        && (lastAttempt is null || now - lastAttempt >= RetryAfter);

    /// <summary>Si la última copia buena es demasiado vieja.</summary>
    /// <param name="now">El instante de referencia.</param>
    /// <param name="lastSucceeded">Cuándo fue la última copia buena; <see langword="null"/> si nunca.</param>
    /// <returns><see langword="true"/> si no hay copia buena, o si pasó <see cref="StaleAfter"/> desde ella.</returns>
    public static bool IsStale(DateTimeOffset now, DateTimeOffset? lastSucceeded) =>
        lastSucceeded is null || now - lastSucceeded > StaleAfter;
}
