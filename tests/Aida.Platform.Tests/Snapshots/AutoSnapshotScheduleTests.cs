using Aida.Platform.Snapshots;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class AutoSnapshotScheduleTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);
    private static readonly byte[] DummySalt = new byte[16];

    private static AutoSnapshotSettings SettingsWithPhrase(int hour = 20, int minute = 0) =>
        new("/copias", hour, minute, 14, DummySalt, SnapshotFormat.Iterations, new DateTimeOffset(2026, 11, 1, 10, 0, 0, Offset));

    private static AutoSnapshotSettings SettingsWithoutPhrase(int hour = 20, int minute = 0) =>
        new("/copias", hour, minute, 14, null, null, null);

    public static TheoryData<string, bool, DateTimeOffset, DateTimeOffset?, DateTimeOffset?, bool> CasosDeIsDue()
    {
        var day = new DateTimeOffset(2026, 11, 15, 20, 30, 0, Offset);
        var yesterdayOk = new DateTimeOffset(2026, 11, 14, 20, 5, 0, Offset);
        var todayOk = new DateTimeOffset(2026, 11, 15, 20, 1, 0, Offset);
        var beforeSlot = new DateTimeOffset(2026, 11, 15, 19, 59, 0, Offset);
        var nextMorningAfterMissedSlot = new DateTimeOffset(2026, 11, 16, 8, 0, 0, Offset);
        var twoDaysAgoOk = new DateTimeOffset(2026, 11, 14, 20, 5, 0, Offset);

        return new TheoryData<string, bool, DateTimeOffset, DateTimeOffset?, DateTimeOffset?, bool>
        {
            // Sin frase: nunca toca
            { "sin_frase", false, day, null, null, false },
            // Nunca hubo copia: toca
            { "nunca_hubo_copia", true, day, null, null, true },
            // La de hoy ya hecha: no toca
            { "la_de_hoy_ya_hecha", true, day, todayOk, todayOk, false },
            // La hora aún no llega y la de ayer se hizo: no toca
            { "hora_no_llega_y_ayer_hecha", true, beforeSlot, yesterdayOk, yesterdayOk, false },
            // Apagado a la hora (20:00 del día 15), al arrancar al día siguiente a las 08:00: toca
            { "apagado_a_la_hora_arranca_al_dia_siguiente", true, nextMorningAfterMissedSlot, twoDaysAgoOk, twoDaysAgoOk, true },
            // Fallo hace 30 minutos: espera RetryAfter (1h), no toca
            { "fallo_hace_30_minutos", true, day, yesterdayOk, day.AddMinutes(-30), false },
            // Fallo hace 59 minutos: todavía no toca
            { "fallo_hace_59_minutos", true, day, yesterdayOk, day.AddMinutes(-59), false },
            // Fallo hace 60 minutos exactos: toca
            { "fallo_hace_60_minutos", true, day, yesterdayOk, day.AddMinutes(-60), true },
            // Fallo hace 61 minutos: toca
            { "fallo_hace_61_minutos", true, day, yesterdayOk, day.AddMinutes(-61), true },
            // Exactamente a la hora del slot sin copia aún: toca
            { "exactamente_en_la_hora_del_slot", true, new DateTimeOffset(2026, 11, 15, 20, 0, 0, Offset), yesterdayOk, yesterdayOk, true },
        };
    }

    [Theory]
    [MemberData(nameof(CasosDeIsDue))]
    public void IsDue_cumple_la_tabla_de_casos(string caso, bool hasPhrase, DateTimeOffset now, DateTimeOffset? lastSucceeded,
        DateTimeOffset? lastAttempt, bool expected)
    {
        var settings = hasPhrase ? SettingsWithPhrase() : SettingsWithoutPhrase();
        var actual = AutoSnapshotSchedule.IsDue(settings, now, lastSucceeded, lastAttempt);
        Assert.True(expected == actual, $"Caso '{caso}': se esperaba {expected} y salió {actual}.");
    }

    [Theory]
    [InlineData(null, true)]    // nunca hubo copia -> atrasada
    [InlineData(25.0, false)]   // 25 horas después -> al día
    [InlineData(26.0, false)]   // 26 horas exactas -> al día (límite StaleAfter)
    [InlineData(26.1, true)]    // > 26 horas -> atrasada
    [InlineData(27.0, true)]    // 27 horas después -> atrasada
    public void IsStale_cumple_la_tabla_de_horas(double? hoursAgo, bool expected)
    {
        var now = new DateTimeOffset(2026, 11, 16, 22, 0, 0, Offset);
        DateTimeOffset? lastSucceeded = hoursAgo is null ? null : now.AddHours(-hoursAgo.Value);
        Assert.Equal(expected, AutoSnapshotSchedule.IsStale(now, lastSucceeded));
    }

    [Fact]
    public void LastSlot_devuelve_hoy_si_ya_llego_y_ayer_si_aun_no()
    {
        var settings = SettingsWithPhrase(hour: 20, minute: 15);
        var before = new DateTimeOffset(2026, 11, 15, 20, 14, 59, Offset);
        var exact = new DateTimeOffset(2026, 11, 15, 20, 15, 0, Offset);
        var after = new DateTimeOffset(2026, 11, 15, 23, 0, 0, Offset);

        Assert.Equal(new DateTimeOffset(2026, 11, 14, 20, 15, 0, Offset), AutoSnapshotSchedule.LastSlot(settings, before));
        Assert.Equal(new DateTimeOffset(2026, 11, 15, 20, 15, 0, Offset), AutoSnapshotSchedule.LastSlot(settings, exact));
        Assert.Equal(new DateTimeOffset(2026, 11, 15, 20, 15, 0, Offset), AutoSnapshotSchedule.LastSlot(settings, after));
    }
}
